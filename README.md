# Kiln mods

Enshrouded mods using the [Kiln SDK](https://github.com/frostdev-ops/kiln), maintained here as independent projects.

[Development workflow, desktop setup and review handover](docs/DEVELOPMENT-WORKFLOW.md)

## Cross-Base Magic Storage

Craft and build using Magic Chests across Flame Altar bases. [Installation and gameplay check](CrossBaseMagicStorage/README.md)

## Survivor Crafting Warehouse — 0.1.0

Admins in a player flame base can open a rescued, assigned primary survivor’s native crafting menu. The two-row interface supports mouse, keyboard and controller navigation. Dev.8 controller navigation is gameplay-confirmed. The dev.9 secondary-screen return awaits gameplay acceptance. [Controls, multiplayer setup and limits](SurvivorWarehouse/README.md) · [Package workflow](.github/workflows/survivor-warehouse.yml)

## Survival QoL — first mod

[Survival QoL documentation](SurvivalQoL/README.md) | [Build workflow](.github/workflows/build.yml)

**Survival QoL v0.2.6** defaults to normal gameplay. Infinite stamina, infinite mana, fall protection and infinite equipment durability default to off. All multipliers start at 1×. Health and mana regeneration bonuses are enabled with 0 extra points per second. Kiln preserves existing profile settings on upgrade.

**Survival QoL v0.2.5:** Adds independent 1×–10× melee, bow and tool action speeds (default 1×), requiring Kiln dev.31.31 / API 0.2.28. Live changes, capability recovery and a 2× melee safeguard without contact sampling are included; gameplay acceptance passed (12/12 checks, Kiln dev.31.31 on Bazzite/Proton, 29 November 2026). Existing staff charge-time functionality is unchanged. **v0.2.3:** Health and Mana Regen Per Second now default to **0 additional points/s (normal game)**, while optional bonus rates remain selectable from 0–100 points/s. Existing active-profile values are preserved; set previously saved 25/35 values to 0 manually to adopt the new baseline. **v0.2.2** introduced the independent 1×–10× stamina recovery slider (1× = native recovery), and **v0.2.1** introduced the accepted oxygen/frost duration multipliers. See the [mod guide](SurvivalQoL/README.md).

Build with `bash scripts/build.sh` (requires git, .NET 10 and internet access), or use **Actions → Package Survival QoL** to download the `survival-qol-package` artifact from a successful run. Pushing a matching version tag (e.g. `v0.2.2`) also attaches the ready-to-install ZIP to a GitHub Release. Configuration is hot-reloadable.

See the mod README for limitations, installation, SDK pin and testing instructions.

## Endless Chests (Kiln) — native settings v0.6.8

[User guide](EndlessChests/README.md) | [Canonical JSON item catalogue](EndlessChests/defaults/catalogue.json) | [Settings-only INI](EndlessChests/defaults/endless-chests.defaults.ini) | [Releases](https://github.com/bisdat/kiln-mods/releases) | [CI](.github/workflows/endless-chests.yml)

Enable **Auto names** and **Auto names groups only** in the mod’s native Kiln settings to reserve automatic refills for enabled catalogue groups such as `-Blocks`. Version 0.6.7 passed gameplay testing with Streamlined Logistics 1.3.1. Version 0.6.8 imports existing settings on first load. [Group-only setup](EndlessChests/README.md#group-only-automatic-recognition-in-v067)

**Breaking change in v0.6.6.** All 230 group names now start with a hyphen, such as `-Blocks`. Update group chest names, manual bindings, alias targets and disabled group keys yourself. See the [upgrade instructions](EndlessChests/README.md#breaking-group-rename-in-v066).

An independent Kiln-native Magic Chest refill mod. **v0.6.0** adds **ten dedicated weapon/shield groups** (one-handed melee ×3, two-handed melee ×2, daggers, bows, wands, staffs, shields), covering **489 weapon IDs plus 58 equipable shield IDs**. **v0.6.1** adds Blocks and Blocks 2; **v0.6.2** adds 24 consolidated groups, each fitting a 72-slot Magic Chest. **v0.6.3** removes the 13 roof blocks from the combined Blocks group and retires Blocks 2, leaving 69 Blocks and 70 Building Materials with no overlap. **v0.6.5** refreshes the catalogue for Kiln dev.32.8 and later and excludes eleven entitlement-locked decorations. It has **230 groups, 5,221 logical positions, 3,470 verified game item IDs and zero unresolved positions**. See the [complete group list and slot counts](EndlessChests/README.md#consolidated-groups-v062). All 195 original groups and the accepted v0.5.2 Mycelium, Indigo, Basalt, Fishing Bait and identity fixes are preserved. [Weapon classification and exact group names](docs/research/ENDLESS-CHESTS-WEAPON-GROUPS.md). A 72-slot Magic Chest is recommended for complete weapon groups; group selections are truncated to available inventory slots on smaller chests. In-game acceptance is tracked under [issue #45](https://github.com/bisdat/kiln-mods/issues/45).

**Upgrade:** `endless-chests.ini` is now for runtime settings, group exclusions by name, and individual exclusions by **decimal game item ID**; old `[Groups]` sections are ignored. No legacy item-name aliasing or suffix compatibility is retained. Existing `chests.json` bindings and canonical group names continue working. With the default settings, a recognised rename clears previous inventory and `Empty` repeatedly clears the chest. Back up the world before testing.

## Building Tools for Kiln — retired

The wrapper is no longer maintained. Use the author's [original native Building Tools package](https://github.com/AleksanderWojtal-CC/Enshrouded-BuildingTools/releases) directly in Kiln, not the ShroudForge variant. Version 0.34.0 passed in-game testing with Kiln dev.31, including cross-base Magic Chests and backpack/storage scrolling with the camera service enabled.

[Migration instructions and historical releases](docs/BUILDINGTOOLS-KILN-ADAPTER.md) | [Archived cross-base research](docs/ARCHIVED-CROSS-BASE-RESEARCH.md).

## Enhanced Fishing Rod — stronger Excellent Fishing Rod

[Enhanced Fishing Rod instructions](EnhancedFishingRod/README.md) |
[Packaging workflow](.github/workflows/enhanced-fishing-rod.yml)

Standalone data-only Kiln mod v0.1.0: changes `Tool_T6_FishingRod_epic` Fishing Strength from **2.5 to 5.0** and Fishing Endurance from **55 to 110**, without changing its crafting recipe, rarity, other rods or hidden loot multipliers. Requires Kiln dev.22 or newer. This is a **test candidate** awaiting in-game confirmation; package with `python3 EnhancedFishingRod/package.py` or use the GitHub Actions ZIP.

## NoClip Toggle — in-game hotkey

[NoClip Toggle guide](NoClipToggle/README.md) |
[Packaging workflow](.github/workflows/noclip-toggle.yml)

NoClip Toggle v0.1.2 requires Kiln 0.2.0-dev.32.9 or newer with mod API 0.2.37 compatibility. The remappable **backtick** shortcut controls Kiln's NoClip on the server tick, with HUD feedback and no routine chat notices. Kiln handles safe-position recovery and its safety notices. Multiplayer requests require Kiln's NoClip admin permission. Reset a previously saved shortcut under Kiln → Keys to use backtick. The repository owner confirmed gameplay acceptance on Kiln 0.2.0-dev.32.9.

## Base Station Magic Storage — native production automation (test candidate)

[User guide](BaseStationMagicStorage/README.md) | [Candidate build](.github/workflows/base-station-magic-storage.yml) | [Issue #50](https://github.com/bisdat/kiln-mods/issues/50)

An independent mod using Kiln API 0.2.6 to auto-fill FactoryStations from **their own base's Magic Chests** and collect finished outputs into deposit-enabled chests. Off by default; an admin can opt in a **single station** for testing, then deliberately enable the entire base with **bstation all on**. It only collects outputs into dedicated Magic Chests named **BSMS Output** (or BSMS Output 2), preventing accidental delivery into an Endless Chests **Empty** chest. These outputs become shared crafting stock for other stations and the blacksmith. It does not borrow items through the player's backpack, change a recipe or a station's stop state, or pretend the Gem Forge or hand-crafting bench is a FactoryStation. In-game acceptance is pending; no public release.

## Gem Forge Magic Storage — automatic native integration v1.0.0

[Installation and feature guide](GemForgeStorage/README.md) | [Build workflow](.github/workflows/gemforge-storage.yml) | [Releases](https://github.com/bisdat/kiln-mods/releases)

**Automatically** makes eligible Magic Chest gems from the player's current flame-altar base appear in Enshrouded's original Gem Forge **GEMS** grid, using Kiln's supported server-authoritative item transactions. Player-held weapons can receive chest gems, while Archaic Essence payments use player inventory first and then the current base's Magic Chest storage. Recycling rewards and removed gems go to the player's backpack. **No console commands, enable switches, inventory loans, memory patches or custom UI.**

Requires **Kiln 0.2.0-dev.29.15+** on the hosting server and on the client viewing offered gems. The mod itself is installed server-side only. Tests on the precursor v0.3.0 integration passed for native selection, socket/unsocket, exact chest-funded upgrading, insufficient-funds refusal, recycling and withdrawal; the production v1.0.0 removes the test commands. The abandoned temporary gem-lending design remains retired, and historical findings remain in [Gem Forge research](docs/research/GEMFORGE-DIRECT-INTEGRATION.md).

## Embervale Teleport — v0.1.10

Hold Shift + left mouse on the map, or pan the controller teleport square over a destination and hold the right stick button for one second. The host validates
the landing, checks administrator permission and observes arrival. Clients can prefer
a native marker's recorded height and close the initiating map after a client-confirmed protected landing.
The host selects Balanced (default) or Strict. Built with the dev.32.18 SDK, minimum API 0.2.45. Version 0.1.9 protected landing was verified in hosted Bazzite/Proton gameplay on dev.32.22.
[Mod guide and gameplay checks](EmbervaleTeleport/README.md) |
[Packaging workflow](.github/workflows/embervale-teleport.yml)

## Licence

Original code, scripts and documentation in this repository are available under
the [MIT License](LICENSE), copyright © 2026 bisdat.

Third-party material is **not relicensed** by this notice. In particular,
Building Tools remains © Aleksander Wojtal under its own MIT licence, and the
Endless Chests catalogue incorporates material attributed to HipShot808.
See [Third-party notices](THIRD_PARTY_NOTICES.md) for attribution and scope.
