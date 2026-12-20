# Linux preview deployment (SPEC-08)
Run one service instance per service principal/repository allowlist. Do not share
a token among distinct trust scopes. No multi-tenant identity provider yet.
Set secrets in a restricted environment file (0600), not Git:
TCG_CONNECTION_STRING, TCG_MCP_REPOSITORIES (comma-separated repo UUIDs),
TCG_HTTP_TOKEN (generate using openssl rand -hex 32), TCG_HTTP_PORT (default 5080).
Publish with dotnet publish src/CodeGraph.Server -c Release. Run under a
dedicated unprivileged user with read-only access to approved worktrees.
Run migrations as a separate privileged database user; the server needs read-only
table access. PostgreSQL must not be publicly exposed. Bind only loopback.
Use a trusted local reverse proxy with TLS, authentication header forwarding,
request limits, log redaction, and no caching. Do not expose port 5080 directly.
Browser-origin requests are denied. MCP clients send Authorization: Bearer TOKEN
to /mcp (stateless Streamable HTTP); REST GET /api/repositories and
/api/repositories/{uuid}/status or /symbols?query=Name use the same ACL.
Use separate instances/tokens for distinct scopes. Audit authenticated requests
at the reverse proxy without recording tokens, bodies or code excerpts.
Backup via pg_dump --format=custom --file=codegraph.dump DATABASE (use secure
PGPASSFILE). Restore into a new isolated database with pg_restore --exit-on-error
--dbname=RESTORE_DATABASE codegraph.dump, inspect snapshot counts and compare
source hashes before switching. Back up authorized worktrees separately.
Test restoration and HTTP client/ACL behavior before production. No live remote
deployment or backup restoration has been performed.

The CI includes a PostgreSQL backup/restore exercise against its disposable
database: pg_dump custom-format, pg_restore into a new database, and deterministic
row counts and table digests including previous snapshots and semantic bucket
metadata. It must pass before claiming restore acceptance. Production copies
and credentials are never involved in CI.
