using Kiln;

namespace EmbervaleTeleport;

public sealed class EmbervaleTeleportMod : Mod
{
    internal const string MoveActionId = "teleport-landing-v15";
    internal const string DiagnosticActionId = "teleport-here";
    private readonly RequestLedger<(ulong Account, Guid Character, EntityId Entity)> _requests = new();
    private ModConfig<EmbervaleTeleportServerConfig> _serverConfig = null!;
    private ClientGesture? _gesture;
    private IDisposable? _diagnosticAction;
    private IDisposable? _moveAction;
    private IDisposable? _command;
    private volatile bool _unloading;

    public override void OnLoad()
    {
        // Register before a hosted world opens. A joined client's own registration is unused.
        _serverConfig = Config.Register<EmbervaleTeleportServerConfig>(ConfigKind.Server);
        var permission = MapPermission.Custom(CheckMapPermission);
        _diagnosticAction = MapActions.Handle(DiagnosticActionId, permission, request => Handle(request, viaMap: true));
        _moveAction = MapActions.Handle(MoveActionId, permission, request => Handle(request, viaMap: true));
        if (Chat.Available)
        {
            _command = Commands.Register("embervale-preflight", command => _ = RunChatDiagnostic(command),
                CommandPermission.Admin, description: "Check terrain at your current X/Z without moving.");
            Context.Log.Info("Registered admin chat diagnostic /embervale-preflight.");
        }
        else
        {
            Context.Log.Info("Chat diagnostic unavailable. Kiln chat service is off.");
        }
        if (Client.Available && Client.IsClient)
        {
            var config = Config.Register<EmbervaleTeleportConfig>(ConfigKind.Client);
            _gesture = new ClientGesture(Context.Log, config.Value.AllowUnclippedMapTargets);
        }
    }

    public override void OnUnload()
    {
        _unloading = true;
        _gesture?.Dispose();
        _command?.Dispose();
        _moveAction?.Dispose();
        _diagnosticAction?.Dispose();
        _requests.Close();
    }

    private string? CheckMapPermission(MapActionRequest request)
    {
        var id = Guid.TryParseExact(request.Argument, "N", out var nonce) ? nonce.ToString("N") : "invalid";
        Context.Log.Info($"Server received map request id={id}, action={request.Action}, hosted={request.Hosted}.");
        var refusal = MapPermission.Admin.Check(request);
        Context.Log.Info($"Server map permission id={id}, admin={refusal is null}.");
        return refusal;
    }

    private async Task RunChatDiagnostic(CommandContext command)
    {
        try
        {
            if (command.Count != 0)
            {
                command.Reply("Usage: /embervale-preflight");
                return;
            }
            var player = command.Source.Player;
            if (player.IsNone || !World.Available || !World.TryGetPosition(player, out var position))
            {
                command.Reply("Embervale Teleport needs a live player position on this server.");
                return;
            }
            if (Unavailable(viaMap: false) is { } why)
            {
                command.Reply($"Server preflight unavailable. {why}");
                return;
            }

            var id = Guid.NewGuid().ToString("N");
            // Public ground-query request constructed from the server's own position and sender.
            // This diagnostic exercises the backend without depending on a client MapView or transport.
            var request = new MapActionRequest(DiagnosticActionId, Context.Info.Id, player, "", 0,
                position with { Y = 0 }, null, id);
            var session = Client.ServerWorldSession;
            var sender = PlayerRef.Of(player);
            var refusal = MapPermission.Admin.Check(request);
            Context.Log.Info($"Server chat diagnostic id={id}, admin={refusal is null}.");
            var result = refusal is null ? await Handle(request, viaMap: false) : MapActionResult.Refuse(refusal);
            if (!_unloading && Client.Available && Client.ServerWorldSession == session &&
                World.Available && World.Status.WorldLive && Capabilities.Is("identity.entities") && sender.IsOnline)
                command.Reply(result.Reason ?? result.Message ?? "Preflight finished.");
        }
        catch (Exception error)
        {
            Context.Log.Error(error, "Server chat diagnostic failed.");
        }
    }

    private static string? Unavailable(bool viaMap)
    {
        if (viaMap && !Capabilities.Is("map.actions")) return Capabilities.Why("map.actions");
        if (!Client.Available) return "Kiln client/session service unavailable.";
        if (!World.Available) return "Kiln world service unavailable.";
        foreach (var capability in new[] { "identity.players", "identity.entities", "queries.voxel_ray", "kiln.build" })
            if (!Capabilities.Is(capability)) return Capabilities.Why(capability);
        return Build.Available ? null : "Kiln build service unavailable.";
    }

    private async Task<MapActionResult> Handle(MapActionRequest request, bool viaMap)
    {
        if (!Guid.TryParseExact(request.Argument, "N", out var nonce) || nonce == Guid.Empty)
        {
            Context.Log.Info("Server preflight refused an invalid request ID.");
            return MapActionResult.Refuse("Invalid request ID.");
        }

        MapActionResult Report(MapActionResult result)
        {
            Context.Log.Info($"Server reply id={nonce:N}, action={request.Action}, status={result.Status}. {result.Reason ?? result.Message}");
            return result;
        }

        if (!Preflight.InMap(request.Position.X, request.Position.Z) ||
            request.Height is not null || request.Marker is not null)
            return Report(MapActionResult.Refuse("Invalid surface map target."));
        if (_unloading) return Report(MapActionResult.Fail("Embervale Teleport is unloading."));
        if (Unavailable(viaMap) is { } why)
            return Report(MapActionResult.Fail($"Server preflight unavailable. {why}"));

        var session = Client.ServerWorldSession;
        if (session == 0 || request.Player.IsNone)
            return Report(MapActionResult.Refuse("No live player session."));
        var player = PlayerRef.Of(request.Player);
        if (!player.IsOnline || player.Entity.Id != request.Player)
            return Report(MapActionResult.Refuse("The player session could not be verified."));

        // Use the same server-resolved identity for the chat and map paths.
        var sender = player.SteamId != 0 ? (player.SteamId, Guid.Empty, EntityId.None) :
            player.HasCharacter ? (0UL, player.CharacterId, EntityId.None) : (0UL, Guid.Empty, request.Player);
        var movement = request.Action == MoveActionId;
        var movementUncertain = false;
        var admission = _requests.Admit(session, sender, nonce, movement);
        if (admission != Admission.Accepted)
            return Report(MapActionResult.Refuse(admission switch
            {
                Admission.Duplicate => "This request was already received.",
                Admission.Busy => "You already have a request in progress.",
                Admission.Uncertain => "A previous native move has an unknown outcome in this world.",
                Admission.Full => "The server reached this world's request limit.",
                _ => "This world is no longer accepting requests.",
            }));

        bool PlayerIsCurrent() => !_unloading && Client.ServerWorldSession == session &&
            World.Available && World.Status.WorldLive && Capabilities.Is("identity.players") &&
            Capabilities.Is("identity.entities") && player.IsOnline && PlayerRef.Of(request.Player) == player;

        bool Allowed() => MapPermission.Admin.Check(request) is null;
        bool Available() => Unavailable(viaMap) is null;

        try
        {
            var x = request.Position.X;
            var z = request.Position.Z;
            var target = FormattableString.Invariant($"X {x:F2}, Z {z:F2}");
            if (movement)
            {
                bool Current() => PlayerIsCurrent() && Allowed() && Available();
                return Report(await Move(request, nonce, Current, value => movementUncertain = value));
            }
            var search = new TerrainSearchResult(TerrainSearchStatus.Unresolved);
            var terrain = await Preflight.Resolve(x, z, PlayerIsCurrent, Allowed, Available,
                () => request.TimeLeft, async budget =>
                {
                    var anchorY = World.TryGetPosition(request.Player, out var playerPosition)
                        ? playerPosition.Y : double.NaN;
                    Context.Log.Info(FormattableString.Invariant($"Terrain search id={nonce:N}, {target}, lower={TerrainSearch.LowerY}, upper={TerrainSearch.UpperY}, anchorY={anchorY:F3}, budget={budget.TotalMilliseconds:F0}ms."));
                    var rays = 0;
                    TerrainRay? lastLoad = null;
                    var resolver = new TerrainSearch(x, z, anchorY, Queries.MaxRayLength, budget,
                        () => Environment.TickCount64,
                        () => Available() && PlayerIsCurrent() && Allowed() && request.TimeLeft > TimeSpan.Zero,
                        async () => await Context.Scheduler.NextTick(), Cast, ray =>
                        {
                            if (lastLoad != ray)
                            {
                                Context.Log.Info($"Terrain column load requested id={nonce:N}, from={ray.From}, to={ray.To}, realm={ray.Realm}.");
                                lastLoad = ray;
                            }
                            var ready = RequestTiles(nonce, ray);
                            if (ready == true) Context.Log.Info($"Terrain column tiles ready id={nonce:N}.");
                            return ready;
                        },
                        reading =>
                        {
                            var hit = reading.Reply.Hit;
                            Context.Log.Info($"Terrain ray id={nonce:N}, index={++rays}, purpose={reading.Purpose}, realm={reading.Ray.Realm}, " +
                                $"from={reading.Ray.From}, to={reading.Ray.To}, status={reading.State}, ok={reading.Reply.Ok}, " +
                                $"reason={reading.Reply.Reason ?? "none"}, hit={hit?.Position}, distance={hit?.Distance}, " +
                                $"material={hit?.Material}, voxel={hit?.Voxel}.");
                        });
                    search = await resolver.Run();
                    Context.Log.Info($"Terrain search id={nonce:N}, outcome={search.Status}, rays={rays}, surface={search.Surface}.");
                    return search.Surface;
                });

            return Report(terrain.Status switch
            {
                PreflightResult.SurfaceValidated when terrain.Surface is { } surface =>
                    MapActionResult.Done(FormattableString.Invariant($"Surface confirmed at {target}, Y {surface.Y:F2}. Diagnostic only.")),
                PreflightResult.Unavailable => MapActionResult.Fail($"Server preflight unavailable. {Unavailable(viaMap)}"),
                PreflightResult.Stale => MapActionResult.Refuse("The world or player session changed."),
                PreflightResult.Refused => MapActionResult.Refuse("Only a server admin may run this diagnostic."),
                PreflightResult.TerrainTimeout => MapActionResult.Fail($"Terrain search timed out ({search.Status})."),
                PreflightResult.NoSurface => MapActionResult.Fail($"Surface not confirmed ({search.Status})."),
                _ => MapActionResult.Fail("The server returned an invalid terrain surface."),
            });
        }
        catch (Exception error) when (error is KilnUnavailableException or BuildException or ArgumentException or InvalidOperationException)
        {
            Context.Log.Warn($"Map action id={nonce:N} interrupted. {error.Message}");
            return Report(MapActionResult.Fail("The server could not verify the operation."));
        }
        finally
        {
            _requests.Finish(session, sender, movementUncertain);
        }
    }

    private async Task<MapActionResult> Move(MapActionRequest request, Guid nonce, Func<bool> current, Action<bool> uncertain)
    {
        if (!Capabilities.Is("kiln.build") || !Teleport.Available || !Capabilities.Is("build.read") || Build.Grid is not { } grid)
            return MapActionResult.Fail("Server terrain or teleport service unavailable.");
        var x = request.Position.X;
        var z = request.Position.Z;
        var mode = _serverConfig.Value.LandingValidation;
        var until = Environment.TickCount64 + Math.Min(6000, (long)request.TimeLeft.TotalMilliseconds - 3500);
        bool Active() => current() && Environment.TickCount64 < until;
        var halfWidth = mode == LandingMode.Strict ? 0.4 : 0;
        var box = Build.BoxBetween(new(x - halfWidth, Math.Max(0, grid.Origin.Y), z - halfWidth),
            new(x + halfWidth, 1500, z + halfWidth));
        bool Inside(CellBox area) => !area.IsEmpty && area.X >= 0 && area.Z >= 0 &&
            area.End.X <= grid.CellsX && area.End.Z <= grid.CellsZ && area.SizeY <= 4096 && area.Count <= 100000;
        if (!Inside(box)) return MapActionResult.Refuse("Landing outside supported terrain grid.");

        ColumnReading Read(CellBox area, double clearance, double variation)
        {
            if (!Inside(area)) return new(null, "OutsideGrid");
            if (!Build.IsLoaded(area) || !Build.TryRead(area, out var voxels)) return new(null, "WaitingForTiles", true);
            return LandingColumn.Surface(Array.ConvertAll(voxels, v => v.Raw), area.SizeX, area.SizeY, area.SizeZ,
                Build.CornerOf(area.Min).Y, grid.CellSize, clearance, variation);
        }

        ColumnReading ReadPatch(double y)
        {
            var radius = grid.CellSize * LandingColumn.RelaxedHalfWidthCells;
            var step = 2 * grid.CellSize;
            var patch = Build.BoxBetween(new(x - radius, y - step - grid.CellSize, z - radius),
                new(x + radius, y + step + 2, z + radius));
            return Read(patch, 2, step);
        }

        var top = box.End.Y;
        ColumnReading ReadLanding() => mode == LandingMode.Strict ? Read(box, 2.5, 0.5) :
            LandingColumn.ReadCenter(mode, box.Y, ref top,
                (low, height) => Read(box with { Y = low, SizeY = height }, 0, 0), ReadPatch);

        var landing = await LandingColumn.Resolve(mode, x, z, Active, ReadLanding, Cast,
            async () => await Context.Scheduler.NextTick());
        Context.Log.Info($"Landing id={nonce:N}, mode={mode}, x={x:F2}, z={z:F2}, reason={landing.Reason}, surface={landing.Point}.");
        if (landing.Point is not { } surface)
        {
            if (!current()) return MapActionResult.Refuse("Landing request lost its session, permission or service.");
            if (Environment.TickCount64 >= until)
                return MapActionResult.Refuse($"Landing timed out ({landing.Reason}).");
            return MapActionResult.Refuse($"Landing refused ({landing.Reason}).");
        }
        if (!Active() || !Teleport.Available) return MapActionResult.Refuse("Landing request expired or unavailable.");
        return await MoveAndObserve(request.Player, TeleportMovement.Destination(surface), nonce, current, uncertain);
    }

    private async Task<MapActionResult> MoveAndObserve(EntityId entity, TerrainPoint destination, Guid nonce, Func<bool> current, Action<bool> uncertain)
    {
        TerrainPoint? Read() => World.TryGetPosition(entity, out var p) ? new(p.X, p.Y, p.Z) : null;
        if (!current() || Read() is not { IsFinite: true } start)
            return MapActionResult.Refuse("The requesting player is no longer available.");
        Context.Log.Info($"Move id={nonce:N}, from={start}, verified landing={destination}.");
        uncertain(true);
        var move = await Teleport.To(entity, Position(destination), new TeleportOptions { Checkpoint = true, FindGround = true });
        uncertain(move.Flags.HasFlag(TeleportFlags.TimedOut));
        if (!current()) return MapActionResult.Fail("Session or authorization changed during movement.");
        var arrival = new NativeArrival(move.Moved, move.Flags.HasFlag(TeleportFlags.TimedOut),
            move.Flags != TeleportFlags.None, move.Entity == entity, new(move.Position.X, move.Position.Y, move.Position.Z));
        var immediate = TeleportMovement.Verify(destination, arrival, Read());
        Context.Log.Info($"Move id={nonce:N}, native={move}, immediate={immediate}.");
        if (!move.Moved || move.Entity != entity) return MapActionResult.Fail($"Landing unverified ({immediate}, {move.Flags}).");
        var began = Environment.TickCount64;
        var result = await TeleportMovement.Observe(start, destination, current, Read, () => Environment.TickCount64 - began,
            async () => await Context.Scheduler.NextTick(),
            (due, age, point) => Context.Log.Info($"Arrival id={nonce:N}, due={due}ms, elapsed={age}ms, server={point}."));
        return immediate == MovementResult.Arrived && result == SustainedArrival.Confirmed ? MapActionResult.Done("Arrival confirmed.")
            : MapActionResult.Fail($"Landing unverified ({immediate}, {move.Flags}, {result}).");
    }

    private static TerrainRayReply Cast(TerrainRay ray)
    {
        try
        {
            var reply = Queries.RaycastVoxels(Position(ray.From), Position(ray.To), ray.Realm);
            return new(reply.Ok, reply.Reason,
                reply.Hit is { } hit ? new TerrainHit(new(hit.Position.X, hit.Position.Y, hit.Position.Z),
                    hit.Distance, hit.Material, hit.Voxel) : null);
        }
        catch (Exception error) when (error is KilnUnavailableException or InvalidOperationException or ArgumentException)
        {
            return new(false, error.Message);
        }
    }

    private bool? RequestTiles(Guid nonce, TerrainRay ray)
    {
        try
        {
            return Build.IsLoaded(Build.BoxBetween(Position(ray.From), Position(ray.To)));
        }
        catch (Exception error) when (error is KilnUnavailableException or InvalidOperationException or ArgumentException or BuildException)
        {
            Context.Log.Info($"Terrain column load refused id={nonce:N}. {error.Message}");
            return null;
        }
    }

    private static WorldPosition Position(TerrainPoint point) => new(point.X, point.Y, point.Z);
}
