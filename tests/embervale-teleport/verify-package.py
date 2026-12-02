"""Check the installable prototype archive without extracting or deploying it."""
import hashlib
import json
from pathlib import Path
import sys
from zipfile import ZipFile


package = Path(sys.argv[1])
prefix = "embervale-teleport/"
expected_files = {
    prefix + "EmbervaleTeleport.dll",
    prefix + "kiln.mod.json",
    prefix + "LICENSE",
    prefix + "THIRD_PARTY_LICENSES.txt",
}
expected_manifest = {
    "id": "embervale-teleport",
    "version": "0.1.5",
    "apiVersion": "0.2.38",
    "side": "both",
    "entryAssembly": "EmbervaleTeleport.dll",
    "license": "MIT",
}

with ZipFile(package) as archive:
    entries = archive.namelist()
    if len(entries) != len(expected_files) or set(entries) != expected_files:
        raise SystemExit(f"Unexpected package entries: {entries}")
    if (broken := archive.testzip()) is not None:
        raise SystemExit(f"Invalid archive entry: {broken}")
    manifest = json.loads(archive.read(prefix + "kiln.mod.json"))
    for key, expected in expected_manifest.items():
        if manifest.get(key) != expected:
            raise SystemExit(f"Unexpected manifest {key}: {manifest.get(key)!r}")
    build = manifest.get("kilnBuild", {})
    if not build.get("version", "").startswith("0.2.0-dev.32.10+") or build.get("api") != "0.2.38":
        raise SystemExit(f"Unexpected SDK build identity: {build}")
    if not archive.read(prefix + "EmbervaleTeleport.dll").startswith(b"MZ"):
        raise SystemExit("The entry DLL does not have a PE header.")
    attribution = archive.read(prefix + "THIRD_PARTY_LICENSES.txt").decode()
    for credit in ("GreeneyeDS", "Copyright (c) 2026 Greeneye0", "Copyright (c) 2026 Kiln contributors"):
        if credit not in attribution:
            raise SystemExit(f"Missing third-party credit: {credit}")

print(f"Verified {len(expected_files)} ZIP entries and the mod manifest.")
print(f"{hashlib.sha256(package.read_bytes()).hexdigest()}  {package}")
