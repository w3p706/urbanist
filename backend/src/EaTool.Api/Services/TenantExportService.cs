using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services;

public sealed record TenantExportResult(
    string FileName,
    byte[] JsonBytes);

public sealed class TenantExportService
{
    private readonly EaToolDbContext _db;
    private readonly ModelExportService _modelExporter;
    private readonly TimeProvider _timeProvider;

    public TenantExportService(
        EaToolDbContext db,
        ModelExportService modelExporter,
        TimeProvider timeProvider)
    {
        _db = db;
        _modelExporter = modelExporter;
        _timeProvider = timeProvider;
    }

    public async Task<TenantExportResult?> ExportAsync(Guid tenantId, CancellationToken ct = default)
    {
        var previousTenantId = _db.ActiveTenantId;
        _db.ActiveTenantId = tenantId;

        try
        {
            await using var tx = _db.Database.IsNpgsql()
                ? await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct)
                : await _db.Database.BeginTransactionAsync(ct);

            var tenant = await _db.Tenants
                .AsNoTracking()
                .SingleOrDefaultAsync(t => t.Id == tenantId, ct);

            if (tenant is null)
            {
                return null;
            }

            var teams = await _db.Teams
                .AsNoTracking()
                .OrderBy(t => t.Name)
                .ThenBy(t => t.Id)
                .Select(t => new TenantArchiveTeam
                {
                    Id = t.Id,
                    Name = t.Name,
                    Description = t.Description ?? string.Empty
                })
                .ToListAsync(ct);

            var members = await (
                from m in _db.TenantMemberships.AsNoTracking()
                join u in _db.Users.AsNoTracking() on m.UserId equals u.Id
                where m.TenantId == tenantId
                orderby u.Email
                select new TenantArchiveMember
                {
                    Id = u.Id,
                    Email = u.Email,
                    DisplayName = u.DisplayName,
                    IsTenantAdmin = m.IsTenantAdmin
                }).ToListAsync(ct);

            var teamMembers = await _db.TeamMembers
                .AsNoTracking()
                .OrderBy(m => m.TeamId)
                .ThenBy(m => m.UserId)
                .Select(m => new TenantArchiveTeamMember
                {
                    TeamId = m.TeamId,
                    UserId = m.UserId,
                    Role = m.Role
                })
                .ToListAsync(ct);

            var shares = await _db.ProjectTeamShares
                .AsNoTracking()
                .OrderBy(s => s.ProjectId)
                .ThenBy(s => s.TeamId)
                .Select(s => new TenantArchiveShare
                {
                    ProjectId = s.ProjectId,
                    TeamId = s.TeamId,
                    Role = s.Role
                })
                .ToListAsync(ct);

            var projects = await _db.Projects
                .AsNoTracking()
                .OrderBy(p => p.Name)
                .ThenBy(p => p.Id)
                .Select(p => new
                {
                    p.Id,
                    p.TeamId,
                    p.Name,
                    p.Description,
                    p.DefaultViewId
                })
                .ToListAsync(ct);

            var projectIds = projects.Select(p => p.Id).ToList();

            var packageOwnershipsByProject = projectIds.Count == 0
                ? new Dictionary<Guid, List<TenantArchivePackageOwnership>>()
                : (await _db.Packages
                    .AsNoTracking()
                    .Where(p => projectIds.Contains(p.ProjectId) && p.OwnerTeamId != null)
                    .OrderBy(p => p.ProjectId)
                    .ThenBy(p => p.Id)
                    .Select(p => new { p.ProjectId, p.Id, TeamId = p.OwnerTeamId!.Value })
                    .ToListAsync(ct))
                    .GroupBy(p => p.ProjectId)
                    .ToDictionary(
                        g => g.Key,
                        g => g.Select(x => new TenantArchivePackageOwnership
                        {
                            PackageId = x.Id,
                            TeamId = x.TeamId
                        }).ToList());

            var customViewpoints = await _db.Viewpoints.AsNoTracking()
                .Where(v => v.TenantId == tenantId).OrderBy(v => v.Name).ToListAsync(ct);

            var catalogEntries = await _db.CatalogEntries
                .AsNoTracking()
                .Include(e => e.Versions)
                .Where(e => e.TenantId == tenantId)
                .OrderBy(e => e.Id)
                .ToListAsync(ct);

            var publisherIds = catalogEntries
                .SelectMany(e => e.Versions)
                .Select(v => v.PublishedBy)
                .Distinct()
                .ToList();

            var publisherEmails = publisherIds.Count == 0
                ? new Dictionary<Guid, string>()
                : await _db.Users
                    .AsNoTracking()
                    .Where(u => publisherIds.Contains(u.Id))
                    .ToDictionaryAsync(u => u.Id, u => u.Email, ct);

            var exportedCatalogEntries = catalogEntries
                .Select(e => new TenantArchiveCatalogEntry
                {
                    Id = e.Id,
                    ProjectId = e.ProjectId,
                    SourceElementId = e.SourceElementId,
                    Category = e.Category,
                    ElementType = e.ElementType,
                    GlossaryKey = e.GlossaryKey,
                    Deprecated = e.Deprecated,
                    Version = e.Version,
                    Versions = e.Versions
                        .OrderBy(v => v.Number)
                        .Select(v => new TenantArchiveCatalogVersion
                        {
                            Number = v.Number,
                            Title = v.Title,
                            Alias = v.Alias ?? string.Empty,
                            Description = v.Description ?? string.Empty,
                            Publisher = v.Publisher,
                            PublishedByEmail = publisherEmails.GetValueOrDefault(v.PublishedBy),
                            PublishedAt = DateTime.SpecifyKind(v.PublishedAt, DateTimeKind.Utc)
                                .ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                            Owner = v.Owner,
                            StandardStatus = v.StandardStatus,
                            StrategicRecommendation = v.StrategicRecommendation,
                            CapabilityDomainRole = v.CapabilityDomainRole,
                            CapabilityDifferentiation = v.CapabilityDifferentiation,
                            CapabilityStrategicImportance = v.CapabilityStrategicImportance,
                            DataClassification = v.DataClassification,
                            DataContainsPersonalData = v.DataContainsPersonalData,
                            DataGranularity = v.DataGranularity
                        })
                        .ToList()
                })
                .ToList();

            var exportedCatalogReferences = await _db.ModelElements
                .AsNoTracking()
                .Where(e => e.CatalogTenantId == tenantId && e.CatalogEntryId != null)
                .OrderBy(e => e.ProjectId)
                .ThenBy(e => e.Id)
                .Select(e => new TenantArchiveCatalogReference
                {
                    ProjectId = e.ProjectId,
                    ElementId = e.Id,
                    CatalogEntryId = e.CatalogEntryId!.Value,
                    CatalogVersion = e.CatalogVersion ?? 1,
                    CatalogDeprecated = e.CatalogDeprecated,
                    CatalogPublisher = e.CatalogPublisher ?? string.Empty,
                    CatalogOwner = e.CatalogOwner,
                    CatalogStandardStatus = e.CatalogStandardStatus,
                    CatalogStrategicRecommendation = e.CatalogStrategicRecommendation,
                    CatalogCapabilityDomainRole = e.CatalogCapabilityDomainRole,
                    CatalogCapabilityDifferentiation = e.CatalogCapabilityDifferentiation,
                    CatalogCapabilityStrategicImportance = e.CatalogCapabilityStrategicImportance,
                    CatalogDataClassification = e.CatalogDataClassification,
                    CatalogDataContainsPersonalData = e.CatalogDataContainsPersonalData,
                    CatalogDataGranularity = e.CatalogDataGranularity
                })
                .ToListAsync(ct);

            var workspaceModels = new List<(Guid Id, Guid TeamId, string Name, string Description, Guid? DefaultViewId, List<TenantArchivePackageOwnership> Ownerships, byte[] ModelJsonBytes)>(projects.Count);
            foreach (var project in projects)
            {
                var model = await _modelExporter.ExportAsync(project.Id, includeUserEmails: true, ct);
                if (model is null) continue;
                var ownerships = packageOwnershipsByProject.GetValueOrDefault(project.Id) ?? [];
                workspaceModels.Add((
                    project.Id,
                    project.TeamId,
                    project.Name,
                    project.Description ?? string.Empty,
                    project.DefaultViewId,
                    ownerships,
                    model.JsonBytes));
            }

            await tx.CommitAsync(ct);

            using var ms = new MemoryStream();
            await using (var writer = new Utf8JsonWriter(ms, new JsonWriterOptions
            {
                Indented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }))
            {
                var serializerOptions = ModelExportMapper.SerializerOptions;

                writer.WriteStartObject();
                writer.WriteString("format", "urbanist-tenant-v1");
                writer.WriteString("schemaVersion", "1.0");

                writer.WritePropertyName("metadata");
                JsonSerializer.Serialize(writer, new TenantArchiveMetadata
                {
                    SourceSystem = "Urbanist",
                    ExportedAt = _timeProvider.GetUtcNow().UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)
                }, serializerOptions);

                writer.WritePropertyName("tenant");
                JsonSerializer.Serialize(writer, new TenantArchiveHeader
                {
                    Id = tenant.Id,
                    Name = tenant.Name,
                    IsActive = tenant.IsActive
                }, serializerOptions);

                writer.WritePropertyName("teams");
                JsonSerializer.Serialize(writer, teams, serializerOptions);

                writer.WritePropertyName("members");
                JsonSerializer.Serialize(writer, members, serializerOptions);

                writer.WritePropertyName("teamMembers");
                JsonSerializer.Serialize(writer, teamMembers, serializerOptions);

                writer.WritePropertyName("shares");
                JsonSerializer.Serialize(writer, shares, serializerOptions);

                writer.WritePropertyName("workspaces");
                writer.WriteStartArray();
                foreach (var ws in workspaceModels)
                {
                    writer.WriteStartObject();
                    writer.WriteString("id", ws.Id);
                    writer.WriteString("teamId", ws.TeamId);
                    writer.WriteString("name", ws.Name);
                    writer.WriteString("description", ws.Description);
                    if (ws.DefaultViewId.HasValue)
                    {
                        writer.WriteString("defaultViewId", ws.DefaultViewId.Value);
                    }
                    if (ws.Ownerships.Count > 0)
                    {
                        writer.WritePropertyName("packageOwnerships");
                        JsonSerializer.Serialize(writer, ws.Ownerships, serializerOptions);
                    }
                    writer.WritePropertyName("model");
                    writer.WriteRawValue(ws.ModelJsonBytes, skipInputValidation: true);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();

                if (customViewpoints.Count > 0)
                {
                    writer.WritePropertyName("viewpoints");
                    JsonSerializer.Serialize(writer, customViewpoints.Select(ViewpointService.ToExport), serializerOptions);
                }

                writer.WritePropertyName("catalogEntries");
                JsonSerializer.Serialize(writer, exportedCatalogEntries, serializerOptions);

                writer.WritePropertyName("catalogReferences");
                JsonSerializer.Serialize(writer, exportedCatalogReferences, serializerOptions);

                writer.WriteEndObject();
            }

            var fileName = $"mandant-{ModelExportService.SanitizeFileName(tenant.Name, "mandant")}.tenant.v1.json";
            return new TenantExportResult(fileName, ms.ToArray());
        }
        finally
        {
            _db.ActiveTenantId = previousTenantId;
        }
    }
}
