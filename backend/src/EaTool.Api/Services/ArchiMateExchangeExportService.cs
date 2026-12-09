using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Portfolio;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services;

public sealed record ArchiMateExportResult(
    string FileName,
    byte[] XmlBytes,
    int SkippedElements,
    int SkippedRelationships,
    int SkippedViews);

public sealed record ArchiMateExportOutcome(
    bool Found,
    bool HasContent,
    string? ErrorMessage,
    ArchiMateExportResult? Result)
{
    public static ArchiMateExportOutcome NotFound() => new(false, false, null, null);

    public static ArchiMateExportOutcome Empty(string message) => new(true, false, message, null);

    public static ArchiMateExportOutcome Ok(ArchiMateExportResult result) => new(true, true, null, result);
}

/// <summary>
/// Exports ArchiMate models on View, Workspace (Project), and Tenant levels as Open Group
/// ArchiMate Model Exchange File Format (AMEFF 3.1/3.2) XML conforming to <c>archimate3_Diagram.xsd</c>.
/// </summary>
public sealed class ArchiMateExchangeExportService
{
    private const string ArchiPrefix = "ArchiMate_";
    private const string ArchiMateNamespace = "http://www.opengroup.org/xsd/archimate/3.0/";
    private const string XsiNamespace = "http://www.w3.org/2001/XMLSchema-instance";
    private const string DcNamespace = "http://purl.org/dc/elements/1.1/";
    private const string SchemaLocation =
        "http://www.opengroup.org/xsd/archimate/3.0/ http://www.opengroup.org/xsd/archimate/3.1/archimate3_Diagram.xsd " +
        "http://purl.org/dc/elements/1.1/ http://www.opengroup.org/xsd/archimate/3.1/dc.xsd";

    private static readonly XNamespace ArchiNs = ArchiMateNamespace;
    private static readonly XNamespace XsiNs = XsiNamespace;
    private static readonly XNamespace DcNs = DcNamespace;

    private static readonly IReadOnlySet<string> ValidXmlElementTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        "BusinessActor", "BusinessRole", "BusinessCollaboration", "BusinessInterface",
        "BusinessProcess", "BusinessFunction", "BusinessInteraction", "BusinessEvent",
        "BusinessService", "BusinessObject", "Contract", "Representation", "Product",
        "ApplicationComponent", "ApplicationCollaboration", "ApplicationInterface",
        "ApplicationFunction", "ApplicationInteraction", "ApplicationProcess",
        "ApplicationEvent", "ApplicationService", "DataObject",
        "Node", "Device", "SystemSoftware", "TechnologyCollaboration", "TechnologyInterface",
        "Path", "CommunicationNetwork", "TechnologyFunction", "TechnologyProcess",
        "TechnologyInteraction", "TechnologyEvent", "TechnologyService", "Artifact",
        "Equipment", "Facility", "DistributionNetwork", "Material",
        "Stakeholder", "Driver", "Assessment", "Goal", "Outcome", "Principle",
        "Requirement", "Constraint", "Meaning", "Value",
        "Resource", "Capability", "CourseOfAction", "ValueStream",
        "WorkPackage", "Deliverable", "ImplementationEvent", "Plateau", "Gap",
        "Grouping", "Location", "AndJunction", "OrJunction"
    };

    private static readonly IReadOnlySet<string> ValidArchiMateRelationshipTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        RelationshipTypes.Composition,
        RelationshipTypes.Aggregation,
        RelationshipTypes.Assignment,
        RelationshipTypes.Realization,
        RelationshipTypes.Serving,
        RelationshipTypes.Access,
        RelationshipTypes.Influence,
        RelationshipTypes.Triggering,
        RelationshipTypes.Flow,
        RelationshipTypes.Specialization,
        RelationshipTypes.Association
    };

    private static readonly IReadOnlyDictionary<string, string> ViewpointMap =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [ViewTypes.ArchiMateLayered] = "Layered",
            [ViewTypes.ArchiMateApplication] = "Application Cooperation",
            [ViewTypes.ArchiMateBusiness] = "Business Process Cooperation",
            [ViewTypes.ArchiMateTechnology] = "Technology",
            [ViewTypes.ArchiMateStrategy] = "Strategy",
            [ViewTypes.ArchiMateMotivation] = "Motivation",
            [ViewTypes.ArchiMateImplementationMigration] = "Implementation and Migration"
        };

    private readonly EaToolDbContext _db;
    private readonly TimeProvider _timeProvider;

    public ArchiMateExchangeExportService(EaToolDbContext db, TimeProvider timeProvider)
    {
        _db = db;
        _timeProvider = timeProvider;
    }

    public async Task<ArchiMateExportOutcome> ExportViewAsync(
        Guid projectId,
        Guid viewId,
        CancellationToken ct = default)
    {
        var project = await _db.Projects
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == projectId, ct);
        if (project is null)
        {
            return ArchiMateExportOutcome.NotFound();
        }

        var view = await _db.DiagramViews
            .AsNoTracking()
            .AsSplitQuery()
            .Include(v => v.Nodes)
            .Include(v => v.Edges)
            .Include(v => v.OwnerUser)
            .SingleOrDefaultAsync(v => v.ProjectId == projectId && v.Id == viewId, ct);
        if (view is null)
        {
            return ArchiMateExportOutcome.NotFound();
        }

        var bundle = await LoadProjectBundleAsync(project, includeViews: false, ct);
        var elementsById = bundle.Elements.ToDictionary(e => e.Id);

        var archiMateNodes = new List<ViewNode>();
        var archiMateNodeIds = new HashSet<Guid>();
        var skippedElements = 0;

        foreach (var node in view.Nodes)
        {
            if (elementsById.TryGetValue(node.ElementId, out var el) && IsArchiMateElement(el.ElementType))
            {
                archiMateNodes.Add(node);
                archiMateNodeIds.Add(node.Id);
            }
            else
            {
                skippedElements++;
            }
        }

        if (archiMateNodes.Count == 0)
        {
            return ArchiMateExportOutcome.Empty("Diese View enthält keine ArchiMate-Elemente für den XML-Export.");
        }

        var placedElementIds = archiMateNodes.Select(n => n.ElementId).ToHashSet();
        var exportedElements = bundle.Elements
            .Where(e => placedElementIds.Contains(e.Id))
            .ToList();

        var eligibleRelationships = SelectExportableRelationships(bundle.Relationships, placedElementIds);
        var exportedEdges = SelectExportableEdges(view.Edges, archiMateNodeIds,
            eligibleRelationships.Select(relationship => relationship.Id).ToHashSet());
        var exportedEdgeRelIds = exportedEdges.Select(edge => edge.RelationshipId).ToHashSet();
        var exportedRelationships = eligibleRelationships.Where(relationship => exportedEdgeRelIds.Contains(relationship.Id)).ToList();
        var skippedRelationships = view.Edges.Count - exportedEdges.Count;

        var scope = new ExportScopeData(
            ModelId: view.Id,
            ModelName: view.Name,
            ModelDescription: string.IsNullOrWhiteSpace(view.Description) ? project.Description : view.Description,
            IsTenantExport: false,
            Workspaces:
            [
                bundle with
                {
                    Elements = exportedElements,
                    Relationships = exportedRelationships,
                    Views = [view]
                }
            ]);

        var xmlBytes = BuildXml(scope);
        var fileName = $"{ModelExportService.SanitizeFileName(view.Name)}.archimate.xml";
        return ArchiMateExportOutcome.Ok(new ArchiMateExportResult(
            FileName: fileName,
            XmlBytes: xmlBytes,
            SkippedElements: skippedElements,
            SkippedRelationships: skippedRelationships,
            SkippedViews: 0));
    }

    public async Task<ArchiMateExportOutcome> ExportProjectAsync(
        Guid projectId,
        CancellationToken ct = default)
    {
        var project = await _db.Projects
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == projectId, ct);
        if (project is null)
        {
            return ArchiMateExportOutcome.NotFound();
        }

        var bundle = await LoadProjectBundleAsync(project, includeViews: true, ct);
        var filtered = FilterProjectBundle(bundle);

        if (filtered.ExportedElements.Count == 0)
        {
            return ArchiMateExportOutcome.Empty("Dieser Workspace enthält keine ArchiMate-Elemente für den XML-Export.");
        }

        var scope = new ExportScopeData(
            ModelId: project.Id,
            ModelName: project.Name,
            ModelDescription: project.Description,
            IsTenantExport: false,
            Workspaces:
            [
                bundle with
                {
                    Elements = filtered.ExportedElements,
                    Relationships = filtered.ExportedRelationships,
                    Views = filtered.ExportedViews
                }
            ]);

        var xmlBytes = BuildXml(scope);
        var fileName = $"{ModelExportService.SanitizeFileName(project.Name)}.archimate.xml";
        return ArchiMateExportOutcome.Ok(new ArchiMateExportResult(
            FileName: fileName,
            XmlBytes: xmlBytes,
            SkippedElements: filtered.SkippedElements,
            SkippedRelationships: filtered.SkippedRelationships,
            SkippedViews: filtered.SkippedViews));
    }

    public async Task<ArchiMateExportOutcome> ExportTenantAsync(
        Guid tenantId,
        CancellationToken ct = default)
    {
        _db.ActiveTenantId = tenantId;
        var tenant = await _db.Tenants
            .AsNoTracking()
            .SingleOrDefaultAsync(t => t.Id == tenantId, ct);
        if (tenant is null)
        {
            return ArchiMateExportOutcome.NotFound();
        }

        var projects = await _db.Projects
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId)
            .OrderBy(p => p.Name)
            .ThenBy(p => p.Id)
            .ToListAsync(ct);

        var projectIds = projects.Select(p => p.Id).ToList();
        var bundles = await LoadTenantBundlesAsync(projects, projectIds, ct);

        var workspaceScopes = new List<WorkspaceBundle>();
        var totalExportedElements = 0;
        var totalSkippedElements = 0;
        var totalSkippedRelationships = 0;
        var totalSkippedViews = 0;

        foreach (var bundle in bundles)
        {
            var filtered = FilterProjectBundle(bundle);
            totalExportedElements += filtered.ExportedElements.Count;
            totalSkippedElements += filtered.SkippedElements;
            totalSkippedRelationships += filtered.SkippedRelationships;
            totalSkippedViews += filtered.SkippedViews;

            if (filtered.ExportedElements.Count > 0 || filtered.ExportedViews.Count > 0)
            {
                workspaceScopes.Add(bundle with
                {
                    Elements = filtered.ExportedElements,
                    Relationships = filtered.ExportedRelationships,
                    Views = filtered.ExportedViews
                });
            }
        }

        if (totalExportedElements == 0)
        {
            return ArchiMateExportOutcome.Empty("Dieser Mandant enthält keine ArchiMate-Elemente für den XML-Export.");
        }

        var scope = new ExportScopeData(
            ModelId: tenant.Id,
            ModelName: tenant.Name,
            ModelDescription: $"Zusammengeführter ArchiMate-Export des Mandanten „{tenant.Name}“",
            IsTenantExport: true,
            Workspaces: workspaceScopes);

        var xmlBytes = BuildXml(scope);
        var fileName = $"mandant-{ModelExportService.SanitizeFileName(tenant.Name)}.archimate.xml";
        return ArchiMateExportOutcome.Ok(new ArchiMateExportResult(
            FileName: fileName,
            XmlBytes: xmlBytes,
            SkippedElements: totalSkippedElements,
            SkippedRelationships: totalSkippedRelationships,
            SkippedViews: totalSkippedViews));
    }

    private async Task<WorkspaceBundle> LoadProjectBundleAsync(
        Project project,
        bool includeViews,
        CancellationToken ct)
    {
        var projectId = project.Id;

        var modelRoots = await _db.ModelRoots
            .AsNoTracking()
            .Where(mr => mr.ProjectId == projectId)
            .OrderBy(mr => mr.SortOrder)
            .ThenBy(mr => mr.Name)
            .ThenBy(mr => mr.Id)
            .ToListAsync(ct);

        var packages = await _db.Packages
            .AsNoTracking()
            .Where(p => p.ProjectId == projectId)
            .OrderBy(p => p.SortOrder)
            .ThenBy(p => p.Name)
            .ThenBy(p => p.Id)
            .ToListAsync(ct);

        var elements = await _db.ModelElements
            .AsNoTracking()
            .Include(e => e.Tags)
            .Include(e => e.OwnerUser)
            .Where(e => e.ProjectId == projectId)
            .OrderBy(e => e.SortOrder)
            .ThenBy(e => e.Title)
            .ThenBy(e => e.Id)
            .ToListAsync(ct);

        var relationships = await _db.ModelRelationships
            .AsNoTracking()
            .Include(r => r.ExchangedObjects)
            .Where(r => r.ProjectId == projectId)
            .OrderBy(r => r.Id)
            .ToListAsync(ct);

        var views = includeViews
            ? await _db.DiagramViews
                .AsNoTracking()
                .AsSplitQuery()
                .Include(v => v.Nodes)
                .Include(v => v.Edges)
                .Include(v => v.OwnerUser)
                .Where(v => v.ProjectId == projectId)
                .OrderBy(v => v.SortOrder)
                .ThenBy(v => v.Name)
                .ThenBy(v => v.Id)
                .ToListAsync(ct)
            : [];

        var portfolioConfig = await _db.PortfolioConfigs
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.ProjectId == projectId, ct);

        var portfolioCriteria = await _db.PortfolioCriteria
            .AsNoTracking()
            .Where(c => c.ProjectId == projectId)
            .OrderBy(c => c.Dimension)
            .ThenBy(c => c.SortOrder)
            .ToListAsync(ct);

        var appAssessments = await _db.ApplicationAssessments
            .AsNoTracking()
            .Include(a => a.CriterionScores)
            .Where(a => a.ProjectId == projectId)
            .ToListAsync(ct);

        var capAssessments = await _db.CapabilityAssessments
            .AsNoTracking()
            .Where(a => a.ProjectId == projectId)
            .ToListAsync(ct);

        return new WorkspaceBundle(
            Project: project,
            ModelRoots: modelRoots,
            Packages: packages,
            Elements: elements,
            Relationships: relationships,
            Views: views,
            PortfolioConfig: portfolioConfig,
            PortfolioCriteria: portfolioCriteria,
            ApplicationAssessmentsByElementId: appAssessments.ToDictionary(a => a.ElementId),
            CapabilityAssessmentsByElementId: capAssessments.ToDictionary(a => a.ElementId));
    }

    private async Task<List<WorkspaceBundle>> LoadTenantBundlesAsync(
        List<Project> projects,
        List<Guid> projectIds,
        CancellationToken ct)
    {
        if (projectIds.Count == 0)
        {
            return [];
        }

        var modelRoots = await _db.ModelRoots
            .AsNoTracking()
            .Where(mr => projectIds.Contains(mr.ProjectId))
            .OrderBy(mr => mr.SortOrder)
            .ThenBy(mr => mr.Name)
            .ThenBy(mr => mr.Id)
            .ToListAsync(ct);

        var packages = await _db.Packages
            .AsNoTracking()
            .Where(p => projectIds.Contains(p.ProjectId))
            .OrderBy(p => p.SortOrder)
            .ThenBy(p => p.Name)
            .ThenBy(p => p.Id)
            .ToListAsync(ct);

        var elements = await _db.ModelElements
            .AsNoTracking()
            .Include(e => e.Tags)
            .Include(e => e.OwnerUser)
            .Where(e => projectIds.Contains(e.ProjectId))
            .OrderBy(e => e.SortOrder)
            .ThenBy(e => e.Title)
            .ThenBy(e => e.Id)
            .ToListAsync(ct);

        var relationships = await _db.ModelRelationships
            .AsNoTracking()
            .Include(r => r.ExchangedObjects)
            .Where(r => projectIds.Contains(r.ProjectId))
            .OrderBy(r => r.Id)
            .ToListAsync(ct);

        var views = await _db.DiagramViews
            .AsNoTracking()
            .AsSplitQuery()
            .Include(v => v.Nodes)
            .Include(v => v.Edges)
            .Include(v => v.OwnerUser)
            .Where(v => projectIds.Contains(v.ProjectId))
            .OrderBy(v => v.SortOrder)
            .ThenBy(v => v.Name)
            .ThenBy(v => v.Id)
            .ToListAsync(ct);

        var portfolioConfigs = await _db.PortfolioConfigs
            .AsNoTracking()
            .Where(c => projectIds.Contains(c.ProjectId))
            .ToListAsync(ct);

        var portfolioCriteria = await _db.PortfolioCriteria
            .AsNoTracking()
            .Where(c => projectIds.Contains(c.ProjectId))
            .OrderBy(c => c.Dimension)
            .ThenBy(c => c.SortOrder)
            .ToListAsync(ct);

        var appAssessments = await _db.ApplicationAssessments
            .AsNoTracking()
            .Include(a => a.CriterionScores)
            .Where(a => projectIds.Contains(a.ProjectId))
            .ToListAsync(ct);

        var capAssessments = await _db.CapabilityAssessments
            .AsNoTracking()
            .Where(a => projectIds.Contains(a.ProjectId))
            .ToListAsync(ct);

        var rootsByProj = modelRoots.GroupBy(x => x.ProjectId).ToDictionary(g => g.Key, g => g.ToList());
        var pkgsByProj = packages.GroupBy(x => x.ProjectId).ToDictionary(g => g.Key, g => g.ToList());
        var elsByProj = elements.GroupBy(x => x.ProjectId).ToDictionary(g => g.Key, g => g.ToList());
        var relsByProj = relationships.GroupBy(x => x.ProjectId).ToDictionary(g => g.Key, g => g.ToList());
        var viewsByProj = views.GroupBy(x => x.ProjectId).ToDictionary(g => g.Key, g => g.ToList());
        var configsByProj = portfolioConfigs.ToDictionary(x => x.ProjectId);
        var criteriaByProj = portfolioCriteria.GroupBy(x => x.ProjectId).ToDictionary(g => g.Key, g => g.ToList());
        var appByProj = appAssessments.GroupBy(x => x.ProjectId).ToDictionary(g => g.Key, g => g.ToDictionary(a => a.ElementId));
        var capByProj = capAssessments.GroupBy(x => x.ProjectId).ToDictionary(g => g.Key, g => g.ToDictionary(a => a.ElementId));

        return projects.Select(p => new WorkspaceBundle(
            Project: p,
            ModelRoots: rootsByProj.GetValueOrDefault(p.Id) ?? [],
            Packages: pkgsByProj.GetValueOrDefault(p.Id) ?? [],
            Elements: elsByProj.GetValueOrDefault(p.Id) ?? [],
            Relationships: relsByProj.GetValueOrDefault(p.Id) ?? [],
            Views: viewsByProj.GetValueOrDefault(p.Id) ?? [],
            PortfolioConfig: configsByProj.GetValueOrDefault(p.Id),
            PortfolioCriteria: criteriaByProj.GetValueOrDefault(p.Id) ?? [],
            ApplicationAssessmentsByElementId: appByProj.GetValueOrDefault(p.Id) ?? new Dictionary<Guid, ApplicationAssessment>(),
            CapabilityAssessmentsByElementId: capByProj.GetValueOrDefault(p.Id) ?? new Dictionary<Guid, CapabilityAssessment>()
        )).ToList();
    }

    private static List<ModelRelationship> SelectExportableRelationships(
        IEnumerable<ModelRelationship> relationships, HashSet<Guid> elementIds) =>
        SelectWithAvailableDependency(relationships.Where(relationship =>
            ValidArchiMateRelationshipTypes.Contains(relationship.RelationshipType) &&
            (relationship.SourceElementId is not { } source || elementIds.Contains(source)) &&
            (relationship.TargetElementId is not { } target || elementIds.Contains(target))),
            relationship => relationship.Id,
            relationship => relationship.SourceRelationshipId ?? relationship.TargetRelationshipId);

    private static List<ViewEdge> SelectExportableEdges(
        IEnumerable<ViewEdge> edges, HashSet<Guid> nodeIds, HashSet<Guid> relationshipIds) =>
        SelectWithAvailableDependency(edges.Where(edge =>
            relationshipIds.Contains(edge.RelationshipId) &&
            (edge.SourceNodeId is not { } source || nodeIds.Contains(source)) &&
            (edge.TargetNodeId is not { } target || nodeIds.Contains(target))),
            edge => edge.Id, edge => edge.SourceEdgeId ?? edge.TargetEdgeId);

    private static List<T> SelectWithAvailableDependency<T>(
        IEnumerable<T> candidates, Func<T, Guid> idOf, Func<T, Guid?> dependencyOf)
    {
        var included = new List<T>();
        var waiting = new Dictionary<Guid, List<T>>();
        foreach (var candidate in candidates.OrderBy(idOf))
        {
            if (dependencyOf(candidate) is { } dependency)
            {
                if (!waiting.TryGetValue(dependency, out var dependents))
                    waiting[dependency] = dependents = [];
                dependents.Add(candidate);
            }
            else
            {
                included.Add(candidate);
            }
        }
        for (var index = 0; index < included.Count; index++)
        {
            if (waiting.Remove(idOf(included[index]), out var dependents))
                included.AddRange(dependents);
        }
        return included;
    }

    private static FilteredWorkspaceResult FilterProjectBundle(WorkspaceBundle bundle)
    {
        var exportedElements = new List<ModelElement>();
        var skippedElements = 0;

        foreach (var el in bundle.Elements)
        {
            if (IsArchiMateElement(el.ElementType))
            {
                exportedElements.Add(el);
            }
            else
            {
                skippedElements++;
            }
        }

        var exportedElementIds = exportedElements.Select(e => e.Id).ToHashSet();

        var exportedRelationships = SelectExportableRelationships(bundle.Relationships, exportedElementIds);
        var skippedRelationships = bundle.Relationships.Count - exportedRelationships.Count;

        var exportedViews = new List<DiagramView>();
        var skippedViews = 0;

        foreach (var view in bundle.Views)
        {
            var hasArchiNode = view.Nodes.Any(n => exportedElementIds.Contains(n.ElementId));
            var isEmptyArchiView = view.Nodes.Count == 0 && ViewpointMap.ContainsKey(view.ViewType);

            if (hasArchiNode || isEmptyArchiView)
            {
                exportedViews.Add(view);
            }
            else
            {
                skippedViews++;
            }
        }

        return new FilteredWorkspaceResult(
            exportedElements,
            exportedRelationships,
            exportedViews,
            skippedElements,
            skippedRelationships,
            skippedViews);
    }

    private byte[] BuildXml(ExportScopeData scope)
    {
        var propertyRegistry = new PropertyDefinitionRegistry();

        var elementXmlItems = new List<XElement>();
        var relationshipXmlItems = new List<XElement>();
        var viewXmlItems = new List<XElement>();

        var exportedElementIds = new HashSet<Guid>();
        var exportedRelationshipIds = new HashSet<Guid>();

        foreach (var ws in scope.Workspaces)
        {
            var validCriterionIds = ws.PortfolioCriteria.Select(c => c.Id).ToHashSet();

            foreach (var el in ws.Elements)
            {
                exportedElementIds.Add(el.Id);
                elementXmlItems.Add(BuildElementXml(el, ws, validCriterionIds, scope.IsTenantExport, propertyRegistry));
            }

            foreach (var rel in ws.Relationships)
            {
                exportedRelationshipIds.Add(rel.Id);
                relationshipXmlItems.Add(BuildRelationshipXml(rel, propertyRegistry));
            }
        }

        foreach (var ws in scope.Workspaces)
        {
            foreach (var view in ws.Views)
            {
                viewXmlItems.Add(BuildViewXml(
                    view,
                    ws.Project.Name,
                    exportedElementIds,
                    exportedRelationshipIds,
                    scope.IsTenantExport,
                    propertyRegistry));
            }
        }

        var root = new XElement(
            ArchiNs + "model",
            new XAttribute(XNamespace.Xmlns + "xsi", XsiNamespace),
            new XAttribute(XNamespace.Xmlns + "dc", DcNamespace),
            new XAttribute(XsiNs + "schemaLocation", SchemaLocation),
            new XAttribute("identifier", $"model-{scope.ModelId:N}"),
            new XAttribute("version", "3.2"));

        root.Add(CreateLangElement("name", scope.ModelName));

        if (!string.IsNullOrWhiteSpace(scope.ModelDescription))
        {
            root.Add(CreateLangElement("documentation", scope.ModelDescription.Trim()));
        }

        // Metadata (Dublin Core 1.1)
        var exportedIso = DateTime.SpecifyKind(_timeProvider.GetUtcNow().UtcDateTime, DateTimeKind.Utc)
            .ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

        var metadata = new XElement(
            ArchiNs + "metadata",
            new XElement(ArchiNs + "schema", "Dublin Core"),
            new XElement(ArchiNs + "schemaversion", "1.1"),
            new XElement(DcNs + "title", CreateXmlLangAttr(), scope.ModelName),
            new XElement(DcNs + "creator", "Urbanist"),
            new XElement(DcNs + "date", exportedIso));

        if (!string.IsNullOrWhiteSpace(scope.ModelDescription))
        {
            metadata.Add(new XElement(DcNs + "description", CreateXmlLangAttr(), scope.ModelDescription.Trim()));
        }

        root.Add(metadata);

        if (elementXmlItems.Count > 0)
        {
            root.Add(new XElement(ArchiNs + "elements", elementXmlItems));
        }

        if (relationshipXmlItems.Count > 0)
        {
            root.Add(new XElement(ArchiNs + "relationships", relationshipXmlItems));
        }

        var organizations = BuildOrganizationsXml(scope);
        if (organizations is not null)
        {
            root.Add(organizations);
        }

        var propDefs = propertyRegistry.BuildXml();
        if (propDefs is not null)
        {
            root.Add(propDefs);
        }

        if (viewXmlItems.Count > 0)
        {
            root.Add(new XElement(
                ArchiNs + "views",
                new XElement(ArchiNs + "diagrams", viewXmlItems)));
        }

        var doc = new XDocument(new XDeclaration("1.0", "utf-8", null), root);
        using var ms = new MemoryStream();
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = true,
            IndentChars = "  "
        };
        using (var writer = XmlWriter.Create(ms, settings))
        {
            doc.Save(writer);
        }
        return ms.ToArray();
    }

    private static XElement BuildElementXml(
        ModelElement el,
        WorkspaceBundle ws,
        HashSet<Guid> validCriterionIds,
        bool includeWorkspaceProperty,
        PropertyDefinitionRegistry registry)
    {
        var xmlType = ToXmlElementType(el.ElementType);
        var xEl = new XElement(
            ArchiNs + "element",
            new XAttribute("identifier", $"el-{el.Id:N}"),
            new XAttribute(XsiNs + "type", xmlType),
            ElementTypes.IsJunction(el.ElementType) && string.IsNullOrWhiteSpace(el.Title)
                ? null : CreateLangElement("name", el.Title));

        var docText = CombineDocumentation(el.Description, el.Notes);
        if (docText is not null)
        {
            xEl.Add(CreateLangElement("documentation", docText));
        }

        var propValues = CollectElementProperties(el, ws, validCriterionIds, includeWorkspaceProperty);
        var propsEl = BuildPropertiesElement(propValues, registry);
        if (propsEl is not null)
        {
            xEl.Add(propsEl);
        }

        return xEl;
    }

    private static XElement BuildRelationshipXml(
        ModelRelationship rel,
        PropertyDefinitionRegistry registry)
    {
        var xRel = new XElement(
            ArchiNs + "relationship",
            new XAttribute("identifier", $"rel-{rel.Id:N}"),
            new XAttribute("source", rel.SourceRelationshipId is { } source ? $"rel-{source:N}" : $"el-{rel.SourceElementId:N}"),
            new XAttribute("target", rel.TargetRelationshipId is { } target ? $"rel-{target:N}" : $"el-{rel.TargetElementId:N}"),
            new XAttribute(XsiNs + "type", rel.RelationshipType));

        if (string.Equals(rel.RelationshipType, RelationshipTypes.Access, StringComparison.Ordinal) &&
            AccessTypes.IsValid(rel.AccessType))
        {
            xRel.Add(new XAttribute("accessType", rel.AccessType!));
        }
        else if (string.Equals(rel.RelationshipType, RelationshipTypes.Influence, StringComparison.Ordinal) &&
                 !string.IsNullOrWhiteSpace(rel.InfluenceModifier))
        {
            xRel.Add(new XAttribute("modifier", rel.InfluenceModifier.Trim()));
        }
        else if (string.Equals(rel.RelationshipType, RelationshipTypes.Association, StringComparison.Ordinal) &&
                 rel.IsDirected.HasValue)
        {
            xRel.Add(new XAttribute("isDirected", rel.IsDirected.Value ? "true" : "false"));
        }

        if (!string.IsNullOrWhiteSpace(rel.Name))
        {
            xRel.Add(CreateLangElement("name", rel.Name));
        }

        if (!string.IsNullOrWhiteSpace(rel.Description))
        {
            xRel.Add(CreateLangElement("documentation", rel.Description.Trim()));
        }

        var propValues = new List<PropertyEntry>();
        AddStringProp(propValues, "urbanist:stereotype", rel.Stereotype);
        if (string.Equals(rel.RelationshipType, RelationshipTypes.Access, StringComparison.Ordinal))
        {
            AddStringProp(propValues, "urbanist:crudFlags", rel.CrudFlags);
            if (rel.IsSystemOfRecord)
            {
                AddBoolProp(propValues, "urbanist:isSystemOfRecord", true);
            }
        }
        else if (string.Equals(rel.RelationshipType, RelationshipTypes.Flow, StringComparison.Ordinal) &&
                 rel.ExchangedObjects.Count > 0)
        {
            var exchangedIds = rel.ExchangedObjects
                .OrderBy(o => o.SortOrder)
                .ThenBy(o => o.ElementId)
                .Select(o => $"el-{o.ElementId:N}");
            AddStringProp(propValues, "urbanist:exchangedObjects", string.Join(",", exchangedIds));
        }

        var propsEl = BuildPropertiesElement(propValues, registry);
        if (propsEl is not null)
        {
            xRel.Add(propsEl);
        }

        return xRel;
    }

    private static XElement BuildViewXml(
        DiagramView view,
        string workspaceName,
        HashSet<Guid> exportedElementIds,
        HashSet<Guid> exportedRelationshipIds,
        bool includeWorkspaceProperty,
        PropertyDefinitionRegistry registry)
    {
        var xView = new XElement(
            ArchiNs + "view",
            new XAttribute("identifier", $"view-{view.Id:N}"),
            new XAttribute(XsiNs + "type", "Diagram"));

        var viewpoint = view.ViewpointId is { } id && ArchiMateExampleViewpoints.ById.TryGetValue(id, out var definition)
            ? definition.Name : ViewpointMap.GetValueOrDefault(view.ViewType);
        if (viewpoint is not null)
        {
            xView.Add(new XAttribute("viewpoint", viewpoint));
        }

        xView.Add(CreateLangElement("name", view.Name));

        if (!string.IsNullOrWhiteSpace(view.Description))
        {
            xView.Add(CreateLangElement("documentation", view.Description.Trim()));
        }

        var viewProps = new List<PropertyEntry>();
        AddStringProp(viewProps, "urbanist:status", view.Status);
        AddStringProp(viewProps, "urbanist:viewpointId", view.ViewpointId?.ToString("D") ?? "none");
        if (ViewTypes.IsArchiMate(view.ViewType)) AddStringProp(viewProps, "urbanist:diagramType", view.ViewType);
        AddStringProp(viewProps, "urbanist:owner", view.OwnerUser?.DisplayName);
        AddStringProp(viewProps, "urbanist:shortCode", view.ShortCode);
        if (includeWorkspaceProperty)
        {
            AddStringProp(viewProps, "urbanist:workspace", workspaceName);
        }

        var propsEl = BuildPropertiesElement(viewProps, registry);
        if (propsEl is not null)
        {
            xView.Add(propsEl);
        }

        // Resolve absolute coordinates across ALL ViewNodes (including non-ArchiMate parents before lifting)
        var allNodesById = view.Nodes.ToDictionary(n => n.Id);
        var absPosCache = new Dictionary<Guid, (double X, double Y)>();

        (double X, double Y) ResolveAbs(Guid nodeId, HashSet<Guid> visiting)
        {
            if (absPosCache.TryGetValue(nodeId, out var cached))
            {
                return cached;
            }

            if (!allNodesById.TryGetValue(nodeId, out var vn) || !visiting.Add(nodeId))
            {
                return (0, 0);
            }

            var x = double.IsFinite(vn.X) ? vn.X : 0;
            var y = double.IsFinite(vn.Y) ? vn.Y : 0;

            if (vn.ParentNodeId.HasValue && allNodesById.ContainsKey(vn.ParentNodeId.Value))
            {
                var (px, py) = ResolveAbs(vn.ParentNodeId.Value, visiting);
                x += px;
                y += py;
            }

            visiting.Remove(nodeId);
            var pos = (x, y);
            absPosCache[nodeId] = pos;
            return pos;
        }

        var exportedNodes = view.Nodes
            .Where(n => exportedElementIds.Contains(n.ElementId))
            .OrderBy(n => n.Id)
            .ToList();
        var exportedNodeIds = exportedNodes.Select(n => n.Id).ToHashSet();

        var absPositions = new Dictionary<Guid, (double X, double Y)>(exportedNodes.Count);
        foreach (var node in exportedNodes)
        {
            absPositions[node.Id] = ResolveAbs(node.Id, []);
        }

        var exportedEdges = SelectExportableEdges(view.Edges, exportedNodeIds, exportedRelationshipIds);

        var edgeWaypoints = new Dictionary<Guid, IReadOnlyList<EdgeWaypointDto>>(exportedEdges.Count);
        foreach (var edge in exportedEdges)
        {
            edgeWaypoints[edge.Id] = DtoMapper.DeserializeWaypoints(edge.WaypointsJson)
                .Where(w => double.IsFinite(w.X) && double.IsFinite(w.Y))
                .ToList();
        }

        // Normalize negative coordinates so every x, y >= 0
        var minX = 0d;
        var minY = 0d;
        foreach (var pos in absPositions.Values)
        {
            if (pos.X < minX) minX = pos.X;
            if (pos.Y < minY) minY = pos.Y;
        }
        foreach (var wps in edgeWaypoints.Values)
        {
            foreach (var wp in wps)
            {
                if (wp.X < minX) minX = wp.X;
                if (wp.Y < minY) minY = wp.Y;
            }
        }

        var offsetX = minX < 0 ? Math.Ceiling(-minX) + 20 : 0;
        var offsetY = minY < 0 ? Math.Ceiling(-minY) + 20 : 0;

        // Build parent -> children map (lifting children whose parent was non-ArchiMate)
        var effectiveParentById = new Dictionary<Guid, Guid?>(exportedNodes.Count);
        var childrenByParent = new Dictionary<Guid, List<ViewNode>>();
        var topLevelNodes = new List<ViewNode>();

        foreach (var node in exportedNodes)
        {
            Guid? effectiveParent = null;
            var visited = new HashSet<Guid> { node.Id };
            var curParentId = node.ParentNodeId;

            while (curParentId.HasValue && allNodesById.TryGetValue(curParentId.Value, out var parentNode))
            {
                if (!visited.Add(parentNode.Id))
                {
                    break;
                }
                if (exportedNodeIds.Contains(parentNode.Id))
                {
                    effectiveParent = parentNode.Id;
                    break;
                }
                curParentId = parentNode.ParentNodeId;
            }

            effectiveParentById[node.Id] = effectiveParent;
            if (effectiveParent.HasValue)
            {
                if (!childrenByParent.TryGetValue(effectiveParent.Value, out var list))
                {
                    list = [];
                    childrenByParent[effectiveParent.Value] = list;
                }
                list.Add(node);
            }
            else
            {
                topLevelNodes.Add(node);
            }
        }

        XElement BuildNodeXml(ViewNode node)
        {
            var (absX, absY) = absPositions[node.Id];
            var x = Math.Max(0, (int)Math.Round(absX + offsetX));
            var y = Math.Max(0, (int)Math.Round(absY + offsetY));
            var w = double.IsFinite(node.Width) && node.Width >= 1 ? Math.Max(1, (int)Math.Round(node.Width)) : 220;
            var h = double.IsFinite(node.Height) && node.Height >= 1 ? Math.Max(1, (int)Math.Round(node.Height)) : 100;

            var xNode = new XElement(
                ArchiNs + "node",
                new XAttribute("identifier", $"node-{node.Id:N}"),
                new XAttribute("elementRef", $"el-{node.ElementId:N}"),
                new XAttribute(XsiNs + "type", "Element"),
                new XAttribute("x", x.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("y", y.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("w", w.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("h", h.ToString(CultureInfo.InvariantCulture)));

            if (childrenByParent.TryGetValue(node.Id, out var children))
            {
                foreach (var child in children)
                {
                    xNode.Add(BuildNodeXml(child));
                }
            }

            return xNode;
        }

        foreach (var topNode in topLevelNodes)
        {
            xView.Add(BuildNodeXml(topNode));
        }

        foreach (var edge in exportedEdges)
        {
            var xConn = new XElement(
                ArchiNs + "connection",
                new XAttribute("identifier", $"conn-{edge.Id:N}"),
                new XAttribute("source", edge.SourceEdgeId is { } source ? $"conn-{source:N}" : $"node-{edge.SourceNodeId:N}"),
                new XAttribute("target", edge.TargetEdgeId is { } target ? $"conn-{target:N}" : $"node-{edge.TargetNodeId:N}"),
                new XAttribute("relationshipRef", $"rel-{edge.RelationshipId:N}"),
                new XAttribute(XsiNs + "type", "Relationship"));

            foreach (var wp in edgeWaypoints[edge.Id])
            {
                var bx = Math.Max(0, (int)Math.Round(wp.X + offsetX));
                var by = Math.Max(0, (int)Math.Round(wp.Y + offsetY));
                xConn.Add(new XElement(
                    ArchiNs + "bendpoint",
                    new XAttribute("x", bx.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("y", by.ToString(CultureInfo.InvariantCulture))));
            }

            xView.Add(xConn);
        }

        return xView;
    }

    private static XElement? BuildOrganizationsXml(ExportScopeData scope)
    {
        var items = new List<XElement>();

        // 1. Model Elements hierarchy
        foreach (var ws in scope.Workspaces)
        {
            var wsItem = BuildWorkspaceElementsOrg(ws, scope.IsTenantExport);
            if (scope.IsTenantExport)
            {
                if (wsItem.Count > 0)
                {
                    items.Add(new XElement(
                        ArchiNs + "item",
                        new XAttribute("identifier", $"org-ws-{ws.Project.Id:N}"),
                        CreateLangElement("label", ws.Project.Name),
                        wsItem));
                }
            }
            else
            {
                items.AddRange(wsItem);
            }
        }

        // 2. Views hierarchy
        var viewBranchItems = new List<XElement>();
        foreach (var ws in scope.Workspaces)
        {
            var wsViewPkgs = BuildWorkspaceViewsOrg(ws);
            if (wsViewPkgs.Count == 0)
            {
                continue;
            }

            if (scope.IsTenantExport)
            {
                viewBranchItems.Add(new XElement(
                    ArchiNs + "item",
                    new XAttribute("identifier", $"org-views-ws-{ws.Project.Id:N}"),
                    CreateLangElement("label", ws.Project.Name),
                    wsViewPkgs));
            }
            else
            {
                viewBranchItems.AddRange(wsViewPkgs);
            }
        }

        if (viewBranchItems.Count > 0)
        {
            items.Add(new XElement(
                ArchiNs + "item",
                new XAttribute("identifier", "org-views-root"),
                CreateLangElement("label", "Views"),
                viewBranchItems));
        }

        return items.Count > 0 ? new XElement(ArchiNs + "organizations", items) : null;
    }

    private static List<XElement> BuildWorkspaceElementsOrg(WorkspaceBundle ws, bool isTenantExport)
    {
        if (ws.Elements.Count == 0)
        {
            return [];
        }

        var elementsByPkg = ws.Elements
            .GroupBy(e => e.PackageId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var pkgById = ws.Packages.ToDictionary(p => p.Id);
        var childPkgsByParent = ws.Packages
            .Where(p => p.ParentPackageId.HasValue && pkgById.ContainsKey(p.ParentPackageId.Value))
            .GroupBy(p => p.ParentPackageId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        XElement? BuildPackageItem(Package pkg, HashSet<Guid> visiting)
        {
            if (!visiting.Add(pkg.Id)) return null;

            var childItems = new List<XElement>();
            if (childPkgsByParent.TryGetValue(pkg.Id, out var children))
            {
                foreach (var child in children)
                {
                    var childEl = BuildPackageItem(child, visiting);
                    if (childEl is not null)
                    {
                        childItems.Add(childEl);
                    }
                }
            }

            if (elementsByPkg.TryGetValue(pkg.Id, out var pkgElements))
            {
                foreach (var el in pkgElements)
                {
                    childItems.Add(new XElement(
                        ArchiNs + "item",
                        new XAttribute("identifierRef", $"el-{el.Id:N}")));
                }
            }

            visiting.Remove(pkg.Id);

            if (childItems.Count == 0)
            {
                return null;
            }

            return new XElement(
                ArchiNs + "item",
                new XAttribute("identifier", $"org-pkg-{pkg.Id:N}"),
                CreateLangElement("label", pkg.Name),
                childItems);
        }

        var rootItems = new List<XElement>();
        var coveredElementIds = new HashSet<Guid>();

        foreach (var mr in ws.ModelRoots)
        {
            var topPackages = ws.Packages
                .Where(p => p.ModelRootId == mr.Id && (!p.ParentPackageId.HasValue || !pkgById.ContainsKey(p.ParentPackageId.Value)))
                .ToList();

            var mrChildItems = new List<XElement>();
            foreach (var pkg in topPackages)
            {
                var pkgItem = BuildPackageItem(pkg, []);
                if (pkgItem is not null)
                {
                    mrChildItems.Add(pkgItem);
                }
            }

            if (mrChildItems.Count > 0)
            {
                rootItems.Add(new XElement(
                    ArchiNs + "item",
                    new XAttribute("identifier", $"org-root-{mr.Id:N}"),
                    CreateLangElement("label", mr.Name),
                    mrChildItems));

                foreach (var item in mrChildItems.DescendantsAndSelf(ArchiNs + "item"))
                {
                    var refAttr = item.Attribute("identifierRef")?.Value;
                    if (refAttr is not null && refAttr.StartsWith("el-", StringComparison.Ordinal) &&
                        Guid.TryParseExact(refAttr[3..], "N", out var g))
                    {
                        coveredElementIds.Add(g);
                    }
                }
            }
        }

        // Defensive fallback for any orphan elements without matching ModelRoot
        var orphans = ws.Elements.Where(e => !coveredElementIds.Contains(e.Id)).ToList();
        if (orphans.Count > 0 && isTenantExport)
        {
            foreach (var el in orphans)
            {
                rootItems.Add(new XElement(ArchiNs + "item", new XAttribute("identifierRef", $"el-{el.Id:N}")));
            }
        }

        return rootItems;
    }

    private static List<XElement> BuildWorkspaceViewsOrg(WorkspaceBundle ws)
    {
        if (ws.Views.Count == 0)
        {
            return [];
        }

        var viewsByPkg = ws.Views
            .GroupBy(v => v.PackageId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var pkgById = ws.Packages.ToDictionary(p => p.Id);
        var childPkgsByParent = ws.Packages
            .Where(p => p.ParentPackageId.HasValue && pkgById.ContainsKey(p.ParentPackageId.Value))
            .GroupBy(p => p.ParentPackageId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        XElement? BuildPackageViewItem(Package pkg, HashSet<Guid> visiting)
        {
            if (!visiting.Add(pkg.Id)) return null;

            var childItems = new List<XElement>();
            if (childPkgsByParent.TryGetValue(pkg.Id, out var children))
            {
                foreach (var child in children)
                {
                    var childEl = BuildPackageViewItem(child, visiting);
                    if (childEl is not null)
                    {
                        childItems.Add(childEl);
                    }
                }
            }

            if (viewsByPkg.TryGetValue(pkg.Id, out var pkgViews))
            {
                foreach (var view in pkgViews)
                {
                    childItems.Add(new XElement(
                        ArchiNs + "item",
                        new XAttribute("identifierRef", $"view-{view.Id:N}")));
                }
            }

            visiting.Remove(pkg.Id);

            if (childItems.Count == 0)
            {
                return null;
            }

            return new XElement(
                ArchiNs + "item",
                new XAttribute("identifier", $"org-views-pkg-{pkg.Id:N}"),
                CreateLangElement("label", pkg.Name),
                childItems);
        }

        var items = new List<XElement>();
        var coveredViewIds = new HashSet<Guid>();

        foreach (var pkg in ws.Packages.Where(p => !p.ParentPackageId.HasValue || !pkgById.ContainsKey(p.ParentPackageId.Value)))
        {
            var pkgItem = BuildPackageViewItem(pkg, []);
            if (pkgItem is not null)
            {
                items.Add(pkgItem);
                foreach (var item in pkgItem.DescendantsAndSelf(ArchiNs + "item"))
                {
                    var refAttr = item.Attribute("identifierRef")?.Value;
                    if (refAttr is not null && refAttr.StartsWith("view-", StringComparison.Ordinal) &&
                        Guid.TryParseExact(refAttr[5..], "N", out var g))
                    {
                        coveredViewIds.Add(g);
                    }
                }
            }
        }

        foreach (var view in ws.Views.Where(v => !coveredViewIds.Contains(v.Id)))
        {
            items.Add(new XElement(ArchiNs + "item", new XAttribute("identifierRef", $"view-{view.Id:N}")));
        }

        return items;
    }

    private static List<PropertyEntry> CollectElementProperties(
        ModelElement el,
        WorkspaceBundle ws,
        HashSet<Guid> validCriterionIds,
        bool includeWorkspaceProperty)
    {
        var list = new List<PropertyEntry>();

        // 1. General scalar fields
        AddStringProp(list, "urbanist:alias", el.Alias);
        AddStringProp(list, "urbanist:stereotype", el.Stereotype);
        AddStringProp(list, "urbanist:externalUrl", el.ExternalUrl);

        ws.ApplicationAssessmentsByElementId.TryGetValue(el.Id, out var appAssessment);
        var ownerName = el.OwnerUser?.DisplayName ?? (string.IsNullOrWhiteSpace(appAssessment?.Owner) ? null : appAssessment!.Owner);
        AddStringProp(list, "urbanist:owner", ownerName);
        AddDateProp(list, "urbanist:lastReviewedAt", el.LastReviewedAt);

        // 2. Catalog provenance
        if (el.CatalogEntryId.HasValue)
        {
            AddStringProp(list, "urbanist:catalogEntryId", el.CatalogEntryId.Value.ToString("D"));
            if (el.CatalogVersion.HasValue)
            {
                AddNumberProp(list, "urbanist:catalogVersion", el.CatalogVersion.Value);
            }
            AddStringProp(list, "urbanist:catalogPublisher", el.CatalogPublisher);
            AddBoolProp(list, "urbanist:catalogDeprecated", el.CatalogDeprecated);
        }

        // 3. Technology fields
        if (TechnologyElementTypes.IsSupported(el.ElementType))
        {
            AddDateProp(list, "urbanist:vendorSupportEndDate", el.VendorSupportEndDate);
            AddCurrencyProp(list, "urbanist:technologyAnnualCost", el.TechnologyAnnualCost);
            AddStringProp(list, "urbanist:technologyStandardStatus", el.TechnologyStandardStatus);
        }

        // 4. Data Governance fields
        if (DataGovernanceElementTypes.IsSupported(el.ElementType))
        {
            AddStringProp(list, "urbanist:dataGranularity", el.DataGranularity);
            AddStringProp(list, "urbanist:dataClassification", el.DataClassification);
            if (el.DataContainsPersonalData.HasValue)
            {
                AddBoolProp(list, "urbanist:dataContainsPersonalData", el.DataContainsPersonalData.Value);
            }
            if (el.DataIsSensitive.HasValue)
            {
                AddBoolProp(list, "urbanist:dataIsSensitive", el.DataIsSensitive.Value);
            }
            AddStringProp(list, "urbanist:dataSensitiveCategory", el.DataSensitiveCategory);
            AddStringProp(list, "urbanist:dataLegalBasis", el.DataLegalBasis);
            if (el.DataRetentionMonths.HasValue)
            {
                AddNumberProp(list, "urbanist:dataRetentionMonths", el.DataRetentionMonths.Value);
            }
            AddStringProp(list, "urbanist:dataRetentionTrigger", el.DataRetentionTrigger);
            AddStringProp(list, "urbanist:dataDeletionMechanism", el.DataDeletionMechanism);
            AddStringProp(list, "urbanist:dataResidency", el.DataResidency);
            AddStringProp(list, "urbanist:dataConfidentiality", el.DataConfidentiality);
            AddStringProp(list, "urbanist:dataIntegrity", el.DataIntegrity);
            AddStringProp(list, "urbanist:dataAvailability", el.DataAvailability);
        }

        // 5. Application Portfolio fields
        if (string.Equals(el.ElementType, ElementTypes.ArchiMateApplicationComponent, StringComparison.Ordinal) &&
            appAssessment is not null)
        {
            var effectiveRec = ResolveEffectiveTimeRecommendation(appAssessment, ws, validCriterionIds);
            if (!string.IsNullOrWhiteSpace(effectiveRec) &&
                !string.Equals(effectiveRec, PortfolioRecommendations.Unclassified, StringComparison.Ordinal))
            {
                AddStringProp(list, "urbanist:timeRecommendation", effectiveRec);
            }

            AddCurrencyProp(list, "urbanist:annualOperatingCost", appAssessment.AnnualOperatingCost);
            AddStringProp(list, "urbanist:businessCriticality", appAssessment.BusinessCriticality);
            AddStringProp(list, "urbanist:lifecycleStatus", appAssessment.LifecycleStatus);
            AddStringProp(list, "urbanist:organizationalUnit", appAssessment.OrganizationalUnit);
            AddStringProp(list, "urbanist:applicationCategory", appAssessment.ApplicationCategory);
            AddDateProp(list, "urbanist:endOfLifeDate", appAssessment.EndOfLifeDate);
            AddDateProp(list, "urbanist:actualIntroductionDate", appAssessment.ActualIntroductionDate);
            AddDateProp(list, "urbanist:actualRetirementDate", appAssessment.ActualRetirementDate);
            AddDateProp(list, "urbanist:plannedIntroductionStartDate", appAssessment.PlannedIntroductionStartDate);
            AddDateProp(list, "urbanist:plannedGoLiveDate", appAssessment.PlannedGoLiveDate);
            AddDateProp(list, "urbanist:plannedPhaseOutStartDate", appAssessment.PlannedPhaseOutStartDate);
            AddDateProp(list, "urbanist:plannedRetirementDate", appAssessment.PlannedRetirementDate);
            if (appAssessment.RetiredWithoutSuccessor)
            {
                AddBoolProp(list, "urbanist:retiredWithoutSuccessor", true);
            }
            if (appAssessment.LastAssessedAt.HasValue)
            {
                var d = DateOnly.FromDateTime(DateTime.SpecifyKind(appAssessment.LastAssessedAt.Value, DateTimeKind.Utc));
                AddDateProp(list, "urbanist:lastAssessedAt", d);
            }
        }

        // 6. Capability Portfolio fields
        if (string.Equals(el.ElementType, ElementTypes.ArchiMateCapability, StringComparison.Ordinal) &&
            ws.CapabilityAssessmentsByElementId.TryGetValue(el.Id, out var cap))
        {
            AddStringProp(list, "urbanist:domainRole", cap.DomainRole);
            AddStringProp(list, "urbanist:differentiation", cap.Differentiation);
            AddStringProp(list, "urbanist:paceLayer", cap.PaceLayer);
            AddStringProp(list, "urbanist:sourcingStrategy", cap.SourcingStrategy);
            AddNullableIntProp(list, "urbanist:strategicImportance", cap.StrategicImportance);
            AddNullableIntProp(list, "urbanist:processMaturity", cap.ProcessMaturity);
            AddNullableIntProp(list, "urbanist:targetProcessMaturity", cap.TargetProcessMaturity);
            AddNullableIntProp(list, "urbanist:dataQualityMaturity", cap.DataQualityMaturity);
            AddNullableIntProp(list, "urbanist:targetDataQualityMaturity", cap.TargetDataQualityMaturity);
            AddNullableIntProp(list, "urbanist:skillsPeopleMaturity", cap.SkillsPeopleMaturity);
            AddNullableIntProp(list, "urbanist:targetSkillsPeopleMaturity", cap.TargetSkillsPeopleMaturity);
            AddNullableIntProp(list, "urbanist:automationMaturity", cap.AutomationMaturity);
            AddNullableIntProp(list, "urbanist:targetAutomationMaturity", cap.TargetAutomationMaturity);
            AddNullableIntProp(list, "urbanist:measurabilityMaturity", cap.MeasurabilityMaturity);
            AddNullableIntProp(list, "urbanist:targetMeasurabilityMaturity", cap.TargetMeasurabilityMaturity);
            AddNullableIntProp(list, "urbanist:technologyMaturityOverride", cap.TechnologyMaturityOverride);
            AddNullableIntProp(list, "urbanist:targetTechnologyMaturity", cap.TargetTechnologyMaturity);
        }

        // 7. Workspace provenance in tenant export
        if (includeWorkspaceProperty)
        {
            AddStringProp(list, "urbanist:workspace", ws.Project.Name);
        }

        // 8. Custom ElementTags (deduplicated against already emitted urbanist:* keys)
        var existingKeys = list.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var tag in el.Tags
                     .Where(t => !string.IsNullOrWhiteSpace(t.Key))
                     .OrderBy(t => t.SortOrder)
                     .ThenBy(t => t.Key, StringComparer.Ordinal))
        {
            var key = tag.Key.Trim();
            if (!existingKeys.Add(key))
            {
                continue;
            }
            list.Add(new PropertyEntry(key, "string", tag.Value ?? string.Empty));
        }

        return list;
    }

    private static string? ResolveEffectiveTimeRecommendation(
        ApplicationAssessment assessment,
        WorkspaceBundle ws,
        HashSet<Guid> validCriterionIds)
    {
        if (!string.IsNullOrWhiteSpace(assessment.ManualRecommendation))
        {
            return assessment.ManualRecommendation;
        }

        if (assessment.CriterionScores.Count == 0 || ws.PortfolioCriteria.Count == 0)
        {
            return null;
        }

        var scores = assessment.CriterionScores
            .Where(s => validCriterionIds.Contains(s.CriterionId))
            .ToDictionary(s => s.CriterionId, s => s.Score);

        var bizThreshold = ws.PortfolioConfig?.BusinessThreshold ?? PortfolioDefaults.DefaultThreshold;
        var techThreshold = ws.PortfolioConfig?.TechnicalThreshold ?? PortfolioDefaults.DefaultThreshold;

        var calc = PortfolioCalculator.Calculate(ws.PortfolioCriteria, scores, bizThreshold, techThreshold);
        return calc.AutoRecommendation;
    }

    private static XElement? BuildPropertiesElement(
        List<PropertyEntry> entries,
        PropertyDefinitionRegistry registry)
    {
        if (entries.Count == 0)
        {
            return null;
        }

        var props = new List<XElement>(entries.Count);
        foreach (var entry in entries)
        {
            var defId = registry.GetOrRegister(entry.Name, entry.DataType);
            props.Add(new XElement(
                ArchiNs + "property",
                new XAttribute("propertyDefinitionRef", defId),
                CreateLangElement("value", entry.Value)));
        }

        return new XElement(ArchiNs + "properties", props);
    }

    private static void AddStringProp(List<PropertyEntry> list, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            list.Add(new PropertyEntry(name, "string", value.Trim()));
        }
    }

    private static void AddBoolProp(List<PropertyEntry> list, string name, bool value) =>
        list.Add(new PropertyEntry(name, "boolean", value ? "true" : "false"));

    private static void AddDateProp(List<PropertyEntry> list, string name, DateOnly? date)
    {
        if (date.HasValue)
        {
            list.Add(new PropertyEntry(name, "date", date.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        }
    }

    private static void AddNumberProp(List<PropertyEntry> list, string name, int value) =>
        list.Add(new PropertyEntry(name, "number", value.ToString(CultureInfo.InvariantCulture)));

    private static void AddNullableIntProp(List<PropertyEntry> list, string name, int? value)
    {
        if (value.HasValue)
        {
            AddNumberProp(list, name, value.Value);
        }
    }

    private static void AddCurrencyProp(List<PropertyEntry> list, string name, decimal? value)
    {
        if (value.HasValue)
        {
            var normalized = value.Value / 1.0000000000000000000000000000m;
            list.Add(new PropertyEntry(name, "currency", normalized.ToString(CultureInfo.InvariantCulture)));
        }
    }

    private static string? CombineDocumentation(string? description, string? notes)
    {
        var d = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        var n = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        return (d, n) switch
        {
            (not null, not null) => $"{d}\n\n{n}",
            (not null, null) => d,
            (null, not null) => n,
            _ => null
        };
    }

    private static XElement CreateLangElement(string localName, string value) =>
        new(ArchiNs + localName, CreateXmlLangAttr(), value);

    private static XAttribute CreateXmlLangAttr() =>
        new(XNamespace.Xml + "lang", "de");

    private static bool IsArchiMateElement(string? elementType) =>
        elementType is not null &&
        elementType.StartsWith(ArchiPrefix, StringComparison.Ordinal) &&
        ValidXmlElementTypes.Contains(elementType[ArchiPrefix.Length..]);

    private static string ToXmlElementType(string elementType) =>
        elementType[ArchiPrefix.Length..];

    private sealed record PropertyEntry(string Name, string DataType, string Value);

    private sealed record WorkspaceBundle(
        Project Project,
        List<ModelRoot> ModelRoots,
        List<Package> Packages,
        List<ModelElement> Elements,
        List<ModelRelationship> Relationships,
        List<DiagramView> Views,
        PortfolioConfig? PortfolioConfig,
        List<PortfolioCriterion> PortfolioCriteria,
        Dictionary<Guid, ApplicationAssessment> ApplicationAssessmentsByElementId,
        Dictionary<Guid, CapabilityAssessment> CapabilityAssessmentsByElementId);

    private sealed record FilteredWorkspaceResult(
        List<ModelElement> ExportedElements,
        List<ModelRelationship> ExportedRelationships,
        List<DiagramView> ExportedViews,
        int SkippedElements,
        int SkippedRelationships,
        int SkippedViews);

    private sealed record ExportScopeData(
        Guid ModelId,
        string ModelName,
        string? ModelDescription,
        bool IsTenantExport,
        List<WorkspaceBundle> Workspaces);

    private sealed class PropertyDefinitionRegistry
    {
        private readonly Dictionary<string, (string Identifier, string DataType)> _byName =
            new(StringComparer.Ordinal);
        private readonly List<(string Identifier, string Name, string DataType)> _ordered = [];
        private readonly HashSet<string> _usedIds = new(StringComparer.Ordinal);

        public string GetOrRegister(string name, string dataType)
        {
            if (_byName.TryGetValue(name, out var existing))
            {
                return existing.Identifier;
            }

            var sanitized = SanitizeNcName(name);
            var baseId = $"propdef-{sanitized}";
            var candidate = baseId;
            var suffix = 2;
            while (!_usedIds.Add(candidate))
            {
                candidate = $"{baseId}-{suffix++}";
            }

            _byName[name] = (candidate, dataType);
            _ordered.Add((candidate, name, dataType));
            return candidate;
        }

        public XElement? BuildXml()
        {
            if (_ordered.Count == 0)
            {
                return null;
            }

            var children = _ordered.Select(d => new XElement(
                ArchiNs + "propertyDefinition",
                new XAttribute("identifier", d.Identifier),
                new XAttribute("type", d.DataType),
                CreateLangElement("name", d.Name)));

            return new XElement(ArchiNs + "propertyDefinitions", children);
        }

        private static string SanitizeNcName(string key)
        {
            var sb = new StringBuilder(key.Length);
            foreach (var ch in key)
            {
                if ((ch >= 'a' && ch <= 'z') ||
                    (ch >= 'A' && ch <= 'Z') ||
                    (ch >= '0' && ch <= '9') ||
                    ch == '_' || ch == '-' || ch == '.')
                {
                    sb.Append(ch);
                }
                else
                {
                    sb.Append('-');
                }
            }

            var result = sb.ToString().Trim('-');
            if (string.IsNullOrEmpty(result))
            {
                return "prop";
            }

            if (!(char.IsAsciiLetter(result[0]) || result[0] == '_'))
            {
                return $"p-{result}";
            }

            return result;
        }
    }
}
