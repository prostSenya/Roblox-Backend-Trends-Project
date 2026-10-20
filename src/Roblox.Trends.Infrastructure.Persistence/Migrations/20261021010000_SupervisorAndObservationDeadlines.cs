using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Roblox.Trends.Infrastructure.Persistence.Migrations;

[DbContext(typeof(TrendsDbContext))]
[Migration("20261021010000_SupervisorAndObservationDeadlines")]
public sealed class SupervisorAndObservationDeadlines : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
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
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DELETE FROM monitoring_alert_incidents WHERE rule_code IN
              ('supervised_worker_missing','measurement_due_missed');
            ALTER TABLE monitoring_alert_incidents
              DROP CONSTRAINT ck_monitoring_alert_rule_code_v3,
              DROP CONSTRAINT ck_monitoring_alert_evidence_v3,
              DROP CONSTRAINT ck_monitoring_alert_scope_v3;
            ALTER TABLE monitoring_alert_incidents
              ADD CONSTRAINT ck_monitoring_alert_rule_code_v2 CHECK (rule_code IN
                ('terminal_job_failure','expired_job_lease','stale_worker_heartbeat')),
              ADD CONSTRAINT ck_monitoring_alert_evidence_v2 CHECK (evidence_kind IN
                ('retained_job_state','retained_worker_heartbeat')),
              ADD CONSTRAINT ck_monitoring_alert_scope_v2 CHECK (
                (rule_code IN ('terminal_job_failure','expired_job_lease')
                  AND evidence_kind='retained_job_state' AND job_id IS NOT NULL
                  AND job_type IS NOT NULL AND worker_instance_id IS NULL AND worker_role IS NULL)
                OR (rule_code='stale_worker_heartbeat'
                  AND evidence_kind='retained_worker_heartbeat' AND job_id IS NULL
                  AND job_type IS NULL AND worker_instance_id IS NOT NULL AND worker_role IS NOT NULL
                  AND worker_role IN ('collection','scheduler','cleanup','analysis','export')));
            DROP TABLE monitoring_observation_deadlines;
            DROP TABLE monitoring_supervisor_children;
        """);
    }
}
