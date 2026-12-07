#!/usr/bin/env bash
# Seeds a deployment with ~2000 log rows for US-19 performance testing
# across Harbor's multi-database architecture (harbor_auth, harbor_project, harbor_deploy).
#
# Pre-condition: scripts/ci/seed-deployment-data.sh must have run first
# (creates qa_tester2, qa_seeded_project, and qa_seed_svc_001).

set -euo pipefail

POSTGRES_CONTAINER="${POSTGRES_CONTAINER-harbor-postgres}"
POSTGRES_USER="${POSTGRES_USER:-harboruser}"
POSTGRES_HOST="${POSTGRES_HOST:-localhost}"
POSTGRES_PORT="${POSTGRES_PORT:-5432}"
POSTGRES_PASSWORD="${POSTGRES_PASSWORD:-harborpass}"
AUTH_POSTGRES_DATABASE="${AUTH_POSTGRES_DATABASE:-harbor_auth}"
PROJECT_POSTGRES_DATABASE="${PROJECT_POSTGRES_DATABASE:-harbor_project}"
DEPLOY_POSTGRES_DATABASE="${DEPLOY_POSTGRES_DATABASE:-${POSTGRES_DATABASE:-harbor_deploy}}"

run_psql_db() {
  local database="$1"
  shift
  if [ -n "$POSTGRES_CONTAINER" ]; then
    docker exec -i "$POSTGRES_CONTAINER" psql -U "$POSTGRES_USER" -d "$database" "$@"
  else
    PGPASSWORD="$POSTGRES_PASSWORD" psql \
      -h "$POSTGRES_HOST" -p "$POSTGRES_PORT" \
      -U "$POSTGRES_USER" -d "$database" "$@"
  fi
}

echo "Looking up qa_tester2 in ${AUTH_POSTGRES_DATABASE}..."

OWNER_ID=$(run_psql_db "$AUTH_POSTGRES_DATABASE" -t -A \
  -c "SELECT \"Id\" FROM \"Users\" WHERE \"Username\" = 'qa_tester2';")

if [ -z "$OWNER_ID" ]; then
  echo "qa_tester2 not found - run scripts/ci/seed-deployment-data.sh first."
  exit 1
fi

echo "Looking up qa_seed_svc_001 in ${PROJECT_POSTGRES_DATABASE}..."

SERVICE_ID=$(run_psql_db "$PROJECT_POSTGRES_DATABASE" -t -A \
  -c "SELECT \"Id\" FROM \"Services\" WHERE \"PublicId\" = 'qa_seed_svc_001';")
PROJECT_ID=$(run_psql_db "$PROJECT_POSTGRES_DATABASE" -t -A \
  -c "SELECT \"ProjectId\" FROM \"Services\" WHERE \"PublicId\" = 'qa_seed_svc_001';")

if [ -z "$SERVICE_ID" ] || [ -z "$PROJECT_ID" ]; then
  echo "qa_seed_svc_001 not found - run scripts/ci/seed-deployment-data.sh first."
  exit 1
fi

echo "Seeding performance test data for qa_tester2 (OwnerId=${OWNER_ID}, ProjectId=${PROJECT_ID}, ServiceId=${SERVICE_ID}) in ${DEPLOY_POSTGRES_DATABASE}..."

run_psql_db "$DEPLOY_POSTGRES_DATABASE" -v ON_ERROR_STOP=1 <<SQL
DO \$\$
DECLARE
    v_deployment_id INTEGER;
BEGIN
    -- Re-runnable: clear any previous performance seed rows (and their logs) first.
    DELETE FROM "DeploymentLogs" WHERE "DeploymentId" IN (
        SELECT "Id" FROM "Deployments" WHERE "PublicId" = 'qa_seed_dep_perf_large'
    );
    DELETE FROM "Deployments" WHERE "PublicId" = 'qa_seed_dep_perf_large';

    INSERT INTO "Deployments" (
        "PublicId","ServiceId","ProjectId","OwnerId",
        "ProjectName","ServiceName","OwnerName",
        "Environment","Version","CommitSha","Status","StartedAt","CompletedAt","FailureReason"
    )
    VALUES (
        'qa_seed_dep_perf_large', ${SERVICE_ID}, ${PROJECT_ID}, ${OWNER_ID},
        'qa_seeded_project', 'qa_seeded_service', 'qa_tester2',
        'production', 'perf-large', 'abc1234', 'Failed',
        NOW() - INTERVAL '1 hour', NOW() - INTERVAL '1 hour' + INTERVAL '5 minutes',
        'Performance test deployment with 2000 log rows.'
    )
    RETURNING "Id" INTO v_deployment_id;

    INSERT INTO "DeploymentLogs" ("DeploymentId","Timestamp","Level","Message")
    SELECT v_deployment_id,
           NOW() - INTERVAL '1 hour' + (n || ' seconds')::interval,
           CASE WHEN n % 10 = 0 THEN 'Error' ELSE 'Info' END,
           'Log line ' || LPAD(n::text, 4, '0') || ' - simulating deployment output for performance testing'
    FROM generate_series(1, 2000) AS n;
END
\$\$;
SQL

echo "Performance test data seeded successfully (2000 log rows)."
