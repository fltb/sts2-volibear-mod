#!/usr/bin/env python3
"""Inspect a channel before building or running its compatibility gate.

This command is intentionally read-only. It validates the single compatibility profile,
manifest metadata, installed game release and BaseLib reference before expensive tests run.
"""
from __future__ import annotations

import argparse
import json
import subprocess
import sys
from pathlib import Path

import compat_config

ROOT = Path(__file__).resolve().parents[1]
DATA_NAMES = ("data_sts2_linuxbsd_x86_64", "data_sts2_windows_x86_64")


def data_dir(game: Path) -> Path:
    for name in DATA_NAMES:
        candidate = game / name
        if (candidate / "sts2.dll").is_file():
            return candidate
    raise ValueError(f"no managed game data directory under {game}")


def inspect(channel: str, game_dir: Path | None) -> dict:
    profile_name, profile, manifest = compat_config.assert_consistent(channel)
    result: dict = {
        "channel": channel,
        "profile": profile_name,
        "mod_version": manifest["version"],
        "min_game_version": profile["min_game_version"],
        "base_lib_version": profile["base_lib_version"],
        "game": None,
        "checks": {"metadata": True},
    }
    if game_dir is None:
        result["checks"]["game"] = "NOT_RUN"
        return result
    game = game_dir.expanduser().resolve()
    release_path = game / "release_info.json"
    if not release_path.is_file():
        raise ValueError(f"missing release_info.json: {release_path}")
    release = json.loads(release_path.read_text(encoding="utf-8-sig"))
    data = data_dir(game)
    version = str(release.get("version", "")).removeprefix("v")
    commit = release.get("commit")
    result["game"] = {"version": version, "commit": commit, "data": str(data)}
    if channel == "stable":
        accepted = version == profile["min_game_version"]
    else:
        accepted = version == profile["min_game_version"] or version.startswith(profile["min_game_version"].rsplit(".", 1)[0] + ".")
    result["checks"]["game"] = accepted
    if not accepted:
        raise ValueError(f"{channel} target is {version}, expected {profile['min_game_version']}")
    base = game / "mods" / "BaseLib" / "BaseLib.dll"
    result["checks"]["baselib"] = base.is_file()
    result["baselib"] = str(base)
    if not base.is_file():
        raise ValueError(f"missing BaseLib.dll: {base}")
    return result


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="command", required=True)
    for name in ("inspect", "verify"):
        command = sub.add_parser(name)
        command.add_argument("--channel", choices=("stable", "pbe"), required=True)
        command.add_argument("--game-dir", type=Path)
        command.add_argument("--scope", choices=("affected", "release"), default="affected")
        command.add_argument("--json", type=Path)
    args = parser.parse_args(argv)
    try:
        report = inspect(args.channel, args.game_dir)
        if args.command == "verify":
            report["scope"] = args.scope
            report["tests"] = "NOT_RUN"
            if args.scope == "affected":
                test_args = [sys.executable, "-m", "unittest", "tests.test_compat_tool", "tests.test_dependencies", "tests.test_compat_report", "tests.test_release_package", "-q"]
                completed = subprocess.run(test_args, cwd=ROOT, text=True, capture_output=True)
                report["tests"] = {"exit": completed.returncode, "stdout": completed.stdout[-2000:], "stderr": completed.stderr[-2000:]}
                if completed.returncode:
                    raise RuntimeError("affected compatibility tests failed")
            else:
                report["tests"] = "requires native release gate"
        print(json.dumps(report, ensure_ascii=False, indent=2))
        if args.json:
            args.json.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        return 0
    except (OSError, KeyError, ValueError, RuntimeError, subprocess.CalledProcessError) as error:
        print(f"compatibility check failed: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
