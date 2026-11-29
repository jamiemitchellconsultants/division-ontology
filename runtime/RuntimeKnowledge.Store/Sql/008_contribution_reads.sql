CREATE INDEX contribution_annotations_by_owner
    ON workspace_projection.contributions (generation, target_key, contribution_id)
    WHERE kind = 'annotation' AND NOT removed;

CREATE TABLE workspace_projection.contribution_wire_records (
    generation uuid NOT NULL,
    contribution_id uuid NOT NULL,
    revision integer NOT NULL CHECK (revision > 0),
    wire_bytes bigint NOT NULL CHECK (wire_bytes > 0),
    sha256 text NOT NULL CHECK (sha256 ~ '^[0-9a-f]{64}$'),
    part_count integer NOT NULL CHECK (part_count > 0),
    PRIMARY KEY (generation, contribution_id),
    UNIQUE (generation, contribution_id, revision),
    FOREIGN KEY (generation, contribution_id) REFERENCES workspace_projection.contributions ON DELETE CASCADE
);

CREATE TABLE workspace_projection.contribution_wire_parts (
    generation uuid NOT NULL,
    contribution_id uuid NOT NULL,
    revision integer NOT NULL,
    ordinal integer NOT NULL CHECK (ordinal >= 0),
    bytes bytea NOT NULL CHECK (octet_length(bytes) BETWEEN 1 AND 262144),
    PRIMARY KEY (generation, contribution_id, revision, ordinal),
    FOREIGN KEY (generation, contribution_id, revision)
        REFERENCES workspace_projection.contribution_wire_records (generation, contribution_id, revision) ON DELETE CASCADE
);

CREATE TABLE workspace_projection.contribution_codifications (
    generation uuid NOT NULL,
    published_key jsonb NOT NULL,
    contribution_id uuid NOT NULL,
    PRIMARY KEY (generation, published_key, contribution_id),
    FOREIGN KEY (generation, contribution_id)
        REFERENCES workspace_projection.contribution_wire_records ON DELETE CASCADE
);
CREATE INDEX contribution_codifications_by_record
    ON workspace_projection.contribution_codifications (generation, contribution_id);

CREATE FUNCTION workspace_projection.refresh_contribution_read(record workspace_projection.contributions)
RETURNS void LANGUAGE plpgsql SET search_path = pg_catalog AS $body$
DECLARE
    wire bytea;
    part_bytes constant integer := 262144;
    total integer;
    parts integer;
BEGIN
    DELETE FROM workspace_projection.contribution_wire_records w
        WHERE w.generation = record.generation AND w.contribution_id = record.contribution_id;
    IF record.removed THEN
        RETURN;
    END IF;

    wire := convert_to(record.body::text, 'UTF8');
    total := octet_length(wire);
    parts := (total - 1) / part_bytes + 1;
    INSERT INTO workspace_projection.contribution_wire_records
        (generation, contribution_id, revision, wire_bytes, sha256, part_count)
    VALUES (record.generation, record.contribution_id, record.revision, total, encode(sha256(wire), 'hex'), parts);

    INSERT INTO workspace_projection.contribution_wire_parts (generation, contribution_id, revision, ordinal, bytes)
    SELECT record.generation, record.contribution_id, record.revision, ordinal,
           substring(wire FROM ordinal * part_bytes + 1 FOR part_bytes)
      FROM generate_series(0, parts - 1) AS ordinal;

    IF record.kind = 'relationship' THEN
        INSERT INTO workspace_projection.contribution_codifications (generation, published_key, contribution_id)
        SELECT record.generation, association->'publishedRelationship', record.contribution_id
          FROM jsonb_array_elements(record.body->'associations') AS association
        ON CONFLICT DO NOTHING;
    END IF;
END
$body$;

CREATE FUNCTION workspace_projection.project_contribution_reads()
RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog AS $body$
BEGIN
    PERFORM workspace_projection.refresh_contribution_read(NEW);
    RETURN NEW;
END
$body$;

CREATE TRIGGER project_contribution_reads
    AFTER INSERT OR UPDATE ON workspace_projection.contributions
    FOR EACH ROW EXECUTE FUNCTION workspace_projection.project_contribution_reads();

CREATE FUNCTION workspace_projection.backfill_contribution_reads(requested_generation uuid)
RETURNS void LANGUAGE plpgsql SET search_path = pg_catalog AS $body$
DECLARE
    current_row workspace_projection.contributions;
BEGIN
    FOR current_row IN
        SELECT * FROM workspace_projection.contributions c
        WHERE requested_generation IS NULL OR c.generation = requested_generation
        ORDER BY c.generation, c.contribution_id
        FOR UPDATE
    LOOP
        PERFORM workspace_projection.refresh_contribution_read(current_row);
    END LOOP;
END
$body$;

CREATE FUNCTION workspace_projection.contribution_reads_ready(requested_generation uuid)
RETURNS boolean LANGUAGE sql STABLE SET search_path = pg_catalog AS $body$
    SELECT NOT EXISTS (
        SELECT FROM workspace_projection.contributions c
        LEFT JOIN workspace_projection.contribution_wire_records w USING (generation, contribution_id)
        WHERE c.generation = requested_generation
          AND CASE WHEN c.removed THEN w.contribution_id IS NOT NULL ELSE
              w.revision IS DISTINCT FROM c.revision
              OR w.sha256 IS DISTINCT FROM encode(sha256(convert_to(c.body::text, 'UTF8')), 'hex')
              OR NOT EXISTS (
                  SELECT FROM workspace_projection.contribution_wire_parts p
                  WHERE p.generation = w.generation AND p.contribution_id = w.contribution_id AND p.revision = w.revision
                  HAVING count(*) = w.part_count AND min(p.ordinal) = 0 AND max(p.ordinal) = w.part_count - 1
                     AND sum(octet_length(p.bytes)) = w.wire_bytes
                     AND bool_and(p.ordinal = w.part_count - 1 OR octet_length(p.bytes) = 262144)
                     AND encode(sha256(string_agg(p.bytes, ''::bytea ORDER BY p.ordinal)), 'hex') = w.sha256
              )
              OR (SELECT ARRAY(
                  SELECT DISTINCT association->'publishedRelationship'
                  FROM jsonb_array_elements(c.body->'associations') AS association
                  ORDER BY 1
              )) <> (SELECT ARRAY(
                  SELECT k.published_key FROM workspace_projection.contribution_codifications k
                  WHERE k.generation = c.generation AND k.contribution_id = c.contribution_id
                  ORDER BY 1
              ))
          END
    )
$body$;

REVOKE EXECUTE ON FUNCTION workspace_projection.refresh_contribution_read(workspace_projection.contributions),
    workspace_projection.project_contribution_reads(), workspace_projection.backfill_contribution_reads(uuid),
    workspace_projection.contribution_reads_ready(uuid) FROM PUBLIC;

GRANT SELECT ON workspace_projection.contribution_wire_records, workspace_projection.contribution_wire_parts,
    workspace_projection.contribution_codifications TO workspace_api, workspace_publisher;
GRANT EXECUTE ON FUNCTION workspace_projection.contribution_reads_ready(uuid) TO workspace_publisher;

SELECT workspace_projection.backfill_contribution_reads(NULL);
DO $body$
BEGIN
    IF EXISTS (
        SELECT FROM (
            SELECT generation FROM workspace_projection.state
            UNION SELECT generation FROM workspace_projection.rebuilds
            UNION SELECT generation FROM workspace_projection.contributions
        ) generations WHERE NOT workspace_projection.contribution_reads_ready(generation)
    ) THEN
        RAISE EXCEPTION 'Contribution read projections failed backfill verification';
    END IF;
END
$body$;
