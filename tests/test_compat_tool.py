import json
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

import sys
ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "tools"))
import compat
import compat_config


class CompatibilityToolTests(unittest.TestCase):
    def test_channels_are_consistent_and_share_release_version(self):
        for channel in ("stable", "pbe"):
            profile, selected, manifest = compat_config.assert_consistent(channel)
            self.assertIn(profile, ("api111", "api114", "api115"))
            self.assertEqual(compat_config.load()["mod_version"], "0.1.7")
            self.assertEqual(manifest["version"], "0.1.7")

    def test_inspect_without_game_is_explicitly_incomplete(self):
        report = compat.inspect("pbe", None)
        self.assertEqual(report["checks"]["metadata"], True)
        self.assertEqual(report["checks"]["game"], "NOT_RUN")
        self.assertEqual(report["profile"], "api115")

    def test_inspect_validates_game_release_and_baselib(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            (root / "data_sts2_linuxbsd_x86_64").mkdir()
            (root / "data_sts2_linuxbsd_x86_64/sts2.dll").write_bytes(b"fixture")
            (root / "release_info.json").write_text(json.dumps({"version": "v0.115.0", "commit": "5b7e59a8"}))
            (root / "mods/BaseLib").mkdir(parents=True)
            (root / "mods/BaseLib/BaseLib.dll").write_bytes(b"fixture")
            (root / "mods/BaseLib/BaseLibCompatibilityHelper.dll").write_bytes(b"fixture")
            (root / "mods/BaseLib/BaseLib.json").write_text(json.dumps({"id":"BaseLib","version":"v3.4.8"}))
            (root / "mods/BaseLib/BaseLibCompatibilityHelper.json").write_text(json.dumps({"id":"BaseLibCompatibilityHelper","version":"v3.4.8"}))
            report = compat.inspect("pbe", root)
            self.assertTrue(report["checks"]["game"])
            self.assertTrue(report["checks"]["baselib"])

    def test_unknown_release_is_rejected_before_tests(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            (root / "data_sts2_linuxbsd_x86_64").mkdir()
            (root / "data_sts2_linuxbsd_x86_64/sts2.dll").write_bytes(b"fixture")
            (root / "release_info.json").write_text(json.dumps({"version": "v0.115.0", "commit": "fixture"}))
            (root / "mods/BaseLib").mkdir(parents=True)
            (root / "mods/BaseLib/BaseLib.dll").write_bytes(b"fixture")
            with self.assertRaises(ValueError):
                compat.inspect("pbe", root)


if __name__ == "__main__":
    unittest.main()
