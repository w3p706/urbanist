using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using EaTool.Api.Services.Analysis;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class InformationFlowCalculatorTests
{
    private static readonly Guid ProjectId = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid PackageId = Guid.Parse("20000000-0000-0000-0000-000000000001");
    private static readonly DateTime NowUtc = new(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);

    private static ModelElement MakeElement(
        string elementType,
        string title,
        string? stereotype = null,
        List<ElementTag>? tags = null,
        string? dataClassification = null,
        bool? containsPersonalData = null,
        Guid? systemOfRecordId = null)
    {
        var id = Guid.NewGuid();
        var el = new ModelElement
        {
            Id = id,
            ProjectId = ProjectId,
            PackageId = PackageId,
            ElementType = elementType,
            Title = title,
            Stereotype = stereotype,
            DataClassification = dataClassification,
            DataContainsPersonalData = containsPersonalData,
            DataSystemOfRecordElementId = systemOfRecordId
        };
        if (tags is not null)
        {
            foreach (var t in tags)
            {
                t.ElementId = id;
                el.Tags.Add(t);
            }
        }
        return el;
    }

    private static ModelRelationship MakeRel(
        string relType,
        Guid sourceId,
        Guid targetId,
        string name = "",
        string? accessType = null,
        string? crudFlags = null,
        bool isSystemOfRecord = false,
        params Guid[] exchangedObjectIds)
    {
        var id = Guid.NewGuid();
        var rel = new ModelRelationship
        {
            Id = id,
            ProjectId = ProjectId,
            SourceElementId = sourceId,
            TargetElementId = targetId,
            RelationshipType = relType,
            Name = name,
            AccessType = accessType,
            CrudFlags = crudFlags,
            IsSystemOfRecord = isSystemOfRecord
        };
        for (var i = 0; i < exchangedObjectIds.Length; i++)
        {
            rel.ExchangedObjects.Add(new RelationshipExchangedObject
            {
                RelationshipId = id,
                ElementId = exchangedObjectIds[i],
                SortOrder = i
            });
        }
        return rel;
    }

    private static InformationFlowInput BuildInput(
        List<ModelElement> elements,
        List<ModelRelationship> relationships,
        Dictionary<Guid, InformationFlowAppMeta>? appMeta = null) =>
        new()
        {
            ProjectId = ProjectId,
            GeneratedAtUtc = NowUtc,
            Elements = elements,
            Relationships = relationships,
            WorkspaceNamesById = new Dictionary<Guid, string> { [ProjectId] = "Test Workspace" },
            PackagePathsById = new Dictionary<Guid, string> { [PackageId] = "Architektur / Core" },
            AppMetaByElementId = appMeta ?? new Dictionary<Guid, InformationFlowAppMeta>(),
            ViewsByElementId = new Dictionary<Guid, IReadOnlyList<ImpactViewRefDto>>()
        };

    [Fact]
    public void CombinedSources_BundleEdges_And_ResolveDataToBusinessObjectChain()
    {
        var appA = MakeElement(ElementTypes.ArchiMateApplicationComponent, "CRM");
        var appB = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Billing");
        var appC = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Portal");
        var appD = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Ledger");
        var ifB = MakeElement(ElementTypes.ArchiMateApplicationInterface, "Billing Write API");
        var funcC = MakeElement(ElementTypes.ArchiMateApplicationFunction, "Order Processing");
        var svcC = MakeElement(ElementTypes.ArchiMateApplicationService, "Order Service");

        var boOrder = MakeElement(ElementTypes.ArchiMateBusinessObject, "Auftrag");
        var doOrder = MakeElement(ElementTypes.ArchiMateDataObject, "OrderDTO",
            dataClassification: DataClassifications.Internal, systemOfRecordId: appA.Id);
        var boCustomer = MakeElement(ElementTypes.ArchiMateBusinessObject, "Kunde");

        var rels = new List<ModelRelationship>
        {
            // Source A: Explicit Flow A -> B with exchanged DataObject (which realizes BusinessObject)
            MakeRel(RelationshipTypes.Flow, appA.Id, appB.Id, "Aufträge", exchangedObjectIds: doOrder.Id),
            MakeRel(RelationshipTypes.Realization, doOrder.Id, boOrder.Id),

            // Source C: CRUD on same pair A -> B via BusinessObject Kunde (A writes as SoR, B reads)
            MakeRel(RelationshipTypes.Access, appA.Id, boCustomer.Id, accessType: AccessTypes.Write, crudFlags: "CU", isSystemOfRecord: true),
            MakeRel(RelationshipTypes.Access, appB.Id, boCustomer.Id, accessType: AccessTypes.Read, crudFlags: "R"),

            // Source B1: Write-only Access on Interface reverses Serving direction (Consumer A -> Provider B)
            MakeRel(RelationshipTypes.Composition, appB.Id, ifB.Id),
            MakeRel(RelationshipTypes.Access, ifB.Id, boOrder.Id, accessType: AccessTypes.Write, crudFlags: "C"),
            MakeRel(RelationshipTypes.Serving, ifB.Id, appA.Id),

            // Source B2: AppC --Assignment--> FuncC --Realization--> SvcC --Serving--> AppD (Read access -> C -> D)
            MakeRel(RelationshipTypes.Assignment, appC.Id, funcC.Id),
            MakeRel(RelationshipTypes.Realization, funcC.Id, svcC.Id),
            MakeRel(RelationshipTypes.Access, svcC.Id, boCustomer.Id, accessType: AccessTypes.Read, crudFlags: "R"),
            MakeRel(RelationshipTypes.Serving, svcC.Id, appD.Id)
        };

        var result = InformationFlowCalculator.Analyze(BuildInput(
            [appA, appB, appC, appD, ifB, funcC, svcC, boOrder, doOrder, boCustomer],
            rels));

        // Bundled edge A -> B combines ExplicitFlow + InterfaceOrService (write-only reversed Serving) + CrudDerived!
        var edgeAB = Assert.Single(result.Edges, e => e.SourceElementId == appA.Id && e.TargetElementId == appB.Id);
        Assert.Contains(InformationFlowSources.ExplicitFlow, edgeAB.Sources);
        Assert.Contains(InformationFlowSources.InterfaceOrService, edgeAB.Sources);
        Assert.Contains(InformationFlowSources.CrudDerived, edgeAB.Sources);
        // Strongest coupling wins: ViaInterface > DirectPointToPoint > DerivedFromCrud
        Assert.Equal(InformationFlowCouplingTypes.ViaInterface, edgeAB.CouplingType);
        Assert.False(edgeAB.IsFragileP2p); // Decoupled via interface!
        Assert.Contains(edgeAB.MediatedVia, m => m.ElementId == ifB.Id);

        // ExchangedObjects includes DataObject (ExplicitFlowObject) with RealizedBusinessObjectIds -> boOrder, boOrder ("Auftrag"), and boCustomer ("Kunde")
        var orderDtoRef = Assert.Single(edgeAB.ExchangedObjects, o => o.ElementId == doOrder.Id);
        Assert.Equal(InformationFlowDerivationKinds.ExplicitFlowObject, orderDtoRef.DerivationKind);
        Assert.Contains(boOrder.Id, orderDtoRef.RealizedBusinessObjectIds);
        Assert.Contains(edgeAB.ExchangedObjects, o => o.ElementId == boOrder.Id);
        Assert.Contains(edgeAB.ExchangedObjects, o => o.ElementId == boCustomer.Id);

        // Indirect AppC -> FuncC -> SvcC -> AppD
        var edgeCD = Assert.Single(result.Edges, e => e.SourceElementId == appC.Id && e.TargetElementId == appD.Id);
        Assert.Equal(InformationFlowCouplingTypes.ViaService, edgeCD.CouplingType);
        Assert.Contains(edgeCD.MediatedVia, m => m.ElementId == svcC.Id);
    }

    [Fact]
    public void WriteAndReadAccessOnInterface_ProducesBidirectionalEdges()
    {
        var provider = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Provider");
        var consumer = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Consumer");
        var iface = MakeElement(ElementTypes.ArchiMateApplicationInterface, "Sync API");
        var dataObj = MakeElement(ElementTypes.ArchiMateDataObject, "SyncPayload");

        var rels = new List<ModelRelationship>
        {
            MakeRel(RelationshipTypes.Composition, provider.Id, iface.Id),
            MakeRel(RelationshipTypes.Access, iface.Id, dataObj.Id, accessType: AccessTypes.ReadWrite, crudFlags: "RU"),
            MakeRel(RelationshipTypes.Serving, iface.Id, consumer.Id)
        };

        var result = InformationFlowCalculator.Analyze(BuildInput([provider, consumer, iface, dataObj], rels));

        Assert.Equal(2, result.Edges.Count);
        var forward = Assert.Single(result.Edges, e => e.SourceElementId == provider.Id && e.TargetElementId == consumer.Id);
        var reverse = Assert.Single(result.Edges, e => e.SourceElementId == consumer.Id && e.TargetElementId == provider.Id);
        Assert.True(forward.IsBidirectional);
        Assert.True(reverse.IsBidirectional);
        Assert.Equal(InformationFlowCouplingTypes.ViaInterface, forward.CouplingType);
        Assert.Equal(InformationFlowCouplingTypes.ViaInterface, reverse.CouplingType);
    }

    [Fact]
    public void MasterConflict_SuppressesCrudFlow_And_EmitsFinding()
    {
        var appA = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Writer A");
        var appB = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Writer B");
        var appC = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Reader C");
        var sharedData = MakeElement(ElementTypes.ArchiMateDataObject, "Kundenstamm");

        var rels = new List<ModelRelationship>
        {
            MakeRel(RelationshipTypes.Access, appA.Id, sharedData.Id, accessType: AccessTypes.Write, crudFlags: "CU"),
            MakeRel(RelationshipTypes.Access, appB.Id, sharedData.Id, accessType: AccessTypes.Write, crudFlags: "U"),
            MakeRel(RelationshipTypes.Access, appC.Id, sharedData.Id, accessType: AccessTypes.Read, crudFlags: "R")
        };

        var result = InformationFlowCalculator.Analyze(BuildInput([appA, appB, appC, sharedData], rels));

        Assert.Empty(result.Edges);
        var finding = Assert.Single(result.Findings, f => f.Code == DataConflictCodes.MasterConflict);
        Assert.Equal(InformationFlowTargetKinds.DataObject, finding.TargetKind);
        Assert.Equal(sharedData.Id, finding.ElementId);
    }

    [Fact]
    public void BrandesBetweenness_3NodeChain_ComputesNormalized050_And_LessThan3NodesIsZero()
    {
        var a = MakeElement(ElementTypes.ArchiMateApplicationComponent, "A");
        var b = MakeElement(ElementTypes.ArchiMateApplicationComponent, "B");
        var c = MakeElement(ElementTypes.ArchiMateApplicationComponent, "C");

        // < 3 nodes => 0.0
        var twoNodeResult = InformationFlowCalculator.Analyze(BuildInput(
            [a, b],
            [MakeRel(RelationshipTypes.Flow, a.Id, b.Id, "ab")]));
        Assert.All(twoNodeResult.Nodes, n => Assert.Equal(0m, n.BetweennessCentrality));

        // 3 nodes chain A -> B -> C => B has betweenness 1 / ((3-1)*(3-2)) = 0.5
        var threeNodeResult = InformationFlowCalculator.Analyze(BuildInput(
            [a, b, c],
            [
                MakeRel(RelationshipTypes.Flow, a.Id, b.Id, "ab"),
                MakeRel(RelationshipTypes.Flow, b.Id, c.Id, "bc")
            ]));

        Assert.Equal(0m, threeNodeResult.Nodes.Single(n => n.ElementId == a.Id).BetweennessCentrality);
        Assert.Equal(0.5m, threeNodeResult.Nodes.Single(n => n.ElementId == b.Id).BetweennessCentrality);
        Assert.Equal(0m, threeNodeResult.Nodes.Single(n => n.ElementId == c.Id).BetweennessCentrality);
    }

    [Fact]
    public void HubClassifications_Distinguish_HiddenHub_DeclaredHub_Sink_And_Source()
    {
        var hiddenHub = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Kern-Billing");
        var declaredHub = MakeElement(ElementTypes.ArchiMateApplicationComponent, "API-Gateway");
        var dwhSink = MakeElement(ElementTypes.ArchiMateApplicationComponent, "DWH");
        var crmSource = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Master CRM");
        var p1 = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Partner 1");
        var p2 = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Partner 2");
        var p3 = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Partner 3");
        var p4 = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Partner 4");
        var s1 = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Sink Leaf 1");
        var s2 = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Sink Leaf 2");
        var s3 = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Sink Leaf 3");
        var s4 = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Sink Leaf 4");
        var q1 = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Src Leaf 1");
        var q2 = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Src Leaf 2");
        var q3 = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Src Leaf 3");
        var q4 = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Src Leaf 4");

        var sensitiveBo = MakeElement(ElementTypes.ArchiMateBusinessObject, "Kundendaten",
            dataClassification: DataClassifications.Confidential, containsPersonalData: true);

        var meta = new Dictionary<Guid, InformationFlowAppMeta>
        {
            [hiddenHub.Id] = new(PortfolioRecommendations.Sustain, PortfolioCriticalities.High, PortfolioLifecycleStatuses.Active, null, "Core", "Core-System", null),
            [declaredHub.Id] = new(PortfolioRecommendations.Invest, PortfolioCriticalities.VeryHigh, PortfolioLifecycleStatuses.Active, null, "Integration", "API-Gateway", null),
            [dwhSink.Id] = new(PortfolioRecommendations.Sustain, PortfolioCriticalities.Medium, PortfolioLifecycleStatuses.Active, null, "BI", "Analytics", null),
            [crmSource.Id] = new(PortfolioRecommendations.Invest, PortfolioCriticalities.High, PortfolioLifecycleStatuses.Active, null, "Sales", "CRM", null)
        };

        var rels = new List<ModelRelationship>
        {
            // HiddenHub: 2 in (p1, p2) + 2 out (p3, p4) = 4 partners, IsBridge = true, carries personal data -> Error!
            MakeRel(RelationshipTypes.Flow, p1.Id, hiddenHub.Id, "f1", exchangedObjectIds: sensitiveBo.Id),
            MakeRel(RelationshipTypes.Flow, p2.Id, hiddenHub.Id, "f2"),
            MakeRel(RelationshipTypes.Flow, hiddenHub.Id, p3.Id, "f3"),
            MakeRel(RelationshipTypes.Flow, hiddenHub.Id, p4.Id, "f4"),

            // DeclaredHub: p1 -> declaredHub -> p2
            MakeRel(RelationshipTypes.Flow, p1.Id, declaredHub.Id, "g1"),
            MakeRel(RelationshipTypes.Flow, declaredHub.Id, p2.Id, "g2"),

            // DWH Sink: 4 incoming (s1..s4 -> dwhSink), 0 outgoing => HighFanInSink (not HiddenHub)
            MakeRel(RelationshipTypes.Flow, s1.Id, dwhSink.Id, "d1"),
            MakeRel(RelationshipTypes.Flow, s2.Id, dwhSink.Id, "d2"),
            MakeRel(RelationshipTypes.Flow, s3.Id, dwhSink.Id, "d3"),
            MakeRel(RelationshipTypes.Flow, s4.Id, dwhSink.Id, "d4"),

            // CRM Source: 4 outgoing (crmSource -> q1..q4), 0 incoming => HighFanOutSource (not HiddenHub)
            MakeRel(RelationshipTypes.Flow, crmSource.Id, q1.Id, "s1"),
            MakeRel(RelationshipTypes.Flow, crmSource.Id, q2.Id, "s2"),
            MakeRel(RelationshipTypes.Flow, crmSource.Id, q3.Id, "s3"),
            MakeRel(RelationshipTypes.Flow, crmSource.Id, q4.Id, "s4")
        };

        var result = InformationFlowCalculator.Analyze(BuildInput(
            [hiddenHub, declaredHub, dwhSink, crmSource, p1, p2, p3, p4, s1, s2, s3, s4, q1, q2, q3, q4, sensitiveBo],
            rels,
            meta));

        var hiddenNode = result.Nodes.Single(n => n.ElementId == hiddenHub.Id);
        Assert.Equal(InformationFlowHubClassifications.HiddenHub, hiddenNode.HubClassification);
        Assert.Equal(InformationFlowSeverities.Error, hiddenNode.HubSeverity);
        Assert.False(hiddenNode.IsDeclaredIntegrationPlatform);

        var declaredNode = result.Nodes.Single(n => n.ElementId == declaredHub.Id);
        Assert.Equal(InformationFlowHubClassifications.DeclaredHub, declaredNode.HubClassification);
        Assert.True(declaredNode.IsDeclaredIntegrationPlatform);
        Assert.Equal(InformationFlowSeverities.Info, declaredNode.HubSeverity);

        var sinkNode = result.Nodes.Single(n => n.ElementId == dwhSink.Id);
        Assert.Equal(InformationFlowHubClassifications.HighFanInSink, sinkNode.HubClassification);
        Assert.Equal(InformationFlowSeverities.Info, sinkNode.HubSeverity);

        var sourceNode = result.Nodes.Single(n => n.ElementId == crmSource.Id);
        Assert.Equal(InformationFlowHubClassifications.HighFanOutSource, sourceNode.HubClassification);
        Assert.Equal(InformationFlowSeverities.Info, sourceNode.HubSeverity);

        Assert.Equal(1, result.Summary.HiddenHubCount);
        Assert.Equal(1, result.Summary.DeclaredHubCount);
    }

    [Fact]
    public void DeclaredPlatformSignals_Match_Tag_And_Stereotype()
    {
        var byTag = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Bus",
            tags: [new ElementTag { Id = Guid.NewGuid(), Key = "integrationRole", Value = "broker" }]);
        var byStereo = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Gateway", stereotype: "API-Gateway");
        var normal = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Order App", stereotype: "monolith");

        Assert.True(InformationFlowCalculator.IsDeclaredIntegrationPlatform(byTag, null));
        Assert.True(InformationFlowCalculator.IsDeclaredIntegrationPlatform(byStereo, null));
        Assert.False(InformationFlowCalculator.IsDeclaredIntegrationPlatform(normal, new InformationFlowAppMeta(null, null, null, null, null, "Fachapplikation", null)));
    }

    [Fact]
    public void P2pFactors_F1ToF5_And_SeverityEscalation()
    {
        var retiringApp = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Legacy Core");
        var portalApp = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Kundenportal");
        var partner2 = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Shop");
        var partner3 = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Archiv");
        var cleanSrc = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Clean A");
        var cleanTgt = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Clean B");

        var sensitiveUnmanaged = MakeElement(ElementTypes.ArchiMateDataObject, "Gehaltsdaten",
            dataClassification: DataClassifications.Secret, containsPersonalData: true, systemOfRecordId: null);

        var meta = new Dictionary<Guid, InformationFlowAppMeta>
        {
            [retiringApp.Id] = new(PortfolioRecommendations.Retire, PortfolioCriticalities.High, PortfolioLifecycleStatuses.PhaseOut, new DateOnly(2027, 3, 1), "IT", "Core", null)
        };

        var rels = new List<ModelRelationship>
        {
            // Bidirectional + Retiring + Sensitive unmanaged + High P2P mesh (retiringApp has 3 P2P partners!) -> Error
            MakeRel(RelationshipTypes.Flow, retiringApp.Id, portalApp.Id, "Lohn", exchangedObjectIds: sensitiveUnmanaged.Id),
            MakeRel(RelationshipTypes.Flow, portalApp.Id, retiringApp.Id, "Rückmeldung"),
            MakeRel(RelationshipTypes.Flow, retiringApp.Id, partner2.Id, "Bestellung"),
            MakeRel(RelationshipTypes.Flow, retiringApp.Id, partner3.Id, "Beleg"),

            // Undocumented direct Flow ONLY (empty name, no exchangedObjects) => Info, NOT counted as FragileP2p!
            MakeRel(RelationshipTypes.Flow, cleanSrc.Id, cleanTgt.Id, "")
        };

        var result = InformationFlowCalculator.Analyze(BuildInput(
            [retiringApp, portalApp, partner2, partner3, cleanSrc, cleanTgt, sensitiveUnmanaged],
            rels,
            meta));

        var criticalEdge = Assert.Single(result.Edges, e => e.SourceElementId == retiringApp.Id && e.TargetElementId == portalApp.Id);
        Assert.True(criticalEdge.IsFragileP2p);
        Assert.Equal(InformationFlowSeverities.Error, criticalEdge.P2pSeverity);
        Assert.Contains(InformationFlowP2pReasonCodes.BidirectionalP2p, criticalEdge.P2pReasons);
        Assert.Contains(InformationFlowP2pReasonCodes.RetiringEndpointP2p, criticalEdge.P2pReasons);
        Assert.Contains(InformationFlowP2pReasonCodes.SensitiveUnmanagedP2p, criticalEdge.P2pReasons);
        Assert.Contains(InformationFlowP2pReasonCodes.HighP2pMesh, criticalEdge.P2pReasons);

        var undocumentedEdge = Assert.Single(result.Edges, e => e.SourceElementId == cleanSrc.Id && e.TargetElementId == cleanTgt.Id);
        Assert.False(undocumentedEdge.IsFragileP2p);
        Assert.Equal(InformationFlowSeverities.Info, undocumentedEdge.P2pSeverity);
        Assert.Equal([InformationFlowP2pReasonCodes.UndocumentedDirectFlow], undocumentedEdge.P2pReasons);

        // High mesh warning on retiringApp -> partner2 (F2 + F4 => Error) and cleanSrc -> cleanTgt is Info only
        Assert.Equal(4, result.Summary.FragileP2pCount); // retiring->portal, portal->retiring, retiring->partner2, retiring->partner3
        Assert.Equal(5, result.Summary.P2pEdgeCount);
    }

    [Fact]
    public void LifecycleFilter_Collaborations_And_EgoFocus_WorkAsSpecified()
    {
        var active1 = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Active 1");
        var active2 = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Active 2");
        var planned = MakeElement(ElementTypes.ArchiMateApplicationComponent, "Planned App");
        var collabWithFlow = MakeElement(ElementTypes.ArchiMateApplicationCollaboration, "Active Collab");
        var collabWithoutFlow = MakeElement(ElementTypes.ArchiMateApplicationCollaboration, "Unused Collab");

        var meta = new Dictionary<Guid, InformationFlowAppMeta>
        {
            [active1.Id] = new(PortfolioRecommendations.Invest, null, PortfolioLifecycleStatuses.Active, null, null, null, null),
            [active2.Id] = new(PortfolioRecommendations.Sustain, null, PortfolioLifecycleStatuses.Active, null, null, null, null),
            [planned.Id] = new(PortfolioRecommendations.Unclassified, null, PortfolioLifecycleStatuses.Planned, null, null, null, null)
        };

        var rels = new List<ModelRelationship>
        {
            MakeRel(RelationshipTypes.Flow, active1.Id, active2.Id, "f1"),
            MakeRel(RelationshipTypes.Flow, active2.Id, collabWithFlow.Id, "f2"),
            MakeRel(RelationshipTypes.Flow, active1.Id, planned.Id, "f3")
        };

        var input = BuildInput([active1, active2, planned, collabWithFlow, collabWithoutFlow], rels, meta);

        var filtered = InformationFlowCalculator.Analyze(input, new InformationFlowOptions(OnlyActiveLifecycle: true, IncludeCollaborations: true));
        Assert.DoesNotContain(filtered.Nodes, n => n.ElementId == planned.Id);
        Assert.DoesNotContain(filtered.Nodes, n => n.ElementId == collabWithoutFlow.Id);
        Assert.Contains(filtered.Nodes, n => n.ElementId == collabWithFlow.Id);

        // 1-hop ego-network around active1 (with onlyActiveLifecycle=false) excludes collabWithFlow (at hop 2)
        var ego1 = InformationFlowCalculator.Analyze(input, new InformationFlowOptions(FocusElementId: active1.Id, Hops: 1));
        Assert.Equal(3, ego1.Nodes.Count); // active1, active2, planned
        Assert.DoesNotContain(ego1.Nodes, n => n.ElementId == collabWithFlow.Id);

        // 2-hop ego-network around active1 includes collabWithFlow
        var ego2 = InformationFlowCalculator.Analyze(input, new InformationFlowOptions(FocusElementId: active1.Id, Hops: 2));
        Assert.Contains(ego2.Nodes, n => n.ElementId == collabWithFlow.Id);
    }
}
