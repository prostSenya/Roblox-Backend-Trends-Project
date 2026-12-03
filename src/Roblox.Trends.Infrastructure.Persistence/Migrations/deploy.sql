CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE TABLE analysis_snapshots (
        snapshot_id uuid NOT NULL,
        algorithm_version text NOT NULL,
        created_at_utc timestamp with time zone NOT NULL,
        period_start_utc timestamp with time zone NOT NULL,
        period_end_utc timestamp with time zone NOT NULL,
        games_json jsonb NOT NULL,
        inputs_json jsonb NOT NULL,
        persisted_at_utc timestamp with time zone NOT NULL,
        expires_at_utc timestamp with time zone NOT NULL,
        CONSTRAINT "PK_analysis_snapshots" PRIMARY KEY (snapshot_id),
        CONSTRAINT ck_analysis_snapshots_retention CHECK (expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours')
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE TABLE classifications (
        id uuid NOT NULL,
        target_kind text NOT NULL,
        target_id text NOT NULL,
        label_type text NOT NULL,
        label_value text NOT NULL,
        confidence text NOT NULL,
        source text NOT NULL,
        persisted_at_utc timestamp with time zone NOT NULL,
        expires_at_utc timestamp with time zone NOT NULL,
        CONSTRAINT "PK_classifications" PRIMARY KEY (id),
        CONSTRAINT ck_classifications_retention CHECK (expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours')
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE TABLE external_entities (
        id uuid NOT NULL,
        source_id text NOT NULL,
        external_entity_id text NOT NULL,
        entity_kind text NOT NULL,
        title text NOT NULL,
        url text,
        persisted_at_utc timestamp with time zone NOT NULL,
        expires_at_utc timestamp with time zone NOT NULL,
        CONSTRAINT "PK_external_entities" PRIMARY KEY (id),
        CONSTRAINT ck_external_entities_retention CHECK (expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours')
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE TABLE external_observations (
        id uuid NOT NULL,
        entity_id uuid NOT NULL,
        persisted_at_utc timestamp with time zone NOT NULL,
        expires_at_utc timestamp with time zone NOT NULL,
        semantic_key character varying(64) NOT NULL,
        payload_hash character varying(64) NOT NULL,
        source_id text NOT NULL,
        external_entity_id text NOT NULL,
        entity_kind text NOT NULL,
        metric_key text NOT NULL,
        value numeric NOT NULL,
        unit_scale text NOT NULL,
        window_start_utc timestamp with time zone NOT NULL,
        window_end_utc timestamp with time zone NOT NULL,
        observed_at_utc timestamp with time zone NOT NULL,
        collected_at_utc timestamp with time zone NOT NULL,
        region text,
        language text,
        data_quality text NOT NULL,
        provenance text NOT NULL,
        adapter_version text NOT NULL,
        CONSTRAINT "PK_external_observations" PRIMARY KEY (id),
        CONSTRAINT ck_external_observations_retention CHECK (expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'),
        CONSTRAINT ck_external_observations_window CHECK (window_start_utc <= window_end_utc)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE TABLE game_observations (
        id uuid NOT NULL,
        universe_id bigint NOT NULL,
        persisted_at_utc timestamp with time zone NOT NULL,
        expires_at_utc timestamp with time zone NOT NULL,
        semantic_key character varying(64) NOT NULL,
        payload_hash character varying(64) NOT NULL,
        source_id text NOT NULL,
        external_entity_id text NOT NULL,
        entity_kind text NOT NULL,
        metric_key text NOT NULL,
        value numeric NOT NULL,
        unit_scale text NOT NULL,
        window_start_utc timestamp with time zone NOT NULL,
        window_end_utc timestamp with time zone NOT NULL,
        observed_at_utc timestamp with time zone NOT NULL,
        collected_at_utc timestamp with time zone NOT NULL,
        region text,
        language text,
        data_quality text NOT NULL,
        provenance text NOT NULL,
        adapter_version text NOT NULL,
        CONSTRAINT "PK_game_observations" PRIMARY KEY (id),
        CONSTRAINT ck_game_observations_retention CHECK (expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'),
        CONSTRAINT ck_game_observations_window CHECK (window_start_utc <= window_end_utc)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE TABLE games (
        universe_id bigint GENERATED BY DEFAULT AS IDENTITY,
        root_place_id bigint,
        name text NOT NULL,
        developer_name text NOT NULL,
        created_at_utc timestamp with time zone,
        first_seen_at_utc timestamp with time zone NOT NULL,
        persisted_at_utc timestamp with time zone NOT NULL,
        expires_at_utc timestamp with time zone NOT NULL,
        CONSTRAINT "PK_games" PRIMARY KEY (universe_id),
        CONSTRAINT ck_games_retention CHECK (expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours')
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE TABLE jobs (
        job_id uuid NOT NULL,
        job_type text NOT NULL,
        source_id text,
        status text NOT NULL,
        payload_json jsonb NOT NULL,
        priority integer NOT NULL,
        attempt_count integer NOT NULL,
        max_attempts integer NOT NULL,
        available_at_utc timestamp with time zone NOT NULL,
        started_at_utc timestamp with time zone,
        finished_at_utc timestamp with time zone,
        lease_owner text,
        lease_token uuid,
        lease_until_utc timestamp with time zone,
        checkpoint_json jsonb,
        result_id uuid,
        error_code text,
        error_message text,
        persisted_at_utc timestamp with time zone NOT NULL,
        expires_at_utc timestamp with time zone NOT NULL,
        CONSTRAINT "PK_jobs" PRIMARY KEY (job_id),
        CONSTRAINT ck_jobs_attempts CHECK (max_attempts BETWEEN 1 AND 100 AND attempt_count BETWEEN 0 AND max_attempts),
        CONSTRAINT ck_jobs_retention CHECK (expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'),
        CONSTRAINT ck_jobs_status CHECK (status IN ('queued', 'running', 'completed', 'failed'))
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE TABLE notes (
        id uuid NOT NULL,
        target_kind text NOT NULL,
        target_id text NOT NULL,
        author text NOT NULL,
        text text NOT NULL,
        created_at_utc timestamp with time zone NOT NULL,
        persisted_at_utc timestamp with time zone NOT NULL,
        expires_at_utc timestamp with time zone NOT NULL,
        CONSTRAINT "PK_notes" PRIMARY KEY (id),
        CONSTRAINT ck_notes_retention CHECK (expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours')
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE TABLE snapshot_rows (
        id uuid NOT NULL,
        snapshot_id uuid NOT NULL,
        entity_kind text NOT NULL,
        entity_id text NOT NULL,
        popularity_score numeric,
        growth_score numeric,
        opportunity_score numeric,
        phase text NOT NULL,
        confidence text NOT NULL,
        persisted_at_utc timestamp with time zone NOT NULL,
        expires_at_utc timestamp with time zone NOT NULL,
        CONSTRAINT "PK_snapshot_rows" PRIMARY KEY (id),
        CONSTRAINT ck_snapshot_rows_retention CHECK (expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'),
        CONSTRAINT "FK_snapshot_rows_analysis_snapshots_snapshot_id" FOREIGN KEY (snapshot_id) REFERENCES analysis_snapshots (snapshot_id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE TABLE export_jobs (
        job_id uuid NOT NULL,
        report_id uuid NOT NULL,
        provider text NOT NULL,
        file_url text,
        status text NOT NULL,
        error_code text,
        persisted_at_utc timestamp with time zone NOT NULL,
        expires_at_utc timestamp with time zone NOT NULL,
        CONSTRAINT "PK_export_jobs" PRIMARY KEY (job_id),
        CONSTRAINT ck_export_jobs_retention CHECK (expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'),
        CONSTRAINT "FK_export_jobs_jobs_job_id" FOREIGN KEY (job_id) REFERENCES jobs (job_id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE INDEX "IX_analysis_snapshots_expires_at_utc" ON analysis_snapshots (expires_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE INDEX "IX_classifications_expires_at_utc" ON classifications (expires_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE INDEX "IX_classifications_target_kind_target_id_label_type_id" ON classifications (target_kind, target_id, label_type, id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE INDEX "IX_export_jobs_expires_at_utc" ON export_jobs (expires_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE INDEX "IX_external_entities_expires_at_utc" ON external_entities (expires_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE UNIQUE INDEX "IX_external_entities_source_id_entity_kind_external_entity_id" ON external_entities (source_id, entity_kind, external_entity_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE INDEX "IX_external_observations_entity_id_metric_key_observed_at_utc_~" ON external_observations (entity_id, metric_key, observed_at_utc, id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE INDEX "IX_external_observations_expires_at_utc" ON external_observations (expires_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE UNIQUE INDEX "IX_external_observations_semantic_key" ON external_observations (semantic_key);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE INDEX "IX_game_observations_expires_at_utc" ON game_observations (expires_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE UNIQUE INDEX "IX_game_observations_semantic_key" ON game_observations (semantic_key);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE INDEX "IX_game_observations_universe_id_metric_key_observed_at_utc_id" ON game_observations (universe_id, metric_key, observed_at_utc, id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE INDEX "IX_games_expires_at_utc" ON games (expires_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE INDEX "IX_games_name_universe_id" ON games (name, universe_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE INDEX "IX_jobs_expires_at_utc" ON jobs (expires_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE INDEX "IX_jobs_job_type_source_id_status_available_at_utc_priority_jo~" ON jobs (job_type, source_id, status, available_at_utc, priority, job_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE INDEX "IX_jobs_status_lease_until_utc" ON jobs (status, lease_until_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE INDEX "IX_notes_expires_at_utc" ON notes (expires_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE INDEX "IX_notes_target_kind_target_id_created_at_utc_id" ON notes (target_kind, target_id, created_at_utc, id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE INDEX "IX_snapshot_rows_expires_at_utc" ON snapshot_rows (expires_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE INDEX "IX_snapshot_rows_snapshot_id" ON snapshot_rows (snapshot_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    CREATE FUNCTION enforce_owned_retention() RETURNS trigger LANGUAGE plpgsql AS $owned$
    DECLARE parent_expiry timestamptz;
    BEGIN
        IF TG_TABLE_NAME = 'snapshot_rows' THEN
            SELECT expires_at_utc INTO parent_expiry FROM analysis_snapshots WHERE snapshot_id = NEW.snapshot_id;
        ELSE
            SELECT expires_at_utc INTO parent_expiry FROM jobs WHERE job_id = NEW.job_id;
        END IF;
        IF parent_expiry IS NOT NULL AND NEW.expires_at_utc > parent_expiry THEN
            RAISE EXCEPTION 'Owned row cannot outlive its parent' USING ERRCODE = '23514';
        END IF;
        RETURN NEW;
    END;
    $owned$;
    CREATE TRIGGER snapshot_rows_retention BEFORE INSERT OR UPDATE ON snapshot_rows
        FOR EACH ROW EXECUTE FUNCTION enforce_owned_retention();
    CREATE TRIGGER export_jobs_retention BEFORE INSERT OR UPDATE ON export_jobs
        FOR EACH ROW EXECUTE FUNCTION enforce_owned_retention();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017114000_InitialPersistence') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261017114000_InitialPersistence', '10.0.10');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017201137_ContentClassificationReview') THEN
    ALTER TABLE classifications ADD evidence_json jsonb;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017201137_ContentClassificationReview') THEN
    ALTER TABLE classifications ADD review_note text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017201137_ContentClassificationReview') THEN
    ALTER TABLE classifications ADD reviewed_at_utc timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017201137_ContentClassificationReview') THEN
    ALTER TABLE classifications ADD reviewed_by text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017201137_ContentClassificationReview') THEN
    ALTER TABLE classifications ADD status text NOT NULL DEFAULT 'accepted';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017201137_ContentClassificationReview') THEN
    CREATE INDEX "IX_classifications_status_target_kind_target_id_id" ON classifications (status, target_kind, target_id, id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017201137_ContentClassificationReview') THEN
    ALTER TABLE classifications ADD CONSTRAINT ck_classifications_status CHECK (status IN ('suggested', 'accepted', 'rejected'));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017201137_ContentClassificationReview') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261017201137_ContentClassificationReview', '10.0.10');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017203421_ExternalContentMetadata') THEN
    ALTER TABLE external_entities ADD channel_id character varying(128);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017203421_ExternalContentMetadata') THEN
    ALTER TABLE external_entities ADD metadata_observed_at_utc timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017203421_ExternalContentMetadata') THEN
    ALTER TABLE external_entities ADD metadata_provenance character varying(2048);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017203421_ExternalContentMetadata') THEN
    ALTER TABLE external_entities ADD published_at_utc timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017203421_ExternalContentMetadata') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261017203421_ExternalContentMetadata', '10.0.10');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017212958_GoogleTrendsManualImports') THEN
    CREATE TABLE search_imports (
        id uuid NOT NULL,
        payload_hash character varying(64) NOT NULL,
        context_hash character varying(64) NOT NULL,
        raw_csv_sha256 character varying(64) NOT NULL,
        raw_csv text NOT NULL,
        content_json jsonb NOT NULL,
        series_count integer NOT NULL,
        point_count integer NOT NULL,
        persisted_at_utc timestamp with time zone NOT NULL,
        expires_at_utc timestamp with time zone NOT NULL,
        CONSTRAINT "PK_search_imports" PRIMARY KEY (id),
        CONSTRAINT ck_search_imports_bounds CHECK (series_count BETWEEN 1 AND 8 AND point_count BETWEEN 1 AND 360 AND octet_length(raw_csv) <= 65536),
        CONSTRAINT ck_search_imports_hashes CHECK (payload_hash ~ '^[A-Fa-f0-9]{64}$' AND context_hash ~ '^[A-Fa-f0-9]{64}$' AND raw_csv_sha256 ~ '^[A-Fa-f0-9]{64}$'),
        CONSTRAINT ck_search_imports_retention CHECK (expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours')
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017212958_GoogleTrendsManualImports') THEN
    CREATE INDEX "IX_search_imports_expires_at_utc" ON search_imports (expires_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017212958_GoogleTrendsManualImports') THEN
    CREATE INDEX "IX_search_imports_persisted_at_utc_id" ON search_imports (persisted_at_utc, id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017212958_GoogleTrendsManualImports') THEN
    CREATE FUNCTION reject_search_import_update() RETURNS trigger LANGUAGE plpgsql AS $immutable$
    BEGIN
        RAISE EXCEPTION 'Search imports are immutable' USING ERRCODE = '23514';
    END;
    $immutable$;
    CREATE TRIGGER search_imports_immutable BEFORE UPDATE ON search_imports
        FOR EACH ROW EXECUTE FUNCTION reject_search_import_update();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017212958_GoogleTrendsManualImports') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261017212958_GoogleTrendsManualImports', '10.0.10');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017225747_RobloxChartsDiscovery') THEN
    CREATE TABLE roblox_discovery_runs (
        id uuid NOT NULL,
        status character varying(32) NOT NULL,
        started_at_utc timestamp with time zone NOT NULL,
        completed_at_utc timestamp with time zone NOT NULL,
        unique_game_count integer NOT NULL,
        content_json jsonb NOT NULL,
        persisted_at_utc timestamp with time zone NOT NULL,
        expires_at_utc timestamp with time zone NOT NULL,
        CONSTRAINT "PK_roblox_discovery_runs" PRIMARY KEY (id),
        CONSTRAINT ck_roblox_discovery_runs_bounds CHECK (unique_game_count BETWEEN 0 AND 2000 AND octet_length(content_json::text) <= 2097152 AND started_at_utc <= completed_at_utc),
        CONSTRAINT ck_roblox_discovery_runs_retention CHECK (expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'),
        CONSTRAINT ck_roblox_discovery_runs_status CHECK (status IN ('completed', 'partial', 'unavailable'))
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017225747_RobloxChartsDiscovery') THEN
    CREATE INDEX "IX_roblox_discovery_runs_completed_at_utc_id" ON roblox_discovery_runs (completed_at_utc, id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017225747_RobloxChartsDiscovery') THEN
    CREATE INDEX "IX_roblox_discovery_runs_expires_at_utc" ON roblox_discovery_runs (expires_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017225747_RobloxChartsDiscovery') THEN
    CREATE FUNCTION reject_roblox_discovery_run_update() RETURNS trigger LANGUAGE plpgsql AS $immutable$
    BEGIN
        RAISE EXCEPTION 'Roblox discovery runs are immutable' USING ERRCODE = '23514';
    END;
    $immutable$;
    CREATE TRIGGER roblox_discovery_runs_immutable BEFORE UPDATE ON roblox_discovery_runs
        FOR EACH ROW EXECUTE FUNCTION reject_roblox_discovery_run_update();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261017225747_RobloxChartsDiscovery') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261017225747_RobloxChartsDiscovery', '10.0.10');
    END IF;
END $EF$;
COMMIT;


START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261018120000_RobloxChartsDiscoveryPayloadBound') THEN
    ALTER TABLE roblox_discovery_runs DROP CONSTRAINT ck_roblox_discovery_runs_bounds;
    ALTER TABLE roblox_discovery_runs ADD CONSTRAINT ck_roblox_discovery_runs_bounds
        CHECK (unique_game_count BETWEEN 0 AND 2000 AND octet_length(content_json::text) <= 20971520 AND started_at_utc <= completed_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261018120000_RobloxChartsDiscoveryPayloadBound') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261018120000_RobloxChartsDiscoveryPayloadBound', '10.0.10');
    END IF;
END $EF$;
COMMIT;


START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261019140000_DiscoveryRetainedCatalog') THEN
    CREATE TABLE discovery_candidates (
        universe_id bigint PRIMARY KEY CHECK (universe_id > 0),
        persisted_at_utc timestamptz NOT NULL,
        expires_at_utc timestamptz NOT NULL,
        CONSTRAINT ck_discovery_candidates_retention CHECK (
            expires_at_utc > persisted_at_utc AND
            expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours')
    );
    CREATE INDEX ix_discovery_candidates_expiry ON discovery_candidates (expires_at_utc);

    CREATE TABLE discovery_origins (
        origin_key char(64) PRIMARY KEY CHECK (origin_key ~ '^[0-9a-f]{64}$'),
        universe_id bigint NOT NULL CHECK (universe_id > 0),
        source_id varchar(48) NOT NULL,
        run_id uuid NULL,
        work_id uuid NULL,
        query_text varchar(512) NULL,
        generator_version varchar(128) NULL,
        seed_universe_id bigint NULL CHECK (seed_universe_id > 0),
        path_json jsonb NULL,
        depth integer NULL CHECK (depth BETWEEN 0 AND 32),
        position integer NULL CHECK (position BETWEEN 1 AND 100000),
        requested_context_json jsonb NULL,
        applied_context_json jsonb NULL,
        evidence_json jsonb NOT NULL,
        fetched_at_utc timestamptz NOT NULL,
        persisted_at_utc timestamptz NOT NULL,
        expires_at_utc timestamptz NOT NULL,
        CONSTRAINT ck_discovery_origins_retention CHECK (
            expires_at_utc > persisted_at_utc AND
            expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours' AND
            expires_at_utc <= fetched_at_utc + INTERVAL '1080 hours')
    );
    -- Deliberately no FK to candidates, runs or jobs: each fact has its own expiry.
    CREATE INDEX ix_discovery_origins_universe ON discovery_origins (universe_id, fetched_at_utc DESC);
    CREATE INDEX ix_discovery_origins_seen ON discovery_origins (fetched_at_utc, universe_id);
    CREATE INDEX ix_discovery_origins_expiry ON discovery_origins (expires_at_utc);
    CREATE INDEX ix_discovery_origins_run ON discovery_origins (run_id) WHERE run_id IS NOT NULL;

    CREATE TABLE discovery_catalog_imports (
        run_id uuid PRIMARY KEY,
        origin_count integer NOT NULL CHECK (origin_count BETWEEN 0 AND 2000),
        persisted_at_utc timestamptz NOT NULL,
        expires_at_utc timestamptz NOT NULL,
        CONSTRAINT ck_discovery_catalog_imports_retention CHECK (
            expires_at_utc > persisted_at_utc AND
            expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours')
    );
    CREATE INDEX ix_discovery_catalog_imports_expiry ON discovery_catalog_imports (expires_at_utc);

    CREATE FUNCTION reject_discovery_catalog_update() RETURNS trigger LANGUAGE plpgsql AS $immutable$
    BEGIN
        RAISE EXCEPTION 'Retained discovery facts are immutable' USING ERRCODE = '23514';
    END;
    $immutable$;
    CREATE TRIGGER discovery_candidates_immutable BEFORE UPDATE ON discovery_candidates
        FOR EACH ROW EXECUTE FUNCTION reject_discovery_catalog_update();
    CREATE TRIGGER discovery_origins_immutable BEFORE UPDATE ON discovery_origins
        FOR EACH ROW EXECUTE FUNCTION reject_discovery_catalog_update();
    CREATE TRIGGER discovery_catalog_imports_immutable BEFORE UPDATE ON discovery_catalog_imports
        FOR EACH ROW EXECUTE FUNCTION reject_discovery_catalog_update();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261019140000_DiscoveryRetainedCatalog') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261019140000_DiscoveryRetainedCatalog', '10.0.10');
    END IF;
END $EF$;
COMMIT;


START TRANSACTION;
DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261019160000_DiscoveryWorkFrontier') THEN
    CREATE TABLE discovery_work_plans (
    			    plan_key varchar(128) PRIMARY KEY,
    			    source_id varchar(48) NOT NULL,
    			    plan_version varchar(128) NOT NULL,
    			    max_work integer NOT NULL CHECK (max_work BETWEEN 1 AND 10000),
    			    max_paths integer NOT NULL CHECK (max_paths BETWEEN 1 AND 16),
    			    work_count integer NOT NULL DEFAULT 0 CHECK (work_count BETWEEN 0 AND 10000),
    			    persisted_at_utc timestamptz NOT NULL,
    			    expires_at_utc timestamptz NOT NULL,
    			    CONSTRAINT ck_discovery_work_plans_retention CHECK (expires_at_utc > persisted_at_utc
    			        AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours')
    			);
    			CREATE INDEX ix_discovery_work_plans_expiry ON discovery_work_plans(expires_at_utc);
    			CREATE TABLE discovery_work_items (
    			    work_id uuid PRIMARY KEY,
    			    plan_key varchar(128) NOT NULL,
    			    work_key_hash char(64) NOT NULL,
    			    source_id varchar(48) NOT NULL,
    			    route_key varchar(128) NOT NULL,
    			    request_json jsonb NOT NULL,
    			    status varchar(16) NOT NULL DEFAULT 'pending' CHECK (status IN ('pending','completed','partial')),
    			    reason_code varchar(128),
    			    base_results_json jsonb,
    			    result_count integer CHECK (result_count BETWEEN 0 AND 100),
    			    persisted_at_utc timestamptz NOT NULL,
    			    expires_at_utc timestamptz NOT NULL,
    			    CONSTRAINT ck_discovery_work_items_retention CHECK (expires_at_utc > persisted_at_utc
    			        AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'),
    			    UNIQUE(plan_key, work_key_hash)
    			);
    			CREATE INDEX ix_discovery_work_items_plan ON discovery_work_items(plan_key, status);
    			CREATE INDEX ix_discovery_work_items_expiry ON discovery_work_items(expires_at_utc);
    			CREATE TABLE discovery_work_paths (
    			    work_id uuid NOT NULL,
    			    path_key char(64) NOT NULL,
    			    seed_universe_id bigint CHECK (seed_universe_id > 0),
    			    depth integer NOT NULL CHECK (depth BETWEEN 0 AND 32),
    			    path_json jsonb NOT NULL,
    			    persisted_at_utc timestamptz NOT NULL,
    			    expires_at_utc timestamptz NOT NULL,
    			    CONSTRAINT pk_discovery_work_paths PRIMARY KEY(work_id, path_key),
    			    CONSTRAINT ck_discovery_work_paths_retention CHECK (expires_at_utc > persisted_at_utc
    			        AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours')
    			);
    			CREATE INDEX ix_discovery_work_paths_expiry ON discovery_work_paths(expires_at_utc);
    			CREATE TABLE discovery_route_budgets (
    			    route_key varchar(128) NOT NULL,
    			    scope_key varchar(128) NOT NULL,
    			    window_started_at_utc timestamptz NOT NULL,
    			    consumed integer NOT NULL CHECK (consumed >= 0),
    			    next_allowed_at_utc timestamptz NOT NULL,
    			    cooldown_until_utc timestamptz NOT NULL,
    			    persisted_at_utc timestamptz NOT NULL,
    			    expires_at_utc timestamptz NOT NULL,
    			    CONSTRAINT pk_discovery_route_budgets PRIMARY KEY(route_key, scope_key),
    			    CONSTRAINT ck_discovery_route_budgets_retention CHECK (expires_at_utc > persisted_at_utc
    			        AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours')
    			);
    			CREATE INDEX ix_discovery_route_budgets_expiry ON discovery_route_budgets(expires_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261019160000_DiscoveryWorkFrontier') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261019160000_DiscoveryWorkFrontier', '10.0.10');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;
DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261019180000_DiscoveryPathReplay') THEN
        ALTER TABLE discovery_work_items ADD COLUMN base_continuations_json jsonb;
        ALTER TABLE discovery_work_paths ADD COLUMN propagated_at_utc timestamptz;
        UPDATE discovery_work_paths p
        SET propagated_at_utc = statement_timestamp()
        FROM discovery_work_items i
        WHERE i.work_id = p.work_id AND i.status IN ('completed','partial');
        CREATE INDEX ix_discovery_work_paths_pending_replay
            ON discovery_work_paths(work_id, path_key) WHERE propagated_at_utc IS NULL;
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261019180000_DiscoveryPathReplay') THEN
        INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
        VALUES ('20261019180000_DiscoveryPathReplay', '10.0.10');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;
DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261019200000_RobloxChartsMonitoring') THEN
        CREATE TABLE roblox_chart_tracking_snapshots (
            id uuid PRIMARY KEY,
            universe_id bigint NOT NULL CHECK (universe_id > 0),
            last_top_seen_at_utc timestamptz,
            last_up_seen_at_utc timestamptz,
            first_tracked_at_utc timestamptz NOT NULL,
            persisted_at_utc timestamptz NOT NULL,
            expires_at_utc timestamptz NOT NULL,
            CONSTRAINT ck_roblox_chart_tracking_retention CHECK
                (expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'),
            CONSTRAINT ck_roblox_chart_tracking_dates CHECK (first_tracked_at_utc <= persisted_at_utc)
        );
        CREATE INDEX ix_roblox_chart_tracking_universe_latest
            ON roblox_chart_tracking_snapshots(universe_id, persisted_at_utc DESC, id DESC);
        CREATE INDEX ix_roblox_chart_tracking_expiry
            ON roblox_chart_tracking_snapshots(expires_at_utc);
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261019200000_RobloxChartsMonitoring') THEN
        INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
        VALUES ('20261019200000_RobloxChartsMonitoring', '10.0.10');
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261019220000_CandidateMonitoring') THEN
        CREATE TABLE candidate_monitor_snapshots (
            id uuid PRIMARY KEY,
            universe_id bigint NOT NULL CHECK (universe_id > 0),
            mode varchar(16) NOT NULL CHECK (mode IN ('active', 'reserve', 'probe', 'charts')),
            reason varchar(96) NOT NULL,
            qualification_status varchar(32) NOT NULL,
            qualification_policy_version varchar(96) NOT NULL,
            mode_since_utc timestamptz NOT NULL,
            persisted_at_utc timestamptz NOT NULL,
            next_due_at_utc timestamptz NOT NULL,
            expires_at_utc timestamptz NOT NULL,
            CONSTRAINT ck_candidate_monitor_retention CHECK (
                expires_at_utc > persisted_at_utc
                AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'),
            CONSTRAINT ck_candidate_monitor_clock CHECK (
                mode_since_utc <= persisted_at_utc AND next_due_at_utc > persisted_at_utc)
        );
        CREATE INDEX ix_candidate_monitor_latest
            ON candidate_monitor_snapshots(universe_id, persisted_at_utc DESC, id DESC);
        CREATE INDEX ix_candidate_monitor_expiry ON candidate_monitor_snapshots(expires_at_utc);
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261019220000_CandidateMonitoring') THEN
        INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
        VALUES ('20261019220000_CandidateMonitoring', '10.0.10');
    END IF;
END $EF$;
COMMIT;

-- Task 57: durable scheduler controls; additive, version-checked rollout.
START TRANSACTION;
DO $EF$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261019233000_SchedulerControl') THEN
        CREATE TABLE scheduler_control (
            id smallint PRIMARY KEY CHECK (id = 1),
            charts_discovery_enabled boolean NOT NULL,
            charts_measurements_enabled boolean NOT NULL,
            candidate_monitoring_enabled boolean NOT NULL,
            catalog_maintenance_enabled boolean NOT NULL,
            revision bigint NOT NULL CHECK (revision >= 0),
            updated_at_utc timestamptz NOT NULL
        );
        INSERT INTO scheduler_control VALUES (1, TRUE, TRUE, TRUE, TRUE, 0, statement_timestamp());
        INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
        VALUES ('20261019233000_SchedulerControl', '10.0.10');
    END IF;
END $EF$;
COMMIT;

-- Task 20: metadata description with provenance + immutable review audit of stale suggestions.
START TRANSACTION;
DO $EF$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261020210000_GameDescriptionEvidence') THEN
        ALTER TABLE games ADD COLUMN description varchar(4096);
        ALTER TABLE games ADD COLUMN description_observed_at_utc timestamptz;
        ALTER TABLE games ADD COLUMN description_provenance varchar(128);
        ALTER TABLE classifications ADD COLUMN evidence_current boolean NOT NULL DEFAULT TRUE;
        INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
        VALUES ('20261020210000_GameDescriptionEvidence', '10.0.10');
    END IF;
END $EF$;
COMMIT;

-- Task 20 phase 4: observed daily lifecycle captures (not retrospective backfills).
START TRANSACTION;
DO $EF$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261020220000_TrendLifecycleCaptures') THEN
        CREATE TABLE trend_lifecycle_captures (
            id uuid PRIMARY KEY,
            day_utc timestamptz NOT NULL,
            sampled_at_utc timestamptz NOT NULL,
            label_type varchar(16) NOT NULL,
            metric varchar(16) NOT NULL,
            days integer NOT NULL,
            policy_version varchar(128) NOT NULL,
            content_json jsonb NOT NULL,
            persisted_at_utc timestamptz NOT NULL,
            expires_at_utc timestamptz NOT NULL,
            CONSTRAINT ck_trend_lifecycle_captures_retention CHECK (
                expires_at_utc > persisted_at_utc
                AND expires_at_utc <= persisted_at_utc + interval '1080 hours'),
            CONSTRAINT ck_trend_lifecycle_captures_bounds CHECK (
                label_type IN ('mechanic', 'theme') AND metric IN ('visits', 'ccu')
                AND days IN (1, 3, 7)
                AND (date_trunc('day', day_utc AT TIME ZONE 'UTC') AT TIME ZONE 'UTC') = day_utc
                AND sampled_at_utc >= day_utc
                AND sampled_at_utc < day_utc + interval '24 hours'
                AND octet_length(content_json::text) <= 1048576)
        );
        CREATE UNIQUE INDEX ux_trend_lifecycle_capture_day
            ON trend_lifecycle_captures (day_utc, label_type, metric, days);
        CREATE INDEX ix_trend_lifecycle_capture_expiry
            ON trend_lifecycle_captures (expires_at_utc);
        INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
        VALUES ('20261020220000_TrendLifecycleCaptures', '10.0.10');
    END IF;
END $EF$;
COMMIT;

-- TASK 53: committed monitoring event feed (post Task 20 migrations).
START TRANSACTION;
DO $EF$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261020230000_MonitoringEvents') THEN
        -- TASK 53. Event ID is a transactional global counter, not a PostgreSQL sequence.
        -- The singleton row lock is held until COMMIT/ROLLBACK, making visible IDs commit-ordered.
        CREATE TABLE monitoring_event_clock (
            singleton_id smallint PRIMARY KEY CHECK (singleton_id = 1),
            last_id bigint NOT NULL CHECK (last_id >= 0)
        );
        INSERT INTO monitoring_event_clock VALUES (1, 0);
        CREATE TABLE monitoring_events (
            event_id bigint PRIMARY KEY,
            event_key varchar(160) NOT NULL UNIQUE,
            schema_version smallint NOT NULL DEFAULT 1 CHECK (schema_version = 1),
            kind varchar(40) NOT NULL,
            severity varchar(12) NOT NULL CHECK (severity IN ('info','warning','error')),
            reason_code varchar(96) NOT NULL,
            source_id varchar(128),
            universe_id bigint CHECK (universe_id > 0),
            job_id uuid,
            run_id uuid,
            attempt_number integer CHECK (attempt_number BETWEEN 0 AND 100),
            correlation_id varchar(64),
            occurred_at_utc timestamptz NOT NULL,
            recorded_at_utc timestamptz NOT NULL,
            expires_at_utc timestamptz NOT NULL,
            CONSTRAINT ck_monitoring_events_retention CHECK (
                expires_at_utc > recorded_at_utc
                AND expires_at_utc <= recorded_at_utc + INTERVAL '1080 hours')
        );
        CREATE INDEX ix_monitoring_events_expiry ON monitoring_events(expires_at_utc, event_id);
        CREATE INDEX ix_monitoring_events_source ON monitoring_events(source_id, event_id DESC);
        CREATE INDEX ix_monitoring_events_universe ON monitoring_events(universe_id, event_id DESC) WHERE universe_id IS NOT NULL;
        CREATE INDEX ix_monitoring_events_job ON monitoring_events(job_id, event_id DESC) WHERE job_id IS NOT NULL;
        CREATE INDEX ix_monitoring_events_run ON monitoring_events(run_id, event_id DESC) WHERE run_id IS NOT NULL;
        CREATE INDEX ix_monitoring_events_kind ON monitoring_events(kind, event_id DESC);
        
        CREATE FUNCTION append_monitoring_event(
            p_key varchar, p_kind varchar, p_severity varchar, p_reason varchar,
            p_source varchar, p_universe bigint, p_job uuid, p_run uuid,
            p_attempt integer, p_correlation varchar, p_occurred timestamptz
        ) RETURNS void LANGUAGE plpgsql AS $append$
        DECLARE v_id bigint; v_recorded timestamptz;
        BEGIN
            -- Row lock before allocation serializes committed event visibility.
            PERFORM 1 FROM monitoring_event_clock WHERE singleton_id=1 FOR UPDATE;
            IF EXISTS (SELECT 1 FROM monitoring_events WHERE event_key=p_key) THEN RETURN; END IF;
            UPDATE monitoring_event_clock SET last_id=last_id+1 WHERE singleton_id=1 RETURNING last_id INTO v_id;
            v_recorded := clock_timestamp();
            INSERT INTO monitoring_events(event_id,event_key,kind,severity,reason_code,source_id,
                universe_id,job_id,run_id,attempt_number,correlation_id,occurred_at_utc,recorded_at_utc,expires_at_utc)
            VALUES (v_id,p_key,p_kind,p_severity,p_reason,
                CASE WHEN p_source ~ '^[a-zA-Z0-9_.-]{1,128}$' THEN p_source ELSE NULL END,
                p_universe,p_job,p_run,p_attempt,p_correlation,p_occurred,v_recorded,v_recorded + INTERVAL '1080 hours');
        END;
        $append$;
        
        CREATE FUNCTION monitoring_job_events_trigger() RETURNS trigger LANGUAGE plpgsql AS $job$
        DECLARE v_kind varchar; v_reason varchar; v_severity varchar;
        BEGIN
            IF TG_OP = 'INSERT' THEN
                v_kind := CASE WHEN NEW.available_at_utc > NEW.persisted_at_utc THEN 'job_deferred' ELSE 'job_queued' END;
                v_reason := CASE WHEN v_kind='job_deferred' THEN 'first_attempt_deferred' ELSE 'new_job' END;
                v_severity := 'info';
            ELSIF NEW.status='running' AND (OLD.status IS DISTINCT FROM 'running' OR NEW.attempt_count > OLD.attempt_count) THEN
                v_kind := 'job_started'; v_reason := CASE WHEN NEW.attempt_count > 1 THEN 'retry_attempt' ELSE 'attempt_started' END;
                v_severity := 'info';
            ELSIF NEW.status='queued' AND OLD.status='running' THEN
                v_kind := 'job_retry_scheduled';
                v_reason := CASE WHEN NEW.error_code ~ '^[a-zA-Z0-9_.-]{1,96}$' THEN NEW.error_code ELSE 'error_code_redacted' END;
                v_severity := 'warning';
            ELSIF NEW.status='failed' AND OLD.status IS DISTINCT FROM 'failed' THEN
                v_kind := 'job_failed';
                v_reason := CASE WHEN NEW.error_code ~ '^[a-zA-Z0-9_.-]{1,96}$' THEN NEW.error_code ELSE 'error_code_redacted' END;
                v_severity := 'error';
            ELSIF NEW.status='completed' AND OLD.status IS DISTINCT FROM 'completed' THEN
                v_kind := CASE WHEN NEW.attempt_count > 1 THEN 'job_recovered' ELSE 'job_completed' END;
                v_reason := CASE WHEN NEW.attempt_count > 1 THEN 'completed_after_retry' ELSE 'completed' END;
                v_severity := 'info';
            ELSE
                RETURN NEW; -- lease renewals/checkpoints and unchanged upserts are not events.
            END IF;
            PERFORM append_monitoring_event(
                'job:' || NEW.job_id::text || ':' || v_kind || ':' || NEW.attempt_count::text,
                v_kind,v_severity,v_reason,NEW.source_id,NULL,NEW.job_id,
                CASE WHEN NEW.result_id IS NOT NULL AND NEW.job_type LIKE '%discovery%' THEN NEW.result_id ELSE NULL END,
                NEW.attempt_count,NEW.job_id::text,clock_timestamp());
            RETURN NEW;
        END;
        $job$;
        CREATE TRIGGER monitoring_job_events AFTER INSERT OR UPDATE ON jobs
            FOR EACH ROW EXECUTE FUNCTION monitoring_job_events_trigger();
        
        CREATE FUNCTION monitoring_observation_events_trigger() RETURNS trigger LANGUAGE plpgsql AS $obs$
        BEGIN
            PERFORM append_monitoring_event(
                'observation:' || NEW.semantic_key, 'observation_saved','info','metric_committed',
                NEW.source_id,NEW.universe_id,NULL,NULL,NULL,NEW.id::text,NEW.observed_at_utc);
            RETURN NEW;
        END;
        $obs$;
        CREATE TRIGGER monitoring_observation_events AFTER INSERT ON game_observations
            FOR EACH ROW EXECUTE FUNCTION monitoring_observation_events_trigger();
        
        CREATE FUNCTION monitoring_discovery_events_trigger() RETURNS trigger LANGUAGE plpgsql AS $origin$
        BEGIN
            PERFORM append_monitoring_event(
                'origin:' || trim(NEW.origin_key), 'discovery_origin_saved','info','origin_retained',
                NEW.source_id,NEW.universe_id,NULL,NEW.run_id,NULL,
                COALESCE(NEW.work_id::text,NEW.run_id::text),NEW.fetched_at_utc);
            RETURN NEW;
        END;
        $origin$;
        CREATE TRIGGER monitoring_discovery_events AFTER INSERT ON discovery_origins
            FOR EACH ROW EXECUTE FUNCTION monitoring_discovery_events_trigger();
        INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
        VALUES ('20261020230000_MonitoringEvents', '10.0.10');
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261020233000_MonitoringAlertIncidents') THEN
        -- Task 56: opt-in evaluator, evidence-qualified durable incident episodes.
                    CREATE TABLE monitoring_alert_incidents (
                        incident_id uuid PRIMARY KEY,
                        alert_key varchar(180) NOT NULL,
                        rule_code varchar(64) NOT NULL CHECK (rule_code IN
                            ('terminal_job_failure','expired_job_lease')),
                        policy_version varchar(64) NOT NULL,
                        job_id uuid NOT NULL,
                        job_type varchar(128) NOT NULL,
                        source_id varchar(128),
                        severity varchar(12) NOT NULL CHECK (severity IN ('warning','error')),
                        state varchar(12) NOT NULL CHECK (state IN ('open','resolved')),
                        reason_code varchar(96) NOT NULL,
                        evidence_kind varchar(64) NOT NULL CHECK (evidence_kind='retained_job_state'),
                        opened_at_utc timestamptz NOT NULL,
                        last_confirmed_at_utc timestamptz NOT NULL,
                        last_evaluated_at_utc timestamptz NOT NULL,
                        resolved_at_utc timestamptz,
                        resolution_code varchar(96),
                        expires_at_utc timestamptz NOT NULL,
                        CONSTRAINT ck_monitoring_alert_retention CHECK (
                            expires_at_utc > opened_at_utc
                            AND expires_at_utc <= opened_at_utc + INTERVAL '1080 hours'),
                        CONSTRAINT ck_monitoring_alert_resolution CHECK (
                            (state='open' AND resolved_at_utc IS NULL AND resolution_code IS NULL)
                            OR (state='resolved' AND resolved_at_utc IS NOT NULL AND resolution_code IS NOT NULL))
                    );
                    -- A new episode may be opened after a previous one was proved resolved.
                    CREATE UNIQUE INDEX ux_monitoring_alert_open_key
                        ON monitoring_alert_incidents(alert_key) WHERE state='open';
                    CREATE INDEX ix_monitoring_alert_browse
                        ON monitoring_alert_incidents(opened_at_utc DESC, incident_id DESC);
                    CREATE INDEX ix_monitoring_alert_job
                        ON monitoring_alert_incidents(job_id, state);
                    CREATE INDEX ix_monitoring_alert_expiry
                        ON monitoring_alert_incidents(expires_at_utc);
        
                    CREATE TABLE monitoring_alert_transitions (
                        transition_id uuid PRIMARY KEY,
                        incident_id uuid NOT NULL REFERENCES monitoring_alert_incidents(incident_id)
                            ON DELETE CASCADE,
                        kind varchar(12) NOT NULL CHECK (kind IN ('opened','resolved')),
                        reason_code varchar(96) NOT NULL,
                        recorded_at_utc timestamptz NOT NULL,
                        expires_at_utc timestamptz NOT NULL,
                        CONSTRAINT ck_monitoring_alert_transition_retention CHECK (
                            expires_at_utc > recorded_at_utc
                            AND expires_at_utc <= recorded_at_utc + INTERVAL '1080 hours')
                    );
                    CREATE UNIQUE INDEX ux_monitoring_alert_transition
                        ON monitoring_alert_transitions(incident_id, kind);
                    CREATE INDEX ix_monitoring_alert_transition_expiry
                        ON monitoring_alert_transitions(expires_at_utc);
        
                    -- Evaluation rows prove when the optional producer actually ran. An empty
                    -- incident list without an evaluation does not mean the monitoring system is healthy.
                    CREATE TABLE monitoring_alert_evaluations (
                        evaluation_id uuid PRIMARY KEY,
                        policy_version varchar(64) NOT NULL,
                        evaluated_at_utc timestamptz NOT NULL,
                        expires_at_utc timestamptz NOT NULL,
                        candidates integer NOT NULL CHECK (candidates >= 0),
                        opened integer NOT NULL CHECK (opened >= 0),
                        confirmed integer NOT NULL CHECK (confirmed >= 0),
                        resolved integer NOT NULL CHECK (resolved >= 0),
                        unverified integer NOT NULL CHECK (unverified >= 0),
                        CONSTRAINT ck_monitoring_alert_evaluation_retention CHECK (
                            expires_at_utc > evaluated_at_utc
                            AND expires_at_utc <= evaluated_at_utc + INTERVAL '1080 hours')
                    );
                    CREATE INDEX ix_monitoring_alert_evaluation_time
                        ON monitoring_alert_evaluations(evaluated_at_utc DESC);
                    CREATE INDEX ix_monitoring_alert_evaluation_expiry
                        ON monitoring_alert_evaluations(expires_at_utc);
        INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
        VALUES ('20261020233000_MonitoringAlertIncidents', '10.0.10');
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261020234500_WorkerHeartbeats') THEN
        CREATE TABLE monitoring_worker_heartbeats (
            instance_id uuid PRIMARY KEY,
            role varchar(32) NOT NULL CHECK (role IN ('collection','scheduler','cleanup','analysis','export')),
            source_id varchar(128),
            started_at_utc timestamptz NOT NULL,
            last_heartbeat_utc timestamptz NOT NULL,
            last_successful_cycle_utc timestamptz,
            last_successful_work_utc timestamptz,
            last_error_code varchar(64),
            stopped_at_utc timestamptz,
            expires_at_utc timestamptz NOT NULL,
            CONSTRAINT ck_worker_heartbeat_bounds CHECK (
                started_at_utc <= last_heartbeat_utc
                AND expires_at_utc > last_heartbeat_utc
                AND expires_at_utc <= last_heartbeat_utc + INTERVAL '1080 hours'
                AND (stopped_at_utc IS NULL OR stopped_at_utc >= last_heartbeat_utc)
            )
        );
        CREATE INDEX ix_worker_heartbeat_browse ON monitoring_worker_heartbeats(role,source_id,instance_id);
        CREATE INDEX ix_worker_heartbeat_expiry ON monitoring_worker_heartbeats(expires_at_utc);
        INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
        VALUES ('20261020234500_WorkerHeartbeats', '10.0.10');
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261020235500_WorkerHeartbeatIncidents') THEN
        -- Task 56 phase 2: worker-incarnation incident scopes, without inventing job identity.
        ALTER TABLE monitoring_alert_incidents
            ADD COLUMN worker_instance_id uuid,
            ADD COLUMN worker_role varchar(32);
        ALTER TABLE monitoring_alert_incidents
            ALTER COLUMN job_id DROP NOT NULL,
            ALTER COLUMN job_type DROP NOT NULL;
        ALTER TABLE monitoring_alert_incidents
            DROP CONSTRAINT monitoring_alert_incidents_rule_code_check,
            DROP CONSTRAINT monitoring_alert_incidents_evidence_kind_check;
        ALTER TABLE monitoring_alert_incidents
            ADD CONSTRAINT ck_monitoring_alert_rule_code_v2
                CHECK (rule_code IN ('terminal_job_failure','expired_job_lease','stale_worker_heartbeat')),
            ADD CONSTRAINT ck_monitoring_alert_evidence_v2
                CHECK (evidence_kind IN ('retained_job_state','retained_worker_heartbeat')),
            ADD CONSTRAINT ck_monitoring_alert_scope_v2 CHECK (
                (rule_code IN ('terminal_job_failure','expired_job_lease')
                    AND evidence_kind='retained_job_state'
                    AND job_id IS NOT NULL AND job_type IS NOT NULL
                    AND worker_instance_id IS NULL AND worker_role IS NULL)
                OR
                (rule_code='stale_worker_heartbeat'
                    AND evidence_kind='retained_worker_heartbeat'
                    AND job_id IS NULL AND job_type IS NULL
                    AND worker_instance_id IS NOT NULL AND worker_role IS NOT NULL
                    AND worker_role IN ('collection','scheduler','cleanup','analysis','export'))
            );
        CREATE INDEX ix_monitoring_alert_worker
            ON monitoring_alert_incidents(worker_instance_id, state)
            WHERE worker_instance_id IS NOT NULL;
        INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
        VALUES ('20261020235500_WorkerHeartbeatIncidents', '10.0.10');
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021010000_SupervisorAndObservationDeadlines') THEN
        -- Task 50+56 joint: attested child presence and actual scheduled-observation deadlines.
        CREATE TABLE monitoring_supervisor_children (
         child_instance_id uuid PRIMARY KEY,
         owner_instance_id uuid NOT NULL,
         role varchar(32) NOT NULL CHECK (role IN ('collection','scheduler','cleanup','analysis','export')),
         source_id varchar(128),
         process_id integer NOT NULL CHECK (process_id > 0),
         started_at_utc timestamptz NOT NULL,
         last_owner_heartbeat_utc timestamptz NOT NULL,
         exited_at_utc timestamptz,
         owner_stopped_at_utc timestamptz,
         expires_at_utc timestamptz NOT NULL,
         CONSTRAINT ck_supervised_child_age CHECK (expires_at_utc > last_owner_heartbeat_utc
           AND expires_at_utc <= last_owner_heartbeat_utc + INTERVAL '45 days')
        );
        CREATE INDEX ix_supervisor_owner ON monitoring_supervisor_children(owner_instance_id,last_owner_heartbeat_utc DESC);
        CREATE INDEX ix_supervisor_expiry ON monitoring_supervisor_children(expires_at_utc);
        CREATE TABLE monitoring_observation_deadlines (
         job_id uuid PRIMARY KEY,
         universe_id bigint NOT NULL CHECK (universe_id > 0),
         schedule_source varchar(16) NOT NULL CHECK (schedule_source IN ('charts','candidate')),
         created_at_utc timestamptz NOT NULL,
         due_at_utc timestamptz NOT NULL CHECK (due_at_utc > created_at_utc),
         expires_at_utc timestamptz NOT NULL,
         CONSTRAINT ck_observation_deadline_retention CHECK (expires_at_utc > created_at_utc
           AND expires_at_utc <= created_at_utc + INTERVAL '45 days')
        );
        CREATE INDEX ix_observation_deadline_due ON monitoring_observation_deadlines(due_at_utc,job_id);
CREATE INDEX ix_observation_deadline_by_game ON monitoring_observation_deadlines(universe_id,created_at_utc DESC,job_id DESC);
        CREATE INDEX ix_observation_deadline_expiry ON monitoring_observation_deadlines(expires_at_utc);
        ALTER TABLE monitoring_alert_incidents DROP CONSTRAINT ck_monitoring_alert_rule_code_v2,
          DROP CONSTRAINT ck_monitoring_alert_evidence_v2,
          DROP CONSTRAINT ck_monitoring_alert_scope_v2;
        ALTER TABLE monitoring_alert_incidents
          ADD CONSTRAINT ck_monitoring_alert_rule_code_v3 CHECK (rule_code IN
            ('terminal_job_failure','expired_job_lease','stale_worker_heartbeat',
             'supervised_worker_missing','measurement_due_missed')),
          ADD CONSTRAINT ck_monitoring_alert_evidence_v3 CHECK (evidence_kind IN
            ('retained_job_state','retained_worker_heartbeat','supervisor_child_exit','completed_job_observation_deadline')),
          ADD CONSTRAINT ck_monitoring_alert_scope_v3 CHECK (
            (rule_code IN ('terminal_job_failure','expired_job_lease','measurement_due_missed')
              AND job_id IS NOT NULL AND job_type IS NOT NULL
              AND worker_instance_id IS NULL AND worker_role IS NULL
              AND ((rule_code='measurement_due_missed' AND evidence_kind='completed_job_observation_deadline')
                OR (rule_code<>'measurement_due_missed' AND evidence_kind='retained_job_state')))
            OR (rule_code IN ('stale_worker_heartbeat','supervised_worker_missing')
              AND job_id IS NULL AND job_type IS NULL AND worker_instance_id IS NOT NULL
              AND worker_role IN ('collection','scheduler','cleanup','analysis','export')
              AND ((rule_code='stale_worker_heartbeat' AND evidence_kind='retained_worker_heartbeat')
                OR (rule_code='supervised_worker_missing' AND evidence_kind='supervisor_child_exit')))
          );
        INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
        VALUES ('20261021010000_SupervisorAndObservationDeadlines', '10.0.10');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021120000_ReportListIndex') THEN
    CREATE INDEX ix_analysis_snapshots_created_at_utc_snapshot_id ON analysis_snapshots (created_at_utc, snapshot_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021120000_ReportListIndex') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261021120000_ReportListIndex', '10.0.10');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021130000_ControlPlaneRetentionScope') THEN
    COMMENT ON TABLE scheduler_control IS
    'Technical control-plane singleton, explicitly outside application TTL (approved 2026-10-21). Only enable flags, optimistic revision and technical update time; no application facts or payloads. Cleanup must never reset revision.';
    COMMENT ON TABLE monitoring_event_clock IS
    'Technical commit-order allocation singleton, explicitly outside application TTL (approved 2026-10-21). Only singleton key and last committed allocation counter; no application facts or payloads. Retained monitoring_events still expire within 1080 hours; cleanup must never reset last_id.';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021130000_ControlPlaneRetentionScope') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261021130000_ControlPlaneRetentionScope', '10.0.10');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021140000_MetadataClassificationCompleteness') THEN
    ALTER TABLE games ADD creator_id bigint;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021140000_MetadataClassificationCompleteness') THEN
    ALTER TABLE games ADD creator_type character varying(16);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021140000_MetadataClassificationCompleteness') THEN
    ALTER TABLE games ADD game_url character varying(2048);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021140000_MetadataClassificationCompleteness') THEN
    ALTER TABLE games ADD icon_observed_at_utc timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021140000_MetadataClassificationCompleteness') THEN
    ALTER TABLE games ADD icon_provenance character varying(2048);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021140000_MetadataClassificationCompleteness') THEN
    ALTER TABLE games ADD icon_url character varying(2048);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021140000_MetadataClassificationCompleteness') THEN
    ALTER TABLE games ADD metadata_observed_at_utc timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021140000_MetadataClassificationCompleteness') THEN
    ALTER TABLE games ADD metadata_provenance character varying(2048);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021140000_MetadataClassificationCompleteness') THEN
    ALTER TABLE games ADD metadata_quality character varying(16);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021140000_MetadataClassificationCompleteness') THEN
    ALTER TABLE games ADD updated_at_utc timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021140000_MetadataClassificationCompleteness') THEN
    ALTER TABLE external_entities ADD content_metadata_observed_at_utc timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021140000_MetadataClassificationCompleteness') THEN
    ALTER TABLE external_entities ADD content_metadata_provenance character varying(2048);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021140000_MetadataClassificationCompleteness') THEN
    ALTER TABLE external_entities ADD description character varying(5000);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021140000_MetadataClassificationCompleteness') THEN
    ALTER TABLE external_entities ADD duration_seconds bigint;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021140000_MetadataClassificationCompleteness') THEN
    ALTER TABLE external_entities ADD metadata_quality character varying(16);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021140000_MetadataClassificationCompleteness') THEN
    ALTER TABLE external_entities ADD tags text[];
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021140000_MetadataClassificationCompleteness') THEN
    ALTER TABLE games ADD CONSTRAINT ck_games_official_metadata CHECK ((metadata_quality IS NULL OR metadata_quality IN ('observed','manual'))
    AND ((creator_id IS NULL AND creator_type IS NULL) OR (creator_id IS NOT NULL AND creator_type IS NOT NULL AND creator_id > 0 AND creator_type IN ('User','Group')))
    AND (game_url IS NULL OR (root_place_id IS NOT NULL AND game_url='https://www.roblox.com/games/'||root_place_id::text))
    AND ((icon_url IS NULL AND icon_observed_at_utc IS NULL AND icon_provenance IS NULL)
     OR (icon_url IS NOT NULL AND icon_observed_at_utc IS NOT NULL AND icon_provenance IS NOT NULL)));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021140000_MetadataClassificationCompleteness') THEN
    ALTER TABLE external_entities ADD CONSTRAINT ck_external_content_metadata CHECK ((metadata_quality IS NULL OR metadata_quality IN ('observed','manual'))
    AND (duration_seconds IS NULL OR duration_seconds >= 0)
    AND (tags IS NULL OR cardinality(tags) <= 250 AND octet_length(array_to_string(tags,',')) <= 2000)
    AND ((content_metadata_observed_at_utc IS NULL AND content_metadata_provenance IS NULL
      AND description IS NULL AND tags IS NULL AND duration_seconds IS NULL)
     OR (content_metadata_observed_at_utc IS NOT NULL AND content_metadata_provenance IS NOT NULL)));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021140000_MetadataClassificationCompleteness') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261021140000_MetadataClassificationCompleteness', '10.0.10');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021150000_DashboardKpiCaptures') THEN
    CREATE TABLE dashboard_captures (
        day_utc timestamp with time zone NOT NULL,
        policy_version character varying(128) NOT NULL,
        started_at_utc timestamp with time zone NOT NULL,
        completed_at_utc timestamp with time zone NOT NULL,
        content_json jsonb NOT NULL,
        persisted_at_utc timestamp with time zone NOT NULL,
        expires_at_utc timestamp with time zone NOT NULL,
        CONSTRAINT "PK_dashboard_captures" PRIMARY KEY (policy_version, day_utc),
        CONSTRAINT ck_dashboard_captures_bounds CHECK ((date_trunc('day', day_utc AT TIME ZONE 'UTC') AT TIME ZONE 'UTC') = day_utc
    AND started_at_utc >= day_utc + interval '5 minutes'
    AND completed_at_utc >= started_at_utc AND completed_at_utc < day_utc + interval '24 hours'
    AND octet_length(content_json::text) <= 32768),
        CONSTRAINT ck_dashboard_captures_retention CHECK (expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours')
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021150000_DashboardKpiCaptures') THEN
    CREATE INDEX "IX_dashboard_captures_day_utc" ON dashboard_captures (day_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021150000_DashboardKpiCaptures') THEN
    CREATE INDEX "IX_dashboard_captures_expires_at_utc" ON dashboard_captures (expires_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261021150000_DashboardKpiCaptures') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261021150000_DashboardKpiCaptures', '10.0.10');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;
DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261024020000_UniverseCandidateLifecycle') THEN
CREATE TABLE universe_scan_candidates (
    universe_id bigint PRIMARY KEY CHECK (universe_id > 0),
    status varchar(16) NOT NULL CHECK (status IN ('probation','growing','promoted','excluded')),
    reason varchar(96) NOT NULL,
    policy_version varchar(96) NOT NULL,
    first_observed_at_utc timestamptz NOT NULL,
    next_evaluation_at_utc timestamptz NOT NULL,
    decided_at_utc timestamptz NULL,
    persisted_at_utc timestamptz NOT NULL,
    expires_at_utc timestamptz NOT NULL,
    CONSTRAINT ck_universe_scan_candidates_retention CHECK (
        expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'),
    CONSTRAINT ck_universe_scan_candidates_clock CHECK (first_observed_at_utc = persisted_at_utc)
);
CREATE INDEX ix_universe_scan_candidates_expiry ON universe_scan_candidates (expires_at_utc);
CREATE INDEX ix_universe_scan_candidates_due ON universe_scan_candidates (next_evaluation_at_utc, universe_id)
    WHERE status IN ('probation','growing');
CREATE FUNCTION protect_universe_candidate_lifetime() RETURNS trigger LANGUAGE plpgsql AS $immutable$
BEGIN
    IF NEW.persisted_at_utc IS DISTINCT FROM OLD.persisted_at_utc
        OR NEW.expires_at_utc IS DISTINCT FROM OLD.expires_at_utc
        OR NEW.first_observed_at_utc IS DISTINCT FROM OLD.first_observed_at_utc THEN
        RAISE EXCEPTION 'Universe candidate lifetime is immutable' USING ERRCODE = '23514';
    END IF;
    RETURN NEW;
END;
$immutable$;
CREATE TRIGGER universe_scan_candidates_lifetime BEFORE UPDATE ON universe_scan_candidates
    FOR EACH ROW EXECUTE FUNCTION protect_universe_candidate_lifetime();

CREATE VIEW universe_candidate_eligibility AS
WITH origins AS (
    SELECT universe_id,
        BOOL_OR(source_id <> 'roblox_universe_scan') AS independently_discovered,
        BOOL_OR(source_id = 'roblox_charts' AND evidence_json->>'Kind' = 'genre') AS from_genre
    FROM discovery_origins
    WHERE expires_at_utc > statement_timestamp() AND persisted_at_utc <= statement_timestamp()
    GROUP BY universe_id
), campaigns AS (
    SELECT universe_id,
        CASE WHEN status IN ('probation','growing')
            AND first_observed_at_utc + INTERVAL '720 hours' <= statement_timestamp()
            THEN 'expired' ELSE status END AS status
    FROM universe_scan_candidates
    WHERE expires_at_utc > statement_timestamp() AND persisted_at_utc <= statement_timestamp()
), chart_owned AS (
    SELECT DISTINCT universe_id FROM roblox_chart_tracking_snapshots
    WHERE expires_at_utc > statement_timestamp()
        AND (last_top_seen_at_utc IS NOT NULL OR last_up_seen_at_utc IS NOT NULL)
)
SELECT COALESCE(origins.universe_id, campaigns.universe_id) AS universe_id,
    (campaigns.status IN ('probation','growing') AND COALESCE(origins.independently_discovered, FALSE) = FALSE
        AND chart_owned.universe_id IS NULL)
        AS scan_trial_active,
    COALESCE(origins.from_genre, FALSE) AS from_genre
FROM origins FULL JOIN campaigns ON origins.universe_id = campaigns.universe_id
LEFT JOIN chart_owned ON chart_owned.universe_id = COALESCE(origins.universe_id, campaigns.universe_id)
WHERE (campaigns.status IS DISTINCT FROM 'excluded' AND campaigns.status IS DISTINCT FROM 'expired')
    OR origins.independently_discovered IS TRUE
    OR chart_owned.universe_id IS NOT NULL;
        INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
        VALUES ('20261024020000_UniverseCandidateLifecycle', '10.0.10');
    END IF;
END $EF$;
COMMIT;
