# Codex client acceptance (SPEC-03)

On an authorized workstation where Codex and CodeGraph are already configured,
use a reviewed repository with a published snapshot. In one fresh Codex turn
request `find_symbols` for a known fixture symbol with its allowed repository
ID, and `index_status` for a distinct, unauthorized repository ID. Expect a
nonempty symbol result with a snapshot ID and an explicit unauthorized response.
Capture the official CLI events with `codex exec --json --ephemeral --sandbox
read-only`, without exposing database credentials in the prompt or trace.
Use the normal configured authentication and MCP registration.

Validate the **actual** trace (do not handwrite events):

```sh
python3 scripts/verify_acceptance.py mcp private-codex-trace.jsonl \
    --allowed-repo ALLOWED_UUID --denied-repo DENIED_UUID
```

This checks structured tool events, not the model's prose, and fails on missing
calls, unsuccessful turns or wrong IDs. Verify provenance and actual symbol
identity independently. Do not publish private traces; retain only reviewed
nonsecret acceptance evidence. It does not replace the existing MCP protocol,
PostgreSQL and source-freshness integration tests.
