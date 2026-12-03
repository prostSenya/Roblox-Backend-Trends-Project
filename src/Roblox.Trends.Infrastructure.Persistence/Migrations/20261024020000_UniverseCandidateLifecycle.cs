using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Roblox.Trends.Infrastructure.Persistence.Migrations;

[DbContext(typeof(TrendsDbContext))]
[Migration("20261024020000_UniverseCandidateLifecycle")]
public sealed class UniverseCandidateLifecycle : Migration
{
	protected override void Up(MigrationBuilder migrationBuilder)
	{
		migrationBuilder.Sql("""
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
			""");
	}

	protected override void Down(MigrationBuilder migrationBuilder)
	{
		migrationBuilder.Sql("DROP VIEW universe_candidate_eligibility; DROP TABLE universe_scan_candidates; DROP FUNCTION protect_universe_candidate_lifetime();");
	}
}
