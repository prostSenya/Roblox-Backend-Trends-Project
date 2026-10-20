using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Roblox.Trends.Infrastructure.Persistence.Migrations;

[DbContext(typeof(TrendsDbContext))]
[Migration("20261020220000_TrendLifecycleCaptures")]
public sealed class TrendLifecycleCaptures : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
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
                    label_type IN ('mechanic', 'theme')
                    AND metric IN ('visits', 'ccu')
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
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE trend_lifecycle_captures;");
    }
}
