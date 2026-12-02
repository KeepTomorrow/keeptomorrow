#!/usr/bin/env python3
"""Turns our own lists in the folder it's given (laid out like the app's assets) into hash files,
so their domains can't be read out of the app. Parses and hashes exactly like Blocklist.kt and
Blocklist.cs: 64-bit FNV-1a of each entry, written as sorted 8-byte big-endian numbers. Runs after
clean_lists.py; the text files are removed. A list without entries is an error, because phones
refuse a list set with an empty file."""
import struct
import sys
from pathlib import Path

OWN = ["blocklist/own-*.txt", "categories/*.txt"]
HOSTS_ADDRESSES = {"0.0.0.0", "127.0.0.1", "::", "::1"}
ALLOWED = set("abcdefghijklmnopqrstuvwxyz0123456789-_.")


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


def main(folder: Path) -> None:
    assert fnv1a("example.org") == 0xEE7160631269BF51  # Same check as in the app's tests.
    empty = []
    for pattern in OWN:
        for path in sorted(folder.glob(pattern)):
            names = filter(None, map(parse_line, path.read_text(encoding="utf-8").splitlines()))
            hashes = sorted({fnv1a(name) for name in names})
            path.with_suffix(".hashes").write_bytes(b"".join(struct.pack(">Q", h) for h in hashes))
            path.unlink()
            print(f"{path.name}: {len(hashes)} entries hashed")
            if not hashes:
                empty.append(path.name)
    if empty:  # Only now, so no list is left in plain text.
        sys.exit(f"No entries in {', '.join(empty)}. Phones would refuse the lists; add at least one.")


if __name__ == "__main__":
    main(Path(sys.argv[1]))
