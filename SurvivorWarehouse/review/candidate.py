"""Manage the Warehouse package in an explicitly selected loose-mod directory."""
import fcntl
import hashlib
from io import BytesIO
import json
import os
from pathlib import Path
import sys
import tempfile
import zipfile

MOD = "survivor-warehouse"
VERSION = "0.1.1"
ARCHIVE = f"{MOD}-{VERSION}.zip"
MEMBERS = {"kiln.mod.json", "SurvivorWarehouse.dll", "SurvivorWarehouse.pdb", "LICENSE"}


def read_candidate(folder, version=VERSION):
    archive = folder / f"{MOD}-{version}.zip"
    expected, filename = (folder / "SHA256SUMS").read_text().strip().split()
    if filename != archive.name or hashlib.sha256(archive.read_bytes()).hexdigest() != expected:
        raise ValueError("candidate ZIP checksum mismatch")
    def read_files(z, prefix):
        names = z.namelist()
        if len(names) != len(MEMBERS) or set(names) != {prefix + m for m in MEMBERS}:
            raise ValueError("unexpected ZIP contents")
        return {m: z.read(prefix + m) for m in MEMBERS}

    with zipfile.ZipFile(archive) as z:
        inner = f"{MOD}-{version}.kiln"
        if z.namelist() == [inner]:
            with zipfile.ZipFile(BytesIO(z.read(inner))) as payload:
                files = read_files(payload, "")
        else:
            files = read_files(z, MOD + "/")
    manifest = json.loads(files["kiln.mod.json"])
    for key, value in {"id": MOD, "version": version, "apiVersion": "0.2.46",
                       "dependencies": {"kiln": ">=0.2.0-dev.32.20"},
                       "entryAssembly": "SurvivorWarehouse.dll", "side": "both", "clients": "mod"}.items():
        if manifest.get(key) != value:
            raise ValueError(f"unexpected manifest {key}")
    return files


def verify_installed(target, files):
    if target.is_symlink() or not target.is_dir() or {p.name for p in target.iterdir()} != MEMBERS:
        raise ValueError(f"missing or unexpected installation contents in {target}")
    for name, data in files.items():
        entry = target / name
        if entry.is_symlink() or not entry.is_file() or entry.read_bytes() != data:
            raise ValueError(f"installed file differs: {entry}")


def manage(op, folder, mods):
    files = read_candidate(folder)
    if mods is None:
        if op != "verify":
            raise ValueError("supply the existing loose-mods directory")
        return
    if not mods.is_absolute() or not mods.is_dir() or mods.is_symlink():
        raise ValueError("supply an absolute path to an existing mods directory")
    target = mods / MOD
    fd = os.open(mods, os.O_RDONLY | os.O_DIRECTORY)
    try:
        fcntl.flock(fd, fcntl.LOCK_EX)
        if op == "install" and not os.path.lexists(target):
            with tempfile.TemporaryDirectory(dir=mods, prefix=".scw-stage-") as tmp:
                stage = Path(tmp) / MOD
                stage.mkdir()
                for name, data in files.items():
                    (stage / name).write_bytes(data)
                verify_installed(stage, files)
                stage.rename(target)
        else:
            verify_installed(target, files)
            if op == "uninstall":
                # Move the verified unit out of the loader path before removing its files.
                with tempfile.TemporaryDirectory(dir=mods, prefix=".scw-remove-") as tmp:
                    target.rename(Path(tmp) / MOD)
    finally:
        os.close(fd)


if __name__ == "__main__":
    try:
        op, *args = sys.argv[1:]
        if op not in {"install", "verify", "uninstall"} or len(args) > 1:
            raise ValueError("usage: install|verify|uninstall [absolute-mods-directory]")
        manage(op, Path(__file__).resolve().parent, Path(args[0]) if args else None)
        print(f"{op} OK: {ARCHIVE}")
    except (OSError, ValueError, zipfile.BadZipFile) as exc:
        sys.exit(str(exc))
