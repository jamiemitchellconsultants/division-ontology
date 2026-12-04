-- #305 graph arrangements (ADR 0049). The projections are rebuilt from the journal, per generation.
CREATE TABLE workspace_projection.arrangements (
    generation uuid NOT NULL,
    arrangement_id uuid NOT NULL,
    version integer NOT NULL CHECK (version > 0),
    name text NOT NULL CHECK (char_length(name) BETWEEN 1 AND 100),
    scope text NOT NULL CHECK (scope IN ('personal', 'shared')),
    owner_issuer text NOT NULL,
    owner_subject text NOT NULL,
    focus_key text NOT NULL,
    direction text NOT NULL CHECK (direction IN ('both', 'incoming', 'outgoing')),
    centre_x double precision NOT NULL,
    centre_y double precision NOT NULL,
    zoom double precision NOT NULL CHECK (zoom > 0),
    positions jsonb NOT NULL CHECK (jsonb_typeof(positions) = 'array'),
    snapshot_id text NOT NULL CHECK (snapshot_id ~ '^[0-9a-f]{64}$'),
    fingerprint text NOT NULL CHECK (fingerprint ~ '^[0-9a-f]{64}$'),
    created_by_issuer text NOT NULL,
    created_by_subject text NOT NULL,
    saved_by_issuer text NOT NULL,
    saved_by_subject text NOT NULL,
    saved_at timestamptz NOT NULL,
    changed_at timestamptz NOT NULL,
    deleted boolean NOT NULL DEFAULT false,
    PRIMARY KEY (generation, arrangement_id)
);
CREATE UNIQUE INDEX arrangements_personal_name
    ON workspace_projection.arrangements (generation, owner_issuer, owner_subject, lower(name))
    WHERE scope = 'personal' AND NOT deleted;
CREATE UNIQUE INDEX arrangements_shared_name
    ON workspace_projection.arrangements (generation, lower(name))
    WHERE scope = 'shared' AND NOT deleted;

CREATE TABLE workspace_projection.arrangement_defaults (
    generation uuid NOT NULL,
    focus_key text NOT NULL,
    arrangement_id uuid NOT NULL,
    PRIMARY KEY (generation, focus_key)
);

GRANT SELECT, INSERT, UPDATE ON workspace_projection.arrangements TO workspace_api, workspace_publisher;
-- A default row is removed when its default is cleared or its arrangement deleted; arrangements are only marked deleted.
GRANT SELECT, INSERT, UPDATE, DELETE ON workspace_projection.arrangement_defaults TO workspace_api, workspace_publisher;

-- Reader view marks (B29) are not journalled, so they live outside the rebuildable projections.
CREATE SCHEMA workspace_state;
GRANT USAGE ON SCHEMA workspace_state TO workspace_api;

CREATE TABLE workspace_state.arrangement_views (
    reader_issuer text NOT NULL,
    reader_subject text NOT NULL,
    arrangement_id uuid NOT NULL,
    seen_at timestamptz NOT NULL,
    PRIMARY KEY (reader_issuer, reader_subject, arrangement_id)
);

GRANT SELECT, INSERT, UPDATE, DELETE ON workspace_state.arrangement_views TO workspace_api;
