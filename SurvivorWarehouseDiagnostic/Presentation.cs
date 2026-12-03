using System.Diagnostics;
using Kiln;

namespace Bisdat.SurvivorWarehouseDiagnostic;

// Ui.Frame and the client UI tick have separate clocks. Only fresh overlay frames after Hide count.
internal sealed class Presentation
{
    private int releasedFrames;
    private long sampledAt;
    public ulong Frame { get; private set; }
    public bool Capturing { get; private set; }
    public bool MenuOpen { get; private set; }
    public bool MouseHeld { get; private set; }

    public void Sample(ulong frame, bool open, bool capturing, bool menu, bool held)
    {
        if (frame == Frame) return;
        sampledAt = Stopwatch.GetTimestamp();
        Frame = frame;
        Capturing = capturing;
        MenuOpen = menu;
        MouseHeld = held;
        releasedFrames = open || capturing || menu || held ? 0 : Math.Min(2, releasedFrames + 1);
    }

    public bool Ready(GameScreen screen, bool open, bool menu, uint ownedWorkshop = 0) =>
        releasedFrames == 2 && Stopwatch.GetElapsedTime(sampledAt) < TimeSpan.FromSeconds(1) &&
        !open && !menu && screen.State == GameUiState.Play &&
        !screen.PopupOpen && (ownedWorkshop == 0 ? screen.Hud == HudScreen.InGame :
            MatchesWorkshop(screen, ownedWorkshop));

    public static bool MatchesWorkshop(GameScreen screen, uint workshop) =>
        workshop != 0 && screen.State == GameUiState.Play && screen.Hud == HudScreen.NpcCrafting &&
        screen.Crafting is { AtStation: true } menu && menu.Workshop == workshop;

    public static string DescribeOpen(EntityScreenOpenResult result) => result.Refusal switch
    {
        EntityScreenRefusal.NoCraftingMenu => "The game did not draw the survivor’s crafting menu. Kiln restored the HUD.",
        EntityScreenRefusal.None => "Kiln accepted the native request. Confirm visibility and input in game.",
        _ => "The game declined to open the crafting screen."
    };

    public static bool AllowsSelector(GameScreen screen, bool pending) =>
        !pending && screen.State == GameUiState.Play && screen.Hud != HudScreen.NpcCrafting;
}
