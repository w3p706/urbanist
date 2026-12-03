#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
previous=20261129171637_AddApplicationLifecycleAndSuccession
migration=20261129185231_ScopeCommentDeliveries
container=$(docker run --rm --network none -d -e POSTGRES_HOST_AUTH_METHOD=trust postgres:19-alpine)
trap 'docker stop "$container" >/dev/null' EXIT
for attempt in {1..60}; do
  if docker exec "$container" pg_isready -h localhost -U postgres >/dev/null; then break; fi
  sleep 1
done
psql_test() { docker exec -i "$container" psql -X -q -v ON_ERROR_STOP=1 -U postgres; }
migration_sql() { dotnet ef migrations script "$1" "$2" --project backend/src/EaTool.Api --no-build; }
migration_sql 0 "$previous" | psql_test
psql_test <<'SQL'
INSERT INTO "Users" ("Id","Email","DisplayName","PasswordHash","CreatedAt")
SELECT gen_random_uuid(), i || '@example.org', 'User ' || i, 'existing-hash', now() FROM generate_series(1,7) i;
INSERT INTO "Teams" VALUES (gen_random_uuid(),'Standard-Team','',now());
INSERT INTO "TeamMembers" SELECT t."Id", u."Id", 'Editor', now() FROM "Teams" t, "Users" u ORDER BY u."Email" LIMIT 3;
INSERT INTO "Projects" ("Id","TeamId","Name","Description","CreatedAt","CreatedByUserId")
SELECT gen_random_uuid(),"TeamId",'Workspace','','now',"UserId" FROM "TeamMembers";
INSERT INTO "UserInvitations" ("Id","TeamId","Email","Role","TokenHash","InvitedByUserId","ExpiresAt","AcceptedAt","CreatedAt")
SELECT gen_random_uuid(), t."Id", u."Email", 'Editor', u."Email", u."Id", now()+interval '7 days',
       CASE WHEN u."Email" = '7@example.org' THEN now() END, now()
FROM "Teams" t, "Users" u WHERE u."Email" IN ('6@example.org','7@example.org');
INSERT INTO "PersonalAccessTokens" ("Id","UserId","Name","TokenHash","TokenHint","Scopes","CreatedAt")
SELECT gen_random_uuid(),"UserId",'existing','existing-token','hint','read',now() FROM "TeamMembers" LIMIT 1;
SQL
migration_sql "$previous" "$migration" | psql_test
psql_test <<'SQL'
DO $$
BEGIN
    ASSERT (SELECT count(*) FROM "Users" WHERE "PasswordHash" = 'existing-hash') = 7;
    ASSERT (SELECT count(*) FROM "TenantMemberships" WHERE NOT "IsTenantAdmin") = 3;
    ASSERT (SELECT count(*) FROM "Tenants") = 1;
    ASSERT (SELECT count(*) FROM "UserInvitations") = 2;
    ASSERT (SELECT count(*) FROM "TenantMemberships" m JOIN "Users" u ON m."UserId" = u."Id" WHERE u."Email" IN ('6@example.org','7@example.org')) = 0;
    ASSERT (SELECT count(*) FROM "PersonalAccessTokens" p JOIN "Tenants" t ON t."Id" = p."TenantId") = 1;
    ASSERT (SELECT count(*) FROM "Projects" p JOIN "Teams" t ON p."TeamId" = t."Id" AND p."TenantId" = t."TenantId") = 3;
END $$;
SQL

# Preserve an existing model through the catalog migration and verify the tenant boundary in PostgreSQL.
psql_test <<'SQL'
INSERT INTO "ModelRoots" ("Id","ProjectId","Name","Notation","SortOrder")
SELECT gen_random_uuid(), "Id", 'Architecture', 'ArchiMate', 0 FROM "Projects" LIMIT 1;
INSERT INTO "Packages" ("Id","ProjectId","ModelRootId","Name","Description","SortOrder")
SELECT gen_random_uuid(),"ProjectId","Id",'Services','',0 FROM "ModelRoots";
INSERT INTO "ModelElements" ("Id","ProjectId","PackageId","ElementType","Title","Alias","Description","Notes","SortOrder","UpdatedAt")
SELECT gen_random_uuid(),"ProjectId","Id",'ArchiMate_ApplicationService','Existing service','','','private',0,now() FROM "Packages";
SQL
migration_sql "$migration" 20261129190949_TenantCatalog | psql_test
psql_test <<'SQL'
DO $$
DECLARE
    other_tenant uuid := gen_random_uuid();
    origin "ModelElements"%ROWTYPE;
    catalog_id uuid := gen_random_uuid();
BEGIN
    SELECT * INTO STRICT origin FROM "ModelElements";
    ASSERT origin."CatalogEntryId" IS NULL AND origin."Notes" = 'private';
    ASSERT (SELECT count(*) FROM "CatalogEntries") = 0;
    INSERT INTO "Tenants" ("Id","Name") VALUES (other_tenant,'Other tenant');
    INSERT INTO "CatalogEntries" ("Id","TenantId","ProjectId","SourceElementId","Category","ElementType","Deprecated","Version")
        SELECT catalog_id, p."TenantId", p."Id", origin."Id", 'Service', origin."ElementType", false, 1
        FROM "Projects" p WHERE p."Id" = origin."ProjectId";
    BEGIN
        UPDATE "CatalogEntries" SET "TenantId" = other_tenant WHERE "Id" = catalog_id;
        RAISE EXCEPTION 'Cross-tenant publication was accepted';
    EXCEPTION WHEN foreign_key_violation THEN NULL;
    END;
    BEGIN
        UPDATE "ModelElements" SET "CatalogTenantId" = other_tenant, "CatalogEntryId" = catalog_id WHERE "Id" = origin."Id";
        RAISE EXCEPTION 'Cross-tenant reference was accepted';
    EXCEPTION WHEN foreign_key_violation THEN NULL;
    END;
END $$;
SQL
