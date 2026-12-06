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


# The SDK consumes the project tree and the linked root LICENSE. Include new
# project files by default. These specific review helpers and README ship outside
# the ZIP. Keep external inputs in sync with the project and build entrypoints.
BUILD_INPUTS = (
    "SurvivorWarehouse", "LICENSE", "scripts/build-compat.sh",
    "scripts/build-compat.py", "scripts/resolve-kiln-release.py",
    "NuGet.Config", "global.json", "Directory.Build.props", "Directory.Build.targets",
    "Directory.Build.rsp", "Directory.Packages.props", ".editorconfig", ".globalconfig", ".gitattributes",
    ":(exclude)SurvivorWarehouse/README.md",
    ":(exclude)SurvivorWarehouse/review/candidate.py",
    ":(exclude)SurvivorWarehouse/review/install.sh",
    ":(exclude)SurvivorWarehouse/review/uninstall.sh",
    ":(exclude)SurvivorWarehouse/review/verify.sh",
)


def warehouse_dispatch_inputs(script):
    # Ignore just the version in the standalone Embervale case. Compare the
    # Warehouse case, shared setup, and any unfamiliar shell code byte for byte.
    return re.sub(
        rb'(?m)^(  EmbervaleTeleport\)\n    export KILN_RELEASE_TAG=)v[0-9]+\.[0-9]+\.[0-9]+-dev(?:\.[0-9]+)+'
        rb'(?=\n    exec bash "\$repo/scripts/build-compat\.sh" "\$mod"\n    ;;$)',
        rb'\1<embervale-sdk>', script,
    )


def same_build_inputs(stable_sha, built_sha):
    for sha in (stable_sha, built_sha):
        if not re.fullmatch(r"[0-9a-f]{40}", sha):
            raise ValueError(f"Invalid Warehouse source commit: {sha!r}")
    result = subprocess.run(
        ["git", "diff", "--quiet", "--no-ext-diff", "--ignore-submodules=none",
         stable_sha, built_sha, "--", *BUILD_INPUTS], cwd=ROOT,
    )
    if result.returncode == 1:
        return False
    result.check_returncode()
    # Equal tree entries also cover two revisions without a shared dispatcher.
    entries = [subprocess.check_output(["git", "ls-tree", sha, "--", "scripts/build.sh"], cwd=ROOT)
               for sha in (stable_sha, built_sha)]
    if entries[0] == entries[1]:
        return True
    # An addition, deletion, file type or mode change is a build-input change.
    if any(not entry for entry in entries) or entries[0].split()[:2] != entries[1].split()[:2]:
        return False
    scripts = [subprocess.check_output(["git", "show", f"{sha}:scripts/build.sh"], cwd=ROOT)
               for sha in (stable_sha, built_sha)]
    return warehouse_dispatch_inputs(scripts[0]) == warehouse_dispatch_inputs(scripts[1])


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
    stable_sha = release_json(f"commits/{tag}")["sha"]
    built_sha = built["mod_source_sha"]
    if not same_build_inputs(stable_sha, built_sha):
        return f"Warehouse build inputs differ ({stable_sha} vs {built_sha}); publishing compatibility build"

    assets = {asset["name"]: asset for asset in release["assets"]}
    provenance = read_asset(assets["kiln-sdk-provenance.json"])
    stable = json.loads(provenance)
    if stable["mod"] != "SurvivorWarehouse" or stable["mod_source_sha"] != stable_sha:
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
        subprocess.check_call(["dotnet", "run", "--project", str(ROOT / "tests/kiln-release/navigation"),
                               "--", str(archive.resolve())])
        archive.replace(package)
        metadata.write_bytes(provenance)
    return (f"Publishing verified stable {tag} ZIP, SHA-256 {digest}; "
            f"Warehouse build inputs match at {stable_sha} and {built_sha}")


if __name__ == "__main__":
    print(select(Path("publish")))
