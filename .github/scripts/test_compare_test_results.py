import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


SCRIPT = Path(__file__).with_name("compare_test_results.py")


class RegressionComparisonTests(unittest.TestCase):
    def compare(self, baseline, current):
        with tempfile.TemporaryDirectory() as directory:
            paths = [Path(directory) / "baseline.json", Path(directory) / "current.json"]
            for path, tests in zip(paths, (baseline, current)):
                path.write_text(json.dumps({"reportFormat": "CTRF", "results": {"tests": tests}}), encoding="utf-8")
            return subprocess.run([sys.executable, str(SCRIPT), *map(str, paths)], capture_output=True, text=True)

    def test_passing_cases_and_additions_are_accepted(self):
        passed = {"name": "case", "status": "passed"}
        result = self.compare([passed], [passed, {"name": "new", "status": "passed"}])
        self.assertEqual(0, result.returncode, result.stderr)

    def test_missing_failed_and_skipped_cases_are_regressions(self):
        for current in ([], [{"name": "other", "status": "passed"}],
                        [{"name": "case", "status": "failed"}],
                        [{"name": "case", "status": "skipped"}]):
            with self.subTest(current=current):
                result = self.compare([{"name": "case", "status": "passed"}], current)
                self.assertNotEqual(0, result.returncode)

    def test_duplicate_cases_must_all_remain_passing(self):
        case = {"name": "case", "status": "passed"}
        result = self.compare([case, case], [case])
        self.assertEqual(1, result.returncode)
        self.assertIn("missing passing instances: 1", result.stdout)

    def test_baseline_without_passing_tests_fails_closed(self):
        result = self.compare([{"name": "case", "status": "failed"}],
                              [{"name": "case", "status": "passed"}])
        self.assertEqual(2, result.returncode)

    def test_malformed_report_fails_closed(self):
        result = self.compare([{"name": "case", "status": "passed"}], [{"name": "case"}])
        self.assertEqual(2, result.returncode)


if __name__ == "__main__":
    unittest.main()
