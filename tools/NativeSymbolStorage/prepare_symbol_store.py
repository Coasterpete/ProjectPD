"""Seed an indexed Windows PDB store and optional independent hard-link anchors."""

import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import stat
import sys
import tempfile
import zipfile

sys.dont_write_bytecode = True

from measure_storage import SYMBOLS, checked_path, digest, pdb_key, repo_root, verify_pair
from remove_native_symbol_copies import relative_path


def verify(path, row, independent_of):
    info = checked_path(path)
    if not stat.S_ISREG(info.st_mode) or info.st_size != row["bytes"]:
        raise ValueError(f"Unexpected retained symbol file: {path}")
    if any(path.samefile(other) for other in independent_of):
        raise ValueError(f"Retained symbol shares a physical file with its source: {path}")
    if digest(path, info) != row["sha256"] or pdb_key(path) != row["symbol_key"]:
        raise ValueError(f"Retained symbol identity or hash differs: {path}")


def retain(source, destination, row, independent_of):
    # Check the existing parent chain before allowing mkdir to traverse it.
    parent = destination.parent
    while not parent.exists():
        parent = parent.parent
    checked_path(parent)
    destination.parent.mkdir(parents=True, exist_ok=True)
    checked_path(destination.parent)
    if not destination.exists():
        # Rename without overwrite on Windows. A failed copy leaves no destination.
        with tempfile.TemporaryDirectory(prefix=".symbol-store-", dir=destination.parent) as folder:
            staged = Path(folder, destination.name)
            with staged.open("xb") as output, source.open("rb") as original:
                shutil.copyfileobj(original, output, length=1024 * 1024)
                output.flush()
                os.fsync(output.fileno())
            verify(staged, row, independent_of)
            staged.rename(destination)
    verify(destination, row, independent_of)


def seed(args):
    raw = args.manifest.read_bytes()
    manifest_hash = hashlib.sha256(raw).hexdigest()
    if manifest_hash != args.manifest_sha256.lower():
        raise ValueError(f"Reviewed manifest hash differs: {manifest_hash}")
    manifest = json.loads(raw)
    if manifest["schema"] != 4:
        raise ValueError("Unsupported cleanup manifest")
    store = args.symbol_store.absolute()
    cache = args.nuget_cache.absolute()
    checked_path(store.parent)
    checked_path(cache)
    rows = manifest["entries"] + manifest["withheld_runtime_entries"]
    roots = {repo_root(Path(row["repo"])) for row in rows}
    if store != Path(manifest["symbol_store"]) or any(
        store.is_relative_to(root) or root.is_relative_to(store) for root in {*roots, cache}
    ):
        raise ValueError("Use the reviewed store outside the repositories and NuGet cache")
    if store.exists():
        checked_path(store)

    copies = {}
    anchors = {}
    for row in rows:
        canonical = relative_path(row["store_relative_path"])
        name = canonical.name
        package = SYMBOLS[name.casefold()]
        key = row["symbol_key"]
        if len(key) < 33 or any(character not in "0123456789ABCDEF" for character in key):
            raise ValueError(f"Invalid PDB identity: {key}")
        if canonical != Path(name, key, name):
            raise ValueError(f"Unexpected symbol-store path: {canonical}")
        source = Path(row["cache_path"])
        scope = source.relative_to(cache)
        if len(scope.parts) != 6 or scope.parts[0] != package or scope.parts[2:] != (
            "runtimes", row["rid"], "native", name
        ):
            raise ValueError(f"Unexpected cached package path: {source}")
        record = copies.setdefault(canonical, row)
        if record["sha256"] != row["sha256"] or record["bytes"] != row["bytes"]:
            raise ValueError(f"Conflicting PDB contents for {canonical}")
        if args.legacy_anchors and "legacy_relative_path" in row:
            anchor = relative_path(row["legacy_relative_path"])
            if anchor != Path("legacy-paths", row["sha256"], name):
                raise ValueError(f"Unexpected hard-link anchor: {anchor}")
            anchors[anchor] = canonical

    # Finish verifying package provenance and binary identities before writing to the store.
    for canonical, row in copies.items():
        source = Path(row["cache_path"])
        verify(source, row, ())
        if verify_pair(source, row["symbol_key"]) != row["rid"]:
            raise ValueError(f"Unexpected native DLL architecture: {source}")
        version_dir = source.parents[3]
        archive = version_dir / f"{version_dir.parent.name}.{version_dir.name}.nupkg"
        checked_path(archive)
        with zipfile.ZipFile(archive) as package, package.open(source.relative_to(version_dir).as_posix()) as part:
            if hashlib.file_digest(part, "sha256").hexdigest() != row["sha256"]:
                raise ValueError(f"Package archive disagrees with extracted symbol: {source}")

    for canonical, row in copies.items():
        source = Path(row["cache_path"])
        retain(source, store / canonical, row, (source,))
        if (store / canonical).stat().st_nlink != 1:
            raise ValueError(f"Canonical debugger symbol has an additional link: {store / canonical}")
        print(f"Verified canonical {canonical}", flush=True)
    for anchor, canonical in anchors.items():
        source = store / canonical
        row = copies[canonical]
        retain(source, store / anchor, row, (source, Path(row["cache_path"])))
        print(f"Verified independent legacy anchor {anchor}", flush=True)
    print(f"{len(copies)} canonical symbols. {len(anchors)} independent legacy anchors.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--manifest", type=Path, required=True)
    parser.add_argument("--manifest-sha256", required=True)
    parser.add_argument("--nuget-cache", type=Path, required=True)
    parser.add_argument("--symbol-store", type=Path, required=True)
    parser.add_argument("--legacy-anchors", action="store_true")
    try:
        seed(parser.parse_args())
    except (OSError, ValueError, KeyError, zipfile.BadZipFile) as error:
        parser.exit(1, f"Store preparation stopped: {error}\n")
