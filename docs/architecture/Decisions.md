# Architecture decisions
- ADR-001: PostgreSQL for graph facts, relational keys and atomic publish; no graph database dependency.
- ADR-002: SCIP protobuf (vendored Apache-2.0 schema; see Protocol/LICENSE). Import separately generated indexes. No invocation of build scripts by TCG. Later Roslyn enrichment will distinguish calls from references.
- ADR-003: one registered physical root is the v0.1 worktree identity, immutable snapshots with atomically updated current pointer. Git/config fingerprint and fine-grained refresh are deferred.
- ADR-004: local CLI only, explicit user-controlled import, no source text persisted, loopback Postgres, no links/path traversal, bounded artifact size. Remote ACL and HTTP not part of this milestone.
