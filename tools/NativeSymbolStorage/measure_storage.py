"""Measure checkout storage and write a reviewable native-symbol cleanup plan."""

import argparse
from collections import Counter, defaultdict
import csv
import hashlib
import json
import os
from pathlib import Path
import shutil
import stat
import struct
import subprocess
import uuid


SYMBOLS = {
    "libskiasharp.pdb": "skiasharp.nativeassets.win32",
    "libharfbuzzsharp.pdb": "harfbuzzsharp.nativeassets.win32",
}
MACHINES = {0x014C: "win-x86", 0x8664: "win-x64", 0xAA64: "win-arm64"}
REPARSE = stat.FILE_ATTRIBUTE_REPARSE_POINT
PROTECTED_DIRS = {"feed", "feeds", "local-feed", "packages", "package-feed"}
MSF7 = b"Microsoft C/C++ MSF 7.00\r\n\x1aDS\x00\x00\x00"


def checked_path(path):
    """Resolve only ordinary absolute paths with no junction/symlink ancestors."""
    if not path.is_absolute() or ".." in path.parts or ":" in str(path)[len(path.drive):]:
        raise ValueError(f"Invalid absolute path: {path}")
    for part in [*reversed(path.parents), path]:
        info = part.lstat()
        if info.st_file_attributes & REPARSE:
            raise ValueError(f"Reparse point: {part}")
    return info


def git(root, *args, data=None, exits=(0,)):
    result = subprocess.run(
        ["git", "-C", str(root), *args], input=data, capture_output=True
    )
    if result.returncode not in exits:
        raise ValueError(result.stderr.decode(errors="replace").strip())
    return result.stdout


def repo_root(path):
    checked_path(path)
    actual = Path(os.fsdecode(git(path, "rev-parse", "--show-toplevel").rstrip(b"\r\n")))
    if actual != path:
        raise ValueError(f"Expected checkout root: {path}")
    return actual


def ignored_untracked(root, paths):
    if not paths:
        return set()
    names = [p.relative_to(root).as_posix() for p in paths]
    tracked = {
        name.decode("utf-8").casefold()
        for name in git(root, "ls-files", "-z", "--cached").split(b"\0") if name
    }
    data = ("\0".join(names) + "\0").encode("utf-8")
    return {
        root / name.decode("utf-8")
        for name in git(root, "check-ignore", "-z", "--stdin", data=data, exits=(0, 1)).split(b"\0")
        if name and name.decode("utf-8").casefold() not in tracked
    }


def generated_symbol(relative):
    parts = [part.casefold() for part in relative.parts[:-1]]
    return (
        bool(parts)
        and (parts[0] == "artifacts" or "bin" in parts or "obj" in parts)
        and not PROTECTED_DIRS.intersection(parts)
        and relative.name.casefold() in SYMBOLS
    )


def walk(root, skipped, excluded):
    pending = [root]
    while pending:
        with os.scandir(pending.pop()) as entries:
            for entry in entries:
                if entry.name.casefold() == ".git":
                    continue
                if Path(entry.path) in excluded:
                    continue
                info = entry.stat(follow_symlinks=False)
                if info.st_file_attributes & REPARSE:
                    skipped.append(entry.path)
                elif stat.S_ISDIR(info.st_mode):
                    pending.append(Path(entry.path))
                elif stat.S_ISREG(info.st_mode):
                    yield Path(entry.path), info


def signature(info):
    return (info.st_dev, info.st_ino, info.st_size, info.st_mtime_ns, info.st_birthtime_ns)


def digest(path, info):
    with path.open("rb") as file:
        if signature(os.fstat(file.fileno())) != signature(info):
            raise ValueError(f"File changed before hashing: {path}")
        result = hashlib.file_digest(file, "sha256").hexdigest()
        if signature(os.fstat(file.fileno())) != signature(info):
            raise ValueError(f"File changed during hashing: {path}")
    return result


def read_at(file, offset, length):
    file.seek(offset)
    data = file.read(length)
    if len(data) != length:
        raise ValueError("Truncated binary record")
    return data


def pdb_key(path):
    with path.open("rb") as file:
        magic, block, _, blocks, size, _, map_block = struct.unpack(
            "<32s6I", read_at(file, 0, 56)
        )
        if magic != MSF7 or block not in (512, 1024, 2048, 4096, 8192):
            raise ValueError(f"Expected an MSF 7.0 PDB: {path}")
        count = (size + block - 1) // block
        if count > block // 4 or blocks * block > os.fstat(file.fileno()).st_size:
            raise ValueError(f"Invalid stream directory: {path}")
        directory_blocks = struct.unpack(f"<{count}I", read_at(file, map_block * block, count * 4))
        directory = b"".join(read_at(file, b * block, block) for b in directory_blocks)[:size]
        streams = struct.unpack_from("<I", directory)[0]
        if streams < 2 or (streams + 2) * 4 > len(directory):
            raise ValueError(f"Missing PDB info stream: {path}")
        zero, one = struct.unpack_from("<II", directory, 4)
        first_index = 4 + streams * 4
        if zero != 0xFFFFFFFF:
            first_index += ((zero + block - 1) // block) * 4
        if one < 28 or one == 0xFFFFFFFF:
            raise ValueError(f"Invalid PDB info stream: {path}")
        first_block = struct.unpack_from("<I", directory, first_index)[0]
        _, _, age, guid = struct.unpack("<III16s", read_at(file, first_block * block, 28))
        return f"{uuid.UUID(bytes_le=guid).hex.upper()}{age:X}"


def pe_symbol_identities(path):
    """Read RSDS records directly from the PE debug directory."""
    with path.open("rb") as file:
        dos = read_at(file, 0, 64)
        if dos[:2] != b"MZ":
            raise ValueError(f"Expected a PE DLL: {path}")
        pe = struct.unpack_from("<I", dos, 60)[0]
        header = read_at(file, pe, 24)
        if header[:4] != b"PE\0\0":
            raise ValueError(f"Invalid PE signature: {path}")
        machine, sections = struct.unpack_from("<HH", header, 4)
        optional_size = struct.unpack_from("<H", header, 20)[0]
        optional = read_at(file, pe + 24, optional_size)
        directories = {0x10B: 96, 0x20B: 112}[struct.unpack_from("<H", optional)[0]]
        debug_rva, debug_size = struct.unpack_from("<II", optional, directories + 6 * 8)
        table = read_at(file, pe + 24 + optional_size, sections * 40)
        for offset in range(0, len(table), 40):
            _, address, size, raw = struct.unpack_from("<IIII", table, offset + 8)
            delta = debug_rva - address
            if debug_rva and 0 <= delta and delta + debug_size <= size:
                break
        else:
            raise ValueError(f"Missing PE debug directory: {path}")
        records = read_at(file, raw + delta, debug_size)
        identities = set()
        for record in struct.iter_unpack("<IIHHIIII", records):
            kind, size, _, raw = record[4:]
            if kind != 2 or size < 25:
                continue
            data = read_at(file, raw, size)
            marker, guid, age = struct.unpack_from("<4s16sI", data)
            if marker == b"RSDS":
                name = data[24:].split(b"\0", 1)[0].replace(b"\\", b"/").split(b"/")[-1]
                key = f"{uuid.UUID(bytes_le=guid).hex.upper()}{age:X}"
                identities.add((name.decode("ascii").casefold(), key))
        return MACHINES.get(machine, f"PE machine {machine:#06x}"), identities


def verify_pair(path, key, allow_missing_dll=False):
    dll = path.with_suffix(".dll")
    try:
        checked_path(dll)
    except FileNotFoundError:
        if allow_missing_dll:
            return None
        raise
    rid, identities = pe_symbol_identities(dll)
    if (path.name.casefold(), key) not in identities:
        raise ValueError(f"DLL CodeView identity differs: {dll}")
    return rid


def runtime_symbol_paths(manifest):
    """Return output paths that a .NET host may probe from a deps manifest."""
    document = json.loads(manifest.read_text(encoding="utf-8-sig"))
    paths = set()
    for target in document["targets"].values():
        for library, assets in target.items():
            package = library.split("/", 1)[0].casefold()
            if package not in SYMBOLS.values():
                continue
            for group in ("native", "runtimeTargets"):
                for asset, metadata in assets.get(group, {}).items():
                    name = asset.replace("\\", "/").rsplit("/", 1)[-1].casefold()
                    if SYMBOLS.get(name) != package:
                        continue
                    location = metadata.get("localPath")
                    if location:
                        paths.add(manifest.parent / location)
                    else:
                        paths.add(manifest.parent / asset)
                        paths.add(manifest.parent / name)
    return paths


def runtime_references(root, paths):
    """Inspect local manifests in candidate output folders and their ancestors."""
    references = defaultdict(set)
    ancestors = {parent for path in paths for parent in path.parents if parent.is_relative_to(root)}
    for folder in sorted(ancestors):
        for manifest in sorted(folder.glob("*.deps.json")):
            checked_path(manifest)
            try:
                referenced = runtime_symbol_paths(manifest)
            except (ValueError, KeyError, TypeError, AttributeError) as error:
                raise ValueError(f"Could not evaluate runtime manifest {manifest}: {error}") from error
            for path in referenced & paths:
                references[path].add(str(manifest))
    return references


def inventory_key(relative):
    parts = relative.parts
    if parts[0].casefold() == "artifacts" and len(parts) > 2:
        return "/".join(parts[:2])
    for index, part in enumerate(parts[:-1]):
        if part.casefold() in {"bin", "obj", "testresults"}:
            return "/".join(parts[:index + 1])
    return "(checkout files)"


def write_json(path, obj):
    with path.open("x", encoding="utf-8", newline="\n") as file:
        json.dump(obj, file, indent=2)
        file.write("\n")


def measure(args):
    roots = [repo_root(root.absolute()) for root in args.repo]
    cache = args.nuget_cache.absolute()
    store = args.symbol_store.absolute()
    output = args.output.absolute()
    excluded = {path.absolute() for path in args.exclude}
    checked_path(cache)
    checked_path(output)
    for folder in excluded:
        checked_path(folder)
        if not folder.is_dir() or not any(folder != root and folder.is_relative_to(root) for root in roots):
            raise ValueError(f"Expected an excluded directory inside a checkout: {folder}")
    if len(set(roots)) != len(roots) or any(
        a == b or a.is_relative_to(b) or b.is_relative_to(a)
        for a in roots for b in (cache, store)
    ) or cache == store or cache.is_relative_to(store) or store.is_relative_to(cache):
        raise ValueError("Use distinct checkout, cache and symbol-store roots")
    for name in ("symbol-audit.json", "cleanup-manifest.json", "storage-inventory.csv"):
        if (output / name).exists():
            raise ValueError(f"Use a fresh output directory: {output / name}")

    skipped = []
    references = defaultdict(list)
    store_keys = {}
    for filename, package in SYMBOLS.items():
        for path in sorted((cache / package).glob(f"*/runtimes/win-*/native/{filename}")):
            info = checked_path(path)
            sha = digest(path, info)
            key = pdb_key(path)
            rid = verify_pair(path, key)
            if rid != path.parent.parent.name:
                raise ValueError(f"NuGet RID differs from PE machine: {path}")
            store_relative_path = f"{path.name}/{key}/{path.name}"
            previous_sha = store_keys.setdefault(store_relative_path.casefold(), sha)
            if previous_sha != sha:
                raise ValueError(f"Different hashes claim the same store identity: {store_relative_path}")
            references[sha].append({
                "path": str(path), "package": package, "version": path.relative_to(cache).parts[1],
                "rid": rid, "bytes": info.st_size, "symbol_key": key,
                "store_relative_path": store_relative_path,
            })

    groups = defaultdict(list)
    inventory = defaultdict(Counter)
    candidates = []
    withheld = []
    checkout_file_instances = {}
    all_file_instances = {}
    for root in roots:
        native = []
        for path, info in walk(root, skipped, excluded):
            relative = path.relative_to(root)
            entry = inventory[root.name, inventory_key(relative)]
            entry.update(files=1, bytes=info.st_size)
            extension = path.suffix.casefold()
            if path.name.casefold() in SYMBOLS:
                native.append((path, checked_path(path)))
                entry.update(native_pdbs=1, native_pdb_bytes=info.st_size)
            elif extension == ".pdb":
                entry.update(other_pdbs=1, other_pdb_bytes=info.st_size)
            elif extension in {".dll", ".exe"}:
                entry.update(binary_files=1, binary_bytes=info.st_size)
            elif extension in {".cs", ".csproj", ".props", ".targets", ".cpp", ".h"}:
                entry.update(source_or_build_file_count=1)
            elif extension in {".csv", ".trx", ".binlog", ".nupkg", ".snupkg", ".zip", ".log", ".md", ".png"}:
                entry.update(evidence_or_package_file_count=1)
        ignored = ignored_untracked(root, [path for path, _ in native])
        references_by_path = runtime_references(root, ignored)
        file_instances = {}
        sha_by_instance = {}
        for path, info in sorted(native):
            relative = path.relative_to(root)
            instance = (info.st_dev, info.st_ino)
            file_instances[instance] = all_file_instances[instance] = info.st_size
            file_signature = signature(info)
            if file_signature not in sha_by_instance:
                sha_by_instance[file_signature] = digest(path, info)
            sha = sha_by_instance[file_signature]
            row = {"repo": str(root), "path": str(path), "bytes": info.st_size, "links": info.st_nlink}
            groups[sha].append(row)
            matches = references.get(sha, [])
            if not matches:
                row["status"] = "No byte-identical cached PDB"
                continue
            source = next((item for item in matches if Path(item["path"]).name.casefold() == path.name.casefold()), None)
            if source is None:
                row["status"] = "Cached PDB has a different basename"
                continue
            try:
                adjacent_rid = verify_pair(path, source["symbol_key"], allow_missing_dll=True)
            except (OSError, ValueError, KeyError, struct.error) as error:
                row["status"] = f"Unverified adjacent DLL: {error}"
                continue
            row["rid"] = adjacent_rid or source["rid"]
            row["adjacent_dll_present"] = adjacent_rid is not None
            if row["rid"] != source["rid"]:
                row["status"] = "Adjacent DLL architecture differs from matching cache binary"
                continue
            if path not in ignored or not generated_symbol(relative) or info.st_nlink != 1:
                row["status"] = "Outside ignored generated outputs or has another hard link"
                continue
            item = {
                "repo": str(root), "relative_path": relative.as_posix(), "bytes": info.st_size,
                "sha256": sha, "symbol_key": source["symbol_key"], "rid": row["rid"],
                "adjacent_dll_present": row["adjacent_dll_present"],
                "cache_path": source["path"], "store_relative_path": source["store_relative_path"],
            }
            if path in references_by_path:
                row["runtime_manifests"] = sorted(references_by_path[path])
                row["status"] = "Keep runtime path or consolidate as a hard link"
                withheld.append(dict(
                    item, runtime_manifests=row["runtime_manifests"],
                    legacy_relative_path=f"legacy-paths/{sha}/{path.name}",
                ))
                inventory[root.name, inventory_key(relative)].update(
                    runtime_referenced_files=1, runtime_referenced_bytes=info.st_size
                )
                continue
            row["status"] = "Proposed for cleanup after retention and MSBuild changes"
            candidates.append(item)
            inventory[root.name, inventory_key(relative)].update(
                proposed_files=1, proposed_bytes=info.st_size
            )
        checkout_file_instances[str(root)] = sum(file_instances.values())

    manifest = {
        "schema": 4, "symbol_store": str(store), "entries": candidates,
        "total_bytes": sum(row["bytes"] for row in candidates),
        "withheld_runtime_entries": withheld,
        "withheld_runtime_bytes": sum(row["bytes"] for row in withheld),
    }
    store_files = {}
    if store.exists():
        checked_path(store)
        for path, _ in walk(store, skipped, set()):
            if path.name.casefold() in SYMBOLS:
                info = checked_path(path)
                store_files[path] = info
    store_instances = {
        (info.st_dev, info.st_ino): info.st_size for info in store_files.values()
    }
    audit = {
        "nuget_cache": str(cache), "excluded_directories": sorted(map(str, excluded)),
        "skipped_reparse_points": sorted(skipped),
        "checkout_native_pdb_distinct_file_bytes": checkout_file_instances,
        "combined_native_pdb_distinct_file_bytes": sum(all_file_instances.values()),
        "symbol_store_native_pdb_path_bytes": sum(info.st_size for info in store_files.values()),
        "combined_with_store_native_pdb_distinct_file_bytes": sum(
            (all_file_instances | store_instances).values()
        ),
        "groups": [
            {"sha256": sha, "cache": references.get(sha, []), "checkout": groups.get(sha, [])}
            for sha in sorted(groups.keys() | references.keys())
        ],
    }
    write_json(output / "cleanup-manifest.json", manifest)
    write_json(output / "symbol-audit.json", audit)
    with (output / "storage-inventory.csv").open("x", encoding="utf-8", newline="") as file:
        columns = sorted(set().union(*(row.keys() for row in inventory.values())))
        writer = csv.writer(file)
        writer.writerow(["repo", "scope", *columns])
        for (repo, scope), counts in sorted(inventory.items()):
            writer.writerow([repo, scope, *(counts[key] for key in columns)])
    print(f"{len(candidates)} proposed exact paths, {manifest['total_bytes']:,} logical bytes")
    print(f"{len(withheld)} paths held for runtime, {manifest['withheld_runtime_bytes']:,} logical bytes")
    print(f"Manifest SHA-256: {digest(output / 'cleanup-manifest.json', (output / 'cleanup-manifest.json').stat())}")
    for drive in sorted({root.anchor for root in roots}):
        print(f"{drive} free: {shutil.disk_usage(drive).free:,} bytes")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--repo", type=Path, action="append", required=True)
    parser.add_argument("--nuget-cache", type=Path, required=True)
    parser.add_argument("--symbol-store", type=Path, required=True)
    parser.add_argument("--exclude", type=Path, action="append", default=[],
                        help="Exact checkout directory to omit, for example prior audit fixtures")
    parser.add_argument("--output", type=Path, required=True, help="Existing empty report directory")
    measure(parser.parse_args())
