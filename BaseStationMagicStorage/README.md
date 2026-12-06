# Base Station Magic Storage — v0.1.5 Butter Churn support

Standalone Kiln mod for production stations (FactoryStation: charcoal kilns, smelters, looms, grinders, seed beds and others) within a Flame Altar base. This mod requires Kiln **0.2.0-dev.29.17 / mod API 0.2.9** (upstream [issue #68](https://github.com/frostdev-ops/kiln/issues/68)). Butter Churn joins the 26 station types accepted in-game in v0.1.3.

## Output modes: Kiln Insert menu

Open **Insert → Mods → Configs → Base Station Magic Storage**. There are **two independent checkboxes**, above the 27 station-type checkboxes:

- **Share outputs** (`ShareOutputs`, default **ON**): finished products remain *in the producing station* and become available to same-base player crafting and `Stations.Fill`. Upstream Kiln only lends eligible finished outputs, not inputs, leftovers, or products that are also inputs. Requires `stations.output_sources` for the opt-in; `stations.craft_sources` and `stations.craft_ui` govern server player crafting and Kiln-client menu counts. **In-place sharing is global:** no per-base enablement, individual opt-in or `bstation` command is needed. The 27 type switches still apply. Legacy per-base policies govern only optional automatic fill/collection.
- **Collect outputs** (`CollectOutputs`, default **OFF**): retains v0.1.3 automatic transfer to explicitly named, deposit-enabled Magic Chests beginning with `crafting output`. Also respects the existing per-base `bstation collect on|off` policy.

Both can be ON independently. **With both ON, the collector may empty the station's shared output into its named chest during the next scan.** For output to remain in producing stations, enable **Share outputs** and disable **Collect outputs**, then click **Apply**. Fresh configuration defaults to sharing without collection. Existing saved checkbox values remain authoritative, so if you tested an earlier v0.1.4 candidate, explicitly set **Share outputs ON / Collect outputs OFF** in the Insert menu.

Sharing is base-local, not cross-base. It works even when BSMS automatic filling is OFF and needs no output chest. Kiln dev.29.19 beta 2+ introduces native station-screen material counts and Fill controls for shared outputs; **confirmed functional in our Charcoal Kiln → Forge test**. Earlier Kiln releases may still show greyed-out native Fill controls. Clients without Kiln retain vanilla crafting counts. Test with Creative Mode off, and check `bstation status`.

BSMS records which output-source opt-ins it owns by world and stable station identity, so switching sharing or a station type OFF revokes BSMS-owned sources on the next five-second scan, without switching off another mod's registrations. Native craft payment is revalidated on the server. **In-game acceptance (20 November 2026): PASS — core native workflow.** Kiln dev.29.19 beta 3 + BSMS v0.1.4 showed **20 charcoal available** in the Forge while the Charcoal Kiln retained those finished products. The Forge's native Fill button was enabled; it consumed **2 charcoal** directly from the kiln and produced **1 Metal Sheet**, without a Magic Chest transfer. Queued-input preservation was not separately observed, nor were all station types/multiplayer/restarts. See [upstream #68 acceptance](https://github.com/frostdev-ops/kiln/issues/68#issuecomment-7030320866).

## New-world defaults

| Setting | Default |
| --- | --- |
| Share outputs | **ON** across all bases |
| Collect outputs into named Magic Chests | **OFF** |
| 27 globally supported station types | **ON** |
| Per-base activation to share | **Not required** |
| Automatic filling | **OFF** |
| Automatic collection | **OFF** |

Finished outputs become available as in-place crafting sources automatically, without `bstation enable`, `bstation all on`, or a saved base policy. The upstream Kiln API continues to enforce same-base membership, authorisation and transaction safety. Existing global checkbox values remain authoritative. Existing per-base saved policies affect only the separately optional fill/collection automation, never sharing.

## Future: use station outputs in place (research)

BSMS currently moves completed products into an explicitly named Magic Chest. A proposed alternative would leave outputs at the producer while allowing downstream native crafting and manual remote withdrawal. This is **not implemented**; Kiln currently exposes station output totals as read-only, not as a native crafting source. See [virtual station outputs research](docs/virtual-station-outputs.md), [BSMS #57](https://github.com/bisdat/kiln-mods/issues/57) and [upstream Kiln API request #68](https://github.com/frostdev-ops/kiln/issues/68). Current behaviour and settings are unchanged.

## Behaviour

**Base automation default OFF.** In-place sharing is ON across all bases automatically. Auto-fill and auto-collection remain OFF until deliberately enabled for a base. Once you enable optional automation, the mod can:
- Tops up the station's **currently selected** recipe to 3 complete crafts (configurable 1–20) through the game's Stations.Fill transaction. Inputs come **only from this base's Magic Chests**, not the player backpack. Water uses the base's water sources.
- When **Collect outputs** is enabled, moves finished outputs through native Stations.Collect into **explicitly marked, deposit-enabled Magic Chests** named **crafting output**, optionally followed by any suffix. Matching ignores case and whitespace anywhere in the name. Those chests are then part of the base's normal crafting stock, making charcoal and other outputs immediately available to other production stations and to the blacksmith's native base-stock crafting. It leaves leftovers, inputs and ordinary chests alone.
- **No output destination is selected automatically.** If there is no suitably named Magic Chest, or its name cannot be read reliably, finished products stay safely in the producing station. This prevents accidental deposits into Endless Chests named **Empty**, which are deliberately cleared by that mod.
- Does not change recipe, select options, start/stop states or user decisions. Stopped, stop-pending and no-recipe stations are not auto-filled.
- **27 type-level checkboxes:** each switch controls **every instance** of a station type in every base, including which stations can share outputs. Turning **Oven** OFF disables BSMS fill and collection at all ovens: cooked food stays at the ovens, with ordinary manual crafting unchanged. Turning it ON resumes the base's chosen automation. All default ON to preserve v0.1.2 behaviour. Legacy per-base opt-ins and exclusions still govern automatic fill/collection, **not in-place output sharing**. Each scan is serialized (up to 128 stations) and repeated errors are throttled.
- Fails closed when two configured altar policies merge into one base, or when its settings file is invalid.

**This is base-local, not cross-base.** The API works on a station's own Flame Altar base. Even when Building Tools shows chests from another base, that is not part of Kiln.Bases stock.

FactoryStations are not ordinary hand-crafting workbenches or NPC crafting (which already use the game's base-stock path), and not the Gem Forge (see upstream [Kiln #61](https://github.com/frostdev-ops/kiln/issues/61)). No borrowed inventory, external loader, game-memory patches or custom UI.


## Diagnosing source sharing

In an unconfigured world, **Share outputs ON** and the 27 global station-type switches ON register eligible finished products automatically. No per-base enablement is required. Check `bstation status` for `v0.1.5` and `share=True`; check `bstation list` for `output-source=True` on the producing station and `outputs=` with actual finished products. A station's old `enabled=False` base-automation flag does **not** disable sharing.

For a consuming station, `bstation plan 1` (within 12 metres) reports the read-only recipe inputs and `shared station outputs=`. The native Fill UI requires **Kiln dev.29.19 beta 2 or newer** with Kiln on client and server. Ordinary input stock, recipe selection, station space, water and permissions remain relevant, and Creative Mode should be off for crafting-count tests.

Core in-game native station Fill test: **PASS (20 Nov 2026)** using Charcoal Kiln → Forge. This confirms the common factory-screen path for that example, not a complete regression matrix for every station type, restart or multiplayer mode.

## In-game settings: one switch per production-station type

Open the game's **Kiln Mods menu** (Insert or Mods in the game menu), then open **Configs → Base Station Magic Storage**. The 27 station types are individual checkboxes, exactly like the Survival QoL options. Click **Apply** to save changes. A checked box (ON) permits BSMS automation for **all instances** of that type. An unchecked box (OFF) prevents automatic filling **and** output collection for that entire type, everywhere in the world. Manual vanilla production continues normally.

**Example:** uncheck **Oven** and Apply. All ovens retain finished food, while enabled smelters, charcoal kilns and other types can continue sending finished items to the named Magic Chest `crafting output`.

Settings are global across bases. They are stored by Kiln's config system in its active profile's `configDir`, in `base-station-magic-storage.json`, **not** the per-world/base policy JSON under the mod's data folder. Saved base policies remain relevant to **optional automation only**. The global station-type switch controls output sharing independently of any base-enabled flag; its OFF state excludes all instances of that type. Automatic fill and collection default OFF. All 27 station types default ON. Unknown future station templates are not automated until explicitly supported and exposed in the menu.

**Name audit (10 corrections).** Names were checked against the [Official Enshrouded Wiki's production-station list](https://enshrouded.wiki.gg/wiki/Category:Production_Places) and [crafting equipment](https://enshrouded.wiki.gg/wiki/Crafting). Kiln's [client game catalogue](https://github.com/bisdat/kiln/blob/main/docs/kiln/modding/catalogs.md) provides authoritative English workshop names when generated from the user's installed game; the local catalogue is not stored in GitHub. The other 16 station types already have matching player-facing names.

| Internal game template (unchanged) | Old BSMS menu label | Updated game name | Config property migration |
|---|---|---|---|
| `T5_cardingMachine_Factory` | Carding Machine | **Spinning Machine** | `CardingMachine` → `SpinningMachine` |
| `T6_coffeemaker_brewer_Factory` | Coffee Brewer | **Coffee Brewery** | `CoffeeBrewer` → `CoffeeBrewery` |
| `T1_Seedling_Factory` | Seedling Station | **Seedbed** | `SeedlingStation` → `Seedbed` |
| `T6_Improved_Grinder_Factory` | Improved Grinder | **Mill** | `ImprovedGrinder` → `Mill` |
| `T1_HandGrinder_Factory` | Hand Grinder | **Grinding Stones** | `HandGrinder` → `GrindingStones` |
| `T4_Honey_Factory` | Honey Station | **Beehive** | `HoneyStation` → `Beehive` |
| `T7_Infusion_Station_Factory` | Infusion Station | **Infusion Altar** | `InfusionStation` → `InfusionAltar` |
| `T2_Fireplace_Factory` | Fireplace | **Cooking Station** | `Fireplace` → `CookingStation` |
| `T6_coffemaker_roaster_Factory` | Coffee Roaster | **Coffee Drum Roaster** | `CoffeeRoaster` → `CoffeeDrumRoaster` |
| `T6_Medieval_Grill_Factory` | Medieval Grill | **Seafood Grill** | `MedievalGrill` → `SeafoodGrill` |

**Preserving your choices:** BSMS reads the existing Kiln station-type config before registering the new properties. Where an old key exists and a new key does not, its saved boolean is migrated with `ConfigFile.TrySet`. Existing new-key values always win. The other 16 switches (including **Oven**) are unchanged. If the migration cannot read or persist a saved setting, BSMS disables automation rather than silently resetting that choice. Obsolete old keys might remain marked unknown by Kiln's JSONC writer, but they are no longer consulted.

**Production station options:**

- Alchemy Station (`AlchemyStation`)
- Kiln (`Kiln`)
- Spinning Machine (`SpinningMachine`)
- Blast Furnace (`BlastFurnace`)
- Coffee Brewery (`CoffeeBrewery`)
- Seedbed (`Seedbed`)
- Mill (`Mill`)
- Drying Rack (`DryingRack`)
- Forge (`Forge`)
- Oven (`Oven`)
- Smelter (`Smelter`)
- Table Saw (`TableSaw`)
- Grinding Stones (`GrindingStones`)
- Spinning Wheel (`SpinningWheel`)
- Loom (`Loom`)
- Hand Spindle (`HandSpindle`)
- Beehive (`Beehive`)
- Laboratory (`Laboratory`)
- Infusion Altar (`InfusionAltar`)
- Cooking Station (`CookingStation`)
- Coloring Station (`ColoringStation`)
- Coffee Drum Roaster (`CoffeeDrumRoaster`)
- Ectoplasm Press (`EctoplasmPress`)
- Butter Churn (`ButterChurn`)
- Charcoal Kiln (`CharcoalKiln`)
- Tanning Station (`TanningStation`)
- Seafood Grill (`SeafoodGrill`)

## Butter Churn

Butter and Buttermilk are separate recipes. One craft uses 1 selected milk for 1 Butter or 5 selected milk for 5 Buttermilk. Choose Milk, Frizzy Goat Milk or Uncooked Fae Deer Milk at the churn. The fill target counts complete crafts, so a target of 3 from empty needs 3 or 15 selected milk respectively. With “use all ingredient options” enabled, the game can also consume other milk already in the churn.

### Owner gameplay checks on Kiln dev.32.23 (pending)

Use one churn inside a Flame Altar base with Creative and “use all ingredient options” off. Keep the backpack clear of test items. Stock all three milks in an ordinary Magic Chest and leave a dedicated, deposit-enabled Magic Chest named `crafting output` empty. Opt only the churn into base automation. Record counts around each operation and account for production cycles.

1. With collection off, select Butter and Frizzy Goat Milk. Run `bstation plan 1`. Enable a target-one fill and check that it draws 1 selected milk from the chest and the cycle yields 1 Butter. For Buttermilk, select Uncooked Fae Deer Milk and preload 2. The plan should show 5 per craft and 2 held. Expect a debit of 3 and a batch of 5. Switch auto-fill off after each measured top-up. Check the other milk stocks and backpack.
2. Enable sharing and keep collection off. Leave the product recipe selected and milk queued. With 3 finished Butter in the churn, supply the Oven’s other Shortcrust Pastry Base ingredients and remove other Butter sources. Its native Fill should spend exactly 3 Butter from the churn. For Buttermilk, confirm 5 finished items remain and `bstation list` reports five output items and an active source. This checks Buttermilk registration and classification. Verify that sharing preserves queued milk.
3. Enable global and per-base collection. Check each recipe separately with its product still selected. The named chest should gain exactly the finished quantity, including all 5 Buttermilk from one batch. No milk should enter the sink or finished product enter the input chest. Check the queued milk against normal cycle consumption.
4. With fill and collection eligible, turn Butter Churn off and apply. After the next scan, check for `type-enabled=False` and revocation of the BSMS-owned output source. With a finished product and an input shortfall, verify that the product stays and no new fill draws milk. Turn the switch on and verify participation resumes.

## Commands (admin only)

| Command | Purpose |
|---|---|
| bstation status | Read-only capability, world, configuration and enabled-base status |
| bstation bases | Read-only all-base inventory and policy overview |
| bstation list | Read-only stations in the base where you stand (up to 64), including `type-enabled` from Kiln Configs |
| bstation sinks | Read-only eligible Magic Chest output destinations in this base |
| bstation stock | Read-only current Magic Chest stock of the items produced by the base's selected station recipes |
| bstation plan [n] | **Read-only** fill plan for nearest production station within 12 metres |
| bstation station on / station off | Include/exclude nearest station from individual opt-in mode (12 m). Does not enable the base |
| bstation all on / all off | Deliberately enable automation for every station in this base, or return to individual opt-in |
| bstation enable [n] | Enable the base's automation policy; only individually opted-in stations run unless all on is set. Optional target crafts 1–20 |
| bstation disable | Disable this base's automation |
| bstation target n | Set target complete crafts, 1–20 |
| bstation fill on / off | Control auto-filling independently |
| bstation collect on / off | Control auto-collection independently |
| bstation exclude / include | Exclude or restore the nearest production station |

Commands work in in-game admin chat. The Kiln atomic file console works in a hosted solo world with exactly one active player.

## Legacy automatic fill/collect acceptance test (not required for sharing)

1. **Back up the saved world.** Download a test ZIP only after the draft PR's Actions build succeeds; use Kiln dev.29.14+.
2. Stand inside a Flame Altar base with a charcoal kiln and a Magic Chest containing logs. Run **bstation status**, **bstation bases**, **bstation list**.
3. Stand within 12 metres of that kiln and run **bstation plan 1**. Verify the item and stock listing; confirm an ordinary chest is not included.
4. Run **bstation station on** while standing by the kiln, and **bstation list**: the charcoal kiln must show opted-in=True, and all the other 25 stations must remain opted-in=False. **Do not run bstation all on** in this initial test.
5. **Before enabling collection**, designate one **unbound** Magic Chest as shared stock: use Enshrouded's Rename button and name it **crafting output**. Do not use a chest bound to Endless Chests or named Empty. Keep this output chest eligible for area deposits (quick stack).
6. Run **bstation sinks** and confirm that your renamed output chest is listed. This is read-only.
7. Run **bstation enable 1**. Compare the Magic Chest, kiln and your backpack after a scan. Only the base Magic Chest should lose valid inputs; nothing should pass through your backpack.
8. After one production cycle, confirm finished charcoal enters **crafting output**. Run **bstation stock** and confirm the charcoal appears in the base's crafting stock; use a blacksmith recipe or the **bstation plan 1** for another charcoal-consuming production station to check downstream availability. Run **bstation disable**.
9. v0.1.1 passed automatic fill/collect across 16 distinct station types in a 26-station base; the user accepted the shared-stock charcoal test. Verify additional cases (stopped station, full sink, restarts, other bases) as future regression checks.
10. Inspect kiln/logs/kiln.log for bounded BSMS messages. The v0.1.2 naming change was accepted in-game.

Disable prevents future actions, but cannot undo a previously submitted native transaction.

## Why crafting output is required

Endless Chests automatically **deletes anything added to a chest named Empty**, and some of your named chests are automatically refilled. The SDK's default Stations.CollectToBase chooses any deposit-enabled Magic Chest, including ones that another mod may manage. Therefore this mod deliberately does **not** call that generic collector.

Rename one or more **dedicated, unbound** Magic Chests to **crafting output**, optionally with any suffix (for example **CRAFTING OUTPUT - Smelter**, **craftingoutput2**, or **cra ft ing out put extras**). Matching ignores case and all whitespace anywhere. The old **BSMS Output** name is deliberately no longer recognized; rename existing output chests before installing v0.1.2. The mod resolves matching names **afresh at collection time**, only among Magic Chests in the same Flame Altar base which allow deposits. If a sink was renamed, removed, excluded from deposits, full or temporarily unavailable, it is skipped. The output stays at its production station if no safe sink can accept it. Name-reading capability `items.names` must be available; check **bstation status**.

The shared output chest remains a normal Magic Chest, so downstream native recipe payment and other Stations.Fill operations can use its contents. Do not manually bind crafting output chests in Endless Chests, or use an Endless Chests-managed chest as an output destination.

**Global output sharing now works without `bstation all on`.** For the optional legacy automatic filling/collection workflow only, `bstation all on` selects all supported stations in the current base. The second base containing 25 production stations is configured and enabled separately. **bstation exclude** still overrides all mode; **bstation all off** returns to the individually opted-in stations.

## Legacy per-base settings (optional automatic fill/collection only)

Kiln stores world + persistent Flame Altar GUID policies in its per-mod data folder:
kiln/data/base-station-magic-storage/base-station-magic-storage.json

This is separate from the 27 global switches in Kiln Configs. **It has no effect on in-place output sharing.** A file is only written after an explicit setting command. Existing policies remain for optional auto-fill/collection; new worlds need no per-base commands for sharing. It is written through a temporary file; parse or write errors disable automation. Station exclusions use template and world position rounded to decimetres; if you move a station, exclude it again.


## Build and test

The isolated build uses the checksum-verified official SDK pinned by BSMS. Run the contracts and package the mod from the repository root:

```bash
python3 -m unittest discover -s tests/base-station-magic-storage -p 'test_*.py' -v
KILN_RELEASE_TAG=v0.2.0-dev.29.17 KILN_SDK_VERSION=0.2.0-dev.29.17 bash scripts/build-compat.sh BaseStationMagicStorage
```

The installable ZIP and SDK provenance are written to `bin/Release/`.

Acceptance confirmed in-game: 26 type-level checkboxes operate correctly, including ON/OFF, and the corrected station labels are displayed. With `fill=False`, output sharing or collection continues according to the two global checkboxes. No per-instance station selection or JSON editing is needed.

Tracking: [BSMS v0.1.4 PR #59](https://github.com/bisdat/kiln-mods/pull/59), [original mod issue #50](https://github.com/bisdat/kiln-mods/issues/50), and [official Kiln Stations/Bases API](https://github.com/frostdev-ops/kiln/blob/main/docs/kiln/services/stations.md).
