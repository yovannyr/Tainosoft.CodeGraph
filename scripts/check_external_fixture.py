"""Verify an operator-supplied scip-dotnet fixture in an isolated test database."""
import argparse
import json
import os
from pathlib import Path
import subprocess
import tempfile


def check(condition, message):
    if not condition:
        raise ValueError(message)


def run(args):
    env = dict(os.environ, TCG_CONNECTION_STRING=os.environ["TCG_TEST_CONNECTION_STRING"])

    def cli(*command, reject=False):
        result = subprocess.run(["dotnet", args.cli, *command], env=env,
                                capture_output=True, encoding="utf-8")
        if reject:
            check(result.returncode == 1 and "InvalidDataException" in result.stderr,
                  "Corrupted artifact was not rejected by the importer")
            return
        if result.returncode:
            raise RuntimeError(result.stderr)
        return json.loads(result.stdout)

    expected = Path(__file__).resolve().parents[1] / "fixtures/dotnet/expected-scip.json"
    groups = json.loads(expected.read_text(encoding="utf-8"))
    evidence = cli("verify-artifact", "--path", args.root, "--scip", args.artifact,
                   "--expect", expected, "--require-commit", args.commit,
                   "--require-analyzer", args.analyzer, "--require-artifact-sha256", args.sha256)
    check(evidence["passed"], "Fixture verification failed")
    cli("migrate")
    cli("migrate")
    repo = cli("repo", "add", "--path", args.root)["Id"]
    scope = ("--repo", repo)
    cli("index", *scope, "--scip", args.artifact)
    status = cli("status", *scope)
    check(status["ArtifactSha256"] == args.sha256.lower(), "Published artifact differs")
    keys = {hit["Key"] for hit in cli("symbols", *scope, "--query", "Add")}
    for group, proof in zip(groups, evidence["groups"], strict=True):
        key = proof["SymbolKey"]
        check(key in keys, "Missing stored symbol")
        hits = cli("references", *scope, "--symbol", key)
        for occurrence in group["occurrences"]:
            check(any(hit["Path"] == occurrence["path"]
                      and bool(hit["Roles"] & 1) == occurrence["definition"]
                      and {k.lower(): v for k, v in hit["Range"].items()}
                      == {k.lower(): v for k, v in occurrence["range"].items()}
                      for hit in hits), "Stored occurrence mismatch")
    check(cli("freshness", *scope)["status"] == "matching_manifest", "Stale snapshot")
    check(cli("sync", *scope, "--scip", args.artifact)["status"] == "unchanged", "Unexpected refresh")
    with tempfile.TemporaryDirectory() as directory:
        damaged = Path(directory) / "broken.scip"
        damaged.write_bytes(b"\x80")
        cli("sync", *scope, "--scip", damaged, reject=True)
    check(cli("status", *scope) == status, "Snapshot changed after failure")
    print(json.dumps(dict(repository=repo, status=status, evidence=evidence), indent=2))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for option in ("cli", "root", "artifact", "commit", "analyzer", "sha256"):
        parser.add_argument("--" + option, required=True)
    run(parser.parse_args())
