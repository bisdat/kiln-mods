using Kiln;

namespace Bisdat.SurvivorWarehouse;

public sealed partial class WarehouseMod
{
    private KeyBinding? padOpen;
    private (uint Code, int Controller)? activationPress;
    private uint activationWorld;
    private bool activationReady;

    private void ClearInput()
    {
        activationPress = null;
        activationReady = false;
    }

    private bool OnInput(KeyPress key)
    {
        lock (clientGate)
        {
            var chord = padOpen?.Key ?? KeyChord.None;
            if (phase != Phase.Idle || (!key.Owned && (!key.IsPad || !key.Down || key.Chord != chord)))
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
        return false;
    }

    private void SampleHandoff(UiDraw ui)
    {
        lock (clientGate)
        {
            if (phase is Phase.Release or Phase.Authorizing or Phase.Reading)
                presentation.Sample(ui.FrameNumber, false, ui.Capturing, ui.MenuOpen, ui.ButtonHeld(UiMouseButton.Left));
        }
    }
}
