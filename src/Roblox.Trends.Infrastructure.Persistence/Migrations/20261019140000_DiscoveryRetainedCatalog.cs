using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Roblox.Trends.Infrastructure.Persistence.Migrations;

/// <summary>Source-neutral retained catalog. Facts never depend on the lifetime of another retained row.</summary>
[DbContext(typeof(TrendsDbContext))]
[Migration("20261019140000_DiscoveryRetainedCatalog")]
public sealed class DiscoveryRetainedCatalog : Migration
{
	protected override void Up(MigrationBuilder migrationBuilder)
	{
		migrationBuilder.Sql("""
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
			""");
	}

	protected override void Down(MigrationBuilder migrationBuilder)
	{
		migrationBuilder.Sql("""
			DROP TABLE discovery_catalog_imports;
			DROP TABLE discovery_origins;
			DROP TABLE discovery_candidates;
			DROP FUNCTION reject_discovery_catalog_update();
			""");
	}
}
