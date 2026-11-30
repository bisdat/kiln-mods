#!/usr/bin/env python3
"""Resolve the newest published Kiln development release *with an SDK*.

Launcher/runtime-only patches intentionally ship without SDK packages and
must not break mod CI. A partial SDK release still fails closed, as do pinned
requests for a non-SDK release. Never use a moving branch or stale pinned SDK.
The build independently verifies the tag commit and official asset checksums.
"""
from __future__ import annotations
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import sys
from urllib.error import HTTPError, URLError
from urllib.request import Request, urlopen

URL = "https://api.github.com/repos/frostdev-ops/kiln/releases?per_page=100"
TAG = re.compile(r"^v(?P<version>\d+\.\d+\.\d+-dev\.\d+(?:\.\d+)*)$", re.ASCII)
SHA = re.compile(r"^[0-9a-f]{40}$", re.ASCII)


def select_release(releases: list[dict], requested_tag: str | None = None) -> dict:
    if requested_tag and TAG.fullmatch(requested_tag) is None:
        raise ValueError(f"Invalid pinned Kiln release tag: {requested_tag!r}")
    candidates = [
        r for r in releases
        if r.get("draft") is False
        and r.get("prerelease") is True
        and isinstance(r.get("tag_name"), str)
        and TAG.fullmatch(r["tag_name"])
        and isinstance(r.get("published_at"), str)
        and bool(r["published_at"])
    ]
    if requested_tag:
        candidates = [r for r in candidates if r["tag_name"] == requested_tag]
    if not candidates:
        raise ValueError("No verified published Kiln dev release (no older fallback)")
    if not requested_tag:
        # A launcher-only patch can have a newer publication date but cannot
        # change the mod API. Consider it outside our SDK release stream.
        # Only releases advertising at least one *matching-version* SDK
        # package qualify. A partial SDK upload is not silently skipped:
        # the required-assets check below fails closed instead.
        sdk_candidates = []
        for candidate in candidates:
            version = TAG.fullmatch(candidate["tag_name"]).group("version")
            names = {a.get("name") for a in candidate.get("assets", [])
                     if isinstance(a, dict)}
            if package_names(version) & names:
                sdk_candidates.append(candidate)
        if not sdk_candidates:
            raise ValueError("No published Kiln dev SDK release with matching SDK assets")
        candidates = sdk_candidates
    r = max(candidates, key=lambda x: (x["published_at"], x["tag_name"]))
    v = TAG.fullmatch(r["tag_name"]).group("version")
    assets = {a.get("name") for a in r.get("assets", []) if isinstance(a, dict)}
    required = package_names(v) | {"SHA256SUMS"}
    missing = required - assets
    if missing:
        raise ValueError(f"Selected Kiln SDK release {r['tag_name']} is missing assets: {sorted(missing)}")
    target = r.get("target_commitish")
    if not isinstance(target, str) or not SHA.fullmatch(target):
        raise ValueError("Release target_commitish is not an immutable 40-digit SHA")
    return {
        "version": v,
        "tag": r["tag_name"],
        "published_at": r["published_at"],
        "release_url": r["html_url"],
        "release_target": target,
    }


# These are the only official packages consumed by the six managed builds.
# Keep this list authoritative for resolution, download and provenance validation.
def package_names(version: str) -> set[str]:
    return {f"Kiln.Sdk.{version}.nupkg", f"Kiln.Api.{version}.nupkg"}


def expected_hash(sums: bytes, filename: str) -> str:
    entries = {}
    for line in sums.decode("utf-8-sig").splitlines():
        if not line.strip():
            continue
        match = re.fullmatch(r"([0-9a-fA-F]{64}) [ *](\S+)", line)
        if not match:
            raise ValueError("Malformed official SHA256SUMS entry")
        digest, name = match.groups()
        if name in entries:
            raise ValueError(f"Duplicate official SHA256SUMS entry: {name}")
        entries[name] = digest.lower()
    if filename not in entries:
        raise ValueError(f"Official SHA256SUMS has no verified entry for {filename}")
    return entries[filename]


def sdk_fingerprint(release: dict) -> str:
    version, target = release["version"], release["release_target"]
    if not TAG.fullmatch("v" + version) or not SHA.fullmatch(target):
        raise ValueError("Invalid SDK version or immutable release target")
    hashes = release["official_assets_sha256"]
    if set(hashes) != package_names(version) or any(
        not isinstance(h, str) or not re.fullmatch(r"[0-9a-f]{64}", h)
        for h in hashes.values()
    ):
        raise ValueError("Missing or invalid official package checksums")
    identity = {"schema": "kiln-sdk-identity-v1", "version": version,
                "release_target": target, "official_assets_sha256": hashes}
    canonical = json.dumps(identity, sort_keys=True, separators=(",", ":"))
    return hashlib.sha256(canonical.encode("utf-8")).hexdigest()


def identify_release(release: dict, sums: bytes) -> dict:
    release = dict(release)
    release["official_assets_sha256"] = {
        name: expected_hash(sums, name) for name in sorted(package_names(release["version"]))
    }
    release["sdk_fingerprint"] = sdk_fingerprint(release)
    return release


def get_checksums(tag: str) -> bytes:
    url = f"https://github.com/frostdev-ops/kiln/releases/download/{tag}/SHA256SUMS"
    with urlopen(Request(url, headers={"User-Agent": "bisdat-kiln-mods-ci"}), timeout=90) as response:
        return response.read()


def get_releases() -> list[dict]:
    headers = {
        "Accept": "application/vnd.github+json",
        "User-Agent": "bisdat-kiln-mods-ci",
        "X-GitHub-Api-Version": "2022-11-28",
    }
    if token := os.getenv("GITHUB_TOKEN"):
        headers["Authorization"] = f"Bearer {token}"
    with urlopen(Request(URL, headers=headers), timeout=30) as response:
        result = json.load(response)
    if not isinstance(result, list):
        raise ValueError("GitHub Releases returned a non-array response")
    return result


def save(root: Path, release: dict) -> None:
    (root / ".kiln-release.json").write_text(
        json.dumps(release, indent=2) + "\n", encoding="utf-8"
    )
    if path := os.getenv("GITHUB_OUTPUT"):
        with open(path, "a", encoding="utf-8") as stream:
            stream.write(f"tag={release['tag']}\n")
            stream.write(f"version={release['version']}\n")
            stream.write(f"sdk_fingerprint={release['sdk_fingerprint']}\n")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[1])
    args = parser.parse_args()
    try:
        release = select_release(get_releases(), os.getenv("KILN_RELEASE_TAG") or None)
        release = identify_release(release, get_checksums(release["tag"]))
        save(args.root.resolve(), release)
    except (ValueError, KeyError, OSError, HTTPError, URLError) as exc:
        print(f"Kiln SDK release verification FAILED: {exc}", file=sys.stderr)
        return 1
    print(
        f"Kiln official SDK release: {release['tag']} on {release['published_at']} "
        f"target={release['release_target']} url={release['release_url']} "
        f"fingerprint={release['sdk_fingerprint']}"
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
