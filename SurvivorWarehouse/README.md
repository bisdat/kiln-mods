# Survivor Crafting Warehouse · 0.1.0

Install `survivor-warehouse-0.1.0.zip` on the server and participating clients. When upgrading from a development build, disable the earlier package on every instance. Kiln treats this release as a new mod. Reapply custom bindings and select your preferred survivor once.

Open the Warehouse in a flame base with **Numpad Minus**. To add a controller shortcut, open **Kiln → Keys → Survivor Crafting Warehouse → Open Warehouse (controller)** and bind a button or chord, for example **Pad:LT+Y**. This second action starts unbound. Release the configured button in gameplay to open. With a chord, Kiln masks the final button when the chord matches. Its modifier retains its ordinary behavior.

| Action | Keyboard or mouse | Controller |
| --- | --- | --- |
| Previous / next reachable survivor | Q / E | LB / RB |
| Select directly | Click a profession | Cycle with the bumpers |
| Close | Esc | B |

The gold underline marks the active profession. The Warehouse remembers the last survivor whose native screen opened successfully. On first use it prefers a loaded Carpenter. Labels use the game's current language at roster load. The strip measures each name independently and fits them on one line. When space runs out, click an end hint to browse the remaining names. The end labels follow Kiln's live input device and fall back to Q/E when the device snapshot is unavailable.

## Multiplayer and crafting scope

An admin standing in a player flame base can open native crafting for a rescued, base-assigned primary survivor whose entity is available on the client. Assistants and the Barber are excluded. Select a survivor at another base when the client has that entity loaded. Access to unloaded survivors is limited. The server validates requests and handles native crafting transactions. Assigned-home station requirements and exclusive local material sourcing still need gameplay verification.

Install the same package on server and clients. The repository candidate declares `side: both` and `clients: mod` because the header and controls run on each client and use the mod’s network channel for server authorization. Under normal mod synchronization Kiln checks the client package at join. This corrects the earlier review ZIP’s `clients: none` declaration. [Official multiplayer manifest guidance](https://github.com/frostdev-ops/kiln/blob/9593e53cca722df876e948f32b845189b37915fc/docs/kiln/modding/manifest.md#mods-with-their-own-in-game-ui)

## Native navigation and returning from a secondary screen

Dev.9 addresses the reported loss of the Warehouse session. The two visible bars and their appearance are the same as dev.8. A single native survivor row requires the Kiln extension described below.

When an open Warehouse moves into Backpack, Manual Crafting, Skills or the tabbed in-game menu, the Warehouse pauses. The game handles the secondary screen's controls. The Warehouse clears pending navigation and retains the server session and the last confirmed survivor. Esc or B passes through to the game. If that Back leads to gameplay or the matching NPC workshop within two seconds, the Warehouse requests a fresh server-authorized open of the same survivor. The header becomes active after target, generation and native workshop checks succeed. Back from the main Warehouse still closes it.

An unrelated screen, another workshop, a popup, an expired return gesture or a return without an observed Back ends the session with feedback. Entering another screen during an unfinished survivor switch also ends the attempt. A world change, death, teleport, server revocation or unload cancels the session. The SDK has no distinct Item Upgrades tab identity. A subview which reports the same NPC crafting snapshot is indistinguishable from the main view.

## Gameplay acceptance

Use the working dev.8 save and admin character. Select version 0.1.0 in the test profile on both ends of a joined session. Disable the standalone NPC probe and use one Warehouse version per instance. A solo host needs one copy.

1. From normal play at home, open with Numpad Minus. Check the first survivor, the primary-only roster and the selected underline. Try the same shortcut outside a base. It should leave gameplay active and explain the base requirement.
2. Compare Carpenter recipes, categories, icons, tooltips, requirements, inventory, mouse and keyboard controls with ordinary in-person interaction. Craft one item manually. Repeat from the other base and from the empty base used for dev.6. Check the server result and your inventory.
3. Switch to a different accessible survivor with E, back with Q, then by mouse. Verify the survivor’s recipes against ordinary interaction each time. Hold and rapidly alternate Q/E. Click, drag off a tab and release. Check for unwanted category changes, recipe selection, extra requests or a craft without a deliberate craft action.
4. Press Esc after a successful switch, and again in a separate run during a switch. Open V and ordinary NPC crafting. Both should retain their normal layout and keys. Restart the client and verify that the last *successful* survivor opens directly. Try an unavailable survivor and check the preference again.
5. Check long names, both ends of the roster, hover and selection at your usual resolution and a smaller resolution with larger game/Kiln text scaling. Check that the strip leaves important native controls and tooltips visible. Retain a screenshot and the settings if it obscures anything.
6. Repeat on a joined client. In a disposable session, test teleport, death, a disappearing target, world exit and mod unload, including during a pending switch. Verify that the header and its input ownership end, and that a later ordinary interaction never acquires them.

7. Verify LB/RB on solo and joined clients. Tap, hold, rapidly alternate and overlap the bumpers. Each completed switch should show the expected survivor’s recipes and keep the native crafting view open. Watch the native Crafting, Manual Crafting and Backpack tabs and inventory counts. Try B during a pending switch, close while a bumper is held, release, and open an ordinary crafting menu. Verify both bumpers regain their native behavior.
8. Bind and clear the optional shortcut. Confirm Numpad Minus still works with the second shortcut bound. Try that chord in ordinary crafting and the backpack, then try it from gameplay. Move the mouse after using the pad and switch back. Check Q/E and LB/RB hints, all ten professions where rescued, and mouse paging with a long translation.

9. From the Warehouse, click Backpack, leave with B, and confirm the same survivor reopens once. Press B again and check normal gameplay. Repeat with Esc on Manual Crafting and Skills. Confirm that bumpers and mouse belong to the secondary screen while paused. Repeat on a joined client and after opening a different survivor.
10. While paused, visit another tab, open a popup or leave the world. Confirm the expected return or visible close reason and absence of a late native open. Try Item Upgrades and capture the HUD/workshop and any suspend, return or close log entry. Compare a normal NPC interaction and V crafting after every exit.

Record the client role, survivor, native destination, Back input, resulting HUD, recipe list and inventory. The owner confirmed controller navigation on dev.8. Dev.9’s transition regressions use synthetic screen samples. A physical controller and the game's native tab stack still need gameplay acceptance.

## Implementation and API limits

The native crafting screen continues to draw and process every recipe, requirement, inventory interaction and craft. Kiln provides workshop recipe tabs and side/bottom crafting panels. Its public API exposes no survivor-switching tab or reserved top slot. The prototype draws one strip in Ui.Frame using the public game-look scale and UiTab text style, and measures labels in the same frame as its pointer hit rectangles. Exact placement remains a visual acceptance item because the game exposes no crafting header geometry or space reservation.

The server checks admin authorization and the player’s current base. It filters rescued, base-assigned primary crafters, then rechecks assignment, eligibility, generation and template before authorizing an open. The client checks the replicated identity in a Kiln task and compares its generation with the roster read. A successful open must name the requested entity and NPC crafting screen, and the observed recipe model must match the expected workshop. Only then does the client store the stable survivor ID in its mod data directory. The existing server craft observers and inventory interval records remain in the background. Nothing changes payment, props, inventory contents or survivor position.

The two released overlay frames and final handoff check from dev.6 also apply when switching from the currently owned workshop. A new request waits for that handoff. World/session and per-selection tokens fence delayed responses. A refusal ends Warehouse ownership and reports a short message. Kiln controls the native screen left after a refusal. NoCraftingMenu means the expected menu did not draw. The game owns Back and all native crafting controls.

An owning listener requests Pad and Pointer. For a Warehouse workshop it masks LB/RB down, suppresses an overlapping bumper and accepts one matching release from the same controller. A single queued selection carries the originating run and drains on the client UI tick after screen and world validation. The server discards duplicate and out-of-order selection serials. Back passes to the game and retires pending local work. Ordinary HUDs bypass bumper navigation. The explicit activation chord is the exception in gameplay. A held, owned press finishes masked on close, so the game never sees a new down halfway through a hold. If Kiln reports a raw input leak the Warehouse retires the session. Kiln cannot retract a native request the game already accepted.

GameScreen.Target does not expose an NPC crafting target after opening. Continued ownership uses the Warehouse request, world, HUD and observed workshop. An external replacement with an identical workshop and no intervening observable screen change is indistinguishable through this API. Server validation, native screen changes and explicit Warehouse session retirement limit that interval. Owning Q/E and pointer handling, target removal, UI scaling and presentation under Proton require gameplay verification.

### Source evidence for dev.32.11

- The public listener contract specifies synchronous pad input, masking a kept button until release and controller-specific ownership. The installed client's kiln.log records the XInputGetState and XInputGetStateEx hooks for xinput1_3 and xinput1_4. [KeyInput.cs](https://github.com/frostdev-ops/kiln/blob/9593e53cca722df876e948f32b845189b37915fc/managed/services/Kiln.Ui/KeyInput.cs#L102-L139) and [native polling and masking](https://github.com/frostdev-ops/kiln/blob/9593e53cca722df876e948f32b845189b37915fc/native/services/ui/input.cpp#L1283-L1336).
- The public crafting extension adds recipe tabs and subcategories for a workshop. Its removal handle refers to a Kiln addition. The native ABI takes workshop and recipe IDs and exposes no operation for suppressing or replacing the game's HUD navigation strip. A native-header visibility override scoped to the current open would require a Kiln extension. Dev.8 keeps the integrated header. [CraftingUi.cs](https://github.com/frostdev-ops/kiln/blob/9593e53cca722df876e948f32b845189b37915fc/managed/services/Kiln.Ui/CraftingUi.cs#L49-L135) and [KilnCraftMenuApi](https://github.com/frostdev-ops/kiln/blob/9593e53cca722df876e948f32b845189b37915fc/native/core/abi/services/kiln_ui.h#L1598-L1640).
- Hint selection uses the public live input snapshot. [UiWidgetInput](https://github.com/frostdev-ops/kiln/blob/9593e53cca722df876e948f32b845189b37915fc/managed/services/Kiln.Ui/UiWidgetTypes.cs#L275-L294).
- The ten workshop and text IDs in Professions.cs come from the installed game's WorkshopRegistryResource (3baba1c2-bc82-4ab7-b20e-16dec28208af), using Kiln’s offline kfc decoder. The client resolves the workshop name tag through Content.Text. For example, the Blacksmith workshop 0x41bf48ce uses 0xc821585b, confirmed as Blacksmith, Schmied and Forgeron in the installed text tables. Each known role has an English fallback. [Content.Text](https://github.com/frostdev-ops/kiln/blob/9593e53cca722df876e948f32b845189b37915fc/managed/services/Kiln.Content/ContentText.cs#L135-L143).

### Dev.9 feasibility and smallest proposed Kiln extension

The reviewed client log records dev.8 finishing a successfully opened Warehouse session with reason `screen-changed`. The next line records the server trial ending. Dev.8 did not log the destination. Its ObserveUi resets the session as soon as the HUD/workshop stops matching. This accounts for the loss independently of the header rendering.

| Requirement | Contract on the installed release |
| --- | --- |
| Replace/filter the native top row | The complete craftmenu table provides subscription, per-workshop recipe additions, removal by handle and a description of each workshop's categories. The station-menu layout API defines tabs and sets for a mod's own workshop. Neither exposes the built-in HUD tab collection. [Craft menu ABI](https://github.com/frostdev-ops/kiln/blob/9593e53cca722df876e948f32b845189b37915fc/native/core/abi/services/kiln_ui.h#L1598-L1640) and [station menus](https://github.com/frostdev-ops/kiln/blob/9593e53cca722df876e948f32b845189b37915fc/native/core/abi/services/kiln_station_menus.h#L1-L27). |
| Occupy the native row and use its style | Crafting panels have left, right and bottom anchors. There is no published native header slot, bounds, selected-tab styling contract or per-open row layout. [CraftingPanelAnchor](https://github.com/frostdev-ops/kiln/blob/9593e53cca722df876e948f32b845189b37915fc/managed/services/Kiln.Ui/CraftingUi.cs#L13-L34). |
| Disable secondary actions and hit targets | KeyInput can own individual physical presses and pointer gestures. Its contract supplies no native widget identity, hit-test removal, focus-chain edit or semantic tab action veto. Drawing over a tab leaves these entry points intact. [Input ownership ABI](https://github.com/frostdev-ops/kiln/blob/9593e53cca722df876e948f32b845189b37915fc/native/core/abi/services/kiln_ui_input.h#L7-L43). |
| Preserve native recipes and transactions | OpenEntityScreen opens the real NPC crafting screen. The server decides each craft. Kiln returns an open result for the requested entity. [Open contract](https://github.com/frostdev-ops/kiln/blob/9593e53cca722df876e948f32b845189b37915fc/managed/services/Kiln.Ui/UiEntityScreens.cs#L175-L202). |
| Attribute later screen transitions | Screens.Current, Changed and UiTick expose observations. GameScreen.Target is populated for storage, commerce and factory screens. NPC crafting has no persistent target or navigation-owner token. A completed open request cannot be canceled to close its screen. [GameScreen.Target](https://github.com/frostdev-ops/kiln/blob/9593e53cca722df876e948f32b845189b37915fc/managed/services/Kiln.Ui/GameUi.cs#L288-L319), [screen events](https://github.com/frostdev-ops/kiln/blob/9593e53cca722df876e948f32b845189b37915fc/managed/services/Kiln.Ui/GameUi.cs#L441-L471) and [request lifetime](https://github.com/frostdev-ops/kiln/blob/9593e53cca722df876e948f32b845189b37915fc/native/core/abi/services/kiln_ui_entity_screens.h#L138-L156). |

Proposed extension for Kiln maintainers, kept local for review. Add an optional, capability-checked native navigation override to an NPC crafting open. The caller supplies ordered stable tab IDs, localized labels, the selected ID and a selection callback. Kiln renders and lays out the row using the game's existing typography, highlight, underline and current-device hints. While the override is active, only those entries participate in rendering, pointer hits, focus traversal and direct tab actions. The callback requests a survivor switch through the mod's existing validated open path. The native recipe model and transaction path continue to belong to the game.

Bind the registration to a handle identifying the confirmed open, local player, world and target. Permit handoff to a newly confirmed survivor in the same Warehouse session. A refused handoff, external screen replacement, native Back, world exit, target loss, disposal or unload retires the override and restores the native row and actions together. Deliver a close reason once. This single scoped extension covers layout, input and ownership without a global HUD editor or a second navigation layer.

## Repository build and rollback

Run `bash scripts/build.sh SurvivorWarehouse` from the repository root with .NET 10. The builder verifies the official SDK and API packages and tag commit, runs the managed Warehouse regressions and writes the installable ZIP and SDK provenance to `bin/Release/`. The Warehouse CI workflow also exercises the install, verify and uninstall helpers in a temporary mod directory.

To roll back, stop the game and server and select the working dev.8 package on both ends.
