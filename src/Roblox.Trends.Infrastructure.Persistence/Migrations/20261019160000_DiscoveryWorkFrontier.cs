using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Roblox.Trends.Infrastructure.Persistence.Migrations;

[DbContext(typeof(TrendsDbContext))]
[Migration("20261019160000_DiscoveryWorkFrontier")]
public sealed class DiscoveryWorkFrontier : Migration
{
	protected override void Up(MigrationBuilder migrationBuilder)
	{
		migrationBuilder.Sql("""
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
			""");
	}

	protected override void Down(MigrationBuilder migrationBuilder)
	{
		migrationBuilder.Sql("""
			DROP TABLE discovery_route_budgets;
			DROP TABLE discovery_work_paths;
			DROP TABLE discovery_work_items;
			DROP TABLE discovery_work_plans;
			""");
	}
}
