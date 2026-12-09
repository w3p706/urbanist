using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using Json.Schema;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services;

public sealed class TenantImportOutcome
{
    public int StatusCode { get; init; }
    public TenantImportResultDto? Result { get; init; }
    public ImportErrorResponse? Error { get; init; }

    public static TenantImportOutcome Created(TenantImportResultDto result) =>
        new() { StatusCode = StatusCodes.Status201Created, Result = result };

    public static TenantImportOutcome Fail(int statusCode, string message, IReadOnlyList<ImportErrorDto> errors) =>
        new() { StatusCode = statusCode, Error = new ImportErrorResponse(message, errors) };
}

public sealed class TenantImportService
{
    private const string SchemaFileName = "urbanist-tenant-v1.schema.json";

    private static readonly JsonSerializerOptions DeserializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly Lazy<JsonSchema> CompiledSchema = new(() => ImportSchemaHelper.LoadSchema(SchemaFileName));

    private static readonly IReadOnlySet<string> AllowedCatalogStandardStatuses = new HashSet<string>(StringComparer.Ordinal)
    {
        "Approved", "Evaluating", "PhasingOut"
    };

    private static readonly IReadOnlySet<string> AllowedCatalogStrategicRecommendations = new HashSet<string>(StringComparer.Ordinal)
    {
        "Recommended", "ExistingUse", "ReplacementPlanned"
    };

    private readonly EaToolDbContext _db;
    private readonly ModelImportService _modelImporter;
    private readonly IPasswordHasher<AppUser> _passwordHasher;
    private readonly CollaborationNotifier _notifier;

    public TenantImportService(
        EaToolDbContext db,
        ModelImportService modelImporter,
        IPasswordHasher<AppUser> passwordHasher,
        CollaborationNotifier notifier)
    {
        _db = db;
        _modelImporter = modelImporter;
        _passwordHasher = passwordHasher;
        _notifier = notifier;
    }

    public async Task<TenantImportOutcome> ImportAsync(
        string rawJson,
        Guid actorUserId,
        string? missingUsersPolicy,
        string? targetTenantName,
        CancellationToken ct = default)
    {
        var policy = string.IsNullOrWhiteSpace(missingUsersPolicy) ? "fail" : missingUsersPolicy.Trim();
        if (!string.Equals(policy, "fail", StringComparison.Ordinal) &&
            !string.Equals(policy, "createDisabled", StringComparison.Ordinal))
        {
            return TenantImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                $"Ungültige Option für missingUsersPolicy: „{policy}“.",
                [new ImportErrorDto("$.missingUsersPolicy", null, "Erlaubte Werte: fail, createDisabled.")]);
        }

        string? normalizedTargetName = null;
        if (targetTenantName is not null)
        {
            normalizedTargetName = targetTenantName.Trim();
            if (normalizedTargetName.Length is 0 or > 200)
            {
                return TenantImportOutcome.Fail(
                    StatusCodes.Status400BadRequest,
                    "Der Mandantenname muss zwischen 1 und 200 Zeichen lang sein.",
                    [new ImportErrorDto("$.tenant.name", null, "Der angegebene Ziel-Mandantenname ist leer oder länger als 200 Zeichen.")]);
            }
        }

        JsonNode? jsonNode;
        try
        {
            jsonNode = JsonNode.Parse(rawJson);
        }
        catch (JsonException ex)
        {
            return TenantImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "Die JSON-Datei enthält ungültige Syntax.",
                [new ImportErrorDto("$", null, $"Ungültige JSON-Syntax: {ex.Message}")]);
        }

        if (jsonNode is null)
        {
            return TenantImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "Die JSON-Datei ist leer.",
                [new ImportErrorDto("$", null, "Der JSON-Inhalt darf nicht leer sein.")]);
        }

        if (!ImportSchemaHelper.EvaluateSchema(CompiledSchema.Value, jsonNode, SchemaFileName, out var schemaErrors))
        {
            return TenantImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "Bitte eine gültige Mandanten-Exportdatei im Format urbanist-tenant-v1 auswählen.",
                schemaErrors);
        }

        TenantArchivePayload? archive;
        try
        {
            archive = jsonNode.Deserialize<TenantArchivePayload>(DeserializerOptions);
        }
        catch (JsonException ex)
        {
            return TenantImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "Die Mandanten-JSON-Datei konnte nicht eingelesen werden.",
                [new ImportErrorDto("$", null, ex.Message)]);
        }

        if (archive is null)
        {
            return TenantImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "Die Mandanten-JSON-Datei konnte nicht eingelesen werden.",
                [new ImportErrorDto("$", null, "Die JSON-Struktur ist ungültig.")]);
        }

        var errors = new List<ImportErrorDto>();
        var viewpointIds = new HashSet<Guid>();
        var viewpointNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (definition, index) in (archive.Viewpoints ?? []).Select((item, index) => (item, index)))
        {
            var path = $"$.viewpoints[{index}]";
            if (!viewpointIds.Add(definition.Id) || ArchiMateExampleViewpoints.ById.ContainsKey(definition.Id))
                errors.Add(new ImportErrorDto(path + ".id", definition.Id.ToString(), "Die Viewpoint-ID ist bereits vergeben."));
            if (!viewpointNames.Add(definition.Name.Trim()))
                errors.Add(new ImportErrorDto(path + ".name", definition.Id.ToString(), "Der Viewpoint-Name ist bereits vergeben."));
            var error = ViewpointService.ValidateDefinition(definition);
            if (error is not null) errors.Add(new ImportErrorDto(path, definition.Id.ToString(), error));
        }

        var parsedModels = new Dictionary<int, ImportPayload>();

        ValidateTenantStructure(archive, normalizedTargetName, errors, parsedModels);

        var emailsLower = archive.Members
            .Where(m => !string.IsNullOrWhiteSpace(m.Email))
            .Select(m => m.Email.Trim().ToLowerInvariant())
            .Distinct()
            .ToArray();

        var existingUsers = emailsLower.Length == 0
            ? new Dictionary<string, AppUser>(StringComparer.OrdinalIgnoreCase)
            : (await _db.Users
                .AsNoTracking()
                .Where(u => emailsLower.Contains(u.Email.ToLower()))
                .ToListAsync(ct))
                .ToDictionary(u => u.Email, StringComparer.OrdinalIgnoreCase);

        if (string.Equals(policy, "fail", StringComparison.Ordinal))
        {
            for (var i = 0; i < archive.Members.Count; i++)
            {
                var m = archive.Members[i];
                var trimmedEmail = m.Email.Trim();
                if (!existingUsers.ContainsKey(trimmedEmail))
                {
                    errors.Add(new ImportErrorDto(
                        $"$.members[{i}].email",
                        m.Id.ToString("D"),
                        $"Das Benutzerkonto „{trimmedEmail}“ existiert nicht. Bitte lege das Konto vorab an oder aktiviere „Fehlende Konten deaktiviert erstellen“."));
                }
            }
        }

        if (errors.Count > 0)
        {
            return TenantImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "Die Mandantendaten enthalten Validierungsfehler.",
                errors);
        }

        var effectiveTenantName = normalizedTargetName ?? archive.Tenant.Name.Trim();
        var previousTenantId = _db.ActiveTenantId;

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        try
        {
            var userIdMap = new Dictionary<Guid, Guid>(archive.Members.Count);
            var usersByEmail = new Dictionary<string, AppUser>(existingUsers, StringComparer.OrdinalIgnoreCase);
            var disabledUserEmails = new List<string>();
            var newUsers = new List<AppUser>();

            foreach (var member in archive.Members)
            {
                var trimmedEmail = member.Email.Trim();
                if (usersByEmail.TryGetValue(trimmedEmail, out var existingUser))
                {
                    userIdMap[member.Id] = existingUser.Id;
                    continue;
                }

                // createDisabled policy
                var fallbackDisplay = trimmedEmail.Contains('@')
                    ? trimmedEmail[..trimmedEmail.IndexOf('@')]
                    : trimmedEmail;
                var displayName = !string.IsNullOrWhiteSpace(member.DisplayName)
                    ? member.DisplayName.Trim()
                    : fallbackDisplay;
                if (displayName.Length > 200)
                {
                    displayName = displayName[..200];
                }

                var newUser = new AppUser
                {
                    Id = Guid.NewGuid(),
                    Email = trimmedEmail,
                    DisplayName = displayName,
                    IsSuperAdmin = false,
                    IsActive = false,
                    AiAudience = AiAudiences.Default,
                    CreatedAt = DateTime.UtcNow
                };
                var randomSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
                newUser.PasswordHash = _passwordHasher.HashPassword(newUser, randomSecret);

                newUsers.Add(newUser);
                usersByEmail[trimmedEmail] = newUser;
                userIdMap[member.Id] = newUser.Id;
                disabledUserEmails.Add(trimmedEmail);
            }

            if (newUsers.Count > 0)
            {
                _db.Users.AddRange(newUsers);
                await _db.SaveChangesAsync(ct);
            }

            var tenant = new Tenant
            {
                Id = Guid.NewGuid(),
                Name = effectiveTenantName,
                IsActive = archive.Tenant.IsActive
            };

            _db.ActiveTenantId = tenant.Id;
            _db.Tenants.Add(tenant);

            _db.TenantMemberships.AddRange(archive.Members.Select(m => new TenantMembership
            {
                TenantId = tenant.Id,
                UserId = userIdMap[m.Id],
                IsTenantAdmin = m.IsTenantAdmin
            }));

            var teamIdMap = archive.Teams.ToDictionary(t => t.Id, _ => Guid.NewGuid());
            _db.Teams.AddRange(archive.Teams.Select(t => new Team
            {
                TenantId = tenant.Id,
                Id = teamIdMap[t.Id],
                Name = t.Name.Trim(),
                Description = t.Description ?? string.Empty
            }));

            _db.TeamMembers.AddRange(archive.TeamMembers.Select(tm => new TeamMember
            {
                TenantId = tenant.Id,
                TeamId = teamIdMap[tm.TeamId],
                UserId = userIdMap[tm.UserId],
                Role = tm.Role
            }));

            var workspaceIdMap = archive.Workspaces.ToDictionary(w => w.Id, _ => Guid.NewGuid());
            var projects = archive.Workspaces.Select(w => new Project
            {
                Id = workspaceIdMap[w.Id],
                TenantId = tenant.Id,
                TeamId = teamIdMap[w.TeamId],
                Name = w.Name.Trim(),
                Description = w.Description ?? string.Empty,
                CreatedByUserId = actorUserId
            }).ToList();

            _db.Projects.AddRange(projects);

            _db.ProjectTeamShares.AddRange(archive.Shares.Select(s => new ProjectTeamShare
            {
                TenantId = tenant.Id,
                ProjectId = workspaceIdMap[s.ProjectId],
                TeamId = teamIdMap[s.TeamId],
                Role = s.Role,
                GrantedByUserId = actorUserId
            }));

            await _db.SaveChangesAsync(ct);

            var importedResults = new Dictionary<Guid, ImportResultDto>();
            var workspaceIdMaps = new Dictionary<Guid, ImportIdMaps>(archive.Workspaces.Count);
            var warnings = new List<string>();
            var viewpointService = new ViewpointService(_db);
            var viewpointIdMap = new Dictionary<Guid, Guid>();
            foreach (var definition in archive.Viewpoints ?? [])
            {
                var resolved = await viewpointService.ResolveImportedAsync(tenant.Id, definition.Id, definition,
                    true, actorUserId, warnings, ct);
                if (resolved.Id is { } id) viewpointIdMap.Add(definition.Id, id);
            }

            await _db.SaveChangesAsync(ct);
            var tenantContext = new TenantImportContext(IncludeInactiveUsers: true, viewpointIdMap, actorUserId,
                IsPlatformAdmin: true);

            for (var i = 0; i < archive.Workspaces.Count; i++)
            {
                var ws = archive.Workspaces[i];
                var mappedProjectId = workspaceIdMap[ws.Id];
                var outcome = await _modelImporter.ImportValidatedForTenantAsync(
                    mappedProjectId,
                    parsedModels[i],
                    tenantContext,
                    ct);

                if (outcome.Result is null || outcome.IdMaps is null)
                {
                    await tx.RollbackAsync(ct);
                    var prefixed = outcome.Error?.Errors is { Count: > 0 }
                        ? ImportSchemaHelper.PrefixErrors(outcome.Error.Errors, $"$.workspaces[{i}].model")
                        : [new ImportErrorDto($"$.workspaces[{i}].model", ws.Id.ToString("D"), "Modell-Import fehlgeschlagen.")];
                    return TenantImportOutcome.Fail(
                        StatusCodes.Status400BadRequest,
                        $"Das Modell im Workspace „{ws.Name}“ konnte nicht importiert werden.",
                        prefixed);
                }

                importedResults[mappedProjectId] = outcome.Result;
                workspaceIdMaps[ws.Id] = outcome.IdMaps;
                if (outcome.Result.Warnings is { Count: > 0 })
                {
                    foreach (var w in outcome.Result.Warnings)
                    {
                        warnings.Add($"Workspace „{ws.Name}“: {w}");
                    }
                }
            }

            // Restore Project.DefaultViewId and Package.OwnerTeamId using mapped IDs
            var projectsById = projects.ToDictionary(p => p.Id);
            var updatedOwnerships = false;

            for (var i = 0; i < archive.Workspaces.Count; i++)
            {
                var ws = archive.Workspaces[i];
                var mappedProjectId = workspaceIdMap[ws.Id];
                var idMaps = workspaceIdMaps[ws.Id];

                var sourceDefaultViewId = ws.DefaultViewId ?? parsedModels[i].DefaultViewId;
                if (sourceDefaultViewId.HasValue && idMaps.ViewIds.TryGetValue(sourceDefaultViewId.Value, out var mappedViewId))
                {
                    projectsById[mappedProjectId].DefaultViewId = mappedViewId;
                }

                if (ws.PackageOwnerships is { Count: > 0 })
                {
                    var mappedPkgIds = ws.PackageOwnerships
                        .Where(po => idMaps.PackageIds.ContainsKey(po.PackageId) && teamIdMap.ContainsKey(po.TeamId))
                        .Select(po => idMaps.PackageIds[po.PackageId])
                        .ToList();

                    if (mappedPkgIds.Count > 0)
                    {
                        var packages = await _db.Packages
                            .Where(p => p.ProjectId == mappedProjectId && mappedPkgIds.Contains(p.Id))
                            .ToDictionaryAsync(p => p.Id, ct);

                        foreach (var po in ws.PackageOwnerships)
                        {
                            if (idMaps.PackageIds.TryGetValue(po.PackageId, out var mappedPkgId) &&
                                teamIdMap.TryGetValue(po.TeamId, out var mappedTeamId) &&
                                packages.TryGetValue(mappedPkgId, out var pkg))
                            {
                                pkg.OwnerTeamId = mappedTeamId;
                                updatedOwnerships = true;
                            }
                        }
                    }
                }
            }

            if (updatedOwnerships || archive.Workspaces.Any(w => w.DefaultViewId.HasValue))
            {
                await _db.SaveChangesAsync(ct);
            }

            // Restore CatalogEntries and CatalogVersions AFTER all workspaces exist
            var catalogEntries = archive.CatalogEntries ?? [];
            var entryIdMap = new Dictionary<Guid, Guid>(catalogEntries.Count);

            if (catalogEntries.Count > 0)
            {
                foreach (var ce in catalogEntries)
                {
                    var newEntryId = Guid.NewGuid();
                    entryIdMap[ce.Id] = newEntryId;

                    var mappedProjectId = workspaceIdMap[ce.ProjectId];
                    var mappedSourceElementId = workspaceIdMaps[ce.ProjectId].ElementIds[ce.SourceElementId];

                    var entryEntity = new CatalogEntry
                    {
                        Id = newEntryId,
                        TenantId = tenant.Id,
                        ProjectId = mappedProjectId,
                        SourceElementId = mappedSourceElementId,
                        Category = ce.Category,
                        ElementType = ce.ElementType,
                        GlossaryKey = string.IsNullOrWhiteSpace(ce.GlossaryKey) ? null : ce.GlossaryKey,
                        Deprecated = ce.Deprecated,
                        Version = ce.Version
                    };

                    foreach (var cv in ce.Versions.OrderBy(v => v.Number))
                    {
                        var publishedByUserId = !string.IsNullOrWhiteSpace(cv.PublishedByEmail) &&
                                                usersByEmail.TryGetValue(cv.PublishedByEmail.Trim(), out var publisherUser)
                            ? publisherUser.Id
                            : actorUserId;

                        var publishedAt = TryParseUtc(cv.PublishedAt, out var parsedDt)
                            ? parsedDt
                            : DateTime.UtcNow;

                        entryEntity.Versions.Add(new CatalogVersion
                        {
                            EntryId = newEntryId,
                            Number = cv.Number,
                            Title = cv.Title,
                            Alias = cv.Alias ?? string.Empty,
                            Description = cv.Description ?? string.Empty,
                            Publisher = cv.Publisher,
                            PublishedBy = publishedByUserId,
                            PublishedAt = publishedAt,
                            Owner = cv.Owner,
                            StandardStatus = cv.StandardStatus,
                            StrategicRecommendation = cv.StrategicRecommendation,
                            CapabilityDomainRole = cv.CapabilityDomainRole,
                            CapabilityDifferentiation = cv.CapabilityDifferentiation,
                            CapabilityStrategicImportance = cv.CapabilityStrategicImportance,
                            DataClassification = cv.DataClassification,
                            DataContainsPersonalData = cv.DataContainsPersonalData,
                            DataGranularity = cv.DataGranularity
                        });
                    }

                    _db.CatalogEntries.Add(entryEntity);
                }

                await _db.SaveChangesAsync(ct);
            }

            // Restore live catalog bindings on referencing ModelElements
            var catalogReferences = archive.CatalogReferences ?? [];
            var referencesRestored = 0;

            if (catalogReferences.Count > 0)
            {
                var mappedRefElementIds = catalogReferences
                    .Select(cr => workspaceIdMaps[cr.ProjectId].ElementIds[cr.ElementId])
                    .Distinct()
                    .ToList();

                var targetElements = await _db.ModelElements
                    .Where(e => mappedRefElementIds.Contains(e.Id))
                    .ToDictionaryAsync(e => e.Id, ct);

                foreach (var cr in catalogReferences)
                {
                    var mappedElId = workspaceIdMaps[cr.ProjectId].ElementIds[cr.ElementId];
                    if (!targetElements.TryGetValue(mappedElId, out var el))
                    {
                        continue;
                    }

                    el.CatalogTenantId = tenant.Id;
                    el.CatalogEntryId = entryIdMap[cr.CatalogEntryId];
                    el.CatalogVersion = cr.CatalogVersion;
                    el.CatalogDeprecated = cr.CatalogDeprecated;
                    el.CatalogPublisher = cr.CatalogPublisher;
                    el.CatalogOwner = cr.CatalogOwner;
                    el.CatalogStandardStatus = cr.CatalogStandardStatus;
                    el.CatalogStrategicRecommendation = cr.CatalogStrategicRecommendation;
                    el.CatalogCapabilityDomainRole = cr.CatalogCapabilityDomainRole;
                    el.CatalogCapabilityDifferentiation = cr.CatalogCapabilityDifferentiation;
                    el.CatalogCapabilityStrategicImportance = cr.CatalogCapabilityStrategicImportance;
                    el.CatalogDataClassification = cr.CatalogDataClassification;
                    el.CatalogDataContainsPersonalData = cr.CatalogDataContainsPersonalData;
                    el.CatalogDataGranularity = cr.CatalogDataGranularity;
                    referencesRestored++;
                }

                await _db.SaveChangesAsync(ct);
            }

            await tx.CommitAsync(ct);

            foreach (var (projectId, result) in importedResults)
            {
                await _notifier.ProjectImportedAsync(projectId, result, ct);
            }

            return TenantImportOutcome.Created(new TenantImportResultDto(
                Id: tenant.Id,
                Name: tenant.Name,
                TeamsImported: archive.Teams.Count,
                MembersImported: archive.Members.Count,
                DisabledUsersCreated: disabledUserEmails.Count,
                DisabledUserEmails: disabledUserEmails,
                WorkspacesImported: archive.Workspaces.Count,
                CatalogEntriesImported: catalogEntries.Count,
                CatalogReferencesRestored: referencesRestored,
                Warnings: warnings));
        }
        catch (DbUpdateException ex)
        {
            await tx.RollbackAsync(ct);
            return TenantImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "Speichern des Mandantenarchivs ist fehlgeschlagen; der Import wurde vollständig zurückgerollt.",
                [new ImportErrorDto("$", null, ex.InnerException?.Message ?? ex.Message)]);
        }
        finally
        {
            _db.ActiveTenantId = previousTenantId;
        }
    }

    private void ValidateTenantStructure(
        TenantArchivePayload archive,
        string? normalizedTargetName,
        List<ImportErrorDto> errors,
        Dictionary<int, ImportPayload> parsedModels)
    {
        var effectiveTenantName = normalizedTargetName ?? archive.Tenant.Name?.Trim() ?? string.Empty;
        if (effectiveTenantName.Length is 0 or > 200)
        {
            errors.Add(new ImportErrorDto("$.tenant.name", archive.Tenant.Id.ToString("D"),
                "Der Mandantenname muss zwischen 1 und 200 Zeichen lang sein."));
        }

        // Teams
        var teamIds = new HashSet<Guid>();
        var teamNames = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < archive.Teams.Count; i++)
        {
            var t = archive.Teams[i];
            var entityId = t.Id.ToString("D");
            if (!teamIds.Add(t.Id))
            {
                errors.Add(new ImportErrorDto($"$.teams[{i}].id", entityId, $"Doppelte Team-ID „{entityId}“."));
            }

            var trimmedName = t.Name?.Trim() ?? string.Empty;
            if (trimmedName.Length is 0 or > 200)
            {
                errors.Add(new ImportErrorDto($"$.teams[{i}].name", entityId, "Der Teamname muss zwischen 1 und 200 Zeichen lang sein."));
            }
            else if (!teamNames.Add(trimmedName))
            {
                errors.Add(new ImportErrorDto($"$.teams[{i}].name", entityId, $"Doppelter Teamname „{trimmedName}“."));
            }
        }

        // Members
        var memberIds = new HashSet<Guid>();
        var memberEmails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < archive.Members.Count; i++)
        {
            var m = archive.Members[i];
            var entityId = m.Id.ToString("D");
            if (!memberIds.Add(m.Id))
            {
                errors.Add(new ImportErrorDto($"$.members[{i}].id", entityId, $"Doppelte Benutzer-ID „{entityId}“."));
            }

            var trimmedEmail = m.Email?.Trim() ?? string.Empty;
            if (trimmedEmail.Length == 0)
            {
                errors.Add(new ImportErrorDto($"$.members[{i}].email", entityId, "Die E-Mail-Adresse darf nicht leer sein."));
            }
            else if (!memberEmails.Add(trimmedEmail))
            {
                errors.Add(new ImportErrorDto($"$.members[{i}].email", entityId, $"Doppelte E-Mail-Adresse „{trimmedEmail}“."));
            }
        }

        // TeamMembers
        var seenTeamMembers = new HashSet<(Guid TeamId, Guid UserId)>();
        for (var i = 0; i < archive.TeamMembers.Count; i++)
        {
            var tm = archive.TeamMembers[i];
            if (!teamIds.Contains(tm.TeamId))
            {
                errors.Add(new ImportErrorDto($"$.teamMembers[{i}].teamId", tm.TeamId.ToString("D"),
                    $"Referenzierte teamId „{tm.TeamId:D}“ existiert nicht in teams."));
            }

            if (!memberIds.Contains(tm.UserId))
            {
                errors.Add(new ImportErrorDto($"$.teamMembers[{i}].userId", tm.UserId.ToString("D"),
                    $"Referenzierte userId „{tm.UserId:D}“ existiert nicht in members."));
            }

            if (!TeamRoles.IsValid(tm.Role))
            {
                errors.Add(new ImportErrorDto($"$.teamMembers[{i}].role", tm.UserId.ToString("D"),
                    $"Ungültige Teamrolle „{tm.Role}“."));
            }

            if (!seenTeamMembers.Add((tm.TeamId, tm.UserId)))
            {
                errors.Add(new ImportErrorDto($"$.teamMembers[{i}]", tm.UserId.ToString("D"),
                    "Doppelte Team-Mitgliedschaft für dieses Team und diesen Benutzer."));
            }
        }

        // Workspaces + Model validation
        var workspacesById = new Dictionary<Guid, TenantArchiveWorkspace>();
        var workspaceElementsByProject = new Dictionary<Guid, Dictionary<Guid, ImportElement>>();

        for (var i = 0; i < archive.Workspaces.Count; i++)
        {
            var ws = archive.Workspaces[i];
            var entityId = ws.Id.ToString("D");

            if (!workspacesById.TryAdd(ws.Id, ws))
            {
                errors.Add(new ImportErrorDto($"$.workspaces[{i}].id", entityId, $"Doppelte Workspace-ID „{entityId}“."));
            }

            var trimmedWsName = ws.Name?.Trim() ?? string.Empty;
            if (trimmedWsName.Length is 0 or > 200)
            {
                errors.Add(new ImportErrorDto($"$.workspaces[{i}].name", entityId,
                    "Der Workspace-Name muss zwischen 1 und 200 Zeichen lang sein."));
            }

            if (!teamIds.Contains(ws.TeamId))
            {
                errors.Add(new ImportErrorDto($"$.workspaces[{i}].teamId", entityId,
                    $"Referenzierte teamId „{ws.TeamId:D}“ existiert nicht in teams."));
            }

            var modelValidation = _modelImporter.ValidatePayload(ws.Model.GetRawText(), out var parsedModel);
            if (modelValidation.Error is not null || parsedModel is null)
            {
                if (modelValidation.Error?.Errors is { Count: > 0 } modelErrors)
                {
                    errors.AddRange(ImportSchemaHelper.PrefixErrors(modelErrors, $"$.workspaces[{i}].model"));
                }
                else
                {
                    errors.Add(new ImportErrorDto($"$.workspaces[{i}].model", entityId, "Das Workspace-Modell ist ungültig."));
                }
                continue;
            }

            parsedModels[i] = parsedModel;
            workspaceElementsByProject[ws.Id] = parsedModel.Elements.ToDictionary(e => e.Id);

            if (ws.DefaultViewId.HasValue && !parsedModel.Views.Any(v => v.Id == ws.DefaultViewId.Value))
            {
                errors.Add(new ImportErrorDto($"$.workspaces[{i}].defaultViewId", ws.DefaultViewId.Value.ToString("D"),
                    $"Die Standard-View „{ws.DefaultViewId.Value:D}“ existiert nicht in model.views."));
            }
        }

        // Shares
        var seenShares = new HashSet<(Guid ProjectId, Guid TeamId)>();
        var sharedTeamsByProject = new Dictionary<Guid, HashSet<Guid>>();
        for (var i = 0; i < archive.Shares.Count; i++)
        {
            var s = archive.Shares[i];
            var entityId = s.ProjectId.ToString("D");

            if (!workspacesById.TryGetValue(s.ProjectId, out var ws))
            {
                errors.Add(new ImportErrorDto($"$.shares[{i}].projectId", entityId,
                    $"Referenzierte projectId „{s.ProjectId:D}“ existiert nicht in workspaces."));
            }
            else if (ws.TeamId == s.TeamId)
            {
                errors.Add(new ImportErrorDto($"$.shares[{i}].teamId", s.TeamId.ToString("D"),
                    "Ein Workspace kann nicht für sein eigenes Owner-Team freigegeben werden."));
            }

            if (!teamIds.Contains(s.TeamId))
            {
                errors.Add(new ImportErrorDto($"$.shares[{i}].teamId", s.TeamId.ToString("D"),
                    $"Referenzierte teamId „{s.TeamId:D}“ existiert nicht in teams."));
            }

            if (!TeamRoles.IsValid(s.Role))
            {
                errors.Add(new ImportErrorDto($"$.shares[{i}].role", entityId, $"Ungültige Freigabe-Rolle „{s.Role}“."));
            }

            if (!seenShares.Add((s.ProjectId, s.TeamId)))
            {
                errors.Add(new ImportErrorDto($"$.shares[{i}]", entityId, "Doppelte Workspace-Freigabe für dasselbe Team."));
            }

            if (!sharedTeamsByProject.TryGetValue(s.ProjectId, out var set))
            {
                set = new HashSet<Guid>();
                sharedTeamsByProject[s.ProjectId] = set;
            }
            set.Add(s.TeamId);
        }

        // Validate PackageOwnerships now that shares are collected
        for (var i = 0; i < archive.Workspaces.Count; i++)
        {
            var ws = archive.Workspaces[i];
            if (ws.PackageOwnerships is not { Count: > 0 } || !parsedModels.TryGetValue(i, out var parsedModel))
            {
                continue;
            }

            var pkgIds = parsedModel.Packages.Select(p => p.Id).ToHashSet();
            var participatingTeams = new HashSet<Guid> { ws.TeamId };
            if (sharedTeamsByProject.TryGetValue(ws.Id, out var shared))
            {
                foreach (var tid in shared) participatingTeams.Add(tid);
            }

            var seenOwnedPackages = new HashSet<Guid>();
            for (var j = 0; j < ws.PackageOwnerships.Count; j++)
            {
                var po = ws.PackageOwnerships[j];
                if (!seenOwnedPackages.Add(po.PackageId))
                {
                    errors.Add(new ImportErrorDto($"$.workspaces[{i}].packageOwnerships[{j}].packageId", po.PackageId.ToString("D"),
                        $"Doppelte Pflegehoheit für Package „{po.PackageId:D}“."));
                }

                if (!pkgIds.Contains(po.PackageId))
                {
                    errors.Add(new ImportErrorDto($"$.workspaces[{i}].packageOwnerships[{j}].packageId", po.PackageId.ToString("D"),
                        $"Referenziertes Package „{po.PackageId:D}“ existiert nicht in model.packages."));
                }

                if (!participatingTeams.Contains(po.TeamId))
                {
                    errors.Add(new ImportErrorDto($"$.workspaces[{i}].packageOwnerships[{j}].teamId", po.TeamId.ToString("D"),
                        $"Team „{po.TeamId:D}“ ist an diesem Workspace nicht beteiligt."));
                }
            }
        }

        // Validate CatalogEntries and CatalogReferences against DB constraints
        var catalogEntries = archive.CatalogEntries ?? [];
        var catalogEntriesById = new Dictionary<Guid, TenantArchiveCatalogEntry>();
        var seenSourceElementIds = new HashSet<Guid>();
        var seenGlossaryKeys = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < catalogEntries.Count; i++)
        {
            var ce = catalogEntries[i];
            var path = $"$.catalogEntries[{i}]";
            var entityId = ce.Id.ToString("D");

            if (!catalogEntriesById.TryAdd(ce.Id, ce))
            {
                errors.Add(new ImportErrorDto($"{path}.id", entityId, $"Doppelte Katalogeintrags-ID „{entityId}“."));
            }

            if (!workspacesById.ContainsKey(ce.ProjectId))
            {
                errors.Add(new ImportErrorDto($"{path}.projectId", entityId,
                    $"Referenzierte projectId „{ce.ProjectId:D}“ existiert nicht in workspaces."));
            }
            else if (workspaceElementsByProject.TryGetValue(ce.ProjectId, out var wsElements))
            {
                if (!wsElements.TryGetValue(ce.SourceElementId, out var sourceEl))
                {
                    errors.Add(new ImportErrorDto($"{path}.sourceElementId", entityId,
                        $"Quell-Element „{ce.SourceElementId:D}“ existiert nicht im Workspace „{ce.ProjectId:D}“."));
                }
                else if (!string.Equals(sourceEl.ElementType, ce.ElementType, StringComparison.Ordinal))
                {
                    errors.Add(new ImportErrorDto($"{path}.elementType", entityId,
                        $"Elementtyp „{ce.ElementType}“ stimmt nicht mit dem Quell-Element („{sourceEl.ElementType}“) überein."));
                }
            }

            if (!seenSourceElementIds.Add(ce.SourceElementId))
            {
                errors.Add(new ImportErrorDto($"{path}.sourceElementId", entityId,
                    $"Für sourceElementId „{ce.SourceElementId:D}“ existiert bereits ein Katalogeintrag."));
            }

            if (!WorkspaceCatalogService.Categories.Contains(ce.Category))
            {
                errors.Add(new ImportErrorDto($"{path}.category", entityId, $"Ungültige Katalogkategorie „{ce.Category}“."));
            }

            if (!ElementTypes.IsValid(ce.ElementType))
            {
                errors.Add(new ImportErrorDto($"{path}.elementType", entityId, $"Ungültiger Elementtyp „{ce.ElementType}“."));
            }

            if (!string.IsNullOrWhiteSpace(ce.GlossaryKey) && !seenGlossaryKeys.Add(ce.GlossaryKey))
            {
                errors.Add(new ImportErrorDto($"{path}.glossaryKey", entityId,
                    $"Doppelter Glossarschlüssel „{ce.GlossaryKey}“ im Mandantenkatalog."));
            }

            if (ce.Versions.Count == 0)
            {
                errors.Add(new ImportErrorDto($"{path}.versions", entityId, "Ein Katalogeintrag muss mindestens eine Version enthalten."));
            }
            else
            {
                var versionNumbers = new HashSet<int>();
                for (var v = 0; v < ce.Versions.Count; v++)
                {
                    var cv = ce.Versions[v];
                    var vPath = $"{path}.versions[{v}]";
                    if (!versionNumbers.Add(cv.Number))
                    {
                        errors.Add(new ImportErrorDto($"{vPath}.number", entityId, $"Doppelte Versionsnummer {cv.Number}."));
                    }
                    if (!TryParseUtc(cv.PublishedAt, out _))
                    {
                        errors.Add(new ImportErrorDto($"{vPath}.publishedAt", entityId, $"Ungültiges Veröffentlichungsdatum „{cv.PublishedAt}“."));
                    }
                    ValidateCatalogProjectionFields(
                        vPath,
                        entityId,
                        cv.StandardStatus,
                        cv.StrategicRecommendation,
                        cv.CapabilityDomainRole,
                        cv.CapabilityDifferentiation,
                        cv.CapabilityStrategicImportance,
                        cv.DataClassification,
                        cv.DataGranularity,
                        errors);
                }

                if (!versionNumbers.Contains(ce.Version))
                {
                    errors.Add(new ImportErrorDto($"{path}.version", entityId,
                        $"Aktive Version {ce.Version} existiert nicht in versions[]."));
                }
            }
        }

        var catalogReferences = archive.CatalogReferences ?? [];
        var seenRefElementIds = new HashSet<Guid>();
        var seenProjectEntryPairs = new HashSet<(Guid ProjectId, Guid CatalogEntryId)>();

        for (var i = 0; i < catalogReferences.Count; i++)
        {
            var cr = catalogReferences[i];
            var path = $"$.catalogReferences[{i}]";
            var entityId = cr.ElementId.ToString("D");

            if (!seenRefElementIds.Add(cr.ElementId))
            {
                errors.Add(new ImportErrorDto($"{path}.elementId", entityId,
                    $"Doppelte Katalogreferenz für Element „{entityId}“."));
            }

            if (!workspacesById.ContainsKey(cr.ProjectId))
            {
                errors.Add(new ImportErrorDto($"{path}.projectId", entityId,
                    $"Referenzierte projectId „{cr.ProjectId:D}“ existiert nicht in workspaces."));
            }
            else if (workspaceElementsByProject.TryGetValue(cr.ProjectId, out var wsElements) &&
                     !wsElements.ContainsKey(cr.ElementId))
            {
                errors.Add(new ImportErrorDto($"{path}.elementId", entityId,
                    $"Referenziertes Element „{entityId}“ existiert nicht im Workspace „{cr.ProjectId:D}“."));
            }

            if (!catalogEntriesById.TryGetValue(cr.CatalogEntryId, out var targetEntry))
            {
                errors.Add(new ImportErrorDto($"{path}.catalogEntryId", entityId,
                    $"Referenzierter Katalogeintrag „{cr.CatalogEntryId:D}“ existiert nicht in catalogEntries."));
            }
            else if (targetEntry.ProjectId == cr.ProjectId)
            {
                errors.Add(new ImportErrorDto($"{path}.catalogEntryId", entityId,
                    "Ein Katalogeintrag kann nicht im selben Quell-Workspace referenziert werden."));
            }

            if (!seenProjectEntryPairs.Add((cr.ProjectId, cr.CatalogEntryId)))
            {
                errors.Add(new ImportErrorDto($"{path}.catalogEntryId", entityId,
                    $"Katalogeintrag „{cr.CatalogEntryId:D}“ wird im Workspace „{cr.ProjectId:D}“ mehrfach referenziert."));
            }

            ValidateCatalogProjectionFields(
                path,
                entityId,
                cr.CatalogStandardStatus,
                cr.CatalogStrategicRecommendation,
                cr.CatalogCapabilityDomainRole,
                cr.CatalogCapabilityDifferentiation,
                cr.CatalogCapabilityStrategicImportance,
                cr.CatalogDataClassification,
                cr.CatalogDataGranularity,
                errors,
                isReference: true);
        }
    }

    private static void ValidateCatalogProjectionFields(
        string basePath,
        string entityId,
        string? standardStatus,
        string? strategicRecommendation,
        string? capabilityDomainRole,
        string? capabilityDifferentiation,
        int? capabilityStrategicImportance,
        string? dataClassification,
        string? dataGranularity,
        List<ImportErrorDto> errors,
        bool isReference = false)
    {
        var prefix = isReference ? "catalog" : string.Empty;
        string Field(string camel) => string.IsNullOrEmpty(prefix)
            ? camel
            : prefix + char.ToUpperInvariant(camel[0]) + camel[1..];

        if (standardStatus is not null && !AllowedCatalogStandardStatuses.Contains(standardStatus))
        {
            errors.Add(new ImportErrorDto($"{basePath}.{Field("standardStatus")}", entityId,
                $"Ungültiger Standardstatus „{standardStatus}“."));
        }

        if (strategicRecommendation is not null && !AllowedCatalogStrategicRecommendations.Contains(strategicRecommendation))
        {
            errors.Add(new ImportErrorDto($"{basePath}.{Field("strategicRecommendation")}", entityId,
                $"Ungültige strategische Empfehlung „{strategicRecommendation}“."));
        }

        if (capabilityDomainRole is not null && !CapabilityDomainRoles.IsValid(capabilityDomainRole))
        {
            errors.Add(new ImportErrorDto($"{basePath}.{Field("capabilityDomainRole")}", entityId,
                $"Ungültige Capability-Rolle „{capabilityDomainRole}“."));
        }

        if (capabilityDifferentiation is not null && !CapabilityDifferentiations.IsValid(capabilityDifferentiation))
        {
            errors.Add(new ImportErrorDto($"{basePath}.{Field("capabilityDifferentiation")}", entityId,
                $"Ungültige Differenzierung „{capabilityDifferentiation}“."));
        }

        if (capabilityStrategicImportance is < 1 or > 5)
        {
            errors.Add(new ImportErrorDto($"{basePath}.{Field("capabilityStrategicImportance")}", entityId,
                "Strategische Bedeutung muss zwischen 1 und 5 liegen."));
        }

        if (dataClassification is not null && !DataClassifications.IsValid(dataClassification))
        {
            errors.Add(new ImportErrorDto($"{basePath}.{Field("dataClassification")}", entityId,
                $"Ungültige Datenklassifizierung „{dataClassification}“."));
        }

        if (dataGranularity is not null && !DataGranularities.IsValid(dataGranularity))
        {
            errors.Add(new ImportErrorDto($"{basePath}.{Field("dataGranularity")}", entityId,
                $"Ungültige Datengranularität „{dataGranularity}“."));
        }
    }

    private static bool TryParseUtc(string? raw, out DateTime value) =>
        DateTime.TryParse(
            raw,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
            out value);
}
