using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Portfolio;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services;

internal sealed record WorkspaceUserRef(
    Guid UserId,
    string Email,
    string DisplayName);

internal sealed record WorkspaceTeamRef(
    Guid TeamId,
    string Name);

internal static class ModelImportValidationHelper
{
    public static void ValidateElementFields(
        string jsonPath,
        Guid id,
        string elementType,
        string? bpmnEventDefinition,
        bool? bpmnIsInterrupting,
        string? bpmnLoopCharacteristic,
        bool? bpmnIsForCompensation,
        bool? bpmnIsAdHoc,
        bool? bpmnIsExpanded,
        bool? bpmnIsCollection,
        string? bpmnDataState,
        string? vendorSupportEndDate,
        string? technologyStandardStatus,
        decimal? technologyAnnualCost,
        string? lastReviewedAt,
        string? externalUrl,
        List<ImportErrorDto> errors)
    {
        var entityId = id.ToString("D");

        if (!BpmnRelationshipMatrix.ValidateElementProperties(
                elementType,
                string.IsNullOrWhiteSpace(bpmnEventDefinition) ? null : bpmnEventDefinition.Trim(),
                bpmnIsInterrupting,
                string.IsNullOrWhiteSpace(bpmnLoopCharacteristic) ? null : bpmnLoopCharacteristic.Trim(),
                bpmnIsForCompensation,
                bpmnIsAdHoc,
                bpmnIsExpanded,
                bpmnIsCollection,
                string.IsNullOrWhiteSpace(bpmnDataState) ? null : bpmnDataState.Trim(),
                out var bpmnElError))
        {
            errors.Add(new ImportErrorDto(
                jsonPath,
                entityId,
                bpmnElError ?? "Invalid BPMN element properties."));
        }

        if ((!string.IsNullOrWhiteSpace(vendorSupportEndDate) || !string.IsNullOrWhiteSpace(technologyStandardStatus) || technologyAnnualCost.HasValue) &&
            !TechnologyElementTypes.IsSupported(elementType))
        {
            errors.Add(new ImportErrorDto(
                jsonPath,
                entityId,
                $"vendorSupportEndDate, technologyStandardStatus and technologyAnnualCost are only allowed on ArchiMate_SystemSoftware, ArchiMate_Node, and ArchiMate_TechnologyService (found '{elementType}')."));
        }

        if (technologyAnnualCost is < 0m)
        {
            errors.Add(new ImportErrorDto($"{jsonPath}.technologyAnnualCost", entityId, "technologyAnnualCost must not be negative."));
        }

        if (!PortfolioService.TryParseIsoDate(vendorSupportEndDate, "vendorSupportEndDate", out _, out var supportEndErr))
        {
            errors.Add(new ImportErrorDto($"{jsonPath}.vendorSupportEndDate", entityId, supportEndErr!));
        }

        if (!string.IsNullOrWhiteSpace(technologyStandardStatus) &&
            !TechnologyStandardStatuses.IsValid(technologyStandardStatus.Trim()))
        {
            errors.Add(new ImportErrorDto(
                $"{jsonPath}.technologyStandardStatus",
                entityId,
                $"Invalid technologyStandardStatus '{technologyStandardStatus}'."));
        }

        if (!PortfolioService.TryParseIsoDate(lastReviewedAt, "lastReviewedAt", out _, out var reviewedErr))
        {
            errors.Add(new ImportErrorDto($"{jsonPath}.lastReviewedAt", entityId, reviewedErr!));
        }

        if (!ExternalUrlValidator.TryNormalize(externalUrl, out _, out var externalUrlErr))
        {
            errors.Add(new ImportErrorDto($"{jsonPath}.externalUrl", entityId, externalUrlErr!));
        }
    }

    public static void ValidateDataGovernanceBlock(
        string elementPath,
        Guid elementId,
        string elementType,
        ImportDataGovernance? dg,
        IReadOnlyDictionary<Guid, string>? elementsInPayloadById,
        bool requireSystemOfRecordInPayload,
        List<ImportErrorDto> errors)
    {
        if (dg is null) return;

        var entityId = elementId.ToString("D");
        void DgError(string field, string message) =>
            errors.Add(new ImportErrorDto($"{elementPath}.dataGovernance.{field}", entityId, message));

        if (!DataGovernanceElementTypes.IsSupported(elementType))
        {
            errors.Add(new ImportErrorDto(
                $"{elementPath}.dataGovernance",
                entityId,
                $"dataGovernance is only allowed on ArchiMate_BusinessObject and ArchiMate_DataObject (found '{elementType}')."));
            return;
        }

        if (!string.IsNullOrWhiteSpace(dg.Granularity) && !DataGranularities.IsValid(dg.Granularity.Trim()))
            DgError("granularity", $"Invalid granularity '{dg.Granularity}'.");
        if (!string.IsNullOrWhiteSpace(dg.Classification) && !DataClassifications.IsValid(dg.Classification.Trim()))
            DgError("classification", $"Invalid classification '{dg.Classification}'.");
        if (!string.IsNullOrWhiteSpace(dg.LegalBasis) && !DataLegalBases.IsValid(dg.LegalBasis.Trim()))
            DgError("legalBasis", $"Invalid legalBasis '{dg.LegalBasis}'.");
        if (!string.IsNullOrWhiteSpace(dg.Residency) && !DataResidencies.IsValid(dg.Residency.Trim()))
            DgError("residency", $"Invalid residency '{dg.Residency}'.");
        if (!string.IsNullOrWhiteSpace(dg.Confidentiality) && !ProtectionLevels.IsValid(dg.Confidentiality.Trim()))
            DgError("confidentiality", $"Invalid confidentiality '{dg.Confidentiality}'.");
        if (!string.IsNullOrWhiteSpace(dg.Integrity) && !ProtectionLevels.IsValid(dg.Integrity.Trim()))
            DgError("integrity", $"Invalid integrity '{dg.Integrity}'.");
        if (!string.IsNullOrWhiteSpace(dg.Availability) && !ProtectionLevels.IsValid(dg.Availability.Trim()))
            DgError("availability", $"Invalid availability '{dg.Availability}'.");
        if (dg.RetentionMonths is < 0 or > 1200)
            DgError("retentionMonths", "retentionMonths must be between 0 and 1200.");
        if (dg.SensitiveCategory?.Length > 200) DgError("sensitiveCategory", "sensitiveCategory must not exceed 200 characters.");
        if (dg.RetentionTrigger?.Length > 300) DgError("retentionTrigger", "retentionTrigger must not exceed 300 characters.");
        if (dg.DeletionMechanism?.Length > 500) DgError("deletionMechanism", "deletionMechanism must not exceed 500 characters.");

        if (dg.SystemOfRecordElementId is Guid sorId && elementsInPayloadById is not null)
        {
            if (elementsInPayloadById.TryGetValue(sorId, out var sorType))
            {
                if (sorType != ElementTypes.ArchiMateApplicationComponent)
                    DgError("systemOfRecordElementId", "systemOfRecordElementId must reference an ArchiMate_ApplicationComponent.");
            }
            else if (requireSystemOfRecordInPayload)
            {
                DgError("systemOfRecordElementId", $"Referenced systemOfRecordElementId '{sorId:D}' does not exist in elements.");
            }
        }
    }

    public static void ValidateRelationshipFields(
        string relPath,
        Guid relId,
        Guid sourceElementId,
        Guid targetElementId,
        string relationshipType,
        string? accessType,
        string? influenceModifier,
        bool? isDirected,
        string? sourceMultiplicity,
        string? targetMultiplicity,
        string? sourceRole,
        string? targetRole,
        string? stereotype,
        bool? isDefaultFlow,
        string? conditionExpression,
        string? crudFlags,
        bool? isSystemOfRecord,
        IReadOnlyDictionary<Guid, string> elementTypesById,
        List<ImportErrorDto> errors)
    {
        var entityId = relId.ToString("D");

        var hasSourceEl = elementTypesById.TryGetValue(sourceElementId, out var sourceType);
        if (!hasSourceEl)
        {
            errors.Add(new ImportErrorDto(
                $"{relPath}.sourceElementId",
                entityId,
                $"Referenced sourceElementId '{sourceElementId:D}' does not exist in elements."));
        }

        var hasTargetEl = elementTypesById.TryGetValue(targetElementId, out var targetType);
        if (!hasTargetEl)
        {
            errors.Add(new ImportErrorDto(
                $"{relPath}.targetElementId",
                entityId,
                $"Referenced targetElementId '{targetElementId:D}' does not exist in elements."));
        }

        if (hasSourceEl && hasTargetEl)
        {
            if (!ArchiMateRelationshipMatrix.ValidateRelationship(
                    sourceType!,
                    targetType!,
                    relationshipType,
                    string.IsNullOrWhiteSpace(accessType) ? null : accessType.Trim(),
                    string.IsNullOrWhiteSpace(influenceModifier) ? null : influenceModifier.Trim(),
                    isDirected,
                    out var relError,
                    out _,
                    string.IsNullOrWhiteSpace(sourceMultiplicity) ? null : sourceMultiplicity.Trim(),
                    string.IsNullOrWhiteSpace(targetMultiplicity) ? null : targetMultiplicity.Trim(),
                    string.IsNullOrWhiteSpace(sourceRole) ? null : sourceRole.Trim(),
                    string.IsNullOrWhiteSpace(targetRole) ? null : targetRole.Trim(),
                    string.IsNullOrWhiteSpace(stereotype) ? null : stereotype.Trim(),
                    isDefaultFlow,
                    string.IsNullOrWhiteSpace(conditionExpression) ? null : conditionExpression.Trim(),
                    string.IsNullOrWhiteSpace(crudFlags) ? null : crudFlags.Trim(),
                    isSystemOfRecord))
            {
                errors.Add(new ImportErrorDto(
                    $"{relPath}.relationshipType",
                    entityId,
                    relError ?? $"Relationship '{relationshipType}' is not allowed between '{sourceType}' and '{targetType}'."));
            }
        }
    }

    public static void ValidateViewNodesAndEdges(
        string viewPathPrefix,
        Guid viewId,
        IReadOnlyList<ImportViewNode> nodes,
        IReadOnlyList<ImportViewEdge> edges,
        IReadOnlyDictionary<Guid, string> elementTypesById,
        IReadOnlyDictionary<Guid, (Guid SourceElementId, Guid TargetElementId)> relationshipsById,
        Action<Guid, string> trackId,
        List<ImportErrorDto> errors)
    {
        var viewNodesById = new Dictionary<Guid, ImportViewNode>();
        for (var j = 0; j < nodes.Count; j++)
        {
            var node = nodes[j];
            var nodeEntityId = node.Id.ToString("D");
            trackId(node.Id, $"{viewPathPrefix}.nodes[{j}].id");
            viewNodesById.TryAdd(node.Id, node);

            if (!elementTypesById.ContainsKey(node.ElementId))
            {
                errors.Add(new ImportErrorDto(
                    $"{viewPathPrefix}.nodes[{j}].elementId",
                    nodeEntityId,
                    $"Referenced elementId '{node.ElementId:D}' does not exist in elements."));
            }
        }

        for (var j = 0; j < nodes.Count; j++)
        {
            var node = nodes[j];
            if (!node.ParentNodeId.HasValue) continue;

            var nodeEntityId = node.Id.ToString("D");
            var parentId = node.ParentNodeId.Value;

            if (parentId == node.Id)
            {
                errors.Add(new ImportErrorDto(
                    $"{viewPathPrefix}.nodes[{j}].parentNodeId",
                    nodeEntityId,
                    $"Node '{node.Id:D}' cannot reference itself as parentNodeId."));
                continue;
            }

            if (!viewNodesById.TryGetValue(parentId, out var parentNode))
            {
                errors.Add(new ImportErrorDto(
                    $"{viewPathPrefix}.nodes[{j}].parentNodeId",
                    nodeEntityId,
                    $"Referenced parentNodeId '{parentId:D}' does not exist in view '{viewId:D}' nodes."));
                continue;
            }

            var visited = new HashSet<Guid> { node.Id };
            var cursor = node.ParentNodeId;
            while (cursor.HasValue)
            {
                if (!visited.Add(cursor.Value))
                {
                    errors.Add(new ImportErrorDto(
                        $"{viewPathPrefix}.nodes[{j}].parentNodeId",
                        nodeEntityId,
                        $"Circular parentNodeId hierarchy detected involving node '{node.Id:D}'."));
                    break;
                }
                cursor = viewNodesById.TryGetValue(cursor.Value, out var nextNode) ? nextNode.ParentNodeId : null;
            }

            if (elementTypesById.TryGetValue(parentNode.ElementId, out var parentType) &&
                elementTypesById.TryGetValue(node.ElementId, out var childType) &&
                !BpmnRelationshipMatrix.IsValidParentChild(parentType, childType, out var parentChildError))
            {
                errors.Add(new ImportErrorDto(
                    $"{viewPathPrefix}.nodes[{j}].parentNodeId",
                    nodeEntityId,
                    parentChildError ?? "Invalid parent-child node containment."));
            }
        }

        for (var j = 0; j < edges.Count; j++)
        {
            var edge = edges[j];
            var edgeEntityId = edge.Id.ToString("D");
            trackId(edge.Id, $"{viewPathPrefix}.edges[{j}].id");

            var hasRel = relationshipsById.TryGetValue(edge.RelationshipId, out var rel);
            if (!hasRel)
            {
                errors.Add(new ImportErrorDto(
                    $"{viewPathPrefix}.edges[{j}].relationshipId",
                    edgeEntityId,
                    $"Referenced relationshipId '{edge.RelationshipId:D}' does not exist in relationships."));
            }

            var hasSource = viewNodesById.TryGetValue(edge.SourceNodeId, out var sourceNode);
            if (!hasSource)
            {
                errors.Add(new ImportErrorDto(
                    $"{viewPathPrefix}.edges[{j}].sourceNodeId",
                    edgeEntityId,
                    $"Referenced sourceNodeId '{edge.SourceNodeId:D}' does not exist in view '{viewId:D}' nodes."));
            }

            var hasTarget = viewNodesById.TryGetValue(edge.TargetNodeId, out var targetNode);
            if (!hasTarget)
            {
                errors.Add(new ImportErrorDto(
                    $"{viewPathPrefix}.edges[{j}].targetNodeId",
                    edgeEntityId,
                    $"Referenced targetNodeId '{edge.TargetNodeId:D}' does not exist in view '{viewId:D}' nodes."));
            }

            if (hasRel && hasSource && rel.SourceElementId != sourceNode!.ElementId)
            {
                errors.Add(new ImportErrorDto(
                    $"{viewPathPrefix}.edges[{j}].sourceNodeId",
                    edgeEntityId,
                    $"Source node '{edge.SourceNodeId:D}' references element '{sourceNode.ElementId:D}', which does not match relationship sourceElementId '{rel.SourceElementId:D}'."));
            }

            if (hasRel && hasTarget && rel.TargetElementId != targetNode!.ElementId)
            {
                errors.Add(new ImportErrorDto(
                    $"{viewPathPrefix}.edges[{j}].targetNodeId",
                    edgeEntityId,
                    $"Target node '{edge.TargetNodeId:D}' references element '{targetNode.ElementId:D}', which does not match relationship targetElementId '{rel.TargetElementId:D}'."));
            }
        }
    }

    public static List<ImportViewNode> OrderViewNodesTopologically(List<ImportViewNode> nodes)
    {
        var remaining = new Queue<ImportViewNode>(nodes);
        var inserted = new HashSet<Guid>();
        var ordered = new List<ImportViewNode>(nodes.Count);

        var maxIterations = nodes.Count * nodes.Count + nodes.Count + 1;
        var iterations = 0;

        while (remaining.Count > 0 && iterations++ < maxIterations)
        {
            var node = remaining.Dequeue();
            if (!node.ParentNodeId.HasValue || inserted.Contains(node.ParentNodeId.Value))
            {
                ordered.Add(node);
                inserted.Add(node.Id);
            }
            else
            {
                remaining.Enqueue(node);
            }
        }

        while (remaining.Count > 0)
        {
            ordered.Add(remaining.Dequeue());
        }

        return ordered;
    }

    public static async Task<(IReadOnlyList<WorkspaceUserRef> Users, IReadOnlyList<WorkspaceTeamRef> Teams)> LoadWorkspaceMembersAndTeamsAsync(
        EaToolDbContext db,
        Guid projectId,
        bool includeInactiveUsers,
        CancellationToken ct)
    {
        var projectTeamId = await db.Projects
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(p => p.Id == projectId)
            .Select(p => (Guid?)p.TeamId)
            .SingleOrDefaultAsync(ct);

        if (!projectTeamId.HasValue)
        {
            return ([], []);
        }

        var sharedTeamIds = await db.ProjectTeamShares
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(s => s.ProjectId == projectId)
            .Select(s => s.TeamId)
            .ToListAsync(ct);

        var teamIds = new HashSet<Guid>(sharedTeamIds) { projectTeamId.Value };

        var teams = await db.Teams
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(t => teamIds.Contains(t.Id))
            .Select(t => new WorkspaceTeamRef(t.Id, t.Name))
            .ToListAsync(ct);

        var usersQuery =
            from m in db.TeamMembers.AsNoTracking().IgnoreQueryFilters()
            join u in db.Users.AsNoTracking() on m.UserId equals u.Id
            where teamIds.Contains(m.TeamId) && (includeInactiveUsers || u.IsActive)
            select new WorkspaceUserRef(u.Id, u.Email, u.DisplayName);

        var users = (await usersQuery.ToListAsync(ct))
            .GroupBy(u => u.UserId)
            .Select(g => g.First())
            .ToList();

        return (users, teams);
    }

    public static Guid? ResolveUserId(
        IReadOnlyList<WorkspaceUserRef> users,
        string? email,
        string? displayName,
        string contextLabel,
        List<string> warnings)
    {
        var trimmedEmail = string.IsNullOrWhiteSpace(email) ? null : email.Trim();
        var trimmedName = string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim();
        if (trimmedEmail is null && trimmedName is null)
        {
            return null;
        }

        if (trimmedEmail is not null)
        {
            var byEmail = users
                .Where(u => string.Equals(u.Email, trimmedEmail, StringComparison.OrdinalIgnoreCase))
                .Select(u => u.UserId)
                .Distinct()
                .ToList();

            if (byEmail.Count == 1)
            {
                return byEmail[0];
            }
        }

        if (trimmedName is not null)
        {
            var byName = users
                .Where(u => string.Equals(u.DisplayName, trimmedName, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(u.Email, trimmedName, StringComparison.OrdinalIgnoreCase))
                .Select(u => u.UserId)
                .Distinct()
                .ToList();

            if (byName.Count == 1)
            {
                return byName[0];
            }

            if (byName.Count > 1)
            {
                warnings.Add($"{contextLabel}: Benutzer „{trimmedName}“ ist im Workspace nicht eindeutig und wurde nicht zugeordnet.");
                return null;
            }
        }

        var label = trimmedEmail ?? trimmedName!;
        warnings.Add($"{contextLabel}: Benutzer „{label}“ konnte im Workspace nicht aufgelöst werden.");
        return null;
    }

    public static Guid? ResolveTeamId(
        IReadOnlyList<WorkspaceTeamRef> teams,
        string? teamName,
        string contextLabel,
        List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(teamName))
        {
            return null;
        }

        var trimmed = teamName.Trim();
        var matches = teams
            .Where(t => string.Equals(t.Name, trimmed, StringComparison.OrdinalIgnoreCase))
            .Select(t => t.TeamId)
            .Distinct()
            .ToList();

        if (matches.Count == 1)
        {
            return matches[0];
        }

        if (matches.Count > 1)
        {
            warnings.Add($"{contextLabel}: Abteilung „{trimmed}“ ist im Workspace mehrdeutig – Pflegehoheit nicht gesetzt.");
            return null;
        }

        warnings.Add($"{contextLabel}: Abteilung „{trimmed}“ existiert im Ziel-Workspace nicht – Pflegehoheit nicht gesetzt.");
        return null;
    }
}
