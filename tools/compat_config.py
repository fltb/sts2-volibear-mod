"""Single source of truth for channel/profile metadata used by build and checks."""
from __future__ import annotations

import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
PROFILES = ROOT / "compat/profiles.json"
MANIFESTS = {
    "stable": ROOT / "src/Volibear/Volibear.stable.json",
    "pbe": ROOT / "src/Volibear/Volibear.pbe.json",
}
ROOT_MANIFEST = ROOT / "src/Volibear/Volibear.json"


def load() -> dict:
    return json.loads(PROFILES.read_text(encoding="utf-8"))


def profile_for(channel: str) -> tuple[str, dict]:
    data = load()
    try:
        name = data["channels"][channel]
        return name, data["profiles"][name]
    except KeyError as error:
        raise ValueError(f"unknown compatibility channel/profile: {channel}") from error


def manifest(channel: str) -> dict:
    try:
        path = MANIFESTS[channel]
    except KeyError as error:
        raise ValueError(f"unknown channel: {channel}") from error
    return json.loads(path.read_text(encoding="utf-8-sig"))


def validate_release(channel: str, version: str, commit: str) -> None:
    _, profile = profile_for(channel)
    normalized = str(version).removeprefix("v")
    expected = profile["min_game_version"]
    accepted_version = normalized == expected if channel == "stable" else normalized == expected or normalized.startswith(expected.rsplit(".", 1)[0] + ".")
    if not accepted_version or commit != profile["game_commit"]:
        raise ValueError(
            f"{channel} game mismatch: version={normalized} commit={commit}; "
            f"expected version={expected} commit={profile['game_commit']}"
        )


def assert_consistent(channel: str) -> tuple[str, dict, dict]:
    profile_name, profile = profile_for(channel)
    selected = manifest(channel)
    root = json.loads(ROOT_MANIFEST.read_text(encoding="utf-8-sig"))
    versions = {root.get("version"), selected.get("version"), load().get("mod_version")}
    if len(versions) != 1:
        raise ValueError(f"mod version mismatch: {sorted(versions)}")
    if selected.get("min_game_version") != profile.get("min_game_version"):
        raise ValueError(
            f"{channel} minimum game mismatch: manifest={selected.get('min_game_version')} "
            f"profile={profile.get('min_game_version')}"
        )
    if not profile.get("compile_constants") or "STS2_BETA" not in profile["compile_constants"]:
        raise ValueError(f"{channel} profile has no valid compile constants")
    if selected.get("dependencies", [{}])[0].get("min_version") != profile.get("base_lib_version"):
        raise ValueError(
            f"{channel} BaseLib mismatch: manifest={selected.get('dependencies', [{}])[0].get('min_version')} "
            f"profile={profile.get('base_lib_version')}"
        )
    return profile_name, profile, selected
