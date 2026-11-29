#!/usr/bin/env python3
"""Build only Survival QoL with checksum-verified official SDK packages."""
import hashlib
import importlib.util
import json
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path
import subprocess

ROOT = Path(__file__).resolve().parents[1]
VERSION = "0.2.0-dev.31.31"


def main():
    spec = importlib.util.spec_from_file_location("compat", ROOT / "scripts/build-compat.py")
    compat = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(compat)
    feed = ROOT / ".kiln-mdk/nuget"
    url = f"https://github.com/frostdev-ops/kiln/releases/download/v{VERSION}"
    sums = compat.download(url + "/SHA256SUMS", feed / f"v{VERSION}-SHA256SUMS")
    for package in ("Kiln.Sdk", "Kiln.Api"):
        name = f"{package}.{VERSION}.nupkg"
        expected = compat.expected_hash(sums, name)
        destination = feed / name
        data = destination.read_bytes() if destination.exists() else b""
        if hashlib.sha256(data).hexdigest() != expected:
            data = compat.download(url + "/" + name, destination)
        if hashlib.sha256(data).hexdigest() != expected:
            raise ValueError(f"Official checksum mismatch: {name}")
    subprocess.run(["dotnet", "build", "SurvivalQoL/SurvivalQoL.csproj",
                    "-c", "Release", "-t:KilnPack"], cwd=ROOT, check=True)

    version = ET.parse(ROOT / "SurvivalQoL/SurvivalQoL.csproj").findtext(".//Version")
    package = ROOT / "bin/Release" / f"survival-qol-{version}.zip"
    with zipfile.ZipFile(package) as archive:
        if set(archive.namelist()) != {"survival-qol/kiln.mod.json", "survival-qol/SurvivalQoL.dll"}:
            raise ValueError("Unexpected package contents (runtime assemblies must not be bundled)")
        manifest = json.loads(archive.read("survival-qol/kiln.mod.json"))
        expected = {"id": "survival-qol", "version": version, "apiVersion": "0.2.28",
                    "side": "server", "clients": "none", "dependencies": {"kiln": f">={VERSION}"}}
        for key, value in expected.items():
            if manifest.get(key) != value:
                raise ValueError(f"Wrong manifest {key}: {manifest.get(key)!r}")
        if archive.testzip() is not None:
            raise ValueError("Corrupt package")
    print(f"Verified package: {package}")


if __name__ == "__main__":
    main()
