using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Roblox.Trends.Infrastructure.Persistence.Migrations;

[DbContext(typeof(TrendsDbContext))]
[Migration("20261020235500_WorkerHeartbeatIncidents")]
public sealed class WorkerHeartbeatIncidents : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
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
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            -- Rollback discards worker-specific episodes; their transition rows cascade.
            DELETE FROM monitoring_alert_incidents WHERE rule_code='stale_worker_heartbeat';
            DROP INDEX ix_monitoring_alert_worker;
            ALTER TABLE monitoring_alert_incidents
                DROP CONSTRAINT ck_monitoring_alert_scope_v2,
                DROP CONSTRAINT ck_monitoring_alert_evidence_v2,
                DROP CONSTRAINT ck_monitoring_alert_rule_code_v2;
            ALTER TABLE monitoring_alert_incidents
                DROP COLUMN worker_instance_id,
                DROP COLUMN worker_role;
            ALTER TABLE monitoring_alert_incidents
                ALTER COLUMN job_id SET NOT NULL,
                ALTER COLUMN job_type SET NOT NULL;
            ALTER TABLE monitoring_alert_incidents
                ADD CONSTRAINT monitoring_alert_incidents_rule_code_check
                    CHECK (rule_code IN ('terminal_job_failure','expired_job_lease')),
                ADD CONSTRAINT monitoring_alert_incidents_evidence_kind_check
                    CHECK (evidence_kind='retained_job_state');
            """);
    }
}
