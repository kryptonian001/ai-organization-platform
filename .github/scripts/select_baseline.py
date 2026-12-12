#!/usr/bin/env python3
"""Select a successful, ancestral push baseline from this CI workflow."""

import json
import os
import re
import subprocess
import sys
from urllib.parse import quote, urlencode
from urllib.request import Request, urlopen


SHA = re.compile(r"[0-9a-f]{40}")


def select_baseline(event, head, pull_request_base, runs, is_ancestor):
    if event == "pull_request":
        if not SHA.fullmatch(pull_request_base):
            raise ValueError("Invalid pull request base SHA")
        return pull_request_base
    if not SHA.fullmatch(head):
        raise ValueError("Invalid current commit SHA")
    for run in runs:
        candidate = run["head_sha"]
        if (run["event"] == "push" and run["conclusion"] == "success"
                and SHA.fullmatch(candidate) and candidate != head
                and is_ancestor(candidate, head)):
            return candidate
    raise ValueError("No successful previous CI push run is an ancestor of the current commit")


def successful_runs(api_url, repository, workflow, token):
    owner, name = repository.split("/", 1)
    url = (f"{api_url}/repos/{quote(owner, safe='')}/{quote(name, safe='')}"
           f"/actions/workflows/{quote(workflow, safe='')}/runs")
    page = 1
    while True:
        query = urlencode({"event": "push", "status": "success", "per_page": 100, "page": page})
        request = Request(f"{url}?{query}", headers={
            "Authorization": f"Bearer {token}",
            "Accept": "application/vnd.github+json",
            "X-GitHub-Api-Version": "2022-11-28",
        })
        with urlopen(request, timeout=30) as response:
            runs = json.load(response)["workflow_runs"]
        yield from runs
        if len(runs) < 100:
            return
        page += 1


def is_ancestor(candidate, head):
    available = subprocess.run(["git", "rev-parse", "--verify", "--quiet", f"{candidate}^{{commit}}"],
                               stdout=subprocess.DEVNULL, stderr=subprocess.PIPE, text=True)
    if available.returncode == 1:
        return False
    if available.returncode != 0:
        raise RuntimeError(f"Unable to inspect {candidate}: {available.stderr.strip()}")
    result = subprocess.run(["git", "merge-base", "--is-ancestor", candidate, head],
                            stdout=subprocess.DEVNULL, stderr=subprocess.PIPE, text=True)
    if result.returncode == 0:
        return True
    if result.returncode == 1:
        return False
    raise RuntimeError(f"Unable to check ancestry for {candidate}: {result.stderr.strip()}")


def main():
    try:
        event = os.environ["EVENT_NAME"]
        head = os.environ["HEAD_SHA"]
        runs = () if event == "pull_request" else successful_runs(
            os.environ["GITHUB_API_URL"], os.environ["GITHUB_REPOSITORY"],
            "ci.yml", os.environ["GH_TOKEN"])
        print(select_baseline(event, head, os.environ.get("PR_BASE", ""), runs, is_ancestor))
        return 0
    except (OSError, ValueError, KeyError, RuntimeError) as error:
        print(f"Cannot select CI baseline: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
