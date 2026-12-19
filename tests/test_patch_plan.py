"""Execute the standalone readiness-state fixture in the normal Python regression."""
from pathlib import Path
import subprocess
import sys
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))
from tools.runtime_test import fixture_runtime


class PatchPlanFixture(unittest.TestCase):
    def test_readiness_state_machine(self):
        runtime = fixture_runtime(self, 'sdk', root=ROOT)
        result = runtime.run(ROOT / 'tests/patch_plan/PatchPlan.csproj', timeout=120)
        output = result.stdout + result.stderr
        self.assertEqual(result.returncode, 0, output)
        self.assertIn('PATCH_PLAN_PASS checks=3', result.stdout)

    def test_module_dependency_plan(self):
        runtime = fixture_runtime(self, 'sdk', root=ROOT)
        result = runtime.run(ROOT / 'tests/patch_module_plan/PatchModulePlan.csproj', timeout=120)
        output = result.stdout + result.stderr
        self.assertEqual(result.returncode, 0, output)
        self.assertIn('PATCH_MODULE_PLAN_PASS checks=3', result.stdout)


if __name__ == '__main__':
    unittest.main()
