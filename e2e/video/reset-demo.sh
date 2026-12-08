#!/usr/bin/env bash
# Starts the local demo pharmacy's day over (docker compose --profile app), so each recording sees fresh data:
# moves its shifts back a day, and the next demo login regenerates everything (ADR 0022).
# The demo pharmacy is found by its NIT (Demo:PharmacyNitNumber), never by name. Row-Level Security hides every row from a session without a tenant, sa included: the bypass is set for this one.
set -euo pipefail
cd "$(dirname "$0")/../.."
set -a; . ./.env; set +a
MSYS_NO_PATHCONV=1 docker exec -e SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" farmacia-sqlserver \
  /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -I -d FarmaciaCompose -b -h -1 -Q "
    SET NOCOUNT ON;
    EXEC sys.sp_set_session_context @key = N'TenantBypass', @value = 1;
    UPDATE c SET OpenedAt = DATEADD(day, -1, c.OpenedAt)
    FROM CashSessions c JOIN Pharmacies p ON p.Id = c.PharmacyId
    WHERE p.TaxId LIKE '901555123-%';" > /dev/null
curl -sf -o /dev/null -X POST -H 'Content-Type: application/json' -d '{"role":"Owner"}' "${E2E_BASE_URL:-http://localhost:8080}/api/auth/demo"
echo "Demo data regenerated."
