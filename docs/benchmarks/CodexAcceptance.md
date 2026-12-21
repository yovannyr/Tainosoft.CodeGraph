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

## Windows run on 2026-12-21

Codex CLI 0.175.0, authenticated normally, used the Release stdio host
on Windows with a dedicated PostgreSQL SELECT role. MCP Inspector 2.20.0
listed 11 read-only tools and called find_symbols. Allow 90 seconds for
cold startup on slow volumes. The ephemeral read-only Codex trace had
SHA-256 796845cb3d58105f8df30ce13855ed967ece3c56d0c98d3c19400a50cbb56905.
Both overload definitions and both consumer references matched the fixture.
The interface returned Calculator via IMPLEMENTS. Context was bounded at
500 UTF-16 units. The denied status returned no snapshot or result.
Five analysis tools returned partial with explicit limitations. This raw
SCIP fixture has no proven CALLS, impact or related-test results for the
integer overload. Roslyn enrichment is tested separately.

To reproduce, publish with dotnet publish src/CodeGraph.Mcp -c Release
-o publish/mcp. Create a launcher outside the repository. It must load
TCG_CONNECTION_STRING from the user secret store and set
TCG_MCP_REPOSITORIES to a comma-separated allowlist of registered UUIDs.
Use an absolute trusted dotnet executable and absolute path to the published
CodeGraph.Mcp.dll. On Windows the tested PowerShell launcher decrypts a
user-scoped DPAPI secret in process. Register it with the following command.

~~~powershell
codex mcp add tainosoft-codegraph -- pwsh -NoProfile -File C:\absolute\path\run.ps1
~~~

On Linux and macOS use an executable owner-only shell script ending with
exec /absolute/path/to/dotnet /absolute/path/to/CodeGraph.Mcp.dll after
loading the same two variables. Register with codex mcp add
tainosoft-codegraph -- /absolute/path/to/launcher. These Unix client
instructions are untested. Keep diagnostics on stderr. Inspect existing
registrations first with codex mcp list.

For the full check ask Codex to list repositories, check both IDs, search
Add, fetch both definitions and references, request integer Add context
with maxChars 500, query implementations of ICalculator, and call
get_callers, get_callees, analyze_impact and find_related_tests for integer
Add. Use the exact generator keys returned by the fixture check. Pass
--fixture-snapshot UUID to the mcp verifier above. It checks all eleven
tools in one turn against the supplied snapshot, fixture positions and
expected scip-dotnet keys. A partial response must include warnings.
The check does not imply completeness of the semantic graph.
