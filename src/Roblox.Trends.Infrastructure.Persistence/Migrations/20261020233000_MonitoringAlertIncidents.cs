using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Roblox.Trends.Infrastructure.Persistence.Migrations;

[DbContext(typeof(TrendsDbContext))]
[Migration("20261020233000_MonitoringAlertIncidents")]
public sealed class MonitoringAlertIncidents : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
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
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TABLE monitoring_alert_transitions;
            DROP TABLE monitoring_alert_evaluations;
            DROP TABLE monitoring_alert_incidents;
            """);
    }
}
