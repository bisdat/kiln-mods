#!/usr/bin/env python3
"""Build active mods using checksum-verified official Kiln release SDK assets.

Does not alter pinned stable-mod SDK references in Git: the temporary project
rewrite is reverted in a finally clause. Archive content is never built.
"""
from __future__ import annotations

import hashlib
import importlib.util
from contextlib import contextmanager
import json
import os
from pathlib import Path
import re
import tempfile
from xml.sax.saxutils import escape
import subprocess
import sys
import time
from urllib.request import Request, urlopen

ROOT = Path(__file__).resolve().parents[1]
MOD_IDS = {
    "CrossBaseMagicStorage": "cross-base-magic-storage",
    "SurvivorWarehouse": "survivor-warehouse",
    "SurvivalQoL": "survival-qol",
    "EndlessChests": "endless-chests-kiln",
    "NoClipToggle": "noclip-toggle",
    "BaseStationMagicStorage": "base-station-magic-storage",
    "GemForgeStorage": "gemforge-magic-storage",
    "BaseCleanup": "base-cleanup",
    "EmbervaleTeleport": "embervale-teleport",
}
SHA = re.compile(r"[0-9a-f]{40}")
TAG = re.compile(r"v\d+\.\d+\.\d+-dev\.\d+(?:\.\d+)*")


def run(*args: str, cwd: Path = ROOT, env: dict | None = None) -> str:
    print("+", " ".join(args), flush=True)
    try:
        return subprocess.check_output(args, cwd=cwd, env=env, text=True, stderr=subprocess.STDOUT).strip()
    except subprocess.CalledProcessError as exc:
        # CI must show the compiler's actual diagnostics; suppressing stdout on
        # failure turns a concrete error into an opaque exit status.
        if exc.stdout:
            print(exc.stdout, file=sys.stderr, flush=True)
        raise


def download(url: str, destination: Path) -> bytes:
    destination.parent.mkdir(parents=True, exist_ok=True)
    request = Request(url, headers={"User-Agent": "bisdat-kiln-mods-ci"})
    for attempt in range(3):
        try:
            with urlopen(request, timeout=90) as stream:
                data = stream.read()
            if not data:
                raise ValueError(f"Empty official release asset: {url}")
            destination.write_bytes(data)
            return data
        except (OSError, ValueError):
            if attempt == 2:
                raise
            time.sleep(2 * (attempt + 1))
    raise AssertionError("unreachable")


# Import by path so direct CLI use and importlib-based tooling share the identity code.
spec = importlib.util.spec_from_file_location("kiln_release", ROOT / "scripts/resolve-kiln-release.py")
resolver = importlib.util.module_from_spec(spec)
spec.loader.exec_module(resolver)
expected_hash = resolver.expected_hash


@contextmanager
def isolated_nuget():
    """Fresh packages/feed, including SDK resolution before restore starts.

    NuGet's MSBuild SDK resolver reads the repository config during project
    evaluation; --configfile on restore alone cannot isolate that resolver.
    Restore the tracked config even when download, restore or build fails.
    """
    config = ROOT / "NuGet.Config"
    original = config.read_bytes()
    with tempfile.TemporaryDirectory(prefix="kiln-compat-") as directory:
        isolated = Path(directory)
        feed = isolated / "feed"
        feed.mkdir()
        env = dict(os.environ)
        env.update(NUGET_PACKAGES=str(isolated / "packages"),
                   NUGET_HTTP_CACHE_PATH=str(isolated / "http"),
                   NUGET_PLUGINS_CACHE_PATH=str(isolated / "plugins"),
                   DOTNET_CLI_USE_MSBUILD_SERVER="0", MSBUILDDISABLENODEREUSE="1")
        try:
            config.write_text(f'''<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources><clear />
    <add key="verified-kiln" value="{escape(str(feed))}" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <fallbackPackageFolders><clear /></fallbackPackageFolders>
  <packageSourceMapping><clear />
    <packageSource key="verified-kiln"><package pattern="Kiln.*" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
''', encoding="utf-8")
            yield feed, env
        finally:
            config.write_bytes(original)


def verify_packages(release: dict, feed: Path) -> dict:
    url = f"https://github.com/frostdev-ops/kiln/releases/download/{release['tag']}"
    sums = download(url + "/SHA256SUMS", feed / "SHA256SUMS")
    verified = resolver.identify_release(release, sums)
    if verified["sdk_fingerprint"] != release["sdk_fingerprint"]:
        raise ValueError("Official checksums changed after SDK resolution")
    for filename, expected in verified["official_assets_sha256"].items():
        data = download(url + "/" + filename, feed / filename)
        if hashlib.sha256(data).hexdigest() != expected:
            raise ValueError(f"Official release checksum mismatch: {filename}")
    return verified["official_assets_sha256"]


def build(mod: str) -> None:
    if mod not in MOD_IDS:
        raise ValueError(f"Not an active mod: {mod}")
    project = ROOT / mod / (mod + ".csproj")
    if not project.is_file():
        raise FileNotFoundError(project)

    # Resolve/pin a real published release in this independent CI job.
    run(sys.executable, str(ROOT / "scripts/resolve-kiln-release.py"), "--root", str(ROOT))
    release = json.loads((ROOT / ".kiln-release.json").read_text("utf-8"))
    version, tag, target = (release[k] for k in ("version", "tag", "release_target"))
    if not TAG.fullmatch(tag) or not SHA.fullmatch(target):
        raise ValueError("Release tag or target SHA not validated")
    if os.environ.get("KILN_SDK_VERSION") not in (None, "", version):
        raise ValueError(f"Expected {os.environ['KILN_SDK_VERSION']} but release is {version}")

    if os.environ.get("KILN_SDK_FINGERPRINT") not in (None, "", release["sdk_fingerprint"]):
        raise ValueError("SDK fingerprint differs from compatibility cache lookup")

    # Official tag commit is pinned and verified; never use moving main.
    upstream = ROOT / ".kiln-upstream"
    if not (upstream / ".git").exists():
        upstream.mkdir(parents=True, exist_ok=True)
        run("git", "init", "-q", cwd=upstream)
        run("git", "remote", "add", "origin", "https://github.com/frostdev-ops/kiln.git", cwd=upstream)
    run("git", "fetch", "--depth=1", "origin", f"refs/tags/{tag}", cwd=upstream)
    commit = run("git", "rev-parse", "FETCH_HEAD^{commit}", cwd=upstream)
    if commit != target:
        raise ValueError(f"Published Kiln commit mismatch: tag={commit}, release={target}")
    run("git", "-c", "advice.detachedHead=false", "checkout", "-q", "--detach", commit, cwd=upstream)

    # Isolate SDK evaluation and every restore/build invocation, not just restore.
    original = project.read_bytes()
    with isolated_nuget() as (feed, env):
        hashes = verify_packages(release, feed)
        try:
            text = original.decode("utf-8")
            edited, matches = re.subn(
                r'<Project Sdk="Kiln\.Sdk/[0-9A-Za-z.+-]+">',
                f'<Project Sdk="Kiln.Sdk/{version}">', text, count=1,
            )
            if matches != 1:
                raise ValueError(f"Missing exact Kiln.Sdk reference in {project}")
            project.write_text(edited, encoding="utf-8")
            # Reused MSBuild nodes can retain NuGet sources across config rewrites.
            isolation = ("--disable-build-servers", "-p:RestoreFallbackFolders=",
                         "-p:RestoreAdditionalProjectFallbackFolders=")
            run("dotnet", "restore", str(project), "--force", "--no-http-cache",
                "--configfile", str(ROOT / "NuGet.Config"), *isolation, env=env)
            run("dotnet", "build", str(project), "-c", "Release", "--no-restore", *isolation, env=env)
            run("dotnet", "build", str(project), "-c", "Release", "--no-restore",
                "-t:KilnPack", f"-p:KilnPackageOutputPath={ROOT}/bin/Release/", *isolation, env=env)
            mod_version = re.search(r"<Version>([^<]+)</Version>", original.decode("utf-8"))
            if not mod_version:
                raise ValueError(f"Missing mod version in {project}")
            package = ROOT / "bin" / "Release" / f"{MOD_IDS[mod]}-{mod_version.group(1)}.zip"
            if mod == "SurvivorWarehouse":
                print(run("dotnet", "run", "--project", "tests/survivor-warehouse",
                          "-c", "Release", f"-p:WarehouseTestSdk={version}", "--", str(package), env=env))
            if mod == "EndlessChests":
                api_dir = Path(env["NUGET_PACKAGES"]) / "kiln.api" / version
                print(run("dotnet", "run", "--project", "tests/endless-chests/CommandTests",
                          "-c", "Release", f"-p:KilnApiDir={api_dir}", env=env))
                sdk_dir = Path(env["NUGET_PACKAGES"]) / "kiln.sdk" / version
                print(run("dotnet", "run", "--project", "tests/endless-chests/NativeSettingsTests",
                          "-c", "Release", f"-p:KilnApiDir={api_dir}", f"-p:KilnSdkDir={sdk_dir}",
                          "--", str(package), env=env))
        finally:
            project.write_bytes(original)

    source_sha = run("git", "rev-parse", "HEAD")
    if not package.is_file() or package.stat().st_size <= 0:
        raise ValueError(f"Missing packaged mod ZIP: {package}")

    release.update({
        "checked_out_sha": commit,
        "mod_source_sha": source_sha,
        "mod": mod,
        "official_assets_sha256": hashes,
    })
    output = ROOT / "bin" / "Release" / "kiln-sdk-provenance.json"
    output.write_text(json.dumps(release, indent=2) + "\n", encoding="utf-8")
    print(f"SUCCESS: {mod} built against official {tag}@{commit}: {package}")


def main() -> int:
    try:
        if len(sys.argv) != 2:
            raise ValueError("usage: build-compat.py " + "|".join(MOD_IDS))
        build(sys.argv[1])
    except (OSError, ValueError, subprocess.CalledProcessError) as exc:
        print(f"Kiln compatibility build FAILED: {exc}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
