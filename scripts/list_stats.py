#!/usr/bin/env python3
"""Writes stats.json for the website's top bar from the app's assets folder.
Counts unique gambling entries across blocklist/ (excluding hagezi-bypass.txt)
using the same FNV-1a hash as hash_lists.py, and tracks exact newly added entries
over a rolling 7-day window (unaffected when upstream lists prune dead domains)."""
import argparse
from datetime import datetime, timedelta, timezone
import hashlib
import json
import struct
import sys
import urllib.request
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from hash_lists import fnv1a, parse_line

LIVE_BASE = "https://keeptomorrow.app/lists/v1/"


def hash_txt_bytes(data: bytes) -> set[int]:
    out: set[int] = set()
    for line in data.decode("utf-8", "replace").splitlines():
        name = parse_line(line)
        if name:
            out.add(fnv1a(name))
    return out


def hash_bin_bytes(data: bytes) -> set[int]:
    return {struct.unpack(">Q", data[i : i + 8])[0] for i in range(0, len(data), 8)}


def gambling_hashes(assets: Path) -> tuple[set[int], dict[str, Path]]:
    hashes: set[int] = set()
    by_sha: dict[str, Path] = {}
    for path in sorted((assets / "blocklist").iterdir()):
        if path.name == "hagezi-bypass.txt":
            continue
        if path.suffix not in (".txt", ".hashes"):
            continue
        raw = path.read_bytes()
        by_sha[hashlib.sha256(raw).hexdigest()] = path
        hashes |= hash_txt_bytes(raw) if path.suffix == ".txt" else hash_bin_bytes(raw)
    return hashes, by_sha


def _fetch(url: str) -> bytes:
    req = urllib.request.Request(url, headers={"User-Agent": "KeepTomorrow"})
    with urllib.request.urlopen(req, timeout=60) as response:
        return response.read()


def load_live_hashes(base_url: str, local_by_sha: dict[str, Path]) -> set[int] | None:
    """Loads the currently live gambling hash set so we count true new additions."""
    try:
        manifest = _fetch(base_url.rstrip("/") + "/manifest").decode("utf-8", "replace")
    except Exception:
        return None
    old: set[int] = set()
    for line in manifest.splitlines():
        parts = line.split()
        if len(parts) != 3:
            continue
        sha, _size, rel = parts
        if not rel.startswith("blocklist/") or rel == "blocklist/hagezi-bypass.txt":
            continue
        try:
            raw = local_by_sha[sha].read_bytes() if sha in local_by_sha else _fetch(base_url.rstrip("/") + "/" + sha)
        except Exception:
            return None
        old |= hash_bin_bytes(raw) if rel.endswith(".hashes") else hash_txt_bytes(raw)
    return old


def load_dir_hashes(prev_dir: Path) -> set[int] | None:
    manifest_path = prev_dir / "manifest"
    if not manifest_path.exists():
        return None
    old: set[int] = set()
    for line in manifest_path.read_text(encoding="utf-8", errors="replace").splitlines():
        parts = line.split()
        if len(parts) != 3:
            continue
        sha, _size, rel = parts
        if not rel.startswith("blocklist/") or rel == "blocklist/hagezi-bypass.txt":
            continue
        blob = prev_dir / sha
        if not blob.exists():
            return None
        raw = blob.read_bytes()
        old |= hash_bin_bytes(raw) if rel.endswith(".hashes") else hash_txt_bytes(raw)
    return old


def parse_version(assets: Path) -> datetime:
    raw = (assets / "lists.version").read_text(encoding="utf-8").strip()
    return datetime.strptime(raw, "%Y%m%d%H%M").replace(tzinfo=timezone.utc)


def load_history(path: Path | None) -> list[dict]:
    if not path or not path.exists():
        return []
    try:
        data = json.loads(path.read_text(encoding="utf-8"))
        if isinstance(data.get("history"), list):
            return [
                {"at": h["at"], "blocked": h["blocked"], "new": int(h.get("new", 0))}
                for h in data["history"]
                if isinstance(h.get("at"), str) and isinstance(h.get("blocked"), int)
            ]
        if isinstance(data.get("updatedAt"), str) and isinstance(data.get("blocked"), int):
            return [{"at": data["updatedAt"], "blocked": data["blocked"], "new": 0}]
    except (OSError, ValueError):
        pass
    return []


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("assets", type=Path)
    parser.add_argument("out", type=Path)
    parser.add_argument("previous_stats", nargs="?", type=Path)
    parser.add_argument("--prev-dir", type=Path, help="Previous dist/lists/v1 dir for offline diffing")
    parser.add_argument("--live-base", default=LIVE_BASE, help="Live lists URL to diff against (empty to disable)")
    args = parser.parse_args()

    new_hashes, by_sha = gambling_hashes(args.assets)
    blocked = len(new_hashes)
    now = parse_version(args.assets)
    updated_at = now.strftime("%Y-%m-%dT%H:%M:%SZ")

    old_hashes = None
    if args.prev_dir:
        old_hashes = load_dir_hashes(args.prev_dir)
    if old_hashes is None and args.live_base:
        old_hashes = load_live_hashes(args.live_base, by_sha)
    added_now = len(new_hashes - old_hashes) if old_hashes is not None else 0

    raw_history = load_history(args.previous_stats or args.out)
    existing_same = next((h for h in raw_history if h["at"] == updated_at), None)
    if existing_same and added_now == 0:
        added_now = existing_same.get("new", 0)
    history = [h for h in raw_history if h["at"] != updated_at]
    history.append({"at": updated_at, "blocked": blocked, "new": added_now})
    history.sort(key=lambda h: h["at"])
    history = history[-30:]

    cutoff = now - timedelta(days=7)
    added_7d = sum(
        h.get("new", 0)
        for h in history
        if datetime.fromisoformat(h["at"].replace("Z", "+00:00")) > cutoff
    )

    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_text(
        json.dumps({"blocked": blocked, "added": added_7d, "updatedAt": updated_at, "history": history}, indent=2) + "\n",
        encoding="utf-8",
    )
    print(f"Wrote {args.out}: {blocked:,} gambling addresses (+{added_now:,} this build, +{added_7d:,} in 7d, {updated_at})")


if __name__ == "__main__":
    main()
