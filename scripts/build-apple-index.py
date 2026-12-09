#!/usr/bin/env python3
"""Compiles raw KeepTomorrow blocklists (.txt and .hashes) into compact memory-mapped
KTIDX01 binary index files for iOS, iPadOS and macOS.

Format:
  - Bytes 0..8:  b"KTIDX01\\0"
  - Bytes 8..:   Sorted, deduplicated big-endian uint64 values (first 8 bytes of
                 SHA-256(lowercase domain)).
"""
from __future__ import annotations

import hashlib
import struct
import sys
from pathlib import Path

MAGIC = b"KTIDX01\x00"


def hash64_domain(line: str) -> int | None:
    trimmed = line.strip()
    if not trimmed or trimmed.startswith("#"):
        return None
    host = trimmed.lower().strip(".")
    if not host:
        return None
    digest = hashlib.sha256(host.encode("utf-8")).digest()
    return struct.unpack(">Q", digest[:8])[0]


def collect_hashes(files: list[Path]) -> list[int]:
    seen: set[int] = set()
    for path in files:
        if path.suffix == ".txt":
            with path.open("r", encoding="utf-8", errors="ignore") as f:
                for line in f:
                    h = hash64_domain(line)
                    if h is not None:
                        seen.add(h)
        elif path.suffix == ".hashes":
            data = path.read_bytes()
            for offset in range(0, len(data) - 31, 32):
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
