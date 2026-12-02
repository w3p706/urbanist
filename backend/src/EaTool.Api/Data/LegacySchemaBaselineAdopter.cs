using System.Data;
using EaTool.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Data;

/// <summary>
/// One-time transition helper that adopts existing pre-migrations PostgreSQL databases
/// (previously bootstrapped with <c>EnsureCreatedAsync</c> + idempotent <c>Ensure*Async</c> scripts)
/// into EF Core Migrations by catching them up to the exact <see cref="InitialBaselineMigrationId"/>
/// schema and stamping <c>"__EFMigrationsHistory"</c>.
///
/// Safe to remove once all deployed PostgreSQL instances have moved past the cutover release.
/// </summary>
public static class LegacySchemaBaselineAdopter
{
    public const string InitialBaselineMigrationId = "20261127151104_InitialCreate";
    public const string InitialBaselineProductVersion = "10.0.0";

    public static async Task AdoptIfNeededAsync(
        EaToolDbContext db,
        ILogger logger,
        CancellationToken ct = default)
    {
        if (!db.Database.IsNpgsql())
        {
            return;
        }

        var usersTableExists = await TableExistsAsync(db, "Users", ct);
        if (!usersTableExists)
        {
            // Fresh empty database: let EF Core MigrateAsync apply InitialCreate from scratch.
            return;
        }

        var historyTableExists = await TableExistsAsync(db, "__EFMigrationsHistory", ct);
        if (historyTableExists && await HasAnyHistoryRowsAsync(db, ct))
        {
            // Already managed by EF Core Migrations.
            return;
        }

        logger.LogInformation(
            "Detected existing PostgreSQL schema without EF Core migration history. Running legacy catch-up helpers and adopting baseline {MigrationId}...",
            InitialBaselineMigrationId);

        await EnsureViewEdgeRoutingColumnsAsync(db, ct);
        await EnsureModelRelationshipAttributeColumnsAsync(db, ct);
        await EnsureUmlColumnsAsync(db, ct);
        await EnsureBpmnColumnsAsync(db, ct);
        await EnsureElementNotesColumnAsync(db, ct);
        await EnsureMultiTenancyAndOutboxSchemaAsync(db, ct);
        await EnsureCommentsSchemaAsync(db, ct);
        await EnsureProjectDefaultViewColumnAsync(db, ct);
        await EnsureTreeSortOrderColumnsAsync(db, ct);
        await EnsureModelChatSchemaAsync(db, ct);
        await EnsureAiProviderConfigSchemaAsync(db, ct);
        await EnsurePersonalAccessTokensSchemaAsync(db, ct);
        await EnsureDepartmentCollaborationSchemaAsync(db, ct);
        await EnsureViewShortCodeColumnAsync(db, ct);

        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
                "MigrationId" character varying(150) NOT NULL,
                "ProductVersion" character varying(32) NOT NULL,
                CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
            );
            """, ct);

        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
            VALUES ({0}, {1})
            ON CONFLICT ("MigrationId") DO NOTHING;
            """, [InitialBaselineMigrationId, InitialBaselineProductVersion], ct);

        logger.LogInformation(
            "Successfully adopted legacy PostgreSQL schema as EF Core baseline {MigrationId}.",
            InitialBaselineMigrationId);
    }

    private static async Task<bool> TableExistsAsync(EaToolDbContext db, string tableName, CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await db.Database.OpenConnectionAsync(ct);
        }

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT EXISTS (
                SELECT 1
                FROM information_schema.tables
                WHERE table_schema = current_schema()
                  AND table_name = @tableName
            );
            """;

        var parameter = command.CreateParameter();
        parameter.ParameterName = "@tableName";
        parameter.Value = tableName;
        command.Parameters.Add(parameter);

        var result = await command.ExecuteScalarAsync(ct);
        return result is true;
    }

    private static async Task<bool> HasAnyHistoryRowsAsync(EaToolDbContext db, CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await db.Database.OpenConnectionAsync(ct);
        }

        await using var command = connection.CreateCommand();
        command.CommandText = """SELECT EXISTS (SELECT 1 FROM "__EFMigrationsHistory");""";

        var result = await command.ExecuteScalarAsync(ct);
        return result is true;
    }

    private static Task EnsureViewEdgeRoutingColumnsAsync(EaToolDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "ViewEdges" ADD COLUMN IF NOT EXISTS "SourceHandle" character varying(20);
            ALTER TABLE "ViewEdges" ADD COLUMN IF NOT EXISTS "TargetHandle" character varying(20);
            ALTER TABLE "ViewEdges" ADD COLUMN IF NOT EXISTS "WaypointsJson" text;
            """, ct);

    private static Task EnsureModelRelationshipAttributeColumnsAsync(EaToolDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "ModelRelationships" ADD COLUMN IF NOT EXISTS "AccessType" character varying(20);
            ALTER TABLE "ModelRelationships" ADD COLUMN IF NOT EXISTS "InfluenceModifier" character varying(20);
            ALTER TABLE "ModelRelationships" ADD COLUMN IF NOT EXISTS "IsDirected" boolean;
            """, ct);

    private static Task EnsureUmlColumnsAsync(EaToolDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "ModelElements" ADD COLUMN IF NOT EXISTS "Stereotype" character varying(100);
            ALTER TABLE "ModelElements" ADD COLUMN IF NOT EXISTS "AttributesJson" text;
            ALTER TABLE "ModelElements" ADD COLUMN IF NOT EXISTS "OperationsJson" text;
            ALTER TABLE "ModelRelationships" ADD COLUMN IF NOT EXISTS "SourceMultiplicity" character varying(40);
            ALTER TABLE "ModelRelationships" ADD COLUMN IF NOT EXISTS "TargetMultiplicity" character varying(40);
            ALTER TABLE "ModelRelationships" ADD COLUMN IF NOT EXISTS "SourceRole" character varying(100);
            ALTER TABLE "ModelRelationships" ADD COLUMN IF NOT EXISTS "TargetRole" character varying(100);
            ALTER TABLE "ModelRelationships" ADD COLUMN IF NOT EXISTS "Stereotype" character varying(100);
            """, ct);

    private static Task EnsureBpmnColumnsAsync(EaToolDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "ModelElements" ADD COLUMN IF NOT EXISTS "BpmnEventDefinition" character varying(30);
            ALTER TABLE "ModelElements" ADD COLUMN IF NOT EXISTS "BpmnIsInterrupting" boolean;
            ALTER TABLE "ModelElements" ADD COLUMN IF NOT EXISTS "BpmnLoopCharacteristic" character varying(30);
            ALTER TABLE "ModelElements" ADD COLUMN IF NOT EXISTS "BpmnIsForCompensation" boolean;
            ALTER TABLE "ModelElements" ADD COLUMN IF NOT EXISTS "BpmnIsAdHoc" boolean;
            ALTER TABLE "ModelElements" ADD COLUMN IF NOT EXISTS "BpmnIsExpanded" boolean;
            ALTER TABLE "ModelElements" ADD COLUMN IF NOT EXISTS "BpmnIsCollection" boolean;
            ALTER TABLE "ModelElements" ADD COLUMN IF NOT EXISTS "BpmnDataState" character varying(100);
            ALTER TABLE "ModelRelationships" ADD COLUMN IF NOT EXISTS "IsDefaultFlow" boolean;
            ALTER TABLE "ModelRelationships" ADD COLUMN IF NOT EXISTS "ConditionExpression" character varying(500);
            ALTER TABLE "ViewNodes" ADD COLUMN IF NOT EXISTS "ParentNodeId" uuid;
            CREATE INDEX IF NOT EXISTS "IX_ViewNodes_ViewId_ParentNodeId" ON "ViewNodes" ("ViewId", "ParentNodeId");

            UPDATE "ViewNodes" vn
            SET "ParentNodeId" = NULL
            WHERE "ParentNodeId" IS NOT NULL
              AND NOT EXISTS (SELECT 1 FROM "ViewNodes" parent WHERE parent."Id" = vn."ParentNodeId");

            DO $$
            BEGIN
                IF NOT EXISTS (
                    SELECT 1 FROM pg_constraint WHERE conname = 'FK_ViewNodes_ViewNodes_ParentNodeId'
                ) THEN
                    ALTER TABLE "ViewNodes"
                    ADD CONSTRAINT "FK_ViewNodes_ViewNodes_ParentNodeId"
                    FOREIGN KEY ("ParentNodeId") REFERENCES "ViewNodes" ("Id") ON DELETE SET NULL;
                END IF;
            END $$;
            """, ct);

    private static Task EnsureElementNotesColumnAsync(EaToolDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "ModelElements" ADD COLUMN IF NOT EXISTS "Notes" text NOT NULL DEFAULT '';
            """, ct);

    private static Task EnsureMultiTenancyAndOutboxSchemaAsync(EaToolDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "Users" ADD COLUMN IF NOT EXISTS "IsSuperAdmin" boolean NOT NULL DEFAULT false;
            ALTER TABLE "Users" ADD COLUMN IF NOT EXISTS "IsActive" boolean NOT NULL DEFAULT true;

            CREATE TABLE IF NOT EXISTS "Teams" (
                "Id" uuid NOT NULL,
                "Name" character varying(200) NOT NULL,
                "Description" text NOT NULL DEFAULT '',
                "CreatedAt" timestamp with time zone NOT NULL,
                CONSTRAINT "PK_Teams" PRIMARY KEY ("Id")
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_Teams_Name" ON "Teams" ("Name");

            CREATE TABLE IF NOT EXISTS "TeamMembers" (
                "TeamId" uuid NOT NULL,
                "UserId" uuid NOT NULL,
                "Role" character varying(32) NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                CONSTRAINT "PK_TeamMembers" PRIMARY KEY ("TeamId", "UserId"),
                CONSTRAINT "FK_TeamMembers_Teams_TeamId" FOREIGN KEY ("TeamId") REFERENCES "Teams" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_TeamMembers_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS "IX_TeamMembers_UserId" ON "TeamMembers" ("UserId");

            CREATE TABLE IF NOT EXISTS "UserInvitations" (
                "Id" uuid NOT NULL,
                "TeamId" uuid NOT NULL,
                "Email" character varying(256) NOT NULL,
                "Role" character varying(32) NOT NULL,
                "TokenHash" character varying(128) NOT NULL,
                "InvitedByUserId" uuid NOT NULL,
                "ExpiresAt" timestamp with time zone NOT NULL,
                "AcceptedAt" timestamp with time zone,
                "RevokedAt" timestamp with time zone,
                "CreatedAt" timestamp with time zone NOT NULL,
                CONSTRAINT "PK_UserInvitations" PRIMARY KEY ("Id"),
                CONSTRAINT "FK_UserInvitations_Teams_TeamId" FOREIGN KEY ("TeamId") REFERENCES "Teams" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_UserInvitations_Users_InvitedByUserId" FOREIGN KEY ("InvitedByUserId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_UserInvitations_TokenHash" ON "UserInvitations" ("TokenHash");
            CREATE INDEX IF NOT EXISTS "IX_UserInvitations_TeamId_Email" ON "UserInvitations" ("TeamId", "Email");

            CREATE TABLE IF NOT EXISTS "PasswordResetTokens" (
                "Id" uuid NOT NULL,
                "UserId" uuid NOT NULL,
                "TokenHash" character varying(128) NOT NULL,
                "ExpiresAt" timestamp with time zone NOT NULL,
                "UsedAt" timestamp with time zone,
                "CreatedAt" timestamp with time zone NOT NULL,
                CONSTRAINT "PK_PasswordResetTokens" PRIMARY KEY ("Id"),
                CONSTRAINT "FK_PasswordResetTokens_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_PasswordResetTokens_TokenHash" ON "PasswordResetTokens" ("TokenHash");
            CREATE INDEX IF NOT EXISTS "IX_PasswordResetTokens_UserId" ON "PasswordResetTokens" ("UserId");

            CREATE TABLE IF NOT EXISTS "EmailOutboxMessages" (
                "Id" uuid NOT NULL,
                "ToEmail" character varying(256) NOT NULL,
                "ToName" character varying(200) NOT NULL DEFAULT '',
                "Subject" character varying(300) NOT NULL,
                "HtmlBody" text NOT NULL,
                "TextBody" text NOT NULL,
                "Status" character varying(32) NOT NULL,
                "AttemptCount" integer NOT NULL DEFAULT 0,
                "MaxAttempts" integer NOT NULL DEFAULT 6,
                "NextAttemptAt" timestamp with time zone NOT NULL,
                "LockedUntil" timestamp with time zone,
                "LockedBy" character varying(128),
                "LastError" text,
                "CreatedAt" timestamp with time zone NOT NULL,
                "SentAt" timestamp with time zone,
                CONSTRAINT "PK_EmailOutboxMessages" PRIMARY KEY ("Id")
            );
            CREATE INDEX IF NOT EXISTS "IX_EmailOutboxMessages_Dispatch" ON "EmailOutboxMessages" ("Status", "NextAttemptAt");
            CREATE INDEX IF NOT EXISTS "IX_EmailOutboxMessages_Lease" ON "EmailOutboxMessages" ("Status", "LockedUntil");

            ALTER TABLE "Projects" ADD COLUMN IF NOT EXISTS "TeamId" uuid;

            DO $$
            DECLARE
                legacy_team_id uuid := '10000000-0000-4000-8000-000000000001';
            BEGIN
                IF EXISTS (SELECT 1 FROM "Projects" WHERE "TeamId" IS NULL) THEN
                    INSERT INTO "Teams" ("Id", "Name", "Description", "CreatedAt")
                    VALUES (legacy_team_id, 'Standard-Team', 'Automatisch migriertes Team für bestehende Workspaces', NOW())
                    ON CONFLICT ("Id") DO NOTHING;

                    SELECT "Id" INTO legacy_team_id FROM "Teams" ORDER BY "CreatedAt" ASC LIMIT 1;

                    UPDATE "Projects" SET "TeamId" = legacy_team_id WHERE "TeamId" IS NULL;

                    INSERT INTO "TeamMembers" ("TeamId", "UserId", "Role", "CreatedAt")
                    SELECT legacy_team_id, u."Id", 'Editor', NOW()
                    FROM "Users" u
                    ON CONFLICT ("TeamId", "UserId") DO NOTHING;
                END IF;
            END $$;

            ALTER TABLE "Projects" ALTER COLUMN "TeamId" SET NOT NULL;
            CREATE INDEX IF NOT EXISTS "IX_Projects_TeamId" ON "Projects" ("TeamId");

            DO $$
            BEGIN
                IF NOT EXISTS (
                    SELECT 1 FROM pg_constraint WHERE conname = 'FK_Projects_Teams_TeamId'
                ) THEN
                    ALTER TABLE "Projects"
                    ADD CONSTRAINT "FK_Projects_Teams_TeamId"
                    FOREIGN KEY ("TeamId") REFERENCES "Teams" ("Id") ON DELETE RESTRICT;
                END IF;
            END $$;
            """, ct);

    private static Task EnsureCommentsSchemaAsync(EaToolDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "ModelComments" (
                "Id" uuid NOT NULL,
                "ProjectId" uuid NOT NULL,
                "TargetType" character varying(32) NOT NULL,
                "TargetId" uuid NOT NULL,
                "ParentCommentId" uuid,
                "AuthorUserId" uuid NOT NULL,
                "Body" character varying(4000) NOT NULL,
                "IsResolved" boolean NOT NULL DEFAULT false,
                "ResolvedAt" timestamp with time zone,
                "ResolvedByUserId" uuid,
                "CreatedAt" timestamp with time zone NOT NULL,
                "UpdatedAt" timestamp with time zone,
                CONSTRAINT "PK_ModelComments" PRIMARY KEY ("Id"),
                CONSTRAINT "FK_ModelComments_Projects_ProjectId" FOREIGN KEY ("ProjectId") REFERENCES "Projects" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_ModelComments_ModelComments_ParentCommentId" FOREIGN KEY ("ParentCommentId") REFERENCES "ModelComments" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_ModelComments_Users_AuthorUserId" FOREIGN KEY ("AuthorUserId") REFERENCES "Users" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_ModelComments_Users_ResolvedByUserId" FOREIGN KEY ("ResolvedByUserId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
            );
            CREATE INDEX IF NOT EXISTS "IX_ModelComments_ProjectId" ON "ModelComments" ("ProjectId");
            CREATE INDEX IF NOT EXISTS "IX_ModelComments_Project_Target" ON "ModelComments" ("ProjectId", "TargetType", "TargetId");
            CREATE INDEX IF NOT EXISTS "IX_ModelComments_ParentCommentId" ON "ModelComments" ("ParentCommentId");

            CREATE TABLE IF NOT EXISTS "PendingCommentNotifications" (
                "Id" uuid NOT NULL,
                "ProjectId" uuid NOT NULL,
                "CommentId" uuid NOT NULL,
                "RecipientUserId" uuid NOT NULL,
                "Reason" character varying(32) NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "ScheduledSendAt" timestamp with time zone NOT NULL,
                "ProcessedAt" timestamp with time zone,
                CONSTRAINT "PK_PendingCommentNotifications" PRIMARY KEY ("Id"),
                CONSTRAINT "FK_PendingCommentNotifications_Projects_ProjectId" FOREIGN KEY ("ProjectId") REFERENCES "Projects" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_PendingCommentNotifications_ModelComments_CommentId" FOREIGN KEY ("CommentId") REFERENCES "ModelComments" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_PendingCommentNotifications_Users_RecipientUserId" FOREIGN KEY ("RecipientUserId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_PendingCommentNotifications_Comment_Recipient" ON "PendingCommentNotifications" ("CommentId", "RecipientUserId");
            CREATE INDEX IF NOT EXISTS "IX_PendingCommentNotifications_Due" ON "PendingCommentNotifications" ("ProcessedAt", "ScheduledSendAt");
            CREATE INDEX IF NOT EXISTS "IX_PendingCommentNotifications_Recipient_Project" ON "PendingCommentNotifications" ("RecipientUserId", "ProjectId", "ProcessedAt");
            """, ct);

    private static async Task EnsureViewShortCodeColumnAsync(EaToolDbContext db, CancellationToken ct)
    {
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "DiagramViews" ADD COLUMN IF NOT EXISTS "ShortCode" character varying(32) NOT NULL DEFAULT '';
            """, ct);

        var viewsMissingCode = await db.DiagramViews
            .Where(v => v.ShortCode == string.Empty)
            .ToListAsync(ct);

        if (viewsMissingCode.Count > 0)
        {
            var reservedCodes = new HashSet<string>(StringComparer.Ordinal);
            foreach (var view in viewsMissingCode)
            {
                view.ShortCode = await ViewShortCodeGenerator.GenerateUniqueAsync(db, reservedCodes, ct);
            }

            await db.SaveChangesAsync(ct);
        }

        await db.Database.ExecuteSqlRawAsync("""
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_DiagramViews_ShortCode" ON "DiagramViews" ("ShortCode");
            """, ct);
    }

    private static Task EnsureProjectDefaultViewColumnAsync(EaToolDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "Projects" ADD COLUMN IF NOT EXISTS "DefaultViewId" uuid;
            """, ct);

    private static Task EnsureTreeSortOrderColumnsAsync(EaToolDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "ModelElements" ADD COLUMN IF NOT EXISTS "SortOrder" integer NOT NULL DEFAULT 0;
            ALTER TABLE "DiagramViews" ADD COLUMN IF NOT EXISTS "SortOrder" integer NOT NULL DEFAULT 0;
            """, ct);

    private static Task EnsureModelChatSchemaAsync(EaToolDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "ModelChatThreads" (
                "Id" uuid NOT NULL,
                "ProjectId" uuid NOT NULL,
                "UserId" uuid NOT NULL,
                "Title" character varying(200) NOT NULL,
                "AllowMutations" boolean NOT NULL DEFAULT true,
                "CreatedAt" timestamp with time zone NOT NULL,
                "UpdatedAt" timestamp with time zone NOT NULL,
                CONSTRAINT "PK_ModelChatThreads" PRIMARY KEY ("Id"),
                CONSTRAINT "FK_ModelChatThreads_Projects_ProjectId" FOREIGN KEY ("ProjectId") REFERENCES "Projects" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_ModelChatThreads_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS "IX_ModelChatThreads_Project_User_Updated"
                ON "ModelChatThreads" ("ProjectId", "UserId", "UpdatedAt");

            CREATE TABLE IF NOT EXISTS "ModelChatMessages" (
                "Id" uuid NOT NULL,
                "ThreadId" uuid NOT NULL,
                "Role" character varying(20) NOT NULL,
                "Content" text NOT NULL,
                "ToolCallsJson" text,
                "CreatedAt" timestamp with time zone NOT NULL,
                CONSTRAINT "PK_ModelChatMessages" PRIMARY KEY ("Id"),
                CONSTRAINT "FK_ModelChatMessages_ModelChatThreads_ThreadId" FOREIGN KEY ("ThreadId") REFERENCES "ModelChatThreads" ("Id") ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS "IX_ModelChatMessages_Thread_Created"
                ON "ModelChatMessages" ("ThreadId", "CreatedAt");
            """, ct);

    private static Task EnsureAiProviderConfigSchemaAsync(EaToolDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "AiProviderConfigs" (
                "Id" uuid NOT NULL,
                "Provider" character varying(40) NOT NULL,
                "EncryptedApiKey" text NOT NULL,
                "ApiKeyHint" character varying(64) NOT NULL,
                "IsEnabled" boolean NOT NULL DEFAULT true,
                "CachedModelsJson" text,
                "UpdatedAt" timestamp with time zone NOT NULL,
                CONSTRAINT "PK_AiProviderConfigs" PRIMARY KEY ("Id")
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_AiProviderConfigs_Provider"
                ON "AiProviderConfigs" ("Provider");

            CREATE TABLE IF NOT EXISTS "AiEnabledModels" (
                "Id" uuid NOT NULL,
                "ProviderConfigId" uuid NOT NULL,
                "Provider" character varying(40) NOT NULL,
                "ModelId" character varying(160) NOT NULL,
                "DisplayName" character varying(200) NOT NULL,
                "SupportsThinking" boolean NOT NULL DEFAULT false,
                "IsDefault" boolean NOT NULL DEFAULT false,
                "SortOrder" integer NOT NULL DEFAULT 0,
                "CreatedAt" timestamp with time zone NOT NULL,
                CONSTRAINT "PK_AiEnabledModels" PRIMARY KEY ("Id"),
                CONSTRAINT "FK_AiEnabledModels_AiProviderConfigs_ProviderConfigId"
                    FOREIGN KEY ("ProviderConfigId") REFERENCES "AiProviderConfigs" ("Id") ON DELETE CASCADE
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_AiEnabledModels_Provider_ModelId"
                ON "AiEnabledModels" ("Provider", "ModelId");
            CREATE INDEX IF NOT EXISTS "IX_AiEnabledModels_ProviderConfigId"
                ON "AiEnabledModels" ("ProviderConfigId");

            ALTER TABLE "ModelChatThreads" ADD COLUMN IF NOT EXISTS "PreferredProvider" character varying(40);
            ALTER TABLE "ModelChatThreads" ADD COLUMN IF NOT EXISTS "PreferredModelId" character varying(160);
            ALTER TABLE "ModelChatThreads" ADD COLUMN IF NOT EXISTS "ReasoningEffort" character varying(32);

            ALTER TABLE "ModelChatMessages" ADD COLUMN IF NOT EXISTS "ThinkingContent" text;
            ALTER TABLE "ModelChatMessages" ADD COLUMN IF NOT EXISTS "ModelLabel" character varying(200);
            """, ct);

    private static Task EnsurePersonalAccessTokensSchemaAsync(EaToolDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "PersonalAccessTokens" (
                "Id" uuid NOT NULL,
                "UserId" uuid NOT NULL,
                "Name" character varying(120) NOT NULL,
                "TokenHash" character varying(128) NOT NULL,
                "TokenHint" character varying(32) NOT NULL,
                "Scopes" character varying(64) NOT NULL,
                "ScopedProjectId" uuid,
                "ExpiresAt" timestamp with time zone,
                "LastUsedAt" timestamp with time zone,
                "RevokedAt" timestamp with time zone,
                "RevokedByUserId" uuid,
                "CreatedAt" timestamp with time zone NOT NULL,
                CONSTRAINT "PK_PersonalAccessTokens" PRIMARY KEY ("Id"),
                CONSTRAINT "FK_PersonalAccessTokens_Users_UserId"
                    FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_PersonalAccessTokens_Projects_ScopedProjectId"
                    FOREIGN KEY ("ScopedProjectId") REFERENCES "Projects" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_PersonalAccessTokens_Users_RevokedByUserId"
                    FOREIGN KEY ("RevokedByUserId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_PersonalAccessTokens_TokenHash"
                ON "PersonalAccessTokens" ("TokenHash");
            CREATE INDEX IF NOT EXISTS "IX_PersonalAccessTokens_User_Created"
                ON "PersonalAccessTokens" ("UserId", "CreatedAt");
            CREATE INDEX IF NOT EXISTS "IX_PersonalAccessTokens_ScopedProjectId"
                ON "PersonalAccessTokens" ("ScopedProjectId");
            """, ct);

    private static Task EnsureDepartmentCollaborationSchemaAsync(EaToolDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "ProjectTeamShares" (
                "ProjectId" uuid NOT NULL,
                "TeamId" uuid NOT NULL,
                "Role" character varying(32) NOT NULL,
                "GrantedByUserId" uuid NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                CONSTRAINT "PK_ProjectTeamShares" PRIMARY KEY ("ProjectId", "TeamId"),
                CONSTRAINT "FK_ProjectTeamShares_Projects_ProjectId"
                    FOREIGN KEY ("ProjectId") REFERENCES "Projects" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_ProjectTeamShares_Teams_TeamId"
                    FOREIGN KEY ("TeamId") REFERENCES "Teams" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_ProjectTeamShares_Users_GrantedByUserId"
                    FOREIGN KEY ("GrantedByUserId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
            );
            CREATE INDEX IF NOT EXISTS "IX_ProjectTeamShares_TeamId"
                ON "ProjectTeamShares" ("TeamId");

            ALTER TABLE "Packages" ADD COLUMN IF NOT EXISTS "OwnerTeamId" uuid;
            CREATE INDEX IF NOT EXISTS "IX_Packages_OwnerTeamId" ON "Packages" ("OwnerTeamId");
            DO $$
            BEGIN
                IF NOT EXISTS (
                    SELECT 1 FROM pg_constraint WHERE conname = 'FK_Packages_Teams_OwnerTeamId'
                ) THEN
                    ALTER TABLE "Packages"
                    ADD CONSTRAINT "FK_Packages_Teams_OwnerTeamId"
                    FOREIGN KEY ("OwnerTeamId") REFERENCES "Teams" ("Id") ON DELETE SET NULL;
                END IF;
            END $$;

            ALTER TABLE "DiagramViews" ADD COLUMN IF NOT EXISTS "Status" character varying(32) NOT NULL DEFAULT 'Draft';
            ALTER TABLE "DiagramViews" ADD COLUMN IF NOT EXISTS "IsLocked" boolean NOT NULL DEFAULT false;
            ALTER TABLE "DiagramViews" ADD COLUMN IF NOT EXISTS "UpdatedAt" timestamp with time zone NOT NULL DEFAULT NOW();
            ALTER TABLE "DiagramViews" ADD COLUMN IF NOT EXISTS "UpdatedByUserId" uuid;
            DO $$
            BEGIN
                IF NOT EXISTS (
                    SELECT 1 FROM pg_constraint WHERE conname = 'FK_DiagramViews_Users_UpdatedByUserId'
                ) THEN
                    ALTER TABLE "DiagramViews"
                    ADD CONSTRAINT "FK_DiagramViews_Users_UpdatedByUserId"
                    FOREIGN KEY ("UpdatedByUserId") REFERENCES "Users" ("Id") ON DELETE SET NULL;
                END IF;
            END $$;
            """, ct);
}
