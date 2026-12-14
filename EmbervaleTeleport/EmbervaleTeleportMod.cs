using Kiln;

namespace EmbervaleTeleport;

internal sealed record TripNotice(string Id, bool Arrived, string Message) : INetMessage<TripNotice>
{
    public void Encode(NetWriter writer) => writer.String(Id).Bool(Arrived).String(Message);
    public static TripNotice Decode(ref NetReader reader) => new(reader.String(32), reader.Bool(), reader.String(2048));
}

public sealed class EmbervaleTeleportMod : Mod
{
    internal const string DiagnosticActionId = TravelRequest.DiagnosticAction;
    private readonly RequestLedger<(ulong Account, Guid Character, EntityId Entity)> _requests = new();
    private ModConfig<EmbervaleTeleportServerConfig> _serverConfig = null!;
    private NetChannel? _notices;
    private ClientGesture? _gesture;
    private IDisposable? _diagnosticAction;
    private IDisposable? _moveAction;
    private IDisposable? _legacyAction;
    private IDisposable? _previousAction;
    private IDisposable? _command;
    private volatile bool _unloading;

    public override void OnLoad()
    {
        // Register before a hosted world opens. A joined client's own registration is unused.
        _serverConfig = Config.Register<EmbervaleTeleportServerConfig>(ConfigKind.Server);
        _notices = Network.Channel("embervale-teleport:trip", "1", required: false)
            .Register<TripNotice>((notice, _) => Client.Post(() => _gesture?.TripFinished(notice.Id, notice.Arrived, notice.Message)), NetDirection.ToClient);
        var permission = MapPermission.Custom(CheckMapPermission);
        _diagnosticAction = MapActions.Handle(DiagnosticActionId, permission, request => Handle(request, viaMap: true));
        _moveAction = MapActions.Handle(TravelRequest.Action, permission, request => Handle(request, viaMap: true));
        _previousAction = MapActions.Handle(TravelRequest.PreviousAction, permission, request => Handle(request, viaMap: true));
        _legacyAction = MapActions.Handle(TravelRequest.LegacyAction, permission, request => Handle(request, viaMap: true));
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
            _gesture = new ClientGesture(Context.Log, config);
        }
    }

    public override void OnUnload()
    {
        _unloading = true;
        _gesture?.Dispose();
        _notices?.Dispose();
        _command?.Dispose();
        _previousAction?.Dispose();
        _legacyAction?.Dispose();
        _moveAction?.Dispose();
        _diagnosticAction?.Dispose();
        _requests.Close();
    }

    private string? CheckMapPermission(MapActionRequest request)
    {
        var id = TravelRequest.Parse(request.Action, request.Argument)?.Id.ToString("N") ?? "invalid";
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
        if (TravelRequest.Parse(request.Action, request.Argument) is not { } travel)
        {
            Context.Log.Info("Server preflight refused an invalid request ID.");
            return MapActionResult.Refuse("Invalid request ID.");
        }

        var nonce = travel.Id;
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
        var movement = request.Action is TravelRequest.Action or TravelRequest.PreviousAction or TravelRequest.LegacyAction;
        var movementUncertain = false;
        var admission = _requests.Admit(session, sender, nonce, movement);
        if (admission != Admission.Accepted)
            return Report(MapActionResult.Refuse(admission switch
            {
                Admission.Duplicate => "This request was already received.",
                Admission.Busy => "You already have a request in progress.",
                Admission.Uncertain => "A previous protected trip has an unknown outcome in this world.",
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
                var result = await Move(request, travel, Current, value => movementUncertain = value);
                // The protected trip can outlive the ten-second map-action reply window.
                if (request.Action == TravelRequest.Action && PlayerIsCurrent())
                {
                    var notice = new TripNotice(nonce.ToString("N"), result.Ok, result.Message ?? result.Reason ?? "Trip ended.");
                    if (request.Hosted) Client.Post(() => _gesture?.TripFinished(notice.Id, notice.Arrived, notice.Message));
                    else
                    {
                        try
                        {
                            if (_notices?.SendTo(request.Player, notice) != true)
                                Context.Log.Warn($"Trip notice id={nonce:N} could not be delivered.");
                        }
                        catch (InvalidOperationException error)
                        {
                            Context.Log.Warn($"Trip notice id={nonce:N} unavailable. {error.Message}");
                        }
                    }
                }
                return Report(result);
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

    private static bool ProtectionAvailable() => Capabilities.Is("kiln.rules") && ProtectedTeleport.Available;

    private async Task<MapActionResult> Move(MapActionRequest request, TravelRequest travel, Func<bool> current, Action<bool> uncertain)
    {
        if (!ProtectionAvailable())
        {
            Context.Log.Info($"Protected teleport diagnostic id={travel.Id:N}, " +
                $"rules={Capabilities.Is("kiln.rules")}, protected={ProtectedTeleport.Available}, " +
                $"combat={Combat.Available}, falls={Combat.Status?.Falls.ToString() ?? "unknown"}, " +
                $"world={World.Available}, teleport={Teleport.Available}.");
            return MapActionResult.Refuse("Protected teleport is unavailable on this host.");
        }
        if (!Capabilities.Is("kiln.build") || !Capabilities.Is("build.read") || Build.Grid is not { } grid)
            return MapActionResult.Fail("Server terrain or teleport service unavailable.");
        var nonce = travel.Id;
        var mode = _serverConfig.Value.LandingValidation;
        var radiusLimit = Math.Clamp(_serverConfig.Value.NearbyLandingRadius, 0, 5);
        var budget = new LandingBudget();
        var started = Environment.TickCount64;
        var until = started + Math.Min(6000, (long)request.TimeLeft.TotalMilliseconds - 3500);
        bool Active() => current() && Environment.TickCount64 < until && ProtectionAvailable() && Capabilities.Is("build.read") && Capabilities.Is("kiln.build");
        var x = request.Position.X;
        var z = request.Position.Z;
        Context.Log.Info($"Resolve id={nonce:N}, method={travel.Method}, click=({x},{z}), marker={travel.Marker}, mode={mode}, remaining={request.TimeLeft.TotalMilliseconds:F0}ms.");

        async Task<LandingResult> ResolveAt(double targetX, double targetZ, double? markerY)
        {
            var strict = mode == LandingMode.Strict;
            long nextRead = 0;
            var radius = strict ? 0.4 : grid.CellSize * LandingColumn.RelaxedHalfWidthCells;
            var full = Build.BoxBetween(new(targetX - (strict ? radius : 0), Math.Max(0, grid.Origin.Y), targetZ - (strict ? radius : 0)),
                new(targetX + (strict ? radius : 0), 1500, targetZ + (strict ? radius : 0)));
            bool Inside(CellBox area) => !area.IsEmpty && area.X >= 0 && area.Z >= 0 &&
                area.End.X <= grid.CellsX && area.End.Z <= grid.CellsZ &&
                area.SizeY <= 4096 && area.Count <= 100000;

            ColumnReading Read(CellBox area, double clearance, double variation)
            {
                if (!Inside(area)) return new(null, "OutsideGrid");
                if (!budget.TryReadArea()) return new(null, "VoxelReadLimit");
                if (!Build.IsLoaded(area))
                {
                    nextRead = Environment.TickCount64 + 75;
                    return new(null, "WaitingForTiles", true);
                }
                if (!Build.TryRead(area, out var voxels)) return new(null, "TerrainReadUnavailable", true);
                return LandingColumn.Surface(Array.ConvertAll(voxels, v => v.Raw), area.SizeX, area.SizeY, area.SizeZ,
                    Build.CornerOf(area.Min).Y, grid.CellSize, clearance, variation);
            }

            ColumnReading Patch(double y)
            {
                var step = 2 * grid.CellSize;
                var patch = Build.BoxBetween(new(targetX - radius, y - step - grid.CellSize, targetZ - radius),
                    new(targetX + radius, y + step + 2, targetZ + radius));
                return Read(patch, 2, step);
            }

            var top = full.End.Y;
            ColumnReading ReadLanding()
            {
                var column = strict ? Read(full, 2.5, 0.5) : markerY is { } hint && Math.Pow(targetX - x, 2) + Math.Pow(targetZ - z, 2) <= 4 ? Patch(hint) :
                    LandingColumn.ReadCenter(full.Y, ref top,
                        (low, height) => Read(full with { Y = low, SizeY = height }, 0, 0), Patch);
                return markerY.HasValue && column.Y.HasValue && Math.Abs(column.Y.Value - markerY.Value) > 0.75
                    ? new(null, "MarkerElevationMismatch") : column;
            }

            var deadline = markerY.HasValue ? Math.Min(until, Environment.TickCount64 + 500) : until;
            bool WithinBudget() => Active() && Environment.TickCount64 < deadline;
            async Task<TerrainPoint?> FindGround(double fromY)
            {
                var budget = Math.Min(350, deadline - Environment.TickCount64);
                if (budget <= 0 || !WithinBudget()) return null;
                var query = request with { Position = new(targetX, 0, targetZ) };
                Context.Log.Info($"FindGroundAsync begin id={nonce:N}, fromY={fromY}, budget={budget}ms.");
                var point = await query.FindGroundAsync(fromY, TimeSpan.FromMilliseconds(budget));
                Context.Log.Info($"FindGroundAsync end id={nonce:N}, result={point?.ToString() ?? "null (see kiln.map debug)"}.");
                return point is { } p ? new(p.X, p.Y, p.Z) : null;
            }
            TerrainRayReply Query(TerrainRay ray)
            {
                var result = Cast(ray);
                Context.Log.Info($"Ground ray id={nonce:N}, from={ray.From}, to={ray.To}, ok={result.Ok}, reason={result.Reason}, hit={result.Hit}.");
                return result;
            }
            async Task NextRead()
            {
                do { await Context.Scheduler.NextTick(); }
                while (WithinBudget() && Environment.TickCount64 < nextRead);
            }
            return await LandingColumn.Resolve(mode, targetX, targetZ, WithinBudget, ReadLanding, Query, NextRead, FindGround, budget);
        }

        var (source, landing) = await LandingColumn.Select(x, z, travel.Marker, Active, ResolveAt,
            reason => Context.Log.Info($"Native marker id={nonce:N}, marker={travel.Marker?.Id}, result={reason}."));
        var direct = landing.Reason;
        var nearby = await LandingColumn.SelectNearby(x, z, radiusLimit, landing, Active,
            async () => await Context.Scheduler.NextTick(), (cx, cz) => ResolveAt(cx, cz, null));
        var examined = nearby.Examined;
        landing = nearby.Result;
        if (examined > 0 && landing.Point.HasValue) source = "nearby-terrain";
        var displacement = landing.Point is { } selected
            ? Math.Sqrt(Math.Pow(selected.X - x, 2) + Math.Pow(selected.Z - z, 2)) : double.NaN;
        Context.Log.Info($"Selection id={nonce:N}, requested=({x},{z}), direct={direct}, nearbyCandidates={examined}, radius={radiusLimit}, displacement={displacement:F2}m, readIterations={budget.Reads}/96, voxelAreas={budget.VoxelReads}/96, completedRays={budget.CompletedRays}/4, refusals={budget.Refusals}/8, helpers={budget.Helpers}/1, elapsed={Environment.TickCount64-started}/{until-started}ms.");
        Context.Log.Info($"Landing id={nonce:N}, source={source}, mode={mode}, reason={landing.Reason}, surface={landing.Point}.");
        if (landing.Point is not { } surface)
        {
            if (!current()) return MapActionResult.Refuse("Landing request lost its session, permission or service.");
            if (Environment.TickCount64 >= until)
                return MapActionResult.Refuse($"Landing timed out ({landing.Reason}).");
            if (examined > 0) return MapActionResult.Refuse("No safe nearby landing was confirmed.");
            return MapActionResult.Refuse(landing.Reason switch
            {
                "BuildingMaterial" => "A building occupies the landing area.",
                "InsufficientClearance" => "There is too little headroom at the destination.",
                "TerrainVariation" => "The ground is too uneven for this landing mode.",
                "MissingSupport" => "The landing area lacks terrain support.",
                "OccupiedRayOrigin" => "The ground probe started inside solid terrain.",
                "RayMiss / FindGroundUnresolved" or "RayMiss" => "The server could not confirm a ground crossing.",
                _ => $"Landing refused ({landing.Reason})."
            });
        }
        if (!Active() || !ProtectionAvailable()) return MapActionResult.Refuse("Landing request expired or unavailable.");
        var outcome = await ProtectedMove(request, TeleportMovement.Destination(surface), nonce, current, uncertain);
        return outcome.Ok && source == "nearby-terrain"
            ? MapActionResult.Done($"Landed on nearby terrain ({displacement:F1} m away).") : outcome;
    }

    private async Task<MapActionResult> ProtectedMove(MapActionRequest request, TerrainPoint destination, Guid nonce, Func<bool> current, Action<bool> uncertain)
    {
        var entity = request.Player;
        TerrainPoint? Read() => World.TryGetPosition(entity, out var p) ? new(p.X, p.Y, p.Z) : null;
        if (!current() || Read() is not { IsFinite: true } start)
            return MapActionResult.Refuse("The requesting player is no longer available.");
        Context.Log.Info($"Move id={nonce:N}, from={start}, verified landing={destination}.");
        if (!ProtectedTeleport.Available) return MapActionResult.Refuse("Protected teleport is unavailable on this host.");
        var trip = ProtectedTeleport.To(entity, Position(destination));
        uncertain(true);
        var move = await trip.Completion;
        uncertain(false);
        Context.Log.Info($"Protected trip id={nonce:N}, trip={trip.Id}, outcome={move.Outcome}, reason={move.Reason}, target={move.Target}, final={move.Position}, clientConfirmed={move.ClientConfirmed}, elapsed={move.Elapsed}.");
        if (!current()) return MapActionResult.Fail("Session or authorization changed during the protected trip.");
        var live = Read();
        var result = TeleportMovement.Result(move, entity, destination, live);
        if (!result.Ok && move.Outcome == ProtectedTeleportOutcome.Landed)
            Context.Log.Info($"Unconfirmed landing id={nonce:N}, expected={destination}, live={live}, returnedPlayer={move.Player}, expectedPlayer={entity}.");
        return result;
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
