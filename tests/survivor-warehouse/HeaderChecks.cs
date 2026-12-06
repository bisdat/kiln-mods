using Kiln;

namespace Bisdat.SurvivorWarehouse;

// Compiled only in the regression executable. Feed production handlers deterministic frame and input samples.
public sealed partial class WarehouseMod
{
    public void CheckPreference()
    {
        var smith = new Choice(12, "Blacksmith", 51, 101, 2);
        var farmer = new Choice(13, "Farmer", 52, 102, 3);
        var screen = GameScreen.None with { State = GameUiState.Play, Hud = HudScreen.NpcCrafting,
            Crafting = new CraftingScreen(true, smith.Workshop, 5, false) };
        void Prepare()
        {
            ResetClient("fixture", false);
            choices.AddRange([smith, farmer]);
            phase = Phase.Opening;
            targetEntity = smith.Entity;
            target = smith;
        }
        bool Saved(uint id) => File.ReadAllText(PreferenceFile) == id.ToString();
        Prepare();
        var success = new EntityScreenOpenResult(new EntityId(smith.Entity), EntityScreenKind.NpcCrafting,
            EntityScreenRefusal.None, "");
        ConfirmOpen(screen, success, nameof(Ui.OpenEntityScreenSession), 0);
        preferred = 0;
        ReadPreference();
        if (preferred != smith.Id || !Saved(smith.Id)) throw new Exception("Successful open preference round trip");
        Prepare();
        var declined = new EntityScreenOpenResult(success.Target, success.Screen, EntityScreenRefusal.NotOffered,
            "  Hunter: no offer;  two spaces.");
        ConfirmOpen(screen, declined, nameof(Ui.OpenEntityScreenSession), 0);
        Remember(farmer.Id);
        foreach (var refusal in new[] { EntityScreenRefusal.Replaced, EntityScreenRefusal.NoCraftingMenu })
        {
            Prepare();
            ConfirmOpen(screen, new EntityScreenOpenResult(success.Target, success.Screen, refusal, ""), nameof(EntityScreenSession.SwitchTo), 0);
            if (phase != Phase.Idle || !Saved(farmer.Id)) throw new Exception($"Preference changed on {refusal}");
        }
        Prepare();
        targetEntity++;
        ConfirmOpen(screen, success, nameof(Ui.OpenEntityScreenSession), 0);
        if (phase != Phase.Idle || !Saved(farmer.Id)) throw new Exception("Unexpected entity accepted");
        Prepare();
        ConfirmOpen(screen with { Crafting = null }, success, nameof(Ui.OpenEntityScreenSession), 0);
        if (phase != Phase.Idle || !Saved(farmer.Id)) throw new Exception("Missing workshop accepted");
        Prepare();
        ConfirmOpen(screen, success, nameof(Ui.OpenEntityScreenSession), null);
        if (phase != Phase.Idle || !Saved(farmer.Id)) throw new Exception("Retired session accepted a success");
        Prepare();
        ConfirmOpen(screen, success, nameof(EntityScreenSession.SwitchTo), 1);
        if (!Saved(farmer.Id)) throw new Exception("Superseded completion saved its survivor");
        ResetClient("fixture", false);
    }

    internal static void CheckHeader()
    {
        static void Check(string label, bool ok)
        {
            if (!ok) throw new Exception(label);
            Console.WriteLine($"PASS {label}");
        }

        var session = new MenuSession("test");
        Check("server ignores duplicate, old and foreign selections", session.TakeSelection("test/2") &&
            !session.TakeSelection("test/2") && !session.TakeSelection("test/1") && !session.TakeSelection("foreign/3") &&
            session.TakeSelection("test/3"));
        var mod = new WarehouseMod();
        var e = new KeyPress(0x45, 0, 0, true, false, false, false);
        var carpenter = new Choice(10, "Carpenter", 50, 100, 1);
        var smith = new Choice(12, "Blacksmith", 51, 101, 2);
        var native = GameScreen.None with { State = GameUiState.Play, Hud = HudScreen.NpcCrafting,
            Crafting = new CraftingScreen(true, carpenter.Workshop, 123, false) };
        bool Input(KeyPress k) => mod.HandleInput(k, native, 0, KeyChord.None);
        Check("ordinary crafting keeps E", !Input(e));
        var rb = e with { VirtualKey = KeyChord.Parse("Pad:RB").VirtualKey, Controller = 1 };
        var lb = rb with { VirtualKey = KeyChord.Parse("Pad:LB").VirtualKey };
        var back = rb with { VirtualKey = KeyChord.Parse("Pad:B").VirtualKey };
        Check("ordinary crafting retains both bumpers and Back", !Input(lb) && !Input(rb) && !Input(back));
        var gameplay = native with { Hud = HudScreen.InGame, Crafting = null };
        var chord = KeyChord.Parse("Pad:LT+Y");
        var activate = rb with { VirtualKey = chord.VirtualKey, Mods = chord.Mods };
        Check("activation chord passes on native menus", !mod.HandleInput(activate, native, 7, chord));
        Check("optional activation owns only configured chord", !mod.HandleInput(rb, gameplay, 7, chord) &&
            mod.HandleInput(activate, gameplay, 7, chord));
        mod.HandleInput(activate with { Down = false, Owned = true }, gameplay, 8, chord);
        Check("activation release after world change discarded", !mod.activationReady);
        mod.HandleInput(activate, gameplay, 7, chord);
        mod.HandleInput(activate with { Down = false, Owned = true }, gameplay, 7, chord);
        Check("matching activation release scheduled once", mod.activationReady && mod.activationPress == null);
        mod.ClearInput();
        Check("localized profession from workshop text", Professions.Label(0x41bf48ce,
            tag => tag == 0xc821585b ? "<npc>Schmied</npc>" : null) == "Schmied");
        Check("profession fallback for missing text", Professions.Label(0xfb819774, _ => null) == "Ancient Researcher");
        mod.choices.AddRange([carpenter, new(11, "Farmer", 53, 0), smith]);
        Check("first use picks a loaded primary", mod.DefaultSurvivor() == carpenter);
        mod.preferred = smith.Id;
        Check("preference follows stable survivor ID", mod.DefaultSurvivor() == smith);
        mod.preferred = 11;
        Check("unloaded preference falls back to a loaded primary", mod.DefaultSurvivor() == carpenter);
        mod.active = carpenter;
        mod.phase = Phase.Active;
        Check("native row retains bumpers, Q/E, pointer, B and V", new[] { rb, lb, back, e,
            e with { VirtualKey = 0x51 }, e with { VirtualKey = 1 }, e with { VirtualKey = 0x56 } }.All(k => !Input(k)));
    }
}
