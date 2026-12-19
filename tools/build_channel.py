"""Write the small release pin consumed by SupportedGameBuild."""
from __future__ import annotations

import json
from pathlib import Path


def write(path: Path, channel: str, version: str, commit: str) -> Path:
    path.parent.mkdir(parents=True, exist_ok=True)
    payload = {
        "channel": channel,
        "game_version": version if str(version).startswith("v") else "v" + str(version),
        "game_commit": commit,
    }
    path.write_text(json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return path
