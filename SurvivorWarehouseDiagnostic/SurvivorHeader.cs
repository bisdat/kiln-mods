using Kiln;

namespace Bisdat.SurvivorWarehouseDiagnostic;

public sealed partial class Diagnostic
{
    private sealed record Tab(uint Survivor, string Label, float Left, float Right, int Page = 0);
    private static readonly KeyChord Previous = KeyChord.Parse("Pad:LB"), Next = KeyChord.Parse("Pad:RB"),
        Back = KeyChord.Parse("Pad:B");
    private KeyListener? input;
    private KeyBinding? padOpen;
    private int pressedController;
    private (uint Code, int Controller)? activationPress;
    private uint activationWorld;
    private bool activationReady;
    private readonly List<Tab> tabs = new();
    private float top, bottom;
    private uint pressedCode, pressedTarget;
    private (string Run, uint Survivor)? pendingNavigation;
    private bool queued => pendingNavigation.HasValue;
    private int pageStart = -1, pressedPage;
    private long layoutTime;

    private void ClearInput()
    {
        activationPress = null;
        activationReady = false;
        tabs.Clear();
        pressedCode = pressedTarget = 0;
        pendingNavigation = null;
        pageStart = -1;
        pressedPage = 0;
    }

    private Tab? Hit(KeyPress key)
    {
        if (key.Position is not { } p || p.Y < top || p.Y >= bottom) return null;
        return tabs.FirstOrDefault(t => p.X >= t.Left && p.X < t.Right);
    }

    private static KeyListener ListenForWarehouse(Func<KeyPress, bool> handle) =>
        KeyInput.Listen(handle, KeyListenFlags.Own | KeyListenFlags.Pointer | KeyListenFlags.Pad);

    private bool OnInput(KeyPress key)
    {
        lock (clientGate)
        {
            var chord = padOpen?.Key ?? KeyChord.None;
            if (phase == Phase.Idle && !key.Owned && (!key.IsPad || !key.Down || key.Chord != chord))
                return false;
            return HandleInput(key, Ui.Screens.Current, Client.ClientWorldSession, chord);
        }
    }

    private bool HandleInput(KeyPress key, GameScreen screen, uint world, KeyChord openChord)
    {
        if (unloaded) return false;
        if (phase == Phase.Idle)
        {
            bool gameplay = screen.State == GameUiState.Play && screen.Hud == HudScreen.InGame &&
                !screen.PopupOpen && !key.Captured && !key.TextInput;
            if (key.Owned && !key.Down && activationPress == (key.VirtualKey, key.Controller))
            {
                activationPress = null;
                activationReady = gameplay && world == activationWorld && !key.Leaked && key.Ended == KeyOwnEnd.None;
                return true;
            }
            if (!gameplay || !key.IsPad || key.Chord != openChord || !key.Down || key.Repeat) return false;
            if (activationPress == null && !activationReady)
            {
                activationWorld = world;
                activationPress = (key.VirtualKey, key.Controller);
            }
            return true;
        }
        bool back = (key.VirtualKey == 0x1b || key.VirtualKey == Back.VirtualKey) && key.Down && !key.Repeat;
        if ((phase is Phase.Active or Phase.Secondary) && active != null && IsSecondary(screen))
        {
            if (back && !key.Owned && !key.Captured && !key.TextInput && !screen.PopupOpen && menuWorld == world)
            {
                // Back can reach the input listener before the UI tick first samples this tab.
                if (phase == Phase.Active)
                {
                    ClearInput();
                    phase = Phase.Secondary;
                }
                backFrom = screen.Hud;
                backAt = System.Diagnostics.Stopwatch.GetTimestamp();
            }
            return false;
        }
        if (phase == Phase.Secondary) return false;
        if (menuWorld != world || screen.PopupOpen || key.Captured || key.TextInput ||
            (active != null && !Presentation.MatchesWorkshop(screen, active.Workshop)))
        {
            if (key.Owned && !key.Down && key.VirtualKey == pressedCode && key.Controller == pressedController)
                pressedCode = pressedTarget = 0;
            return false;
        }
        if (back)
        {
            // Let native Back run. Invalidate queued work before another UI update can submit it.
            closing = true;
            return false;
        }
        if (key.Owned)
        {
            if (key.Leaked)
            {
                // Kiln promises a matching release to the game if the raw press could not be masked.
                closing = true;
                return true;
            }
            if (key.VirtualKey != pressedCode || key.Controller != pressedController || key.Down) return true;
            var id = pressedTarget;
            int page = pressedPage;
            pressedPage = 0;
            pressedCode = pressedTarget = 0;
            if (key.Ended != KeyOwnEnd.None || closing || phase != Phase.Active ||
                key.Captured || key.TextInput || key.IsPointer && (Hit(key) is not { } tab || tab.Survivor != id || tab.Page != page)) return true;
            if (page != 0)
            {
                pageStart = Math.Clamp(pageStart + page, 0, choices.Count - 1);
                tabs.Clear();
                return true;
            }
            pendingNavigation = (run, id);
            return true;
        }
        if (active == null || closing || !key.Down || key.Captured || key.TextInput) return false;
        bool bumper = key.VirtualKey == Previous.VirtualKey || key.VirtualKey == Next.VirtualKey;
        if (key.Mods != 0) return bumper; // An overlapping bumper cannot reach the native tab strip.
        bool navigation = bumper || key.VirtualKey is 0x51 or 0x45;
        bool overTab = key.VirtualKey == 1 && Hit(key) != null;
        if (!navigation && !overTab) return false;
        if (phase != Phase.Active || key.Repeat || tabs.Count == 0 ||
            System.Diagnostics.Stopwatch.GetElapsedTime(layoutTime) > TimeSpan.FromMilliseconds(250))
            return true;
        uint idToSelect;
        int pageDelta = 0;
        if (key.VirtualKey == 1)
        {
            if (Hit(key) is not { } hit) return false;
            idToSelect = hit.Survivor;
            pageDelta = hit.Page;
        }
        else if (navigation)
        {
            int index = choices.FindIndex(c => c.Id == active.Id);
            int direction = key.VirtualKey == 0x51 || key.Chord == Previous ? -1 : 1;
            do { index = (index + choices.Count + direction) % choices.Count; }
            while (choices[index].Generation == null && choices[index].Id != active.Id);
            idToSelect = choices[index].Id;
        }
        else return false;
        if (idToSelect == 0 && pageDelta == 0) return true;
        if (!queued && pressedCode == 0 && phase == Phase.Active)
        {
            pressedPage = pageDelta;
            pressedTarget = idToSelect;
            pressedController = key.Controller;
            pressedCode = key.VirtualKey;
        }
        return true;
    }

    // Called from the client UI tick after world, screen and close checks, under clientGate.
    private void DispatchNavigation(GameScreen screen)
    {
        if (pendingNavigation is not { } request) return;
        pendingNavigation = null;
        if (request.Run != run || phase != Phase.Active || closing || active == null ||
            !Presentation.MatchesWorkshop(screen, active.Workshop)) return;
        var choice = choices.Find(c => c.Id == request.Survivor);
        if (choice != null) Select(choice);
    }

    // Render-thread measurements also define the window-thread hit rectangles.
#pragma warning disable KILNX033
    private bool HeaderAvailable => input?.Pointer == true && UiGameLook.Available;

    private void DrawHeader(UiDraw ui)
    {
        lock (clientGate)
        {
            tabs.Clear();
            if (unloaded || closing || phase is Phase.Idle or Phase.Secondary) return;
            presentation.Sample(ui.FrameNumber, false, ui.Capturing, ui.MenuOpen, ui.ButtonHeld(UiMouseButton.Left));
            if (ui.Width <= 0 || ui.Height <= 0 || active == null || ui.Capturing || ui.MenuOpen || Ui.Screens.Current.PopupOpen ||
                !Presentation.MatchesWorkshop(Ui.Screens.Current, active.Workshop)) return;
            var scale = Math.Max(0.1f, UiGameLook.Scale.Scale);
            var width = ui.Width * 0.94f;
            var device = UiWidgets.Input;
            bool pad = input?.Pad == true && device.Live && device.Device == UiInputDevice.Gamepad;
            var prevHint = pad ? "LB" : "Q";
            var nextHint = pad ? "RB" : "E";
            var keyWidth = Math.Min(44 * scale, width * 0.12f);
            var space = width - 2 * keyWidth;
            var widths = choices.Select(c => Math.Min(space,
                ui.MeasureStyledText(c.Name, GameTextStyle.UiTab, 0).Width + 18 * scale)).ToArray();
            int index = choices.FindIndex(c => c.Id == active.Id);
            int first = Math.Clamp(pageStart < 0 ? index : pageStart, 0, choices.Count - 1);
            int end = first + 1;
            float used = widths[first];
            while (end < choices.Count && used + widths[end] <= space) used += widths[end++];
            while (first > 0 && used + widths[first - 1] <= space) used += widths[--first];
            pageStart = first;
            float x = (ui.Width - used - 2 * keyWidth) / 2;
            top = 3 * scale;
            float textHeight = ui.MeasureStyledText("Ag", GameTextStyle.UiTab, 0).Height;
            bottom = top + Math.Max(27 * scale, textHeight + 8 * scale);
            void Add(uint id, string label, float w, int page = 0)
            {
                tabs.Add(new(id, label, x, x + w, page));
                x += w;
            }
            Add(0, prevHint, keyWidth, first == 0 ? 0 : -1);
            for (int i = first; i < end; i++)
            {
                var c = choices[i];
                var unit = widths[i];
                var label = c.Name;
                if (ui.MeasureStyledText(label, GameTextStyle.UiTab, 0).Width > unit - 8 * scale)
                {
                    while (label.Length > 1 && ui.MeasureStyledText(label + "…", GameTextStyle.UiTab, 0).Width > unit - 8 * scale)
                        label = label[..^1];
                    label += "…";
                }
                Add(c.Id, label, unit);
            }
            Add(0, nextHint, keyWidth, end == choices.Count ? 0 : end - first);
            foreach (var tab in tabs)
            {
                bool selected = tab.Survivor == active.Id;
                bool hovered = ui.Pointer is { } cursor && cursor.X >= tab.Left && cursor.X < tab.Right &&
                    cursor.Y >= top && cursor.Y < bottom;
                var fill = selected ? new Color(65, 56, 66, 248) : hovered ? new Color(47, 55, 56, 244) : new Color(36, 32, 52, 240);
                ui.DrawRect(tab.Left, top, tab.Right, bottom, fill, 0, true);
                ui.StyledText((tab.Left + tab.Right) / 2, (top + bottom - textHeight) / 2, tab.Label,
                    GameTextStyle.UiTab, 0, TextAlign.Center, UiLayer.Foreground);
                if (selected) ui.DrawRect(tab.Left, bottom - 2 * scale, tab.Right, bottom, new Color(226, 198, 131, 255), 0, true);
            }
            layoutTime = System.Diagnostics.Stopwatch.GetTimestamp();
        }
    }
#pragma warning restore KILNX033
}
