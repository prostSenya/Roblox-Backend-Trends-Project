-- TASK 118/B: isolated storage experiment, not an EF migration.
-- No live tables are written. The migrated public table is used only as a schema template.
DO $$
BEGIN
    IF current_database() !~ '^trends_test_[a-f0-9]{32}$' THEN
        RAISE EXCEPTION 'Storage lab requires a disposable PostgresFixture database';
    END IF;
END $$;

CREATE SCHEMA compact_history_lab;
CREATE TABLE compact_history_lab.raw (LIKE public.game_observations INCLUDING ALL);
CREATE TABLE compact_history_lab.fallback (LIKE public.game_observations INCLUDING ALL);

-- Keep exact per-metric lineage. Binary hashes represent the original uppercase hex strings.
CREATE TYPE compact_history_lab.metric_slot AS (
    id uuid,
    value bigint,
    semantic_key bytea,
    payload_hash bytea,
    provenance text,
    persisted_at_utc timestamptz,
    expires_at_utc timestamptz
);

CREATE FUNCTION compact_history_lab.valid_slot(slot compact_history_lab.metric_slot)
RETURNS boolean LANGUAGE sql STABLE AS $$
    SELECT CASE WHEN slot IS NULL THEN true ELSE
        slot IS NOT NULL AND (slot).value >= 0
        AND octet_length((slot).semantic_key) = 32
        AND octet_length((slot).payload_hash) = 32
        AND (slot).expires_at_utc > (slot).persisted_at_utc
        AND (slot).expires_at_utc <= (slot).persisted_at_utc + interval '1080 hours'
    END
$$;

CREATE TABLE compact_history_lab.samples (
    universe_id bigint NOT NULL CHECK (universe_id > 0),
    observed_at_utc timestamptz NOT NULL,
    ccu compact_history_lab.metric_slot,
    visits compact_history_lab.metric_slot,
    favorites compact_history_lab.metric_slot,
    PRIMARY KEY (universe_id, observed_at_utc),
    CHECK (ccu IS NOT NULL OR visits IS NOT NULL OR favorites IS NOT NULL),
    CHECK (compact_history_lab.valid_slot(ccu)),
    CHECK (compact_history_lab.valid_slot(visits)),
    CHECK (compact_history_lab.valid_slot(favorites))
);

-- Candidate index design: per-slot uniqueness. Cross-slot / fallback global identity
-- is verified by round-trip, not yet enforced for a live writer.
CREATE UNIQUE INDEX samples_ccu_id ON compact_history_lab.samples (((ccu).id)) WHERE (ccu).id IS NOT NULL;
CREATE UNIQUE INDEX samples_ccu_semantic_key ON compact_history_lab.samples (((ccu).semantic_key)) WHERE (ccu).id IS NOT NULL;
CREATE UNIQUE INDEX samples_visits_id ON compact_history_lab.samples (((visits).id)) WHERE (visits).id IS NOT NULL;
CREATE UNIQUE INDEX samples_visits_semantic_key ON compact_history_lab.samples (((visits).semantic_key)) WHERE (visits).id IS NOT NULL;
CREATE UNIQUE INDEX samples_favorites_id ON compact_history_lab.samples (((favorites).id)) WHERE (favorites).id IS NOT NULL;
CREATE UNIQUE INDEX samples_favorites_semantic_key ON compact_history_lab.samples (((favorites).semantic_key)) WHERE (favorites).id IS NOT NULL;
CREATE INDEX samples_next_expiry ON compact_history_lab.samples
    ((LEAST((ccu).expires_at_utc, (visits).expires_at_utc, (favorites).expires_at_utc)));

-- Only the known official instantaneous global profile is compacted.
-- Unknown source/version/units, regional data, nonintegral values, conflicts and
-- any other unsupported shape remain in the full legacy layout.
CREATE VIEW compact_history_lab.eligible AS
SELECT * FROM compact_history_lab.raw
WHERE source_id = 'roblox' AND entity_kind = 'game'
  AND universe_id > 0 AND external_entity_id = universe_id::text
  AND adapter_version = 'roblox-games-v1.0' AND data_quality = 'observed'
  AND region IS NULL AND language IS NULL
  AND isfinite(observed_at_utc) AND isfinite(persisted_at_utc) AND isfinite(expires_at_utc)
  AND window_start_utc = observed_at_utc AND window_end_utc = observed_at_utc
  AND collected_at_utc = observed_at_utc
  AND ((metric_key = 'ccu' AND unit_scale = 'concurrent_players' AND value <= 2147483647)
      OR (metric_key IN ('visits','favorites') AND unit_scale = 'count'))
  AND value >= 0 AND value <= 9223372036854775807::numeric AND value = trunc(value)
  AND semantic_key ~ '^[0-9A-F]{64}$' AND payload_hash ~ '^[0-9A-F]{64}$';

-- One-time load into a NEW lab; the caller must keep the source stable.
-- Ambiguous groups (two eligible rows of the same metric/time) are never merged.
CREATE FUNCTION compact_history_lab.pack() RETURNS void LANGUAGE plpgsql AS $$
BEGIN
    IF EXISTS (SELECT 1 FROM compact_history_lab.samples)
       OR EXISTS (SELECT 1 FROM compact_history_lab.fallback) THEN
        RAISE EXCEPTION 'Storage lab destination is not empty';
    END IF;
    INSERT INTO compact_history_lab.samples (universe_id, observed_at_utc, ccu, visits, favorites)
    SELECT universe_id, observed_at_utc,
        (array_agg(ROW(id, value::bigint, decode(semantic_key,'hex'), decode(payload_hash,'hex'),
            provenance, persisted_at_utc, expires_at_utc)::compact_history_lab.metric_slot)
            FILTER (WHERE metric_key = 'ccu'))[1],
        (array_agg(ROW(id, value::bigint, decode(semantic_key,'hex'), decode(payload_hash,'hex'),
            provenance, persisted_at_utc, expires_at_utc)::compact_history_lab.metric_slot)
            FILTER (WHERE metric_key = 'visits'))[1],
        (array_agg(ROW(id, value::bigint, decode(semantic_key,'hex'), decode(payload_hash,'hex'),
            provenance, persisted_at_utc, expires_at_utc)::compact_history_lab.metric_slot)
            FILTER (WHERE metric_key = 'favorites'))[1]
    FROM compact_history_lab.eligible
    GROUP BY universe_id, observed_at_utc
    HAVING count(*) FILTER (WHERE metric_key = 'ccu') <= 1
       AND count(*) FILTER (WHERE metric_key = 'visits') <= 1
       AND count(*) FILTER (WHERE metric_key = 'favorites') <= 1;

    INSERT INTO compact_history_lab.fallback
    SELECT r.* FROM compact_history_lab.raw r
    WHERE NOT EXISTS (
        SELECT 1 FROM compact_history_lab.samples s
        WHERE s.universe_id = r.universe_id AND s.observed_at_utc = r.observed_at_utc
          AND (CASE r.metric_key WHEN 'ccu' THEN (s.ccu).id
                   WHEN 'visits' THEN (s.visits).id WHEN 'favorites' THEN (s.favorites).id END) = r.id
    );
END $$;

-- Full raw shape, including independent observation IDs, persisted/expiry timestamps,
-- original provenance and hashes. Numerical equality, not physical byte identity.
CREATE VIEW compact_history_lab.reconstructed AS
SELECT id, universe_id, persisted_at_utc, expires_at_utc, semantic_key, payload_hash,
       source_id, external_entity_id, entity_kind, metric_key, value, unit_scale,
       window_start_utc, window_end_utc, observed_at_utc, collected_at_utc,
       region, language, data_quality, provenance, adapter_version
FROM compact_history_lab.fallback
UNION ALL
SELECT (m.slot).id, s.universe_id, (m.slot).persisted_at_utc, (m.slot).expires_at_utc,
       upper(encode((m.slot).semantic_key, 'hex')), upper(encode((m.slot).payload_hash, 'hex')),
       'roblox', s.universe_id::text, 'game', m.metric_key, (m.slot).value::numeric, m.unit_scale,
       s.observed_at_utc, s.observed_at_utc, s.observed_at_utc, s.observed_at_utc,
       NULL::text, NULL::text, 'observed', (m.slot).provenance, 'roblox-games-v1.0'
FROM compact_history_lab.samples s
CROSS JOIN LATERAL (VALUES ('ccu','concurrent_players',s.ccu),
                           ('visits','count',s.visits),
                           ('favorites','count',s.favorites)) m(metric_key,unit_scale,slot)
WHERE (m.slot).id IS NOT NULL;

-- Compare actual fields, including full multiplicity. No fingerprint-only validation.
CREATE VIEW compact_history_lab.round_trip_mismatches AS
(SELECT * FROM compact_history_lab.raw EXCEPT ALL SELECT * FROM compact_history_lab.reconstructed)
UNION ALL
(SELECT * FROM compact_history_lab.reconstructed EXCEPT ALL SELECT * FROM compact_history_lab.raw);
