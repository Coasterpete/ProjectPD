"""Validate an exact manifest and, when explicitly requested, remove listed PDBs."""

import argparse
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import stat
import sys
import tempfile

sys.dont_write_bytecode = True

from measure_storage import (
    MACHINES, SYMBOLS, checked_path, digest, generated_symbol, ignored_untracked,
    pdb_key, repo_root, runtime_references, signature, verify_pair,
)


def file_info(path):
    info = checked_path(path)
    if not stat.S_ISREG(info.st_mode):
        raise ValueError(f"Expected a regular file: {path}")
    return info


def relative_path(value):
    path = PurePosixPath(value)
    if not path.parts or path.is_absolute() or ".." in path.parts or "\\" in value or ":" in value:
        raise ValueError(f"Invalid manifest relative path: {value}")
    return Path(*path.parts)


def replace_with_link(path, anchor):
    # Preserve the existing directory entry until a new same-volume link is ready.
    with tempfile.TemporaryDirectory(prefix=".symbol-link-", dir=path.parent) as folder:
        staged = Path(folder, path.name)
        os.link(anchor, staged)
        os.replace(staged, path)
    if not path.samefile(anchor):
        raise ValueError(f"Consolidated path no longer identifies its verified anchor: {path}")


def run(args):
    raw = args.manifest.read_bytes()
    manifest_hash = hashlib.sha256(raw).hexdigest()
    print(f"Manifest SHA-256: {manifest_hash}", flush=True)
    if args.apply and (args.manifest_sha256 or "").lower() != manifest_hash:
        raise ValueError("Apply requires --manifest-sha256 with the reviewed manifest's exact hash")
    manifest = json.loads(raw)
    if manifest["schema"] != 4:
        raise ValueError("Unsupported cleanup manifest")
    roots = {repo_root(path.absolute()) for path in args.repo}
    store = args.symbol_store.absolute()
    if store != Path(manifest["symbol_store"]) or any(
        store == root or store.is_relative_to(root) or root.is_relative_to(store) for root in roots
    ):
        raise ValueError("Use the reviewed symbol store outside the allowed checkouts")
    entries = manifest["entries"]
    if sum(row["bytes"] for row in entries) != manifest["total_bytes"]:
        raise ValueError("Manifest byte total differs from its entries")
    legacy_entries = manifest["withheld_runtime_entries"]
    if sum(row["bytes"] for row in legacy_entries) != manifest["withheld_runtime_bytes"]:
        raise ValueError("Manifest byte total differs from its legacy entries")
    operations = [(row, False) for row in entries]
    if args.deduplicate_runtime:
        operations.extend((row, True) for row in legacy_entries)

    paths = set()
    retained = {}
    anchors = {}
    ready = []
    absent = []
    linked = []
    missing_store = set()
    missing_anchors = set()
    for row, legacy in operations:
        root = Path(row["repo"])
        relative = relative_path(row["relative_path"])
        path = root / relative
        if root not in roots or not generated_symbol(relative) or path in paths:
            raise ValueError(f"Unexpected or duplicate cleanup path: {path}")
        paths.add(path)

        sha, key = row["sha256"], row["symbol_key"]
        if len(sha) != 64 or any(c not in "0123456789abcdef" for c in sha):
            raise ValueError(f"Invalid SHA-256: {sha}")
        store_relative = relative_path(row["store_relative_path"])
        if len(key) < 33 or any(c not in "0123456789ABCDEF" for c in key):
            raise ValueError(f"Invalid PDB identity: {key}")
        if store_relative != Path(path.name, key, path.name):
            raise ValueError(f"Unexpected retained symbol path: {store_relative}")
        stored = store / store_relative
        if stored in retained and retained[stored] != (sha, row["bytes"]):
            raise ValueError(f"Different hashes claim the same symbol-store identity: {stored}")
        if stored not in retained:
            source = stored
            try:
                source_info = file_info(source)
            except FileNotFoundError:
                if args.apply:
                    raise ValueError(f"Retained symbol must exist before apply: {stored}") from None
                missing_store.add(stored)
                source = Path(row["cache_path"])
                if source.name.casefold() not in SYMBOLS or source.name.casefold() != path.name.casefold():
                    raise ValueError(f"Unexpected cache symbol name: {source}")
                source_info = file_info(source)
            if source_info.st_size != row["bytes"] or digest(source, source_info) != sha or pdb_key(source) != key:
                raise ValueError(f"Retained symbol verification failed: {source}")
            cache = Path(row["cache_path"])
            if source == stored and (source_info.st_nlink != 1 or (cache.exists() and source.samefile(cache))):
                raise ValueError(f"Canonical debugger symbol must be an independent file: {stored}")
            retained[stored] = (sha, row["bytes"])

        anchor = None
        if legacy:
            anchor_relative = relative_path(row["legacy_relative_path"])
            if anchor_relative != Path("legacy-paths", sha, path.name):
                raise ValueError(f"Unexpected hard-link anchor: {anchor_relative}")
            anchor = store / anchor_relative
            if anchor not in anchors and anchor not in missing_anchors:
                try:
                    info = file_info(anchor)
                except FileNotFoundError:
                    if args.apply:
                        raise ValueError(f"Independent hard-link anchor must exist: {anchor}") from None
                    missing_anchors.add(anchor)
                else:
                    cache = Path(row["cache_path"])
                    if (
                        (stored not in missing_store and os.path.samefile(anchor, stored))
                        or (cache.exists() and os.path.samefile(anchor, cache))
                    ):
                        raise ValueError(f"Hard-link anchor shares the canonical debugger file: {anchor}")
                    if info.st_size != row["bytes"] or digest(anchor, info) != sha:
                        raise ValueError(f"Hard-link anchor differs from retained symbol: {anchor}")
                    anchors[anchor] = info
        try:
            info = file_info(path)
        except FileNotFoundError:
            if legacy:
                raise ValueError(f"Runtime path is already missing: {path}") from None
            absent.append(path)
            continue
        already_linked = anchor in anchors and path.samefile(anchor)
        if anchor in anchors and anchors[anchor].st_dev != info.st_dev:
            raise ValueError(f"Hard links require the same volume: {path}")
        if info.st_size != row["bytes"] or (
            not already_linked and (info.st_nlink != 1 or digest(path, info) != sha)
        ):
            raise ValueError(f"Cleanup file differs from reviewed manifest: {path}")
        if row["rid"] not in MACHINES.values() or not isinstance(row["adjacent_dll_present"], bool):
            raise ValueError(f"Invalid DLL verification data: {path}")
        rid = verify_pair(path, key, allow_missing_dll=not row["adjacent_dll_present"])
        if rid is not None and rid != row["rid"]:
            raise ValueError(f"Adjacent DLL architecture changed: {path}")
        if already_linked:
            linked.append(path)
            continue
        ready.append((root, path, info, anchor))

    for root in roots:
        planned = {path for candidate_root, path, _, _ in ready if candidate_root == root}
        planned.update(path for path in linked if path.is_relative_to(root))
        unexpected = planned - ignored_untracked(root, sorted(planned))
        if unexpected:
            raise ValueError(f"Paths now tracked or outside Git ignore rules: {sorted(unexpected)}")
        needed = runtime_references(root, {
            path for candidate_root, path, _, anchor in ready if candidate_root == root and anchor is None
        })
        if needed:
            raise ValueError(f"Cleanup would remove paths listed in runtime manifests: {dict(needed)}")

    prefix = "Verified" if args.apply else "Dry run verified"
    print(f"{prefix} {len(ready)} files, {sum(info.st_size for _, _, info, _ in ready):,} logical bytes")
    print(f"To unlink: {sum(anchor is None for _, _, _, anchor in ready)}. "
          f"To consolidate in place: {sum(anchor is not None for _, _, _, anchor in ready)}.")
    print(f"Already absent: {len(absent)}. Already linked: {len(linked)}. "
          f"Missing store entries: {len(missing_store)}. Missing anchors: {len(missing_anchors)}.", flush=True)
    if not args.apply:
        return
    for _, path, checked, anchor in ready:
        current = file_info(path)
        if signature(current) != signature(checked) or current.st_nlink != 1:
            raise ValueError(f"File changed after preflight: {path}")
        if anchor is None:
            path.unlink()
            print(f"Removed {path}", flush=True)
            continue
        if signature(file_info(anchor)) != signature(anchors[anchor]):
            raise ValueError(f"Hard-link anchor changed after preflight: {anchor}")
        replace_with_link(path, anchor)
        print(f"Consolidated {path}", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--manifest", type=Path, required=True)
    parser.add_argument("--repo", type=Path, action="append", required=True)
    parser.add_argument("--symbol-store", type=Path, required=True)
    parser.add_argument("--apply", action="store_true", help="Remove files after manifest and store checks")
    parser.add_argument(
        "--deduplicate-runtime", action="store_true",
        help="Also consolidate legacy files that must keep their original paths through hard links",
    )
    parser.add_argument("--manifest-sha256", help="Exact hash of the reviewed manifest, required for apply")
    try:
        run(parser.parse_args())
    except (OSError, ValueError, KeyError) as error:
        parser.exit(1, f"Cleanup stopped: {error}\n")
