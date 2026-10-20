using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Roblox.Trends.Infrastructure.Persistence.Migrations;

[DbContext(typeof(TrendsDbContext))]
[Migration("20261020230000_MonitoringEvents")]
public sealed class MonitoringEvents : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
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
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER monitoring_discovery_events ON discovery_origins;
            DROP TRIGGER monitoring_observation_events ON game_observations;
            DROP TRIGGER monitoring_job_events ON jobs;
            DROP FUNCTION monitoring_discovery_events_trigger();
            DROP FUNCTION monitoring_observation_events_trigger();
            DROP FUNCTION monitoring_job_events_trigger();
            DROP FUNCTION append_monitoring_event(varchar,varchar,varchar,varchar,varchar,bigint,uuid,uuid,integer,varchar,timestamptz);
            DROP TABLE monitoring_events;
            DROP TABLE monitoring_event_clock;
            """);
    }
}
