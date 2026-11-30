CREATE TABLE workspace_projection.impact_projection_ready (
    generation uuid NOT NULL,
    snapshot_id text NOT NULL,
    format smallint NOT NULL CHECK (format = 2),
    projection_digest text NOT NULL CHECK (projection_digest ~ '^[0-9a-f]{64}$'),
    PRIMARY KEY (generation, snapshot_id, format),
    FOREIGN KEY (generation, snapshot_id) REFERENCES workspace_projection.snapshots ON DELETE CASCADE
);

CREATE TABLE workspace_projection.impact_projection_rows (
    generation uuid NOT NULL,
    snapshot_id text NOT NULL,
    format smallint NOT NULL,
    ordinal bigint NOT NULL CHECK (ordinal >= 0),
    kind text COLLATE "C" NOT NULL,
    source_id text COLLATE "C" NOT NULL,
    item_key text COLLATE "C" NOT NULL,
    key_order bytea NOT NULL,
    from_key text COLLATE "C",
    to_key text COLLATE "C",
    from_order bytea,
    to_order bytea,
    body text NOT NULL,
    PRIMARY KEY (generation, snapshot_id, format, ordinal),
    FOREIGN KEY (generation, snapshot_id, format)
        REFERENCES workspace_projection.impact_projection_ready ON DELETE CASCADE DEFERRABLE INITIALLY DEFERRED
);

CREATE INDEX impact_rows_by_kind ON workspace_projection.impact_projection_rows
    (generation, snapshot_id, format, kind, ordinal);
CREATE INDEX impact_rows_by_key ON workspace_projection.impact_projection_rows
    (generation, snapshot_id, format, kind, md5(source_id), md5(item_key), ordinal);
CREATE INDEX impact_rows_by_from ON workspace_projection.impact_projection_rows
    (generation, snapshot_id, format, kind, md5(source_id), md5(from_key),
     substring(to_order for 192), substring(key_order for 192), ordinal)
    WHERE from_key IS NOT NULL;
CREATE INDEX impact_rows_by_to ON workspace_projection.impact_projection_rows
    (generation, snapshot_id, format, kind, md5(source_id), md5(to_key),
     substring(from_order for 192), substring(key_order for 192), ordinal)
    WHERE to_key IS NOT NULL;

CREATE TABLE workspace_projection.impact_projection_blocks (
    generation uuid NOT NULL,
    snapshot_id text NOT NULL,
    format smallint NOT NULL,
    object_sha256 text COLLATE "C" NOT NULL CHECK (object_sha256 ~ '^[0-9a-f]{64}$'),
    ordinal integer NOT NULL CHECK (ordinal >= 0),
    content bytea NOT NULL CHECK (octet_length(content) BETWEEN 1 AND 262144),
    PRIMARY KEY (generation, snapshot_id, format, object_sha256, ordinal),
    FOREIGN KEY (generation, snapshot_id, format)
        REFERENCES workspace_projection.impact_projection_ready ON DELETE CASCADE DEFERRABLE INITIALLY DEFERRED
);

CREATE INDEX impact_rows_by_cited_evidence ON workspace_projection.impact_projection_rows
    (generation, snapshot_id, format, md5(source_id), md5(item_key),
     substring(from_order for 192), substring(key_order for 192), ordinal)
    WHERE kind = 'citation';

GRANT SELECT ON workspace_projection.impact_projection_ready, workspace_projection.impact_projection_rows,
    workspace_projection.impact_projection_blocks TO workspace_api, workspace_publisher;
GRANT INSERT ON workspace_projection.impact_projection_ready, workspace_projection.impact_projection_rows,
    workspace_projection.impact_projection_blocks TO workspace_publisher;
