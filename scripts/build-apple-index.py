#!/usr/bin/env python3
"""Compiles raw KeepTomorrow blocklists (.txt and .hashes) into compact memory-mapped
KTIDX02 binary index files for iOS, iPadOS and macOS.

Format:
  - Bytes 0..8:  b"KTIDX02\\0"
  - Bytes 8..:   Sorted, deduplicated big-endian uint64 FNV-1a hashes (same as
                 scripts/hash_lists.py, Android Blocklist.kt and Windows Blocklist.cs).
"""
from __future__ import annotations

import struct
import sys
from pathlib import Path

MAGIC = b"KTIDX02\x00"
HOSTS_ADDRESSES = {"0.0.0.0", "127.0.0.1", "::", "::1"}
ALLOWED = set("abcdefghijklmnopqrstuvwxyz0123456789-_.")
DOMAIN_CATEGORIES = {"crypto", "trading", "skins"}


def normalize(domain: str) -> str | None:
    name = domain.strip().rstrip(".").lower()
    if not 3 <= len(name) <= 253 or "." not in name or name[0] == "." or ".." in name:
        return None
    return name if set(name) <= ALLOWED else None


def parse_line(line: str) -> str | None:
    text = line.split("#", 1)[0].strip()
    if not text or text[0] == "!":
        return None
    parts = text.split()
    entry = parts[1] if len(parts) > 1 and parts[0] in HOSTS_ADDRESSES else parts[0]
    entry = entry.removeprefix("||").removesuffix("^").removeprefix("*.")
    return normalize(entry)


def fnv1a(name: str) -> int:
    h = 0xCBF29CE484222325
    for c in name:
        h = ((h ^ ord(c)) * 0x100000001B3) & 0xFFFFFFFFFFFFFFFF
    return h


def collect_hashes(files: list[Path]) -> list[int]:
    seen: set[int] = set()
    for path in files:
        if path.suffix == ".txt":
            with path.open("r", encoding="utf-8", errors="ignore") as f:
                for line in f:
                    name = parse_line(line)
                    if name is not None:
                        seen.add(fnv1a(name))
        elif path.suffix == ".hashes":
            data = path.read_bytes()
            for offset in range(0, len(data) - 7, 8):
                seen.add(struct.unpack(">Q", data[offset : offset + 8])[0])
    return sorted(seen)


def write_index(hashes: list[int], output: Path) -> None:
    output.parent.mkdir(parents=True, exist_ok=True)
    tmp = output.with_suffix(output.suffix + ".tmp")
    with tmp.open("wb") as f:
        f.write(MAGIC)
        if hashes:
            f.write(struct.pack(f">{len(hashes)}Q", *hashes))
    tmp.replace(output)


def compile_directory(src_root: Path, dst_root: Path) -> None:
    assert fnv1a("example.org") == 0xEE7160631269BF51
    dst_root.mkdir(parents=True, exist_ok=True)

    blocklist_dir = src_root / "blocklist"
    if blocklist_dir.is_dir():
        sources = sorted(
            p for p in blocklist_dir.iterdir()
            if p.is_file() and p.suffix in {".txt", ".hashes"}
        )
        if sources:
            hashes = collect_hashes(sources)
            out = dst_root / "blocklist" / "core.ktidx"
            write_index(hashes, out)
            print(f"Compiled {len(hashes):,} core domains -> {out} ({out.stat().st_size / 1_048_576:.2f} MB)")

    categories_dir = src_root / "categories"
    if categories_dir.is_dir():
        for src in sorted(categories_dir.glob("*.hashes")):
            if src.stem not in DOMAIN_CATEGORIES:
                continue
            hashes = collect_hashes([src])
            out = dst_root / "categories" / f"{src.stem}.ktidx"
            write_index(hashes, out)
            print(f"Compiled {len(hashes):,} {src.stem} domains -> {out}")

    version_file = src_root / "lists.version"
    if version_file.is_file():
        (dst_root / "lists.version").write_bytes(version_file.read_bytes())


def main() -> int:
    if len(sys.argv) != 3:
        print(f"Usage: {sys.argv[0]} <source_assets_dir> <dest_bundled_lists_dir>", file=sys.stderr)
        return 2
    compile_directory(Path(sys.argv[1]), Path(sys.argv[2]))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
