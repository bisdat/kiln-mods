"""Check the installable mod archive without extracting or deploying it."""
import argparse
import hashlib
import json
from io import BytesIO
from pathlib import Path
import xml.etree.ElementTree as ET
from zipfile import BadZipFile, ZipFile


parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("package", type=Path)
parser.add_argument("--sdk-version", default="0.2.0-dev.32.18")
args = parser.parse_args()
package = args.package
root = Path(__file__).resolve().parents[2]
project = ET.parse(root / "EmbervaleTeleport/EmbervaleTeleport.csproj")
services = project.findtext(".//KilnServices", "").split(";")
if sorted(services) != sorted("Blocks Build Chat Client Combat Map Network Permissions Queries Rules Ui World".split()):
    raise SystemExit(f"Unexpected KilnServices declaration: {services}")
expected_files = {
    "EmbervaleTeleport.dll",
    "kiln.mod.json",
    "LICENSE",
    "THIRD_PARTY_LICENSES.txt",
}
expected_manifest = {
    "id": "embervale-teleport",
    "version": "0.1.10",
    "apiVersion": "0.2.45",
    "side": "both",
    "clients": "none",
    "entryAssembly": "EmbervaleTeleport.dll",
    "license": "MIT",
}

# The SDK's API is independent of the minimum runtime API requested by the mod.
sdk_apis = {"0.2.0-dev.32.18": "0.2.46", "0.2.0-dev.32.23": "0.2.47"}


def verify_payload(archive, prefix):
    entries = archive.namelist()
    if len(entries) != len(expected_files) or set(entries) != {prefix + name for name in expected_files}:
        raise SystemExit(f"Unexpected package entries: {entries}")
    if (broken := archive.testzip()) is not None:
        raise SystemExit(f"Invalid archive entry: {broken}")
    manifest = json.loads(archive.read(prefix + "kiln.mod.json"))
    for key, expected in expected_manifest.items():
        if manifest.get(key) != expected:
            raise SystemExit(f"Unexpected manifest {key}: {manifest.get(key)!r}")
    build = manifest.get("kilnBuild", {})
    if not build.get("version", "").startswith(args.sdk_version + "+") or not build.get("api"):
        raise SystemExit(f"Unexpected SDK build identity: {build}")
    if args.sdk_version in sdk_apis and build["api"] != sdk_apis[args.sdk_version]:
        raise SystemExit(f"Unexpected SDK API: {build}")
    for name, source in (("LICENSE", root / "LICENSE"),
                         ("THIRD_PARTY_LICENSES.txt", root / "EmbervaleTeleport/THIRD_PARTY_LICENSES.txt")):
        if archive.read(prefix + name) != source.read_bytes():
            raise SystemExit(f"Packaged {name} differs from repository notice")
    if not archive.read(prefix + "EmbervaleTeleport.dll").startswith(b"MZ"):
        raise SystemExit("The entry DLL does not have a PE header.")
    attribution = archive.read(prefix + "THIRD_PARTY_LICENSES.txt").decode()
    for credit in ("GreeneyeDS", "Copyright (c) 2026 Greeneye0", "Copyright (c) 2026 Kiln contributors"):
        if credit not in attribution:
            raise SystemExit(f"Missing third-party credit: {credit}")


mod_id = expected_manifest["id"]
inner_name = f"{mod_id}-{expected_manifest['version']}.kiln"
try:
    with ZipFile(package) as release:
        if release.namelist() == [inner_name]:
            # Reading the sole wrapper member also verifies its CRC.
            with ZipFile(BytesIO(release.read(inner_name))) as payload:
                verify_payload(payload, "")
        else:
            verify_payload(release, mod_id + "/")
except BadZipFile as error:
    raise SystemExit(f"Invalid package archive: {error}") from error

print(f"Verified {len(expected_files)} mod files and the mod manifest.")
print(f"{hashlib.sha256(package.read_bytes()).hexdigest()}  {package}")
