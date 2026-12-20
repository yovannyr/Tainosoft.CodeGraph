CREATE TABLE IF NOT EXISTS repository (
 id uuid PRIMARY KEY, root text NOT NULL UNIQUE
);
CREATE TABLE IF NOT EXISTS snapshot (
 id uuid PRIMARY KEY, repo_id uuid NOT NULL REFERENCES repository(id), fingerprint text NOT NULL,
 analyzer text NOT NULL, artifact_sha256 text NOT NULL, published_at timestamptz NOT NULL DEFAULT now(),
 UNIQUE(repo_id,id)
);
CREATE TABLE IF NOT EXISTS current_snapshot (
 repo_id uuid PRIMARY KEY REFERENCES repository(id), snapshot_id uuid NOT NULL,
 FOREIGN KEY(repo_id,snapshot_id) REFERENCES snapshot(repo_id,id)
);
CREATE TABLE IF NOT EXISTS document (
 snapshot_id uuid NOT NULL REFERENCES snapshot(id) ON DELETE CASCADE,
 path text NOT NULL, language text NOT NULL, sha256 text NOT NULL, byte_length bigint NOT NULL, encoding text NOT NULL,
 PRIMARY KEY(snapshot_id,path)
);
CREATE TABLE IF NOT EXISTS symbol (
 snapshot_id uuid NOT NULL REFERENCES snapshot(id) ON DELETE CASCADE,
 key text NOT NULL, name text NOT NULL, kind text NOT NULL, signature text NOT NULL,
 PRIMARY KEY(snapshot_id,key)
);
CREATE TABLE IF NOT EXISTS occurrence (
 snapshot_id uuid NOT NULL, symbol_key text NOT NULL, path text NOT NULL,
 sl int NOT NULL, sc int NOT NULL, el int NOT NULL, ec int NOT NULL, roles int NOT NULL,
 FOREIGN KEY(snapshot_id,symbol_key) REFERENCES symbol(snapshot_id,key) ON DELETE CASCADE,
 FOREIGN KEY(snapshot_id,path) REFERENCES document(snapshot_id,path) ON DELETE CASCADE,
 PRIMARY KEY(snapshot_id,symbol_key,path,sl,sc,el,ec,roles)
);
CREATE TABLE IF NOT EXISTS relationship (
 snapshot_id uuid NOT NULL, source_key text NOT NULL, target_key text NOT NULL, kind text NOT NULL,
 FOREIGN KEY(snapshot_id,source_key) REFERENCES symbol(snapshot_id,key) ON DELETE CASCADE,
 FOREIGN KEY(snapshot_id,target_key) REFERENCES symbol(snapshot_id,key) ON DELETE CASCADE,
 PRIMARY KEY(snapshot_id,source_key,target_key,kind)
);
CREATE INDEX IF NOT EXISTS ix_symbol_name ON symbol(snapshot_id, name);
CREATE INDEX IF NOT EXISTS ix_occurrence_document ON occurrence(snapshot_id,path);
CREATE INDEX IF NOT EXISTS ix_rel_reverse ON relationship(snapshot_id,target_key,kind);

ALTER TABLE snapshot ADD COLUMN IF NOT EXISTS worktree_manifest jsonb;

-- v2: semantic bucket reuse for incremental immutable publication.
-- Legacy snapshots have no bucket manifest and safely fall back to full COPY.
ALTER TABLE document ADD COLUMN IF NOT EXISTS bucket integer NOT NULL DEFAULT -1;
ALTER TABLE symbol ADD COLUMN IF NOT EXISTS bucket integer NOT NULL DEFAULT -1;
ALTER TABLE occurrence ADD COLUMN IF NOT EXISTS bucket integer NOT NULL DEFAULT -1;
ALTER TABLE relationship ADD COLUMN IF NOT EXISTS bucket integer NOT NULL DEFAULT -1;
ALTER TABLE snapshot ADD COLUMN IF NOT EXISTS reused_facts bigint NOT NULL DEFAULT 0;
ALTER TABLE snapshot ADD COLUMN IF NOT EXISTS written_facts bigint NOT NULL DEFAULT 0;
CREATE TABLE IF NOT EXISTS snapshot_bucket (
 snapshot_id uuid NOT NULL REFERENCES snapshot(id) ON DELETE CASCADE,
 fact_table text NOT NULL CHECK (fact_table IN ('document','symbol','occurrence','relationship')),
 bucket integer NOT NULL CHECK(bucket BETWEEN 0 AND 255),
 hash text NOT NULL, row_count integer NOT NULL CHECK(row_count>0),
 PRIMARY KEY(snapshot_id,fact_table,bucket)
);
CREATE INDEX IF NOT EXISTS ix_document_bucket ON document(snapshot_id,bucket);
CREATE INDEX IF NOT EXISTS ix_symbol_bucket ON symbol(snapshot_id,bucket);
CREATE INDEX IF NOT EXISTS ix_occurrence_bucket ON occurrence(snapshot_id,bucket);
CREATE INDEX IF NOT EXISTS ix_relationship_bucket ON relationship(snapshot_id,bucket);
