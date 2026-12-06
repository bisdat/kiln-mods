"""Select the Warehouse asset after compatibility builds and provenance validation."""
import importlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
from urllib.error import HTTPError
from urllib.request import Request, urlopen

resolver = importlib.import_module("resolve-kiln-release")
ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "SurvivorWarehouse/review"))
import candidate


def release_json(path):
    url = f"https://api.github.com/repos/{os.environ['GITHUB_REPOSITORY']}/{path}"
    request = Request(url, headers={"Authorization": "Bearer " + os.environ["GH_TOKEN"]})
    with urlopen(request, timeout=60) as response:
        return json.load(response)


def read_asset(asset):
    # gh follows the asset redirect without forwarding credentials to storage.
    return subprocess.check_output([
        "gh", "api", "-H", "Accept: application/octet-stream",
        f"repos/{os.environ['GITHUB_REPOSITORY']}/releases/assets/{int(asset['id'])}",
    ])


def select(folder):
    package, = folder.glob("survivor-warehouse-[0-9]*.zip")
    match = re.fullmatch(r"survivor-warehouse-(\d+\.\d+\.\d+)\.zip", package.name)
    if not match:
        return "Warehouse version is a candidate; publishing compatibility build"
    version = match[1]
    metadata = folder / "kiln-sdk-provenance-SurvivorWarehouse.json"
    built = json.loads(metadata.read_bytes())
    tag = f"{candidate.MOD}-v{version}"
    try:
        release = release_json(f"releases/tags/{tag}")
    except HTTPError as error:
        if error.code != 404:
            raise
        return "No stable release; publishing compatibility build"
    if release["draft"] or release["prerelease"]:
        return "No published stable release; publishing compatibility build"
    if release["tag_name"] != tag:
        raise ValueError("Unexpected Warehouse release tag")
    if release_json(f"commits/{tag}")["sha"] != built["mod_source_sha"]:
        return "Stable tag has different source; publishing compatibility build"

    assets = {asset["name"]: asset for asset in release["assets"]}
    provenance = read_asset(assets["kiln-sdk-provenance.json"])
    stable = json.loads(provenance)
    if stable["mod"] != "SurvivorWarehouse" or stable["mod_source_sha"] != built["mod_source_sha"]:
        raise ValueError("Stable provenance disagrees with Warehouse release tag")
    fingerprint = resolver.sdk_fingerprint(stable)
    if (stable["sdk_fingerprint"] != fingerprint or stable["checked_out_sha"] != stable["release_target"]
            or stable["tag"] != "v" + stable["version"]):
        raise ValueError("Inconsistent stable SDK provenance")
    if fingerprint != built["sdk_fingerprint"]:
        return "Stable release used a different SDK; publishing compatibility build"

    with tempfile.TemporaryDirectory(dir=folder) as temp:
        stage = Path(temp)
        sums = read_asset(assets["SHA256SUMS"])
        digest = resolver.expected_hash(sums, package.name)
        archive = stage / package.name
        archive.write_bytes(read_asset(assets[package.name]))
        # The review verifier checks the bytes, both supported ZIP layouts and the manifest.
        (stage / "SHA256SUMS").write_text(f"{digest}  {package.name}\n")
        candidate.read_candidate(stage, version)
        subprocess.run(["dotnet", "run", "--project", str(ROOT / "tests/kiln-release/navigation"),
                        "--", str(archive.resolve())], check=True)
        archive.replace(package)
        metadata.write_bytes(provenance)
    return f"Publishing verified stable {tag} ZIP, SHA-256 {digest}"


if __name__ == "__main__":
    print(select(Path("publish")))
