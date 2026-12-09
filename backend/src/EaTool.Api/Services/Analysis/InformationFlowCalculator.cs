using System.Text.RegularExpressions;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using EaTool.Api.Services.Portfolio;

namespace EaTool.Api.Services.Analysis;

public sealed record InformationFlowAppMeta(
    string? EffectiveRecommendation,
    string? BusinessCriticality,
    string? LifecycleStatus,
    DateOnly? EndOfLifeDate,
    string? OrganizationalUnit,
    string? ApplicationCategory,
    string? OwnerDisplayName);

public sealed record InformationFlowOptions(
    bool IncludeFlow = true,
    bool IncludeInterfacesAndServices = true,
    bool IncludeCrudDerived = true,
    bool IncludeCollaborations = true,
    bool OnlyActiveLifecycle = false,
    bool IncludeLinkedWorkspaces = false,
    int MinHubPartners = 4,
    decimal MinHubBetweenness = 0.15m,
    Guid? FocusElementId = null,
    int Hops = 1);

public sealed class InformationFlowInput
{
    public required Guid ProjectId { get; init; }
    public required DateTime GeneratedAtUtc { get; init; }
    public required IReadOnlyList<ModelElement> Elements { get; init; }
    public required IReadOnlyList<ModelRelationship> Relationships { get; init; }
    public required IReadOnlyDictionary<Guid, string> WorkspaceNamesById { get; init; }
    public required IReadOnlyDictionary<Guid, string> PackagePathsById { get; init; }
    public required IReadOnlyDictionary<Guid, InformationFlowAppMeta> AppMetaByElementId { get; init; }
    public required IReadOnlyDictionary<Guid, IReadOnlyList<ImpactViewRefDto>> ViewsByElementId { get; init; }
}

/// <summary>
/// Pure, stateless, deterministic information-flow graph & risk engine.
/// Shared by the live Information Flow API, "Save as View", Consistency Check Rule 8, and AI/MCP tools.
/// </summary>
public static class InformationFlowCalculator
{
    private static readonly Regex IntegrationCategoryTokenRegex = new(
        @"(?:integrations?\w*|middleware|api[\s-]?gateway|message\s+broker|event\s+hub|data\s+hub|messaging|\b(?:esb|ipaas|etl|elt)\b)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex IntegrationStereotypeTokenRegex = new(
        @"(?:integrations?\w*|middleware|api[\s-]?gateway|message\s+broker|event\s+hub|data\s+hub|messaging|\b(?:esb|ipaas|etl|elt|broker)\b)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly IReadOnlySet<string> IntegrationTagValues = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "hub",
        "platform",
        "broker",
        "gateway",
        "esb"
    };

    private static readonly IReadOnlySet<string> SensitiveDataClassifications = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        DataClassifications.Confidential,
        DataClassifications.Secret
    };

    private static readonly IReadOnlySet<string> HighCriticalities = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        PortfolioCriticalities.High,
        PortfolioCriticalities.VeryHigh,
        "Critical"
    };

    private static readonly string[] SourceSortOrder =
    [
        InformationFlowSources.ExplicitFlow,
        InformationFlowSources.InterfaceOrService,
        InformationFlowSources.CrudDerived
    ];

    public static bool IsDeclaredIntegrationPlatform(ModelElement element, InformationFlowAppMeta? meta)
    {
        if (!string.IsNullOrWhiteSpace(meta?.ApplicationCategory) &&
            IntegrationCategoryTokenRegex.IsMatch(meta.ApplicationCategory))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(element.Stereotype) &&
            IntegrationStereotypeTokenRegex.IsMatch(element.Stereotype))
        {
            return true;
        }

        if (element.Tags is { Count: > 0 })
        {
            foreach (var tag in element.Tags)
            {
                if (string.Equals(tag.Key.Trim(), "integrationRole", StringComparison.OrdinalIgnoreCase) &&
                    IntegrationTagValues.Contains((tag.Value ?? string.Empty).Trim()))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static InformationFlowResponseDto Analyze(InformationFlowInput input, InformationFlowOptions? options = null)
    {
        options ??= new InformationFlowOptions();
        var minHubPartners = Math.Clamp(options.MinHubPartners, 2, 20);
        var minHubBetweenness = Math.Clamp(options.MinHubBetweenness, 0.05m, 1.0m);
        var hops = Math.Clamp(options.Hops, 1, 2);
        var today = DateOnly.FromDateTime(input.GeneratedAtUtc);

        var elementsById = new Dictionary<Guid, ModelElement>(input.Elements.Count);
        foreach (var el in input.Elements)
        {
            elementsById[el.Id] = el;
        }

        // Determine collaborations that carry own Flow or Access relationships
        var collaborationWithFlowOrAccess = new HashSet<Guid>();
        foreach (var rel in input.Relationships.Where(r => r.IsElementToElement()))
        {
            if (rel.RelationshipType is RelationshipTypes.Flow or RelationshipTypes.Access)
            {
                collaborationWithFlowOrAccess.Add(rel.SourceElementId!.Value);
                collaborationWithFlowOrAccess.Add(rel.TargetElementId!.Value);
            }
        }

        // 1. Primary nodes
        var candidateNodes = new List<ModelElement>();
        foreach (var el in input.Elements)
        {
            var isPrimaryType =
                el.ElementType == ElementTypes.ArchiMateApplicationComponent ||
                (options.IncludeCollaborations &&
                 el.ElementType == ElementTypes.ArchiMateApplicationCollaboration &&
                 collaborationWithFlowOrAccess.Contains(el.Id));

            if (!isPrimaryType)
            {
                continue;
            }

            if (options.OnlyActiveLifecycle &&
                input.AppMetaByElementId.TryGetValue(el.Id, out var meta) &&
                IsNonActiveLifecycle(meta.LifecycleStatus))
            {
                continue;
            }

            candidateNodes.Add(el);
        }

        var activeNodeIds = candidateNodes.Select(n => n.Id).ToHashSet();
        var isPlatformById = new Dictionary<Guid, bool>(candidateNodes.Count);
        foreach (var el in candidateNodes)
        {
            input.AppMetaByElementId.TryGetValue(el.Id, out var meta);
            isPlatformById[el.Id] = IsDeclaredIntegrationPlatform(el, meta);
        }

        // 2. Shared DataGovernance analysis & owner lookup
        var ownerLookup = DataGovernanceCalculator.BuildApplicationOwnerLookup(elementsById, input.Relationships);
        var dataRisks = new Dictionary<Guid, DataApplicationRisk>();
        foreach (var kv in input.AppMetaByElementId)
        {
            dataRisks[kv.Key] = new DataApplicationRisk(kv.Key, kv.Value.EffectiveRecommendation, kv.Value.EndOfLifeDate);
        }

        var dataAnalysis = DataGovernanceCalculator.Analyze(input.Elements, input.Relationships, dataRisks, today);
        var dataObjectsList = input.Elements
            .Where(e => DataGovernanceElementTypes.IsSupported(e.ElementType))
            .ToList();

        // Collect direct Access relationships by accessor (for B1/B2 interface/service direction & object extraction)
        var accessByAccessorId = new Dictionary<Guid, List<(ModelRelationship Rel, ModelElement DataEl)>>();
        var directAccessDataIds = new HashSet<Guid>();
        foreach (var rel in input.Relationships.Where(r => r.IsElementToElement()))
        {
            if (rel.RelationshipType != RelationshipTypes.Access)
            {
                continue;
            }
            if (!elementsById.TryGetValue(rel.TargetElementId!.Value, out var tgt) ||
                !DataGovernanceElementTypes.IsSupported(tgt.ElementType))
            {
                continue;
            }
            directAccessDataIds.Add(tgt.Id);
            if (!accessByAccessorId.TryGetValue(rel.SourceElementId!.Value, out var list))
            {
                list = new List<(ModelRelationship, ModelElement)>();
                accessByAccessorId[rel.SourceElementId!.Value] = list;
            }
            list.Add((rel, tgt));
        }

        // 3. Extract raw edge contributions and bundle per (SourceAppId, TargetAppId)
        var bundles = new Dictionary<(Guid SourceId, Guid TargetId), EdgeBundle>();

        void AddContribution(
            Guid sourceAppId,
            Guid targetAppId,
            string sourceKind,
            string couplingType,
            Guid relationshipId,
            IEnumerable<ModelElement>? mediatedVia,
            IEnumerable<(Guid ElementId, string DerivationKind)> exchangedObjects,
            bool isUndocumentedDirectFlow = false,
            IEnumerable<string>? titleMatchHints = null)
        {
            if (sourceAppId == targetAppId ||
                !activeNodeIds.Contains(sourceAppId) ||
                !activeNodeIds.Contains(targetAppId))
            {
                return;
            }

            // When linked workspaces are active, only keep flows touching at least one primary-workspace node.
            if (elementsById[sourceAppId].ProjectId != input.ProjectId &&
                elementsById[targetAppId].ProjectId != input.ProjectId)
            {
                return;
            }

            var key = (sourceAppId, targetAppId);
            if (!bundles.TryGetValue(key, out var bundle))
            {
                bundle = new EdgeBundle(sourceAppId, targetAppId);
                bundles[key] = bundle;
            }

            bundle.Sources.Add(sourceKind);
            if (InformationFlowCouplingTypes.Rank(couplingType) > InformationFlowCouplingTypes.Rank(bundle.CouplingType))
            {
                bundle.CouplingType = couplingType;
            }

            if (relationshipId != Guid.Empty)
            {
                bundle.RelationshipIds.Add(relationshipId);
            }

            if (mediatedVia is not null)
            {
                foreach (var med in mediatedVia)
                {
                    bundle.MediatedViaById.TryAdd(med.Id, med);
                }
            }

            if (sourceKind == InformationFlowSources.ExplicitFlow && couplingType == InformationFlowCouplingTypes.DirectPointToPoint)
            {
                bundle.HasExplicitDirectFlow = true;
                if (!isUndocumentedDirectFlow)
                {
                    bundle.HasDocumentedDirectFlow = true;
                }
            }

            if (titleMatchHints is not null)
            {
                foreach (var hint in titleMatchHints)
                {
                    bundle.TitleMatchHints.Add(hint);
                }
            }

            foreach (var (objId, kind) in exchangedObjects)
            {
                AddObjectWithRealizedChain(objId, kind, bundle.ExchangedKindsByObjectId, elementsById, dataAnalysis);
            }
        }

        // --- Source A & B1/B2 --------------------------------------------------
        foreach (var rel in input.Relationships.Where(r => r.IsElementToElement()))
        {
            if (!elementsById.TryGetValue(rel.SourceElementId!.Value, out var src) ||
                !elementsById.TryGetValue(rel.TargetElementId!.Value, out var tgt))
            {
                continue;
            }

            if (rel.RelationshipType == RelationshipTypes.Flow)
            {
                var srcIsPrimary = activeNodeIds.Contains(src.Id);
                var tgtIsPrimary = activeNodeIds.Contains(tgt.Id);

                if (srcIsPrimary && tgtIsPrimary)
                {
                    if (!options.IncludeFlow) continue;

                    var coupling = (isPlatformById[src.Id] || isPlatformById[tgt.Id])
                        ? InformationFlowCouplingTypes.ViaPlatform
                        : InformationFlowCouplingTypes.DirectPointToPoint;

                    var explicitObjs = ExtractFlowExchangedObjects(rel, elementsById);
                    var undocumented = explicitObjs.Count == 0 && string.IsNullOrWhiteSpace(rel.Name);
                    var hints = explicitObjs.Count == 0 && !string.IsNullOrWhiteSpace(rel.Name)
                        ? FindTitleMatchHints(rel.Name, dataObjectsList)
                        : null;

                    AddContribution(
                        src.Id,
                        tgt.Id,
                        InformationFlowSources.ExplicitFlow,
                        coupling,
                        rel.Id,
                        mediatedVia: null,
                        explicitObjs,
                        isUndocumentedDirectFlow: undocumented,
                        titleMatchHints: hints);
                }
                else if (options.IncludeInterfacesAndServices &&
                         (IsInterfaceOrService(src.ElementType) || IsInterfaceOrService(tgt.ElementType)))
                {
                    var srcApps = ResolveAppsForEndpoint(src, activeNodeIds, ownerLookup);
                    var tgtApps = ResolveAppsForEndpoint(tgt, activeNodeIds, ownerLookup);
                    if (srcApps.Count == 0 || tgtApps.Count == 0) continue;

                    var mediators = new List<ModelElement>();
                    var objs = ExtractFlowExchangedObjects(rel, elementsById);
                    var hasService = src.ElementType == ElementTypes.ArchiMateApplicationService ||
                                     tgt.ElementType == ElementTypes.ArchiMateApplicationService;

                    if (IsInterfaceOrService(src.ElementType))
                    {
                        mediators.Add(src);
                        AppendAccessorObjects(src.Id, accessByAccessorId, objs);
                    }
                    if (IsInterfaceOrService(tgt.ElementType))
                    {
                        mediators.Add(tgt);
                        AppendAccessorObjects(tgt.Id, accessByAccessorId, objs);
                    }

                    var coupling = hasService
                        ? InformationFlowCouplingTypes.ViaService
                        : InformationFlowCouplingTypes.ViaInterface;

                    foreach (var sApp in srcApps)
                    {
                        foreach (var tApp in tgtApps)
                        {
                            AddContribution(
                                sApp,
                                tApp,
                                InformationFlowSources.InterfaceOrService,
                                coupling,
                                rel.Id,
                                mediators,
                                objs);
                        }
                    }
                }
            }
            else if (options.IncludeInterfacesAndServices && rel.RelationshipType == RelationshipTypes.Serving)
            {
                var srcIsPrimary = activeNodeIds.Contains(src.Id);
                var tgtIsPrimary = activeNodeIds.Contains(tgt.Id);

                if (srcIsPrimary && tgtIsPrimary)
                {
                    var coupling = (isPlatformById[src.Id] || isPlatformById[tgt.Id])
                        ? InformationFlowCouplingTypes.ViaPlatform
                        : InformationFlowCouplingTypes.DirectPointToPoint;

                    AddContribution(
                        src.Id,
                        tgt.Id,
                        InformationFlowSources.InterfaceOrService,
                        coupling,
                        rel.Id,
                        mediatedVia: null,
                        exchangedObjects: []);
                }
                else if (IsInterfaceOrService(src.ElementType) &&
                         (tgtIsPrimary || IsInterfaceOrService(tgt.ElementType) || DataGovernanceCalculator.IsApplicationBehaviorType(tgt.ElementType)))
                {
                    var providerApps = ownerLookup.ResolveOwningApplicationIds(src).Where(activeNodeIds.Contains).ToList();
                    var consumerApps = ResolveAppsForEndpoint(tgt, activeNodeIds, ownerLookup);
                    if (providerApps.Count == 0 || consumerApps.Count == 0) continue;

                    var mediators = new List<ModelElement> { src };
                    var objs = new List<(Guid ElementId, string DerivationKind)>();
                    AppendAccessorObjects(src.Id, accessByAccessorId, objs);
                    if (IsInterfaceOrService(tgt.ElementType))
                    {
                        mediators.Add(tgt);
                        AppendAccessorObjects(tgt.Id, accessByAccessorId, objs);
                    }

                    var coupling = src.ElementType == ElementTypes.ArchiMateApplicationService
                        ? InformationFlowCouplingTypes.ViaService
                        : InformationFlowCouplingTypes.ViaInterface;

                    var (emitForward, emitReverse) = DetermineServingDirection(src.Id, accessByAccessorId);

                    foreach (var pApp in providerApps)
                    {
                        foreach (var cApp in consumerApps)
                        {
                            if (emitForward)
                            {
                                AddContribution(
                                    pApp,
                                    cApp,
                                    InformationFlowSources.InterfaceOrService,
                                    coupling,
                                    rel.Id,
                                    mediators,
                                    objs);
                            }

                            if (emitReverse)
                            {
                                AddContribution(
                                    cApp,
                                    pApp,
                                    InformationFlowSources.InterfaceOrService,
                                    coupling,
                                    rel.Id,
                                    mediators,
                                    objs);
                            }
                        }
                    }
                }
            }
        }

        // --- Source C: CRUD-derived flows -------------------------------------
        var masterConflictObjects = new List<(ModelElement Element, int WriterCount)>();
        if (options.IncludeCrudDerived)
        {
            var contribByRow = dataAnalysis.ApplicationContributions.ToLookup(c => c.RowId);

            foreach (var dataEl in dataObjectsList)
            {
                if (!dataAnalysis.Objects.TryGetValue(dataEl.Id, out var objInfo))
                {
                    continue;
                }

                var hasMasterConflict = objInfo.Conflicts.Any(c => c.Code == DataConflictCodes.MasterConflict);
                var hasMismatch = objInfo.Conflicts.Any(c => c.Code == DataConflictCodes.SystemOfRecordMismatch);

                if (hasMasterConflict)
                {
                    // Do not guess flow direction on MasterConflict; report finding instead
                    if (dataEl.ProjectId == input.ProjectId)
                    {
                        masterConflictObjects.Add((dataEl, objInfo.WriterApplicationIds.Count));
                    }
                    continue;
                }

                Guid? senderAppId = objInfo.ResolvedSystemOfRecordId;
                if (!senderAppId.HasValue && !hasMismatch && objInfo.WriterApplicationIds.Count == 1)
                {
                    senderAppId = objInfo.WriterApplicationIds.First();
                }

                if (!senderAppId.HasValue || !activeNodeIds.Contains(senderAppId.Value))
                {
                    continue;
                }

                var rowContribs = contribByRow[dataEl.Id].ToList();
                var senderRelIds = rowContribs
                    .Where(c => c.ColumnId == senderAppId.Value)
                    .Select(c => c.RelationshipId)
                    .ToList();

                var derivationKind = directAccessDataIds.Contains(dataEl.Id)
                    ? InformationFlowDerivationKinds.CrudAccess
                    : InformationFlowDerivationKinds.RealizedBusinessObject;

                foreach (var readerAppId in objInfo.ReaderApplicationIds)
                {
                    if (readerAppId == senderAppId.Value || !activeNodeIds.Contains(readerAppId))
                    {
                        continue;
                    }

                    var readerRelIds = rowContribs
                        .Where(c => c.ColumnId == readerAppId)
                        .Select(c => c.RelationshipId)
                        .ToList();

                    var relIds = senderRelIds.Concat(readerRelIds).Distinct().ToList();
                    if (relIds.Count == 0)
                    {
                        AddContribution(
                            senderAppId.Value,
                            readerAppId,
                            InformationFlowSources.CrudDerived,
                            InformationFlowCouplingTypes.DerivedFromCrud,
                            Guid.Empty,
                            mediatedVia: null,
                            [(dataEl.Id, derivationKind)]);
                    }
                    else
                    {
                        foreach (var relId in relIds)
                        {
                            AddContribution(
                                senderAppId.Value,
                                readerAppId,
                                InformationFlowSources.CrudDerived,
                                InformationFlowCouplingTypes.DerivedFromCrud,
                                relId,
                                mediatedVia: null,
                                [(dataEl.Id, derivationKind)]);
                        }
                    }
                }
            }
        }

        // When linked workspaces are active, filter out external nodes that did not participate in any kept edge.
        var keptExternalNodeIds = new HashSet<Guid>();
        foreach (var bundle in bundles.Values)
        {
            if (elementsById[bundle.SourceElementId].ProjectId != input.ProjectId)
            {
                keptExternalNodeIds.Add(bundle.SourceElementId);
            }
            if (elementsById[bundle.TargetElementId].ProjectId != input.ProjectId)
            {
                keptExternalNodeIds.Add(bundle.TargetElementId);
            }
        }

        var graphNodes = candidateNodes
            .Where(n => n.ProjectId == input.ProjectId || keptExternalNodeIds.Contains(n.Id))
            .OrderBy(n => n.ProjectId == input.ProjectId ? 0 : 1)
            .ThenBy(n => n.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(n => n.Id)
            .ToList();

        var graphNodeIds = graphNodes.Select(n => n.Id).ToHashSet();
        var graphBundles = bundles.Values
            .Where(b => graphNodeIds.Contains(b.SourceElementId) && graphNodeIds.Contains(b.TargetElementId))
            .ToList();

        // 4. Compute full-graph metrics (degree, distinct partners, P2P partners, Brandes betweenness)
        var incomingPartners = new Dictionary<Guid, HashSet<Guid>>(graphNodes.Count);
        var outgoingPartners = new Dictionary<Guid, HashSet<Guid>>(graphNodes.Count);
        var p2pPartners = new Dictionary<Guid, HashSet<Guid>>(graphNodes.Count);
        foreach (var n in graphNodes)
        {
            incomingPartners[n.Id] = new HashSet<Guid>();
            outgoingPartners[n.Id] = new HashSet<Guid>();
            p2pPartners[n.Id] = new HashSet<Guid>();
        }

        bool IsP2pCandidate(EdgeBundle b) =>
            (b.CouplingType is InformationFlowCouplingTypes.DirectPointToPoint or InformationFlowCouplingTypes.DerivedFromCrud) &&
            !isPlatformById[b.SourceElementId] &&
            !isPlatformById[b.TargetElementId] &&
            b.MediatedViaById.Count == 0;

        foreach (var b in graphBundles)
        {
            outgoingPartners[b.SourceElementId].Add(b.TargetElementId);
            incomingPartners[b.TargetElementId].Add(b.SourceElementId);
            if (IsP2pCandidate(b))
            {
                p2pPartners[b.SourceElementId].Add(b.TargetElementId);
                p2pPartners[b.TargetElementId].Add(b.SourceElementId);
            }
        }

        var betweenness = ComputeDirectedBrandesBetweenness(graphNodes, graphBundles);

        // Build object metadata cache for edges & hub severity checks
        InformationFlowObjectRefDto BuildObjectRef(Guid objId, string derivationKind)
        {
            var el = elementsById[objId];
            var isRef = el.CatalogEntryId.HasValue;
            var classification = isRef ? el.CatalogDataClassification : el.DataClassification;
            var personal = isRef ? el.CatalogDataContainsPersonalData : el.DataContainsPersonalData;
            dataAnalysis.Objects.TryGetValue(objId, out var analysis);
            var sorId = analysis?.ResolvedSystemOfRecordId;
            var sorTitle = sorId.HasValue && elementsById.TryGetValue(sorId.Value, out var sorEl) ? sorEl.Title : null;
            var realizedBos = dataAnalysis.RealizedBusinessObjectsByDataObject.TryGetValue(objId, out var bos)
                ? bos
                : Array.Empty<Guid>();

            return new InformationFlowObjectRefDto(
                ElementId: el.Id,
                Title: el.Title,
                ElementType: el.ElementType,
                RealizedBusinessObjectIds: realizedBos,
                Classification: classification,
                ContainsPersonalData: personal,
                IsSensitive: el.DataIsSensitive,
                SystemOfRecordElementId: sorId,
                SystemOfRecordTitle: sorTitle,
                HasConflicts: analysis?.Conflicts.Count > 0,
                DerivationKind: derivationKind);
        }

        // Pre-build exchanged object DTOs per bundle and track sensitive objects per node
        var sensitiveIncidentNodes = new HashSet<Guid>();
        var edgeObjectRefsByKey = new Dictionary<(Guid, Guid), List<InformationFlowObjectRefDto>>(graphBundles.Count);
        foreach (var b in graphBundles)
        {
            var objList = b.ExchangedKindsByObjectId
                .Select(kv => BuildObjectRef(kv.Key, kv.Value))
                .OrderBy(o => o.ElementType == ElementTypes.ArchiMateBusinessObject ? 0 : 1)
                .ThenBy(o => o.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(o => o.ElementId)
                .ToList();

            edgeObjectRefsByKey[(b.SourceElementId, b.TargetElementId)] = objList;

            if (objList.Any(IsSensitiveOrPersonalObject))
            {
                sensitiveIncidentNodes.Add(b.SourceElementId);
                sensitiveIncidentNodes.Add(b.TargetElementId);
            }
        }

        // 5. Hub classification & Node DTOs
        var nodeDtos = new List<InformationFlowNodeDto>(graphNodes.Count);
        var nodeDtoById = new Dictionary<Guid, InformationFlowNodeDto>(graphNodes.Count);

        foreach (var el in graphNodes)
        {
            input.AppMetaByElementId.TryGetValue(el.Id, out var meta);
            var inCount = incomingPartners[el.Id].Count;
            var outCount = outgoingPartners[el.Id].Count;
            var allPartners = new HashSet<Guid>(incomingPartners[el.Id]);
            allPartners.UnionWith(outgoingPartners[el.Id]);
            var partnerCount = allPartners.Count;
            var p2pCount = p2pPartners[el.Id].Count;
            var bc = betweenness[el.Id];
            var isPlatform = isPlatformById[el.Id];
            var isBridge = inCount >= 2 && outCount >= 2;
            var isRetiring = IsRetiring(meta, today);

            string hubClass;
            string hubSeverity;
            var hubReasons = new List<string>();

            if (isPlatform && partnerCount >= 2)
            {
                hubClass = InformationFlowHubClassifications.DeclaredHub;
                hubSeverity = isRetiring ? InformationFlowSeverities.Warning : InformationFlowSeverities.Info;
                hubReasons.Add($"Als Integrationsplattform deklariert ({partnerCount} verbundene Applikationen)");
                if (isRetiring)
                {
                    hubReasons.Add("Plattform steht auf „Retire“ oder erreicht in ≤ 12 Monaten das Lebensende");
                }
            }
            else if (!isPlatform &&
                     partnerCount >= minHubPartners &&
                     (isBridge || bc >= minHubBetweenness))
            {
                hubClass = InformationFlowHubClassifications.HiddenHub;
                hubReasons.Add($"{partnerCount} eindeutige Partnerapplikationen (Schwellenwert: ≥ {minHubPartners})");
                if (isBridge)
                {
                    hubReasons.Add($"Brückenfunktion (↘ {inCount} eingehend, ↗ {outCount} ausgehend)");
                }
                if (bc >= minHubBetweenness)
                {
                    hubReasons.Add($"Betweenness-Zentralität {bc:0.00} (Schwellenwert: ≥ {minHubBetweenness:0.00})");
                }
                hubReasons.Add("Im Portfolio nicht als Integrationsplattform deklariert");

                var hasRiskAmplifier =
                    isRetiring ||
                    (!string.IsNullOrWhiteSpace(meta?.BusinessCriticality) && HighCriticalities.Contains(meta.BusinessCriticality)) ||
                    sensitiveIncidentNodes.Contains(el.Id);

                if (isRetiring)
                {
                    hubReasons.Add("Risikoverstärker: Applikation läuft aus (Retire / Supportende ≤ 12 Monate)");
                }
                if (!string.IsNullOrWhiteSpace(meta?.BusinessCriticality) && HighCriticalities.Contains(meta.BusinessCriticality))
                {
                    hubReasons.Add($"Risikoverstärker: Hohe Geschäftskritikalität ({meta.BusinessCriticality})");
                }
                if (sensitiveIncidentNodes.Contains(el.Id))
                {
                    hubReasons.Add("Risikoverstärker: Es fliessen Personendaten oder vertrauliche/geheime Objekte über den Hub");
                }

                hubSeverity = hasRiskAmplifier ? InformationFlowSeverities.Error : InformationFlowSeverities.Warning;
            }
            else if (!isPlatform && inCount >= minHubPartners && outCount <= 1)
            {
                hubClass = InformationFlowHubClassifications.HighFanInSink;
                hubSeverity = InformationFlowSeverities.Info;
                hubReasons.Add($"Datensenke mit {inCount} eingehenden und {outCount} ausgehenden Flüssen");
            }
            else if (!isPlatform && outCount >= minHubPartners && inCount <= 1)
            {
                hubClass = InformationFlowHubClassifications.HighFanOutSource;
                hubSeverity = InformationFlowSeverities.Info;
                hubReasons.Add($"Zentrale Datenquelle mit {outCount} ausgehenden und {inCount} eingehenden Flüssen");
            }
            else
            {
                hubClass = InformationFlowHubClassifications.None;
                hubSeverity = InformationFlowSeverities.None;
            }

            var isExternal = el.ProjectId != input.ProjectId;
            var nodeDto = new InformationFlowNodeDto(
                ElementId: el.Id,
                Title: el.Title,
                Alias: el.Alias,
                ElementType: el.ElementType,
                PackageId: el.PackageId,
                PackagePath: input.PackagePathsById.GetValueOrDefault(el.PackageId, string.Empty),
                WorkspaceId: el.ProjectId,
                WorkspaceName: input.WorkspaceNamesById.GetValueOrDefault(el.ProjectId, string.Empty),
                IsExternalWorkspace: isExternal,
                IsDeclaredIntegrationPlatform: isPlatform,
                HubClassification: hubClass,
                HubSeverity: hubSeverity,
                HubReasons: hubReasons,
                IncomingFlowCount: inCount,
                OutgoingFlowCount: outCount,
                DistinctPartnerCount: partnerCount,
                P2pPartnerCount: p2pCount,
                BetweennessCentrality: bc,
                EffectiveRecommendation: meta?.EffectiveRecommendation,
                BusinessCriticality: meta?.BusinessCriticality,
                LifecycleStatus: meta?.LifecycleStatus,
                EndOfLifeDate: meta?.EndOfLifeDate,
                OrganizationalUnit: meta?.OrganizationalUnit,
                ApplicationCategory: meta?.ApplicationCategory,
                OwnerDisplayName: meta?.OwnerDisplayName,
                ViewIds: input.ViewsByElementId.GetValueOrDefault(el.Id) ?? Array.Empty<ImpactViewRefDto>());

            nodeDtos.Add(nodeDto);
            nodeDtoById[el.Id] = nodeDto;
        }

        // 6. P2P evaluation & Edge DTOs
        var bundleByKey = graphBundles.ToDictionary(b => (b.SourceElementId, b.TargetElementId));
        var edgeDtos = new List<InformationFlowEdgeDto>(graphBundles.Count);

        foreach (var b in graphBundles
                     .OrderBy(x => nodeDtoById[x.SourceElementId].Title, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(x => nodeDtoById[x.TargetElementId].Title, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(x => x.SourceElementId)
                     .ThenBy(x => x.TargetElementId))
        {
            var reverseExists = bundleByKey.TryGetValue((b.TargetElementId, b.SourceElementId), out var reverseBundle);
            var objs = edgeObjectRefsByKey[(b.SourceElementId, b.TargetElementId)];
            var isP2p = IsP2pCandidate(b);

            var p2pReasons = new List<string>();
            var p2pSeverity = InformationFlowSeverities.None;
            var isFragileP2p = false;

            if (isP2p)
            {
                var srcMeta = input.AppMetaByElementId.GetValueOrDefault(b.SourceElementId);
                var tgtMeta = input.AppMetaByElementId.GetValueOrDefault(b.TargetElementId);

                if (reverseExists && reverseBundle is not null && IsP2pCandidate(reverseBundle))
                {
                    p2pReasons.Add(InformationFlowP2pReasonCodes.BidirectionalP2p);
                }

                if (IsRetiring(srcMeta, today) || IsRetiring(tgtMeta, today))
                {
                    p2pReasons.Add(InformationFlowP2pReasonCodes.RetiringEndpointP2p);
                }

                if (objs.Any(o =>
                        IsSensitiveOrPersonalObject(o) &&
                        (!o.SystemOfRecordElementId.HasValue || o.HasConflicts)))
                {
                    p2pReasons.Add(InformationFlowP2pReasonCodes.SensitiveUnmanagedP2p);
                }

                if (p2pPartners[b.SourceElementId].Count >= 3 || p2pPartners[b.TargetElementId].Count >= 3)
                {
                    p2pReasons.Add(InformationFlowP2pReasonCodes.HighP2pMesh);
                }

                if (b.HasExplicitDirectFlow && !b.HasDocumentedDirectFlow && objs.Count == 0)
                {
                    p2pReasons.Add(InformationFlowP2pReasonCodes.UndocumentedDirectFlow);
                }

                var hasRetiring = p2pReasons.Contains(InformationFlowP2pReasonCodes.RetiringEndpointP2p);
                var hasSensitive = p2pReasons.Contains(InformationFlowP2pReasonCodes.SensitiveUnmanagedP2p);
                var hasBidir = p2pReasons.Contains(InformationFlowP2pReasonCodes.BidirectionalP2p);
                var majorFactorCount = p2pReasons.Count(r => r != InformationFlowP2pReasonCodes.UndocumentedDirectFlow);

                if (p2pReasons.Count >= 2 || (hasRetiring && (hasSensitive || hasBidir)))
                {
                    p2pSeverity = InformationFlowSeverities.Error;
                    isFragileP2p = true;
                }
                else if (majorFactorCount == 1)
                {
                    p2pSeverity = InformationFlowSeverities.Warning;
                    isFragileP2p = true;
                }
                else
                {
                    p2pSeverity = InformationFlowSeverities.Info;
                    isFragileP2p = false;
                }
            }

            var sourcesOrdered = SourceSortOrder.Where(b.Sources.Contains).ToList();
            var mediatedOrdered = b.MediatedViaById.Values
                .OrderBy(m => m.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(m => m.Id)
                .Select(m => new InformationFlowMediatedViaDto(m.Id, m.Title, m.ElementType, m.ProjectId))
                .ToList();
            var relIdsOrdered = b.RelationshipIds.OrderBy(id => id).ToList();
            var hintsOrdered = b.TitleMatchHints.Count > 0
                ? b.TitleMatchHints.OrderBy(h => h, StringComparer.OrdinalIgnoreCase).ToList()
                : null;

            edgeDtos.Add(new InformationFlowEdgeDto(
                EdgeKey: $"{b.SourceElementId:D}->{b.TargetElementId:D}",
                SourceElementId: b.SourceElementId,
                TargetElementId: b.TargetElementId,
                CouplingType: b.CouplingType,
                Sources: sourcesOrdered,
                IsBidirectional: reverseExists,
                IsFragileP2p: isFragileP2p,
                P2pSeverity: p2pSeverity,
                P2pReasons: p2pReasons,
                RelationshipCount: relIdsOrdered.Count,
                RelationshipIds: relIdsOrdered,
                MediatedVia: mediatedOrdered,
                ExchangedObjects: objs,
                TitleMatchHints: hintsOrdered));
        }

        // 7. Apply optional ego-network focus filter (after computing global metrics)
        if (options.FocusElementId is Guid focusId)
        {
            if (!nodeDtoById.ContainsKey(focusId))
            {
                nodeDtos = [];
                edgeDtos = [];
            }
            else
            {
                var egoIds = CollectEgoNetworkIds(focusId, hops, edgeDtos);
                nodeDtos = nodeDtos.Where(n => egoIds.Contains(n.ElementId)).ToList();
                edgeDtos = edgeDtos.Where(e => egoIds.Contains(e.SourceElementId) && egoIds.Contains(e.TargetElementId)).ToList();
            }
        }

        var visibleNodeById = nodeDtos.ToDictionary(n => n.ElementId);

        // 8. Build unified Findings sorted by Error -> Warning -> Info
        var findings = new List<InformationFlowFindingDto>();

        foreach (var node in nodeDtos.Where(n => n.HubClassification == InformationFlowHubClassifications.HiddenHub))
        {
            findings.Add(new InformationFlowFindingDto(
                Code: "HIDDEN_INTEGRATION_HUB",
                Severity: node.HubSeverity,
                Title: $"Versteckter Integrations-Hub: {node.Title}",
                Message: $"„{node.Title}“ verbindet {node.DistinctPartnerCount} Applikationen (Betweenness {node.BetweennessCentrality:0.00}), ist aber nicht als Integrationsplattform deklariert.",
                Recommendation: "Integrationsplattform (z. B. API-Gateway oder Event-Broker) zwischenschalten oder Applikationskategorie prüfen, falls es sich bereits um eine Plattform handelt.",
                TargetKind: InformationFlowTargetKinds.Node,
                ElementId: node.ElementId,
                AffectedObjectIds: []));
        }

        foreach (var edge in edgeDtos.Where(e => e.IsFragileP2p))
        {
            var srcNode = visibleNodeById[edge.SourceElementId];
            var tgtNode = visibleNodeById[edge.TargetElementId];
            var arrow = edge.IsBidirectional ? "↔" : "→";
            var factorLabels = edge.P2pReasons.Select(FormatP2pReasonLabel);

            findings.Add(new InformationFlowFindingDto(
                Code: "FRAGILE_P2P_INTEGRATION",
                Severity: edge.P2pSeverity,
                Title: $"Fragile Punkt-zu-Punkt-Kopplung: {srcNode.Title} {arrow} {tgtNode.Title}",
                Message: $"Direkte Kopplung „{srcNode.Title}“ {arrow} „{tgtNode.Title}“ ohne entkoppelnde Schnittstelle oder Plattform ({string.Join("; ", factorLabels)}).",
                Recommendation: "Kopplung über ein Application Interface, einen Application Service oder eine Integrationsplattform entkoppeln.",
                TargetKind: InformationFlowTargetKinds.Edge,
                SourceElementId: edge.SourceElementId,
                TargetElementId: edge.TargetElementId,
                AffectedObjectIds: edge.ExchangedObjects.Select(o => o.ElementId).Distinct().ToList()));
        }

        if (!options.FocusElementId.HasValue)
        {
            foreach (var (dataEl, writerCount) in masterConflictObjects)
            {
                findings.Add(new InformationFlowFindingDto(
                    Code: DataConflictCodes.MasterConflict,
                    Severity: InformationFlowSeverities.Warning,
                    Title: $"Ungeklärter Schreibkonflikt: {dataEl.Title}",
                    Message: $"{writerCount} Applikationen schreiben auf „{dataEl.Title}“, ohne dass ein führendes System festgelegt ist – aus CRUD wird kein Fluss abgeleitet.",
                    Recommendation: "Führendes System (System of Record) unter Portfolio → Daten → Konflikte festlegen.",
                    TargetKind: InformationFlowTargetKinds.DataObject,
                    ElementId: dataEl.Id,
                    AffectedObjectIds: [dataEl.Id]));
            }
        }

        var sortedFindings = findings
            .OrderByDescending(f => InformationFlowSeverities.Rank(f.Severity))
            .ThenBy(f => f.Code, StringComparer.Ordinal)
            .ThenBy(f => f.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // 9. Summary KPIs
        var edgeCount = edgeDtos.Count;
        var p2pEdgeCount = edgeDtos.Count(e =>
            e.CouplingType is InformationFlowCouplingTypes.DirectPointToPoint or InformationFlowCouplingTypes.DerivedFromCrud);
        var p2pRatio = edgeCount > 0 ? Math.Round(100m * p2pEdgeCount / edgeCount, 1) : 0m;
        var decouplingRatio = edgeCount > 0 ? Math.Round(100m * (edgeCount - p2pEdgeCount) / edgeCount, 1) : 0m;

        var summary = new InformationFlowSummaryDto(
            ApplicationCount: nodeDtos.Count,
            EdgeCount: edgeCount,
            ExchangedObjectCount: edgeDtos.SelectMany(e => e.ExchangedObjects).Select(o => o.ElementId).Distinct().Count(),
            DeclaredHubCount: nodeDtos.Count(n => n.HubClassification == InformationFlowHubClassifications.DeclaredHub),
            HiddenHubCount: nodeDtos.Count(n => n.HubClassification == InformationFlowHubClassifications.HiddenHub),
            FragileP2pCount: edgeDtos.Count(e => e.IsFragileP2p),
            P2pEdgeCount: p2pEdgeCount,
            P2pRatioPercent: p2pRatio,
            DecouplingRatioPercent: decouplingRatio);

        return new InformationFlowResponseDto(
            ProjectId: input.ProjectId,
            GeneratedAtUtc: input.GeneratedAtUtc,
            Parameters: new InformationFlowParametersDto(
                IncludeFlow: options.IncludeFlow,
                IncludeInterfacesAndServices: options.IncludeInterfacesAndServices,
                IncludeCrudDerived: options.IncludeCrudDerived,
                IncludeCollaborations: options.IncludeCollaborations,
                OnlyActiveLifecycle: options.OnlyActiveLifecycle,
                IncludeLinkedWorkspaces: options.IncludeLinkedWorkspaces,
                MinHubPartners: minHubPartners,
                MinHubBetweenness: minHubBetweenness,
                FocusElementId: options.FocusElementId,
                Hops: hops),
            Summary: summary,
            Nodes: nodeDtos,
            Edges: edgeDtos,
            Findings: sortedFindings);
    }

    public static string FormatP2pReasonLabel(string code) => code switch
    {
        InformationFlowP2pReasonCodes.BidirectionalP2p => "Bidirektionale Direktkopplung",
        InformationFlowP2pReasonCodes.RetiringEndpointP2p => "Auslaufender Endpunkt (Retire / EoL ≤ 12 Monate)",
        InformationFlowP2pReasonCodes.SensitiveUnmanagedP2p => "Sensible/Personendaten ohne führendes System",
        InformationFlowP2pReasonCodes.HighP2pMesh => "Überfrachteter P2P-Partner (≥ 3 Direktkopplungen)",
        InformationFlowP2pReasonCodes.UndocumentedDirectFlow => "Undokumentierter direkter Flow ohne Name/Datenobjekt",
        _ => code
    };

    private sealed class EdgeBundle
    {
        public Guid SourceElementId { get; }
        public Guid TargetElementId { get; }
        public HashSet<string> Sources { get; } = new(StringComparer.Ordinal);
        public string CouplingType { get; set; } = InformationFlowCouplingTypes.DerivedFromCrud;
        public HashSet<Guid> RelationshipIds { get; } = new();
        public Dictionary<Guid, ModelElement> MediatedViaById { get; } = new();
        public Dictionary<Guid, string> ExchangedKindsByObjectId { get; } = new();
        public bool HasExplicitDirectFlow { get; set; }
        public bool HasDocumentedDirectFlow { get; set; }
        public HashSet<string> TitleMatchHints { get; } = new(StringComparer.OrdinalIgnoreCase);

        public EdgeBundle(Guid sourceElementId, Guid targetElementId)
        {
            SourceElementId = sourceElementId;
            TargetElementId = targetElementId;
        }
    }

    private static bool IsInterfaceOrService(string elementType) =>
        elementType is ElementTypes.ArchiMateApplicationInterface or ElementTypes.ArchiMateApplicationService;

    private static bool IsNonActiveLifecycle(string? lifecycle) =>
        string.Equals(lifecycle, PortfolioLifecycleStatuses.Planned, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(lifecycle, PortfolioLifecycleStatuses.Retired, StringComparison.OrdinalIgnoreCase);

    private static bool IsRetiring(InformationFlowAppMeta? meta, DateOnly today)
    {
        if (meta is null) return false;
        if (string.Equals(meta.EffectiveRecommendation, PortfolioRecommendations.Retire, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return meta.EndOfLifeDate.HasValue && meta.EndOfLifeDate.Value <= today.AddMonths(DataGovernanceCalculator.RetiringHorizonMonths);
    }

    private static bool IsSensitiveOrPersonalObject(InformationFlowObjectRefDto obj) =>
        obj.ContainsPersonalData == true ||
        (!string.IsNullOrWhiteSpace(obj.Classification) && SensitiveDataClassifications.Contains(obj.Classification));

    private static IReadOnlyList<Guid> ResolveAppsForEndpoint(
        ModelElement el,
        IReadOnlySet<Guid> activeNodeIds,
        ApplicationOwnerLookup ownerLookup)
    {
        if (activeNodeIds.Contains(el.Id))
        {
            return [el.Id];
        }

        if (IsInterfaceOrService(el.ElementType) || DataGovernanceCalculator.IsApplicationBehaviorType(el.ElementType))
        {
            return ownerLookup.ResolveOwningApplicationIds(el).Where(activeNodeIds.Contains).ToList();
        }

        return Array.Empty<Guid>();
    }

    private static List<(Guid ElementId, string DerivationKind)> ExtractFlowExchangedObjects(
        ModelRelationship rel,
        IReadOnlyDictionary<Guid, ModelElement> elementsById)
    {
        var result = new List<(Guid, string)>();
        if (rel.ExchangedObjects is not { Count: > 0 })
        {
            return result;
        }

        foreach (var eo in rel.ExchangedObjects.OrderBy(x => x.SortOrder))
        {
            if (elementsById.TryGetValue(eo.ElementId, out var el) &&
                DataGovernanceElementTypes.IsSupported(el.ElementType))
            {
                result.Add((el.Id, InformationFlowDerivationKinds.ExplicitFlowObject));
            }
        }

        return result;
    }

    private static void AppendAccessorObjects(
        Guid accessorId,
        IReadOnlyDictionary<Guid, List<(ModelRelationship Rel, ModelElement DataEl)>> accessByAccessorId,
        List<(Guid ElementId, string DerivationKind)> target)
    {
        if (!accessByAccessorId.TryGetValue(accessorId, out var list))
        {
            return;
        }

        foreach (var (_, dataEl) in list)
        {
            target.Add((dataEl.Id, InformationFlowDerivationKinds.CrudAccess));
        }
    }

    private static void AddObjectWithRealizedChain(
        Guid objId,
        string derivationKind,
        Dictionary<Guid, string> target,
        IReadOnlyDictionary<Guid, ModelElement> elementsById,
        DataGovernanceAnalysis dataAnalysis)
    {
        if (!elementsById.ContainsKey(objId))
        {
            return;
        }

        if (!target.TryGetValue(objId, out var existingKind) ||
            InformationFlowDerivationKinds.Rank(derivationKind) > InformationFlowDerivationKinds.Rank(existingKind))
        {
            target[objId] = derivationKind;
        }

        if (elementsById[objId].ElementType == ElementTypes.ArchiMateDataObject &&
            dataAnalysis.RealizedBusinessObjectsByDataObject.TryGetValue(objId, out var realizedBos))
        {
            foreach (var boId in realizedBos)
            {
                if (!elementsById.ContainsKey(boId)) continue;
                if (!target.TryGetValue(boId, out var boExisting) ||
                    InformationFlowDerivationKinds.Rank(InformationFlowDerivationKinds.RealizedBusinessObject) > InformationFlowDerivationKinds.Rank(boExisting))
                {
                    target[boId] = InformationFlowDerivationKinds.RealizedBusinessObject;
                }
            }
        }
    }

    private static (bool EmitForward, bool EmitReverse) DetermineServingDirection(
        Guid mediatorId,
        IReadOnlyDictionary<Guid, List<(ModelRelationship Rel, ModelElement DataEl)>> accessByAccessorId)
    {
        if (!accessByAccessorId.TryGetValue(mediatorId, out var accesses) || accesses.Count == 0)
        {
            return (true, false);
        }

        var hasRead = false;
        var hasWrite = false;
        foreach (var (rel, _) in accesses)
        {
            var flags = DataGovernanceCalculator.EffectiveFlags(rel);
            if (flags.Contains('R')) hasRead = true;
            if (CrudFlags.IsWriter(flags)) hasWrite = true;
        }

        if (hasWrite && !hasRead)
        {
            return (false, true);
        }

        if (hasWrite && hasRead)
        {
            return (true, true);
        }

        return (true, false);
    }

    private static List<string>? FindTitleMatchHints(string relName, IReadOnlyList<ModelElement> dataObjects)
    {
        var hints = new List<string>();
        foreach (var d in dataObjects)
        {
            if (d.Title.Length >= 3 && relName.Contains(d.Title, StringComparison.OrdinalIgnoreCase))
            {
                hints.Add(d.Title);
            }
        }
        return hints.Count > 0 ? hints : null;
    }

    private static Dictionary<Guid, decimal> ComputeDirectedBrandesBetweenness(
        IReadOnlyList<ModelElement> nodes,
        IReadOnlyList<EdgeBundle> edges)
    {
        var n = nodes.Count;
        var result = new Dictionary<Guid, decimal>(n);
        if (n < 3)
        {
            foreach (var node in nodes)
            {
                result[node.Id] = 0m;
            }
            return result;
        }

        var indexById = new Dictionary<Guid, int>(n);
        for (var i = 0; i < n; i++)
        {
            indexById[nodes[i].Id] = i;
        }

        var adj = new List<int>[n];
        for (var i = 0; i < n; i++) adj[i] = new List<int>();
        foreach (var e in edges)
        {
            if (indexById.TryGetValue(e.SourceElementId, out var u) &&
                indexById.TryGetValue(e.TargetElementId, out var v) &&
                u != v)
            {
                adj[u].Add(v);
            }
        }

        var cb = new double[n];
        var predecessors = new List<int>[n];
        for (var i = 0; i < n; i++) predecessors[i] = new List<int>();
        var sigma = new double[n];
        var dist = new int[n];
        var delta = new double[n];
        var stack = new Stack<int>(n);
        var queue = new Queue<int>(n);

        for (var s = 0; s < n; s++)
        {
            stack.Clear();
            for (var i = 0; i < n; i++)
            {
                predecessors[i].Clear();
                sigma[i] = 0.0;
                dist[i] = -1;
                delta[i] = 0.0;
            }

            sigma[s] = 1.0;
            dist[s] = 0;
            queue.Enqueue(s);

            while (queue.Count > 0)
            {
                var v = queue.Dequeue();
                stack.Push(v);
                var nextDist = dist[v] + 1;

                foreach (var w in adj[v])
                {
                    if (dist[w] < 0)
                    {
                        queue.Enqueue(w);
                        dist[w] = nextDist;
                    }

                    if (dist[w] == nextDist)
                    {
                        sigma[w] += sigma[v];
                        predecessors[w].Add(v);
                    }
                }
            }

            while (stack.Count > 0)
            {
                var w = stack.Pop();
                if (sigma[w] > 0.0)
                {
                    foreach (var v in predecessors[w])
                    {
                        delta[v] += (sigma[v] / sigma[w]) * (1.0 + delta[w]);
                    }
                }

                if (w != s)
                {
                    cb[w] += delta[w];
                }
            }
        }

        var normFactor = (double)(n - 1) * (n - 2);
        for (var i = 0; i < n; i++)
        {
            var normalized = normFactor > 0 ? Math.Clamp(cb[i] / normFactor, 0.0, 1.0) : 0.0;
            result[nodes[i].Id] = Math.Round((decimal)normalized, 4);
        }

        return result;
    }

    private static HashSet<Guid> CollectEgoNetworkIds(
        Guid focusId,
        int hops,
        IReadOnlyList<InformationFlowEdgeDto> edges)
    {
        var neighbors = new Dictionary<Guid, List<Guid>>();
        foreach (var e in edges)
        {
            if (!neighbors.TryGetValue(e.SourceElementId, out var listA))
            {
                listA = new List<Guid>();
                neighbors[e.SourceElementId] = listA;
            }
            listA.Add(e.TargetElementId);

            if (!neighbors.TryGetValue(e.TargetElementId, out var listB))
            {
                listB = new List<Guid>();
                neighbors[e.TargetElementId] = listB;
            }
            listB.Add(e.SourceElementId);
        }

        var visited = new HashSet<Guid> { focusId };
        var queue = new Queue<(Guid Id, int Depth)>();
        queue.Enqueue((focusId, 0));

        while (queue.Count > 0)
        {
            var (cur, depth) = queue.Dequeue();
            if (depth >= hops || !neighbors.TryGetValue(cur, out var adj)) continue;
            foreach (var next in adj)
            {
                if (visited.Add(next))
                {
                    queue.Enqueue((next, depth + 1));
                }
            }
        }

        return visited;
    }
}
