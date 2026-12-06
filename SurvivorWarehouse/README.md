# Survivor Crafting Warehouse · 0.1.1-rc.2

Install the same Warehouse package on the host and participating clients. This review candidate requires Kiln 0.2.0-dev.32.20 or later and mod API 0.2.46. It builds with the official dev.32.23 SDK.

Open the Warehouse in a flame base with **Numpad Minus**. For controller activation, bind **Kiln → Keys → Survivor Crafting Warehouse → Open Warehouse (controller)** to a button or chord, such as **Pad:LT+Y**. This action starts unbound. Release the configured button in gameplay to open it.

The native crafting header lists rescued, base-assigned primary crafting survivors available on the client. Assistants and the Barber are excluded. Switch with **LB/RB**, **Q/E**, or a click on a profession. Close with **B** or **Esc**. The Warehouse remembers the last confirmed, still-selected survivor. On first use it prefers an available Carpenter. After exit, **V** opens personal crafting.

## Authorization and crafting

The server checks admin access and the player's current flame base, then rechecks survivor eligibility, entity identity and generation before authorizing each open. A loaded survivor may live at a different base. The client checks its replicated entity and the workshop shown. The game handles recipes, requirements and payments.

Kiln owns the navigation row for the lifetime of the NPC crafting session. A pending switch goes through the same server checks as the first open. Back ends the session. World changes, death, teleport, target loss and unload retire pending Warehouse work. The native session restores ordinary crafting navigation when it ends.

## Build and acceptance

Run `bash scripts/build.sh SurvivorWarehouse` in the kiln-build Distrobox with .NET 10. The builder verifies the SDK packages, runs managed regressions, and writes the installable ZIP and provenance under `bin/Release/`. The review helpers verify the manifest and archive and support installation tests in a temporary directory.

The owner gameplay-tested rc.2 on Kiln dev.32.23, Enshrouded build 27093864, and reported PASS. The log confirms a successful Hunter open, seven native survivor switches and a return to gameplay with no later Warehouse open. It recorded zero craft requests or results during the observed session. Crafting and the physical Back press are covered by the owner's gameplay report.
