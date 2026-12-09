using EaTool.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Data;

public sealed class EaToolDbContext : DbContext
{
    public EaToolDbContext(DbContextOptions<EaToolDbContext> options) : base(options)
    {
    }

    public Guid? ActiveTenantId { get; set; }

    public IQueryable<TenantMembership> ActiveTenantMemberships => TenantMemberships.Where(m => Tenants.Any(t => t.Id == m.TenantId && t.IsActive));
    public IQueryable<ModelElement> AuthoredElements => ModelElements.Where(e => e.CatalogEntryId == null);
    public DbSet<CatalogEntry> CatalogEntries => Set<CatalogEntry>();
    public DbSet<CatalogVersion> CatalogVersions => Set<CatalogVersion>();
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<TenantMembership> TenantMemberships => Set<TenantMembership>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Team> Teams => Set<Team>();
    public DbSet<TeamMember> TeamMembers => Set<TeamMember>();
    public DbSet<UserInvitation> UserInvitations => Set<UserInvitation>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<UserSession> UserSessions => Set<UserSession>();
    public DbSet<EmailOutboxMessage> EmailOutboxMessages => Set<EmailOutboxMessage>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectTeamShare> ProjectTeamShares => Set<ProjectTeamShare>();
    public DbSet<ModelRoot> ModelRoots => Set<ModelRoot>();
    public DbSet<Package> Packages => Set<Package>();
    public DbSet<ModelElement> ModelElements => Set<ModelElement>();
    public DbSet<ElementTag> ElementTags => Set<ElementTag>();
    public DbSet<ModelRelationship> ModelRelationships => Set<ModelRelationship>();
    public DbSet<RelationshipExchangedObject> RelationshipExchangedObjects => Set<RelationshipExchangedObject>();
    public DbSet<DiagramView> DiagramViews => Set<DiagramView>();
    public DbSet<Viewpoint> Viewpoints => Set<Viewpoint>();
    public DbSet<ViewNode> ViewNodes => Set<ViewNode>();
    public DbSet<ViewEdge> ViewEdges => Set<ViewEdge>();
    public DbSet<ModelComment> ModelComments => Set<ModelComment>();
    public DbSet<PendingCommentNotification> PendingCommentNotifications => Set<PendingCommentNotification>();
    public DbSet<InboxNotification> InboxNotifications => Set<InboxNotification>();
    public DbSet<ModelChatThread> ModelChatThreads => Set<ModelChatThread>();
    public DbSet<ModelChatMessage> ModelChatMessages => Set<ModelChatMessage>();
    public DbSet<AiProviderConfig> AiProviderConfigs => Set<AiProviderConfig>();
    public DbSet<AiEnabledModel> AiEnabledModels => Set<AiEnabledModel>();
    public DbSet<PersonalAccessToken> PersonalAccessTokens => Set<PersonalAccessToken>();
    public DbSet<PortfolioConfig> PortfolioConfigs => Set<PortfolioConfig>();
    public DbSet<PortfolioCriterion> PortfolioCriteria => Set<PortfolioCriterion>();
    public DbSet<ApplicationAssessment> ApplicationAssessments => Set<ApplicationAssessment>();
    public DbSet<ApplicationCriterionScore> ApplicationCriterionScores => Set<ApplicationCriterionScore>();
    public DbSet<ApplicationPlateauStatus> ApplicationPlateauStatuses => Set<ApplicationPlateauStatus>();
    public DbSet<ApplicationExceptionRecord> ApplicationExceptions => Set<ApplicationExceptionRecord>();
    public DbSet<ApplicationSuccessionRecord> ApplicationSuccessions => Set<ApplicationSuccessionRecord>();
    public DbSet<CapabilityAssessment> CapabilityAssessments => Set<CapabilityAssessment>();
    public DbSet<CapabilityPlateauDecision> CapabilityPlateauDecisions => Set<CapabilityPlateauDecision>();
    public DbSet<PortfolioHistoryEntry> PortfolioHistoryEntries => Set<PortfolioHistoryEntry>();
    public DbSet<SynchronizationPoint> SynchronizationPoints => Set<SynchronizationPoint>();
    public DbSet<SynchronizationPointCriterion> SynchronizationPointCriteria => Set<SynchronizationPointCriterion>();

    public async Task<Guid> EnsureTenantMembershipAsync(Guid teamId, Guid userId, CancellationToken ct)
    {
        var tenantId = await Teams.Where(t => t.Id == teamId).Select(t => t.TenantId).SingleAsync(ct);
        if (!await TenantMemberships.AnyAsync(m => m.TenantId == tenantId && m.UserId == userId, ct))
        {
            TenantMemberships.Add(new TenantMembership { TenantId = tenantId, UserId = userId });
        }
        return tenantId;
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Tenant>().Property(t => t.IsActive).HasDefaultValue(true);
        modelBuilder.Entity<Tenant>().Property(t => t.Name).HasMaxLength(200).IsRequired();
        modelBuilder.Entity<TenantMembership>(entity =>
        {
            entity.HasKey(m => new { m.TenantId, m.UserId });
            entity.HasOne<Tenant>().WithMany().HasForeignKey(m => m.TenantId);
            entity.HasOne<AppUser>().WithMany().HasForeignKey(m => m.UserId);
        });

        modelBuilder.Entity<AppUser>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Email).HasMaxLength(256).IsRequired();
            entity.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.PasswordHash).IsRequired();
            entity.Property(x => x.IsSuperAdmin).HasDefaultValue(false);
            entity.Property(x => x.IsActive).HasDefaultValue(true);
            entity.Property(x => x.AiAudience).HasMaxLength(32).IsRequired().HasDefaultValue(AiAudiences.Default);
            entity.HasIndex(x => x.Email).IsUnique();
        });

        modelBuilder.Entity<Team>(entity =>
        {
            entity.HasQueryFilter(x => ActiveTenantId == null || x.TenantId == ActiveTenantId);
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Description).IsRequired();
            entity.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
            entity.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId);
        });

        modelBuilder.Entity<TeamMember>(entity =>
        {
            entity.HasQueryFilter(x => ActiveTenantId == null || x.TenantId == ActiveTenantId);
            entity.HasKey(x => new { x.TeamId, x.UserId });
            entity.HasOne<TenantMembership>().WithMany().HasForeignKey(x => new { x.TenantId, x.UserId })
                .OnDelete(DeleteBehavior.Restrict);
            entity.Property(x => x.Role).HasMaxLength(32).IsRequired();
            entity.HasIndex(x => x.UserId);

            entity.HasOne(x => x.Team)
                .WithMany(t => t.Members)
                .HasForeignKey(x => new { x.TenantId, x.TeamId })
                .HasPrincipalKey(x => new { x.TenantId, x.Id })
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.User)
                .WithMany(u => u.TeamMemberships)
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserInvitation>(entity =>
        {
            entity.HasQueryFilter(x => ActiveTenantId == null || x.Team!.TenantId == ActiveTenantId);
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Email).HasMaxLength(256).IsRequired();
            entity.Property(x => x.Role).HasMaxLength(32).IsRequired();
            entity.Property(x => x.TokenHash).HasMaxLength(128).IsRequired();
            entity.HasIndex(x => x.TokenHash).IsUnique();
            entity.HasIndex(x => new { x.TeamId, x.Email });

            entity.HasOne(x => x.Team)
                .WithMany(t => t.Invitations)
                .HasForeignKey(x => x.TeamId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.InvitedByUser)
                .WithMany()
                .HasForeignKey(x => x.InvitedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PasswordResetToken>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.TokenHash).HasMaxLength(128).IsRequired();
            entity.HasIndex(x => x.TokenHash).IsUnique();
            entity.HasIndex(x => x.UserId);

            entity.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserSession>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.RefreshTokenHash).HasMaxLength(128).IsRequired();
            entity.HasIndex(x => x.RefreshTokenHash).IsUnique();
            entity.HasIndex(x => x.UserId);

            entity.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EmailOutboxMessage>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ToEmail).HasMaxLength(256).IsRequired();
            entity.Property(x => x.ToName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Subject).HasMaxLength(300).IsRequired();
            entity.Property(x => x.HtmlBody).IsRequired();
            entity.Property(x => x.TextBody).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
            entity.Property(x => x.LockedBy).HasMaxLength(128);
            entity.HasIndex(x => new { x.Status, x.NextAttemptAt }).HasDatabaseName("IX_EmailOutboxMessages_Dispatch");
            entity.HasIndex(x => new { x.Status, x.LockedUntil }).HasDatabaseName("IX_EmailOutboxMessages_Lease");
        });

        modelBuilder.Entity<Project>(entity =>
        {
            entity.HasQueryFilter(x => ActiveTenantId == null || x.TenantId == ActiveTenantId);
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Description).IsRequired();
            entity.HasIndex(x => x.TeamId);
            entity.HasOne(x => x.Team)
                .WithMany(t => t.Projects)
                .HasForeignKey(x => new { x.TenantId, x.TeamId })
                .HasPrincipalKey(x => new { x.TenantId, x.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.CreatedByUser)
                .WithMany()
                .HasForeignKey(x => x.CreatedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProjectTeamShare>(entity =>
        {
            entity.HasQueryFilter(x => ActiveTenantId == null || x.TenantId == ActiveTenantId);
            entity.HasKey(x => new { x.ProjectId, x.TeamId });
            entity.Property(x => x.Role).HasMaxLength(32).IsRequired();
            entity.HasIndex(x => x.TeamId);

            entity.HasOne(x => x.Project)
                .WithMany(p => p.TeamShares)
                .HasForeignKey(x => new { x.TenantId, x.ProjectId })
                .HasPrincipalKey(x => new { x.TenantId, x.Id })
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Team)
                .WithMany()
                .HasForeignKey(x => new { x.TenantId, x.TeamId })
                .HasPrincipalKey(x => new { x.TenantId, x.Id })
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.GrantedByUser)
                .WithMany()
                .HasForeignKey(x => x.GrantedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ModelRoot>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Notation).HasMaxLength(50).IsRequired();
            entity.HasIndex(x => x.ProjectId);
            entity.HasOne(x => x.Project)
                .WithMany(p => p.ModelRoots)
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Package>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Description).IsRequired();
            entity.HasIndex(x => x.ProjectId);
            entity.HasIndex(x => x.ModelRootId);
            entity.HasIndex(x => x.ParentPackageId);
            entity.HasIndex(x => x.OwnerTeamId);

            entity.HasOne(x => x.Project)
                .WithMany(p => p.Packages)
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.ModelRoot)
                .WithMany(m => m.Packages)
                .HasForeignKey(x => x.ModelRootId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.ParentPackage)
                .WithMany(p => p.ChildPackages)
                .HasForeignKey(x => x.ParentPackageId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.OwnerTeam)
                .WithMany()
                .HasForeignKey(x => x.OwnerTeamId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<CatalogEntry>(entity =>
        {
            entity.HasIndex(x => x.SourceElementId).IsUnique();
            entity.HasIndex(x => new { x.TenantId, x.GlossaryKey }).IsUnique();
            entity.Property(x => x.Version).IsConcurrencyToken();
            entity.Property(x => x.Deprecated).IsConcurrencyToken();
            entity.HasOne<Project>().WithMany().HasForeignKey(x => new { x.TenantId, x.ProjectId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ModelElement>().WithMany().HasForeignKey(x => new { x.ProjectId, x.SourceElementId })
                .HasPrincipalKey(e => new { e.ProjectId, e.Id }).OnDelete(DeleteBehavior.Restrict);
            entity.HasMany(x => x.Versions).WithOne().HasForeignKey(v => v.EntryId);
        });
        modelBuilder.Entity<CatalogVersion>().Property(e => e.Owner).HasMaxLength(300);
        modelBuilder.Entity<CatalogVersion>().Property(e => e.StandardStatus).HasMaxLength(32);
        modelBuilder.Entity<CatalogVersion>().Property(e => e.StrategicRecommendation).HasMaxLength(32);
        modelBuilder.Entity<CatalogVersion>().Property(e => e.CapabilityDomainRole).HasMaxLength(32);
        modelBuilder.Entity<CatalogVersion>().Property(e => e.CapabilityDifferentiation).HasMaxLength(32);
        modelBuilder.Entity<ModelElement>().Property(e => e.CatalogOwner).HasMaxLength(300);
        modelBuilder.Entity<ModelElement>().Property(e => e.CatalogStandardStatus).HasMaxLength(32);
        modelBuilder.Entity<ModelElement>().Property(e => e.CatalogStrategicRecommendation).HasMaxLength(32);
        modelBuilder.Entity<ModelElement>().Property(e => e.CatalogCapabilityDomainRole).HasMaxLength(32);
        modelBuilder.Entity<ModelElement>().Property(e => e.CatalogCapabilityDifferentiation).HasMaxLength(32);
        modelBuilder.Entity<CatalogVersion>().Property(e => e.DataClassification).HasMaxLength(32);
        modelBuilder.Entity<CatalogVersion>().Property(e => e.DataGranularity).HasMaxLength(32);
        modelBuilder.Entity<ModelElement>().Property(e => e.CatalogDataClassification).HasMaxLength(32);
        modelBuilder.Entity<ModelElement>().Property(e => e.CatalogDataGranularity).HasMaxLength(32);
        modelBuilder.Entity<CatalogVersion>().HasKey(v => new { v.EntryId, v.Number });
        modelBuilder.Entity<ModelElement>(entity =>
        {
            entity.HasIndex(e => new { e.ProjectId, e.CatalogEntryId }).IsUnique();
            entity.HasOne<CatalogEntry>().WithMany().HasForeignKey(e => new { e.CatalogTenantId, e.CatalogEntryId })
                .HasPrincipalKey(e => new { e.TenantId, e.Id }).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Project>().WithMany().HasForeignKey(e => new { e.CatalogTenantId, e.ProjectId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
            entity.ToTable(t => t.HasCheckConstraint("CK_ModelElements_CatalogBinding",
                """("CatalogTenantId" IS NULL) = ("CatalogEntryId" IS NULL)"""));
            entity.HasKey(x => x.Id);
            entity.Property(x => x.TechnologyAnnualCost).HasPrecision(18, 2);
            entity.Property(x => x.ElementType).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(300).IsRequired();
            entity.Property(x => x.Alias).HasMaxLength(150).IsRequired();
            entity.Property(x => x.Description).IsRequired();
            entity.Property(x => x.Notes).IsRequired();
            entity.Property(x => x.ExternalUrl).HasMaxLength(2048);
            entity.Property(x => x.Stereotype).HasMaxLength(100);
            entity.Property(x => x.BpmnEventDefinition).HasMaxLength(30);
            entity.Property(x => x.BpmnLoopCharacteristic).HasMaxLength(30);
            entity.Property(x => x.BpmnDataState).HasMaxLength(100);
            entity.Property(x => x.TechnologyStandardStatus).HasMaxLength(32);
            entity.Property(x => x.DataGranularity).HasMaxLength(32);
            entity.Property(x => x.DataClassification).HasMaxLength(32);
            entity.Property(x => x.DataSensitiveCategory).HasMaxLength(200);
            entity.Property(x => x.DataLegalBasis).HasMaxLength(32);
            entity.Property(x => x.DataRetentionTrigger).HasMaxLength(300);
            entity.Property(x => x.DataDeletionMechanism).HasMaxLength(500);
            entity.Property(x => x.DataResidency).HasMaxLength(32);
            entity.Property(x => x.DataConfidentiality).HasMaxLength(32);
            entity.Property(x => x.DataIntegrity).HasMaxLength(32);
            entity.Property(x => x.DataAvailability).HasMaxLength(32);
            entity.HasIndex(x => x.ProjectId);
            entity.HasIndex(x => x.PackageId);
            entity.HasIndex(x => x.DataSystemOfRecordElementId);

            entity.HasOne(x => x.DataStewardUser)
                .WithMany()
                .HasForeignKey(x => x.DataStewardUserId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(x => x.DataSystemOfRecordElement)
                .WithMany()
                .HasForeignKey(x => x.DataSystemOfRecordElementId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(x => x.Project)
                .WithMany(p => p.Elements)
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Package)
                .WithMany(p => p.Elements)
                .HasForeignKey(x => x.PackageId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.LastReviewedByUser)
                .WithMany()
                .HasForeignKey(x => x.LastReviewedByUserId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(x => x.OwnerUserId);
            entity.HasIndex(x => new { x.ProjectId, x.OwnerUserId });
            entity.HasOne(x => x.OwnerUser)
                .WithMany()
                .HasForeignKey(x => x.OwnerUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ElementTag>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Key).HasMaxLength(150).IsRequired();
            entity.Property(x => x.Value).IsRequired();
            entity.HasIndex(x => x.ElementId);

            entity.HasOne(x => x.Element)
                .WithMany(e => e.Tags)
                .HasForeignKey(x => x.ElementId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ModelRelationship>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_ModelRelationships_SourceEndpoint",
                    "(\"SourceElementId\" IS NULL) <> (\"SourceRelationshipId\" IS NULL)");
                table.HasCheckConstraint("CK_ModelRelationships_TargetEndpoint",
                    "(\"TargetElementId\" IS NULL) <> (\"TargetRelationshipId\" IS NULL)");
                table.HasCheckConstraint("CK_ModelRelationships_NotBetweenRelationships",
                    "\"SourceRelationshipId\" IS NULL OR \"TargetRelationshipId\" IS NULL");
            });
            entity.HasOne(x => x.SourceRelationship).WithMany()
                .HasForeignKey(x => x.SourceRelationshipId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.TargetRelationship).WithMany()
                .HasForeignKey(x => x.TargetRelationshipId).OnDelete(DeleteBehavior.Cascade);
            entity.Property(x => x.RelationshipType).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Description).IsRequired();
            entity.Property(x => x.AccessType).HasMaxLength(20);
            entity.Property(x => x.InfluenceModifier).HasMaxLength(20);
            entity.Property(x => x.SourceMultiplicity).HasMaxLength(40);
            entity.Property(x => x.TargetMultiplicity).HasMaxLength(40);
            entity.Property(x => x.SourceRole).HasMaxLength(100);
            entity.Property(x => x.TargetRole).HasMaxLength(100);
            entity.Property(x => x.Stereotype).HasMaxLength(100);
            entity.Property(x => x.ConditionExpression).HasMaxLength(500);
            entity.Property(x => x.CrudFlags).HasMaxLength(4);
            entity.HasIndex(x => x.ProjectId);
            entity.HasIndex(x => x.SourceElementId);
            entity.HasIndex(x => x.TargetElementId);

            entity.HasOne(x => x.Project)
                .WithMany(p => p.Relationships)
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.SourceElement)
                .WithMany(e => e.OutgoingRelationships)
                .HasForeignKey(x => x.SourceElementId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.TargetElement)
                .WithMany(e => e.IncomingRelationships)
                .HasForeignKey(x => x.TargetElementId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RelationshipExchangedObject>(entity =>
        {
            entity.HasKey(x => new { x.RelationshipId, x.ElementId });
            entity.HasIndex(x => x.ElementId);

            entity.HasOne(x => x.Relationship)
                .WithMany(r => r.ExchangedObjects)
                .HasForeignKey(x => x.RelationshipId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Element)
                .WithMany()
                .HasForeignKey(x => x.ElementId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DiagramView>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ShortCode).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.ViewType).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Description).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(32).IsRequired().HasDefaultValue(ViewStatuses.Draft);
            entity.Property(x => x.IsLocked).HasDefaultValue(false);
            entity.HasIndex(x => x.ShortCode).IsUnique();
            entity.HasIndex(x => x.ProjectId);
            entity.HasIndex(x => x.PackageId);
            entity.HasIndex(x => x.ViewpointId);

            entity.HasOne(x => x.Project)
                .WithMany(p => p.Views)
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Package)
                .WithMany(p => p.Views)
                .HasForeignKey(x => x.PackageId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.UpdatedByUser)
                .WithMany()
                .HasForeignKey(x => x.UpdatedByUserId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(x => x.OwnerUserId);
            entity.HasIndex(x => new { x.ProjectId, x.OwnerUserId });
            entity.HasOne(x => x.OwnerUser)
                .WithMany()
                .HasForeignKey(x => x.OwnerUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Viewpoint>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.NormalizedName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Stakeholders).HasMaxLength(1000).IsRequired();
            entity.Property(x => x.Concerns).HasMaxLength(2000).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(4000).IsRequired();
            entity.HasIndex(x => new { x.TenantId, x.NormalizedName }).IsUnique();
            entity.HasQueryFilter(x => ActiveTenantId == null || x.TenantId == ActiveTenantId);
            entity.HasOne(x => x.Tenant).WithMany().HasForeignKey(x => x.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.UpdatedByUser).WithMany().HasForeignKey(x => x.UpdatedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ViewNode>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.ViewId);
            entity.HasIndex(x => x.ElementId);
            entity.HasIndex(x => new { x.ViewId, x.ElementId });
            entity.HasIndex(x => new { x.ViewId, x.ParentNodeId });

            entity.HasOne(x => x.View)
                .WithMany(v => v.Nodes)
                .HasForeignKey(x => x.ViewId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Element)
                .WithMany(e => e.ViewNodes)
                .HasForeignKey(x => x.ElementId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.ParentNode)
                .WithMany(n => n.ChildNodes)
                .HasForeignKey(x => x.ParentNodeId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ViewEdge>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_ViewEdges_SourceEndpoint",
                    "(\"SourceNodeId\" IS NULL) <> (\"SourceEdgeId\" IS NULL)");
                table.HasCheckConstraint("CK_ViewEdges_TargetEndpoint",
                    "(\"TargetNodeId\" IS NULL) <> (\"TargetEdgeId\" IS NULL)");
                table.HasCheckConstraint("CK_ViewEdges_NotBetweenEdges",
                    "\"SourceEdgeId\" IS NULL OR \"TargetEdgeId\" IS NULL");
            });
            entity.HasOne(x => x.SourceEdge).WithMany()
                .HasForeignKey(x => x.SourceEdgeId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.TargetEdge).WithMany()
                .HasForeignKey(x => x.TargetEdgeId).OnDelete(DeleteBehavior.Cascade);
            entity.Property(x => x.SourceHandle).HasMaxLength(20);
            entity.Property(x => x.TargetHandle).HasMaxLength(20);
            entity.HasIndex(x => x.ViewId);
            entity.HasIndex(x => x.RelationshipId);
            entity.HasIndex(x => new { x.ViewId, x.RelationshipId, x.SourceNodeId, x.TargetNodeId });

            entity.HasOne(x => x.View)
                .WithMany(v => v.Edges)
                .HasForeignKey(x => x.ViewId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Relationship)
                .WithMany(r => r.ViewEdges)
                .HasForeignKey(x => x.RelationshipId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.SourceNode)
                .WithMany(n => n.OutgoingEdges)
                .HasForeignKey(x => x.SourceNodeId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.TargetNode)
                .WithMany(n => n.IncomingEdges)
                .HasForeignKey(x => x.TargetNodeId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ModelComment>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.TargetType).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Body).HasMaxLength(4000).IsRequired();
            entity.Property(x => x.IsResolved).HasDefaultValue(false);
            entity.HasIndex(x => x.ProjectId);
            entity.HasIndex(x => new { x.ProjectId, x.TargetType, x.TargetId })
                .HasDatabaseName("IX_ModelComments_Project_Target");
            entity.HasIndex(x => x.ParentCommentId);

            entity.HasOne(x => x.Project)
                .WithMany(p => p.Comments)
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.ParentComment)
                .WithMany(c => c.Replies)
                .HasForeignKey(x => x.ParentCommentId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.AuthorUser)
                .WithMany()
                .HasForeignKey(x => x.AuthorUserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.ResolvedByUser)
                .WithMany()
                .HasForeignKey(x => x.ResolvedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PendingCommentNotification>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Reason).HasMaxLength(32).IsRequired();
            entity.HasIndex(x => new { x.CommentId, x.RecipientUserId })
                .IsUnique()
                .HasDatabaseName("IX_PendingCommentNotifications_Comment_Recipient");
            entity.HasIndex(x => new { x.ProcessedAt, x.ScheduledSendAt })
                .HasDatabaseName("IX_PendingCommentNotifications_Due");
            entity.HasIndex(x => new { x.RecipientUserId, x.ProjectId, x.ProcessedAt })
                .HasDatabaseName("IX_PendingCommentNotifications_Recipient_Project");

            entity.HasOne(x => x.Project)
                .WithMany()
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Comment)
                .WithMany()
                .HasForeignKey(x => x.CommentId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.RecipientUser)
                .WithMany()
                .HasForeignKey(x => x.RecipientUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<InboxNotification>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Reason).HasMaxLength(32).IsRequired();
            entity.HasIndex(x => new { x.CommentId, x.RecipientUserId })
                .IsUnique()
                .HasDatabaseName("IX_InboxNotifications_Comment_Recipient");
            entity.HasIndex(x => new { x.RecipientUserId, x.ReadAt, x.CreatedAt })
                .HasDatabaseName("IX_InboxNotifications_Recipient_Read");
            entity.HasIndex(x => x.ProjectId)
                .HasDatabaseName("IX_InboxNotifications_Project");

            entity.HasOne(x => x.Project)
                .WithMany()
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            // Restrict: comments are removed through CommentCleanupHelper, which deletes the inbox rows first.
            entity.HasOne(x => x.Comment)
                .WithMany()
                .HasForeignKey(x => x.CommentId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.RecipientUser)
                .WithMany()
                .HasForeignKey(x => x.RecipientUserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.ActorUser)
                .WithMany()
                .HasForeignKey(x => x.ActorUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ModelChatThread>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Title).HasMaxLength(200).IsRequired();
            entity.Property(x => x.AllowMutations).HasDefaultValue(true);
            entity.Property(x => x.PreferredProvider).HasMaxLength(40);
            entity.Property(x => x.PreferredModelId).HasMaxLength(160);
            entity.Property(x => x.ReasoningEffort).HasMaxLength(32);
            entity.Property(x => x.AiAudience).HasMaxLength(32);
            entity.HasIndex(x => new { x.ProjectId, x.UserId, x.UpdatedAt })
                .HasDatabaseName("IX_ModelChatThreads_Project_User_Updated");
            entity.HasIndex(x => new { x.TenantId, x.UserId, x.UpdatedAt })
                .HasDatabaseName("IX_ModelChatThreads_Tenant_User_Updated");
            entity.HasQueryFilter(x => ActiveTenantId == null || x.TenantId == ActiveTenantId);

            entity.HasOne(x => x.Project)
                .WithMany(p => p.ChatThreads)
                .HasForeignKey(x => x.ProjectId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ModelChatMessage>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Role).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Content).IsRequired();
            entity.Property(x => x.ModelLabel).HasMaxLength(200);
            entity.HasIndex(x => new { x.ThreadId, x.CreatedAt })
                .HasDatabaseName("IX_ModelChatMessages_Thread_Created");

            entity.HasOne(x => x.Thread)
                .WithMany(t => t.Messages)
                .HasForeignKey(x => x.ThreadId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AiProviderConfig>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Provider).HasMaxLength(40).IsRequired();
            entity.Property(x => x.EncryptedApiKey).IsRequired();
            entity.Property(x => x.ApiKeyHint).HasMaxLength(64).IsRequired();
            entity.Property(x => x.IsEnabled).HasDefaultValue(true);
            entity.HasIndex(x => x.Provider).IsUnique();
        });

        modelBuilder.Entity<AiEnabledModel>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Provider).HasMaxLength(40).IsRequired();
            entity.Property(x => x.ModelId).HasMaxLength(160).IsRequired();
            entity.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
            entity.HasIndex(x => new { x.Provider, x.ModelId }).IsUnique();
            entity.HasIndex(x => x.ProviderConfigId);

            entity.HasOne(x => x.ProviderConfig)
                .WithMany(p => p.EnabledModels)
                .HasForeignKey(x => x.ProviderConfigId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PersonalAccessToken>(entity =>
        {
            entity.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
            entity.HasQueryFilter(x => ActiveTenantId == null || x.TenantId == ActiveTenantId);
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.Property(x => x.TokenHash).HasMaxLength(128).IsRequired();
            entity.Property(x => x.TokenHint).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Scopes).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => x.TokenHash).IsUnique();
            entity.HasIndex(x => new { x.UserId, x.CreatedAt })
                .HasDatabaseName("IX_PersonalAccessTokens_User_Created");
            entity.HasIndex(x => x.ScopedProjectId);

            entity.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.ScopedProject)
                .WithMany()
                .HasForeignKey(x => x.ScopedProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.RevokedByUser)
                .WithMany()
                .HasForeignKey(x => x.RevokedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PortfolioConfig>(entity =>
        {
            entity.HasKey(x => x.ProjectId);
            entity.Property(x => x.BusinessThreshold).HasPrecision(6, 4);
            entity.Property(x => x.TechnicalThreshold).HasPrecision(6, 4);
            entity.Property(x => x.InvestLabel).HasMaxLength(80).IsRequired();
            entity.Property(x => x.MigrateLabel).HasMaxLength(80).IsRequired();
            entity.Property(x => x.SustainLabel).HasMaxLength(80).IsRequired();
            entity.Property(x => x.RetireLabel).HasMaxLength(80).IsRequired();
            entity.Property(x => x.InvestBgColor).HasMaxLength(16).IsRequired();
            entity.Property(x => x.InvestPointColor).HasMaxLength(16).IsRequired();
            entity.Property(x => x.MigrateBgColor).HasMaxLength(16).IsRequired();
            entity.Property(x => x.MigratePointColor).HasMaxLength(16).IsRequired();
            entity.Property(x => x.SustainBgColor).HasMaxLength(16).IsRequired();
            entity.Property(x => x.SustainPointColor).HasMaxLength(16).IsRequired();
            entity.Property(x => x.RetireBgColor).HasMaxLength(16).IsRequired();
            entity.Property(x => x.RetirePointColor).HasMaxLength(16).IsRequired();
            entity.Property(x => x.DefaultSizeProperty).HasMaxLength(40).IsRequired();
            entity.Property(x => x.DefaultColorProperty).HasMaxLength(40).IsRequired();
            entity.Property(x => x.CurrencyCode).HasMaxLength(10).IsRequired();
            entity.HasIndex(x => x.ActivePlateauElementId);

            entity.HasOne(x => x.Project)
                .WithOne(p => p.PortfolioConfig)
                .HasForeignKey<PortfolioConfig>(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.ActivePlateauElement)
                .WithMany()
                .HasForeignKey(x => x.ActivePlateauElementId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(x => x.UpdatedByUser)
                .WithMany()
                .HasForeignKey(x => x.UpdatedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<PortfolioCriterion>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Dimension).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(1000).IsRequired();
            entity.Property(x => x.Weight).HasPrecision(10, 4);
            entity.HasIndex(x => new { x.ProjectId, x.Dimension, x.SortOrder })
                .HasDatabaseName("IX_PortfolioCriteria_Project_Dimension_Sort");

            entity.HasOne(x => x.Project)
                .WithMany(p => p.PortfolioCriteria)
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ApplicationAssessment>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ManualRecommendation).HasMaxLength(32);
            entity.Property(x => x.ManualJustification).HasMaxLength(2000).IsRequired();
            entity.Property(x => x.AnnualOperatingCost).HasPrecision(18, 2);
            entity.Property(x => x.BusinessCriticality).HasMaxLength(32);
            entity.Property(x => x.LifecycleStatus).HasMaxLength(32);
            entity.Property(x => x.OrganizationalUnit).HasMaxLength(200).IsRequired();
            entity.Property(x => x.ApplicationCategory).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Owner).HasMaxLength(200).IsRequired();
            entity.Property(x => x.RetiredWithoutSuccessor).HasDefaultValue(false);
            entity.HasIndex(x => x.ProjectId);
            entity.HasIndex(x => x.ElementId).IsUnique();

            entity.HasOne(x => x.Project)
                .WithMany(p => p.ApplicationAssessments)
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Element)
                .WithOne()
                .HasForeignKey<ApplicationAssessment>(x => x.ElementId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.ManualUpdatedByUser)
                .WithMany()
                .HasForeignKey(x => x.ManualUpdatedByUserId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(x => x.LastAssessedByUser)
                .WithMany()
                .HasForeignKey(x => x.LastAssessedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ApplicationCriterionScore>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.AssessmentId, x.CriterionId }).IsUnique();
            entity.HasIndex(x => x.CriterionId);

            entity.HasOne(x => x.Assessment)
                .WithMany(a => a.CriterionScores)
                .HasForeignKey(x => x.AssessmentId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Criterion)
                .WithMany(c => c.Scores)
                .HasForeignKey(x => x.CriterionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ApplicationPlateauStatus>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.TargetStatus).HasMaxLength(32).IsRequired();
            entity.HasIndex(x => new { x.ProjectId, x.ElementId, x.PlateauElementId })
                .IsUnique()
                .HasDatabaseName("IX_ApplicationPlateauStatuses_Project_Element_Plateau");
            entity.HasIndex(x => x.ElementId);
            entity.HasIndex(x => x.PlateauElementId);

            entity.HasOne(x => x.Project)
                .WithMany(p => p.ApplicationPlateauStatuses)
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Element)
                .WithMany()
                .HasForeignKey(x => x.ElementId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.PlateauElement)
                .WithMany()
                .HasForeignKey(x => x.PlateauElementId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.UpdatedByUser)
                .WithMany()
                .HasForeignKey(x => x.UpdatedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ApplicationSuccessionRecord>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Scope).HasMaxLength(500).IsRequired();
            entity.HasIndex(x => new { x.ProjectId, x.PredecessorElementId, x.SuccessorElementId })
                .IsUnique()
                .HasDatabaseName("IX_ApplicationSuccessions_Project_Predecessor_Successor");
            entity.HasIndex(x => new { x.ProjectId, x.PredecessorElementId })
                .HasDatabaseName("IX_ApplicationSuccessions_Project_Predecessor");
            entity.HasIndex(x => new { x.ProjectId, x.SuccessorElementId })
                .HasDatabaseName("IX_ApplicationSuccessions_Project_Successor");

            entity.HasOne(x => x.Project)
                .WithMany(p => p.ApplicationSuccessions)
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.PredecessorElement)
                .WithMany()
                .HasForeignKey(x => x.PredecessorElementId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.SuccessorElement)
                .WithMany()
                .HasForeignKey(x => x.SuccessorElementId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.CreatedByUser)
                .WithMany()
                .HasForeignKey(x => x.CreatedByUserId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(x => x.UpdatedByUser)
                .WithMany()
                .HasForeignKey(x => x.UpdatedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ApplicationExceptionRecord>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Title).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Rationale).HasMaxLength(2000).IsRequired();
            entity.HasIndex(x => new { x.ProjectId, x.ElementId })
                .HasDatabaseName("IX_ApplicationExceptions_Project_Element");
            entity.HasIndex(x => x.LinkedElementId);

            entity.HasOne(x => x.Project)
                .WithMany(p => p.ApplicationExceptions)
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Element)
                .WithMany()
                .HasForeignKey(x => x.ElementId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.LinkedElement)
                .WithMany()
                .HasForeignKey(x => x.LinkedElementId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(x => x.CreatedByUser)
                .WithMany()
                .HasForeignKey(x => x.CreatedByUserId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(x => x.UpdatedByUser)
                .WithMany()
                .HasForeignKey(x => x.UpdatedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<PortfolioHistoryEntry>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ElementTitleSnapshot).HasMaxLength(300).IsRequired();
            entity.Property(x => x.ChangeType).HasMaxLength(40).IsRequired();
            entity.Property(x => x.ChangedByDisplayName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Summary).HasMaxLength(600).IsRequired();
            entity.Property(x => x.PreviousValueJson).IsRequired();
            entity.Property(x => x.NewValueJson).IsRequired();
            entity.Property(x => x.Justification).HasMaxLength(2000);
            entity.HasIndex(x => new { x.ProjectId, x.ChangedAt })
                .HasDatabaseName("IX_PortfolioHistory_Project_ChangedAt");
            entity.HasIndex(x => new { x.ProjectId, x.ElementId, x.ChangedAt })
                .HasDatabaseName("IX_PortfolioHistory_Project_Element_ChangedAt");

            entity.HasOne(x => x.Project)
                .WithMany(p => p.PortfolioHistoryEntries)
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Element)
                .WithMany()
                .HasForeignKey(x => x.ElementId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(x => x.ChangedByUser)
                .WithMany()
                .HasForeignKey(x => x.ChangedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<SynchronizationPoint>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ApproverName).HasMaxLength(200).IsRequired();
            entity.HasIndex(x => x.ElementId).IsUnique();
            entity.HasIndex(x => x.ProjectId);
            entity.HasIndex(x => x.SourcePlateauElementId);
            entity.HasIndex(x => x.TargetPlateauElementId);

            entity.HasOne(x => x.Project)
                .WithMany(p => p.SynchronizationPoints)
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Element)
                .WithMany()
                .HasForeignKey(x => x.ElementId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.SourcePlateauElement)
                .WithMany()
                .HasForeignKey(x => x.SourcePlateauElementId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.TargetPlateauElement)
                .WithMany()
                .HasForeignKey(x => x.TargetPlateauElementId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.ApproverUser)
                .WithMany()
                .HasForeignKey(x => x.ApproverUserId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(x => x.UpdatedByUser)
                .WithMany()
                .HasForeignKey(x => x.UpdatedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<SynchronizationPointCriterion>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Condition).HasMaxLength(1000).IsRequired();
            entity.Property(x => x.ResponsibleName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.AcceptanceNote).HasMaxLength(2000).IsRequired();
            entity.Property(x => x.ConfirmedByDisplayNameSnapshot).HasMaxLength(200).IsRequired();
            entity.HasIndex(x => new { x.SynchronizationPointId, x.SortOrder });
            entity.HasIndex(x => x.ProjectId);
            entity.HasIndex(x => x.DeliverableElementId);

            entity.HasOne(x => x.SynchronizationPoint)
                .WithMany(p => p.Criteria)
                .HasForeignKey(x => x.SynchronizationPointId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Project)
                .WithMany()
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.ResponsibleTeam)
                .WithMany()
                .HasForeignKey(x => x.ResponsibleTeamId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(x => x.ResponsibleUser)
                .WithMany()
                .HasForeignKey(x => x.ResponsibleUserId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(x => x.DeliverableElement)
                .WithMany()
                .HasForeignKey(x => x.DeliverableElementId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(x => x.ConfirmedByUser)
                .WithMany()
                .HasForeignKey(x => x.ConfirmedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<CapabilityAssessment>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.DomainRole).HasMaxLength(32);
            entity.Property(x => x.Differentiation).HasMaxLength(32);
            entity.Property(x => x.PaceLayer).HasMaxLength(32);
            entity.Property(x => x.SourcingStrategy).HasMaxLength(32);
            entity.HasIndex(x => x.ProjectId);
            entity.HasIndex(x => x.ElementId).IsUnique();

            entity.HasOne(x => x.Project)
                .WithMany(p => p.CapabilityAssessments)
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Element)
                .WithOne()
                .HasForeignKey<CapabilityAssessment>(x => x.ElementId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.LastAssessedByUser)
                .WithMany()
                .HasForeignKey(x => x.LastAssessedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<CapabilityPlateauDecision>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Decision).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Rationale).HasMaxLength(2000).IsRequired();
            entity.HasIndex(x => new { x.ProjectId, x.ElementId, x.PlateauElementId })
                .IsUnique()
                .HasDatabaseName("IX_CapabilityPlateauDecisions_Project_Element_Plateau");
            entity.HasIndex(x => x.ElementId);
            entity.HasIndex(x => x.PlateauElementId);

            entity.HasOne(x => x.Project)
                .WithMany(p => p.CapabilityPlateauDecisions)
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Element)
                .WithMany()
                .HasForeignKey(x => x.ElementId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.PlateauElement)
                .WithMany()
                .HasForeignKey(x => x.PlateauElementId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.UpdatedByUser)
                .WithMany()
                .HasForeignKey(x => x.UpdatedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });
    }
}
