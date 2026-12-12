import unittest
from unittest.mock import patch

from select_baseline import is_ancestor, select_baseline, successful_runs


HEAD = "a" * 40
BASE = "b" * 40
OTHER = "c" * 40


def run(sha, event="push", conclusion="success"):
    return {"head_sha": sha, "event": event, "conclusion": conclusion}


class BaselineSelectionTests(unittest.TestCase):
    def test_pull_request_uses_base_without_searching_runs(self):
        self.assertEqual(BASE, select_baseline("pull_request", HEAD, BASE, None, None))

    def test_selects_first_successful_distinct_ancestor(self):
        runs = [run(HEAD), run(OTHER), run(BASE, conclusion="failure"), run(BASE)]
        self.assertEqual(BASE, select_baseline("push", HEAD, "", runs, lambda sha, head: sha == BASE))

    def test_no_successful_ancestor_fails(self):
        with self.assertRaisesRegex(ValueError, "No successful"):
            select_baseline("workflow_dispatch", HEAD, "", [run(OTHER)], lambda sha, head: False)

    def test_invalid_pull_request_base_fails(self):
        with self.assertRaisesRegex(ValueError, "Invalid pull request"):
            select_baseline("pull_request", HEAD, "", (), None)

    @patch("select_baseline.subprocess.run")
    def test_unavailable_commit_is_not_an_ancestor(self, git):
        git.return_value.returncode = 1
        self.assertFalse(is_ancestor(BASE, HEAD))

    @patch("select_baseline.subprocess.run")
    def test_git_errors_are_not_treated_as_unrelated_commits(self, git):
        git.return_value.returncode = 128
        git.return_value.stderr = "git failure"
        with self.assertRaisesRegex(RuntimeError, "git failure"):
            is_ancestor(BASE, HEAD)

    @patch("select_baseline.urlopen")
    def test_paginated_runs_are_considered(self, open_url):
        import io
        import json
        open_url.side_effect = [io.BytesIO(json.dumps({"workflow_runs": [run(OTHER)] * 100}).encode()),
                                io.BytesIO(json.dumps({"workflow_runs": [run(BASE)]}).encode())]
        results = successful_runs("https://api.github.com", "owner/repo", "ci.yml", "token")
        self.assertEqual(BASE, select_baseline("push", HEAD, "", results, lambda sha, head: sha == BASE))
        self.assertEqual(2, open_url.call_count)


if __name__ == "__main__":
    unittest.main()
