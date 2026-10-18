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
