using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class ArchiMateImportTests
{
    private const string ArchiNs = "http://www.opengroup.org/xsd/archimate/3.0/";
    private static readonly XNamespace Ns = ArchiNs;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static string FindRepoPath(params string[] relativeSegments)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(new[] { dir.FullName }.Concat(relativeSegments).ToArray());
            if (File.Exists(candidate) || Directory.Exists(candidate))
            {
                return candidate;
            }
            dir = dir.Parent;
        }
        throw new FileNotFoundException($"Could not locate {Path.Combine(relativeSegments)} from {AppContext.BaseDirectory}.");
    }

    private static async Task<(HttpClient Client, AuthResponse Auth)> LoginAsync(
        TestWebApplicationFactory factory,
        string email,
        string password)
    {
        var client = factory.CreateClient();
        var resp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));
        resp.EnsureSuccessStatusCode();
        var auth = (await resp.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions))!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return (client, auth);
    }

    private static StringContent XmlContent(string xml) =>
        new(xml, Encoding.UTF8, "application/xml");

    [Fact]
    public async Task Roundtrip_GasPortfolioAndRichProperties_PreservesSemanticsGeometryAndRemapsOnSecondImport()
    {
        using var factory = new TestWebApplicationFactory();
        var (alice, aliceAuth) = await LoginAsync(factory, "alice@example.com", "Demo1234!");

        var wsA = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Quelle Gasportfolio", "Roundtrip-Quelle")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var sampleJson = await File.ReadAllTextAsync(FindRepoPath("samples", "gasportfolio-example.v1.json"), Encoding.UTF8);
        using (var importContent = new StringContent(sampleJson, Encoding.UTF8, "application/json"))
        {
            var resp = await alice.PostAsync($"/api/projects/{wsA.Id}/import", importContent);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        // Enrich elements in Workspace A with ExternalUrl, OwnerUserId, Technology, DataGovernance, Portfolio, Capability, nested ViewNodes & Bendpoints
        Guid containerNodeId;
        Guid childNodeId;
        Guid viewId;
        Guid capElId;
        Guid appElId;
        Guid dataElId;
        Guid techElId;

        var wsAData = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{wsA.Id}/workspace", JsonOptions))!;
        var pkg = wsAData.Packages.First(p => p.ModelRootId == wsAData.ModelRoots.First(r => r.Notation == ModelNotations.ArchiMate).Id);
        appElId = wsAData.Elements.First(e => e.ElementType == ElementTypes.ArchiMateApplicationComponent).Id;
        dataElId = wsAData.Elements.First(e => e.ElementType == ElementTypes.ArchiMateDataObject).Id;
        viewId = wsAData.Views.First().Id;

        // Patch ExternalUrl and Owner on appElId
        var patchApp = await alice.PatchAsJsonAsync($"/api/projects/{wsA.Id}/elements/{appElId}",
            new { externalUrl = "https://portal.example.com/apps/gpm", ownerUserId = aliceAuth.User.Id });
        patchApp.EnsureSuccessStatusCode();

        // Patch DataGovernance on dataElId
        var patchDg = await alice.PatchAsJsonAsync($"/api/projects/{wsA.Id}/portfolio/data/{dataElId}",
            new { classification = DataClassifications.Confidential, containsPersonalData = true, retentionMonths = 36 });
        patchDg.EnsureSuccessStatusCode();

        // Add Technology and Capability elements with assessments
        var techCreated = (await (await alice.PostAsJsonAsync($"/api/projects/{wsA.Id}/elements",
            new CreateElementRequest(pkg.Id, ElementTypes.ArchiMateSystemSoftware, "PostgreSQL Cluster")))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        techElId = techCreated.Id;

        var capCreated = (await (await alice.PostAsJsonAsync($"/api/projects/{wsA.Id}/elements",
            new CreateElementRequest(pkg.Id, ElementTypes.ArchiMateCapability, "Portfolio-Bewertung")))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        capElId = capCreated.Id;

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();

            var techEntity = await db.ModelElements.SingleAsync(e => e.Id == techElId);
            techEntity.VendorSupportEndDate = new DateOnly(2028, 12, 31);
            techEntity.TechnologyAnnualCost = 14500.50m;
            techEntity.TechnologyStandardStatus = TechnologyStandardStatuses.Approved;

            db.ApplicationAssessments.Add(new ApplicationAssessment
            {
                Id = Guid.NewGuid(),
                ProjectId = wsA.Id,
                ElementId = appElId,
                ManualRecommendation = PortfolioRecommendations.Invest,
                ManualJustification = "Strategische Kernapplikation",
                AnnualOperatingCost = 120000m,
                BusinessCriticality = PortfolioCriticalities.High,
                LifecycleStatus = PortfolioLifecycleStatuses.Active,
                OrganizationalUnit = "Energiehandel"
            });

            db.CapabilityAssessments.Add(new CapabilityAssessment
            {
                Id = Guid.NewGuid(),
                ProjectId = wsA.Id,
                ElementId = capElId,
                DomainRole = CapabilityDomainRoles.Core,
                Differentiation = CapabilityDifferentiations.Differentiating,
                StrategicImportance = 5,
                ProcessMaturity = 3,
                TargetProcessMaturity = 5
            });

            // Nested ViewNode + Waypoint
            var grpEl = new ModelElement
            {
                Id = Guid.NewGuid(),
                ProjectId = wsA.Id,
                PackageId = pkg.Id,
                ElementType = ElementTypes.ArchiMateGrouping,
                Title = "Applikationsgruppe"
            };
            db.ModelElements.Add(grpEl);
            await db.SaveChangesAsync();

            var parentNode = new ViewNode
            {
                Id = Guid.NewGuid(),
                ViewId = viewId,
                ElementId = grpEl.Id,
                X = 100,
                Y = 80,
                Width = 420,
                Height = 260
            };
            var nestedChild = new ViewNode
            {
                Id = Guid.NewGuid(),
                ViewId = viewId,
                ElementId = capElId,
                ParentNodeId = parentNode.Id,
                X = 35,
                Y = 45,
                Width = 180,
                Height = 75
            };
            containerNodeId = parentNode.Id;
            childNodeId = nestedChild.Id;
            db.ViewNodes.AddRange(parentNode, nestedChild);

            var rel = new ModelRelationship
            {
                Id = Guid.NewGuid(),
                ProjectId = wsA.Id,
                SourceElementId = appElId,
                TargetElementId = capElId,
                RelationshipType = RelationshipTypes.Realization,
                Name = "realisiert"
            };
            db.ModelRelationships.Add(rel);
            await db.SaveChangesAsync();

            var appNode = await db.ViewNodes.FirstAsync(n => n.ViewId == viewId && n.ElementId == appElId);
            db.ViewEdges.Add(new ViewEdge
            {
                Id = Guid.NewGuid(),
                ViewId = viewId,
                RelationshipId = rel.Id,
                SourceNodeId = appNode.Id,
                TargetNodeId = nestedChild.Id,
                WaypointsJson = DtoMapper.SerializeWaypoints([new EdgeWaypointDto(250, 140), new EdgeWaypointDto(300, 180)])
            });

            await db.SaveChangesAsync();
        }

        // Export Workspace A as AMEFF XML
        var exportResp = await alice.GetAsync($"/api/projects/{wsA.Id}/export/archimate");
        Assert.Equal(HttpStatusCode.OK, exportResp.StatusCode);
        var xml = await exportResp.Content.ReadAsStringAsync();

        // Import into empty Workspace B (mode=empty)
        var wsB = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Ziel Workspace B")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var importBResp = await alice.PostAsync($"/api/projects/{wsB.Id}/import/archimate?mode=empty", XmlContent(xml));
        Assert.Equal(HttpStatusCode.OK, importBResp.StatusCode);
        var importBResult = (await importBResp.Content.ReadFromJsonAsync<ArchiMateImportResultDto>(JsonOptions))!;
        Assert.False(importBResult.DryRun);
        Assert.True(importBResult.ElementsImported >= 7);
        Assert.True(importBResult.ViewsImported >= 1);

        var wsBData = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{wsB.Id}/workspace", JsonOptions))!;

        // Check ExternalUrl, OwnerUserId, regular tags, and NO technical urbanist:* tags
        var importedApp = wsBData.Elements.Single(e => e.Title == "Gasportfoliomanagement");
        Assert.Equal("https://portal.example.com/apps/gpm", importedApp.ExternalUrl);
        Assert.Equal(aliceAuth.User.Id, importedApp.OwnerUserId);
        Assert.Contains(importedApp.Tags, t => t.Key == "domain" && t.Value == "Gas");
        Assert.DoesNotContain(importedApp.Tags, t => t.Key.StartsWith("urbanist:", StringComparison.OrdinalIgnoreCase));

        // Check DataGovernance
        var importedData = wsBData.Elements.Single(e => e.Title == "Gasportfolio Datenobjekt");
        Assert.NotNull(importedData.DataGovernance);
        Assert.Equal(DataClassifications.Confidential, importedData.DataGovernance!.Classification);
        Assert.True(importedData.DataGovernance.ContainsPersonalData);
        Assert.Equal(36, importedData.DataGovernance.RetentionMonths);

        // Check Technology fields
        var importedTech = wsBData.Elements.Single(e => e.Title == "PostgreSQL Cluster");
        Assert.Equal(new DateOnly(2028, 12, 31), importedTech.VendorSupportEndDate);
        Assert.Equal(14500.50m, importedTech.TechnologyAnnualCost);
        Assert.Equal(TechnologyStandardStatuses.Approved, importedTech.TechnologyStandardStatus);

        // Check relative coordinates & bendpoints in imported View
        var importedView = wsBData.Views.Single(v => v.Name == "Nach Medium");
        var importedParentNode = importedView.Nodes.Single(n => n.ElementId == wsBData.Elements.Single(e => e.Title == "Applikationsgruppe").Id);
        var importedChildNode = importedView.Nodes.Single(n => n.ElementId == wsBData.Elements.Single(e => e.Title == "Portfolio-Bewertung").Id);
        Assert.Equal(importedParentNode.Id, importedChildNode.ParentNodeId);
        Assert.Equal(35d, importedChildNode.X, 1);
        Assert.Equal(45d, importedChildNode.Y, 1);

        var importedWpEdge = importedView.Edges.Single(e => e.TargetNodeId == importedChildNode.Id);
        Assert.NotNull(importedWpEdge.Waypoints);
        Assert.Equal(2, importedWpEdge.Waypoints!.Count);

        // Check Portfolio & Capability assessments persisted
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();
            var bAppAssessment = await db.ApplicationAssessments.SingleOrDefaultAsync(a => a.ProjectId == wsB.Id && a.ElementId == importedApp.Id);
            Assert.NotNull(bAppAssessment);
            Assert.Equal(PortfolioRecommendations.Invest, bAppAssessment!.ManualRecommendation);
            Assert.Equal(120000m, bAppAssessment.AnnualOperatingCost);

            var importedCap = wsBData.Elements.Single(e => e.Title == "Portfolio-Bewertung");
            var bCapAssessment = await db.CapabilityAssessments.SingleOrDefaultAsync(a => a.ProjectId == wsB.Id && a.ElementId == importedCap.Id);
            Assert.NotNull(bCapAssessment);
            Assert.Equal(CapabilityDomainRoles.Core, bCapAssessment!.DomainRole);
            Assert.Equal(5, bCapAssessment.StrategicImportance);
            Assert.Equal(5, bCapAssessment.TargetProcessMaturity);
        }

        // Second import into Workspace C -> collision-free ID remapping
        var wsC = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Ziel Workspace C")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var importCResp = await alice.PostAsync($"/api/projects/{wsC.Id}/import/archimate?mode=empty", XmlContent(xml));
        Assert.Equal(HttpStatusCode.OK, importCResp.StatusCode);
        var wsCData = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{wsC.Id}/workspace", JsonOptions))!;
        var wsBElIds = wsBData.Elements.Select(e => e.Id).ToHashSet();
        Assert.All(wsCData.Elements, e => Assert.DoesNotContain(e.Id, wsBElIds));
        Assert.Contains(wsCData.Elements, e => e.Title == "Gasportfoliomanagement");
        _ = containerNodeId;
        _ = childNodeId;
    }

    [Fact]
    public async Task MergeImport_HandlesKeepVsUpdate_Deduplication_NotesProtection_CatalogAndLocks()
    {
        using var factory = new TestWebApplicationFactory();
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");

        var ws = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Merge Ziel-Workspace")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await alice.PostAsJsonAsync($"/api/projects/{ws.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate", ModelNotations.ArchiMate)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await alice.PostAsJsonAsync($"/api/projects/{ws.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Core")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        // 1. Existing element with Description & Notes & Tag & CriterionScore
        var appA = (await (await alice.PostAsJsonAsync($"/api/projects/{ws.Id}/elements",
            new CreateElementRequest(pkg.Id, ElementTypes.ArchiMateApplicationComponent, "Core ERP",
                Description: "Bestehende Beschreibung", Notes: "Interne Notiz")))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        var svcB = (await (await alice.PostAsJsonAsync($"/api/projects/{ws.Id}/elements",
            new CreateElementRequest(pkg.Id, ElementTypes.ArchiMateApplicationService, "ERP Service")))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        // Ambiguous duplicate elements
        (await alice.PostAsJsonAsync($"/api/projects/{ws.Id}/elements",
            new CreateElementRequest(pkg.Id, ElementTypes.ArchiMateBusinessProcess, "Doppelter Prozess"))).EnsureSuccessStatusCode();
        (await alice.PostAsJsonAsync($"/api/projects/{ws.Id}/elements",
            new CreateElementRequest(pkg.Id, ElementTypes.ArchiMateBusinessProcess, "Doppelter Prozess"))).EnsureSuccessStatusCode();

        // Catalog reference in ws (published from source ws)
        var catalogSrcWs = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Katalog Herausgeber")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var catRoot = (await (await alice.PostAsJsonAsync($"/api/projects/{catalogSrcWs.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate", ModelNotations.ArchiMate)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var catPkg = (await (await alice.PostAsJsonAsync($"/api/projects/{catalogSrcWs.Id}/packages",
            new CreatePackageRequest(catRoot.Id, null, "Cat")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var catSrcEl = (await (await alice.PostAsJsonAsync($"/api/projects/{catalogSrcWs.Id}/elements",
            new CreateElementRequest(catPkg.Id, ElementTypes.ArchiMateApplicationComponent, "Standard IdP", Description: "Katalog-Text")))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        var pubResp = await alice.PostAsJsonAsync($"/api/projects/{catalogSrcWs.Id}/elements/{catSrcEl.Id}/publications",
            new { title = "Standard IdP", alias = "IDP", description = "Katalog-Text", category = "CoreSystem", expectedVersion = 0 });
        pubResp.EnsureSuccessStatusCode();
        var catEntryId = (await pubResp.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("id").GetGuid();

        var adoptResp = await alice.PostAsJsonAsync($"/api/projects/{ws.Id}/catalog-references",
            new { entryId = catEntryId, packageId = pkg.Id });
        adoptResp.EnsureSuccessStatusCode();
        var adoptedId = (await adoptResp.Content.ReadFromJsonAsync<JsonElement>(JsonOptions))
            .GetProperty("id").GetGuid();

        // Existing relationship + View (with handles) + Locked View
        var view = (await (await alice.PostAsJsonAsync($"/api/projects/{ws.Id}/views",
            new CreateViewRequest(pkg.Id, "Landschaft", ViewTypes.ArchiMateLayered)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        var lockedView = (await (await alice.PostAsJsonAsync($"/api/projects/{ws.Id}/views",
            new CreateViewRequest(pkg.Id, "Gesperrte View", ViewTypes.ArchiMateLayered)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        Guid existingRelId;
        Guid nodeAId;
        Guid nodeBId;
        Guid existingEdgeId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();
            var rel = new ModelRelationship
            {
                Id = Guid.NewGuid(),
                ProjectId = ws.Id,
                SourceElementId = appA.Id,
                TargetElementId = svcB.Id,
                RelationshipType = RelationshipTypes.Realization,
                Name = "bietet"
            };
            db.ModelRelationships.Add(rel);
            existingRelId = rel.Id;

            var nA = new ViewNode { Id = Guid.NewGuid(), ViewId = view.Id, ElementId = appA.Id, X = 40, Y = 40, Width = 220, Height = 100 };
            var nB = new ViewNode { Id = Guid.NewGuid(), ViewId = view.Id, ElementId = svcB.Id, X = 320, Y = 40, Width = 220, Height = 100 };
            nodeAId = nA.Id;
            nodeBId = nB.Id;
            db.ViewNodes.AddRange(nA, nB);

            var edge = new ViewEdge
            {
                Id = Guid.NewGuid(),
                ViewId = view.Id,
                RelationshipId = rel.Id,
                SourceNodeId = nA.Id,
                TargetNodeId = nB.Id,
                SourceHandle = EdgeHandles.Right,
                TargetHandle = EdgeHandles.Left
            };
            existingEdgeId = edge.Id;
            db.ViewEdges.Add(edge);

            var lv = await db.DiagramViews.SingleAsync(v => v.Id == lockedView.Id);
            lv.IsLocked = true;

            // Give appA criterion score so timeRecommendation won't overwrite
            var crit = new PortfolioCriterion
            {
                Id = Guid.NewGuid(),
                ProjectId = ws.Id,
                Dimension = PortfolioDimensions.Business,
                Name = "Nutzen",
                Weight = 1m,
                SortOrder = 0
            };
            db.PortfolioCriteria.Add(crit);
            var assess = new ApplicationAssessment
            {
                Id = Guid.NewGuid(),
                ProjectId = ws.Id,
                ElementId = appA.Id
            };
            db.ApplicationAssessments.Add(assess);
            db.ApplicationCriterionScores.Add(new ApplicationCriterionScore
            {
                Id = Guid.NewGuid(),
                AssessmentId = assess.Id,
                CriterionId = crit.Id,
                Score = 4
            });

            await db.SaveChangesAsync();
        }

        // Build XML to merge: matches appA (by el-{guid}), svcB (by type+title), ambiguous process, catalog ref, new element, relationship, unlocked view & locked view
        var mergeXml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <model xmlns="http://www.opengroup.org/xsd/archimate/3.0/"
                   xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
                   identifier="model-merge">
              <name xml:lang="de">Merge Test</name>
              <elements>
                <element identifier="el-{appA.Id:N}" xsi:type="ApplicationComponent">
                  <name xml:lang="de">Core ERP</name>
                  <documentation xml:lang="de">{"Aktualisierte Beschreibung\n\nInterne Notiz"}</documentation>
                  <properties>
                    <property propertyDefinitionRef="pd-alias"><value>ERP-NEW</value></property>
                    <property propertyDefinitionRef="pd-time"><value>Migrate</value></property>
                    <property propertyDefinitionRef="pd-tag"><value>Finance</value></property>
                  </properties>
                </element>
                <element identifier="ext-svc-1" xsi:type="ApplicationService">
                  <name xml:lang="de">ERP Service</name>
                  <documentation xml:lang="de">Service Doku</documentation>
                </element>
                <element identifier="ext-ambig-1" xsi:type="BusinessProcess">
                  <name xml:lang="de">Doppelter Prozess</name>
                </element>
                <element identifier="el-{adoptedId:N}" xsi:type="ApplicationComponent">
                  <name xml:lang="de">Manipulierter Katalogname</name>
                  <documentation xml:lang="de">Soll ignoriert werden</documentation>
                </element>
                <element identifier="ext-new-1" xsi:type="BusinessActor">
                  <name xml:lang="de">Sachbearbeitung</name>
                </element>
              </elements>
              <relationships>
                <relationship identifier="ext-rel-dup" source="el-{appA.Id:N}" target="ext-svc-1" xsi:type="Realization">
                  <name xml:lang="de">bietet</name>
                </relationship>
              </relationships>
              <propertyDefinitions>
                <propertyDefinition identifier="pd-alias" type="string"><name>urbanist:alias</name></propertyDefinition>
                <propertyDefinition identifier="pd-time" type="string"><name>urbanist:timeRecommendation</name></propertyDefinition>
                <propertyDefinition identifier="pd-tag" type="string"><name>domain</name></propertyDefinition>
              </propertyDefinitions>
              <views>
                <diagrams>
                  <view identifier="view-{view.Id:N}" xsi:type="Diagram" viewpoint="Layered">
                    <name xml:lang="de">Landschaft</name>
                    <node identifier="node-{nodeAId:N}" elementRef="el-{appA.Id:N}" xsi:type="Element" x="40" y="40" w="220" h="100"/>
                    <node identifier="node-{nodeBId:N}" elementRef="ext-svc-1" xsi:type="Element" x="320" y="40" w="220" h="100"/>
                    <connection identifier="conn-{existingEdgeId:N}" source="node-{nodeAId:N}" target="node-{nodeBId:N}" relationshipRef="ext-rel-dup" xsi:type="Relationship"/>
                  </view>
                  <view identifier="view-{lockedView.Id:N}" xsi:type="Diagram" viewpoint="Layered">
                    <name xml:lang="de">Gesperrte View</name>
                    <node identifier="ext-ln-1" elementRef="ext-new-1" xsi:type="Element" x="10" y="10" w="200" h="80"/>
                  </view>
                </diagrams>
              </views>
            </model>
            """;

        // 1) conflictPolicy=keep: preserves existing Description, fills empty Alias, adds tag, creates copy views
        var keepResp = await alice.PostAsync($"/api/projects/{ws.Id}/import/archimate?mode=merge&conflictPolicy=keep", XmlContent(mergeXml));
        Assert.True(keepResp.StatusCode == HttpStatusCode.OK, await keepResp.Content.ReadAsStringAsync());
        var keepRes = (await keepResp.Content.ReadFromJsonAsync<ArchiMateImportResultDto>(JsonOptions))!;
        Assert.Equal(3, keepRes.ElementsMatched);
        Assert.Equal(2, keepRes.ElementsImported); // ambiguous + new
        Assert.Equal(1, keepRes.RelationshipsMatched);
        Assert.Equal(0, keepRes.RelationshipsImported);
        Assert.Equal(2, keepRes.ViewsImported);
        Assert.Contains(keepRes.Warnings, w => w.Code == "AMBIGUOUS_ELEMENT_MATCH");
        Assert.Contains(keepRes.Warnings, w => w.Code == "CATALOG_REFERENCE_READONLY");

        var wsAfterKeep = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{ws.Id}/workspace", JsonOptions))!;
        var appAfterKeep = wsAfterKeep.Elements.Single(e => e.Id == appA.Id);
        Assert.Equal("Bestehende Beschreibung", appAfterKeep.Description);
        Assert.Equal("ERP-NEW", appAfterKeep.Alias);
        Assert.Contains(appAfterKeep.Tags, t => t.Key == "domain" && t.Value == "Finance");

        // Catalog element untouched
        var catAfterKeep = wsAfterKeep.Elements.Single(e => e.Id == adoptedId);
        Assert.Equal("Standard IdP", catAfterKeep.Title);

        // 2) conflictPolicy=update: updates Description WITHOUT duplicating Notes, preserves handles, copies locked view
        var updateResp = await alice.PostAsync($"/api/projects/{ws.Id}/import/archimate?mode=merge&conflictPolicy=update", XmlContent(mergeXml));
        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);
        var updateRes = (await updateResp.Content.ReadFromJsonAsync<ArchiMateImportResultDto>(JsonOptions))!;
        Assert.Equal(1, updateRes.ViewsUpdated);
        Assert.Contains(updateRes.Warnings, w => w.Code == "VIEW_LOCKED_COPIED");
        Assert.Contains(updateRes.Warnings, w => w.Code == "CATALOG_REFERENCE_READONLY");

        var wsAfterUpdate = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{ws.Id}/workspace", JsonOptions))!;
        var appAfterUpdate = wsAfterUpdate.Elements.Single(e => e.Id == appA.Id);
        Assert.Equal("Aktualisierte Beschreibung", appAfterUpdate.Description);
        Assert.Equal("Interne Notiz", appAfterUpdate.Notes);

        // Catalog reference still untouched
        Assert.Equal("Standard IdP", wsAfterUpdate.Elements.Single(e => e.Id == adoptedId).Title);

        // Handles preserved on updated view edge
        var updatedView = wsAfterUpdate.Views.Single(v => v.Id == view.Id);
        var updatedEdge = Assert.Single(updatedView.Edges);
        Assert.Equal(EdgeHandles.Right, updatedEdge.SourceHandle);
        Assert.Equal(EdgeHandles.Left, updatedEdge.TargetHandle);

        // Locked view untouched & copied
        var lockedOrig = wsAfterUpdate.Views.Single(v => v.Id == lockedView.Id);
        Assert.Empty(lockedOrig.Nodes);
        Assert.True(wsAfterUpdate.Views.Count(v => v.Name.StartsWith("Gesperrte View", StringComparison.Ordinal)) >= 2);

        // ManualRecommendation not set because CriterionScore existed
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();
            var assess = await db.ApplicationAssessments.SingleAsync(a => a.ProjectId == ws.Id && a.ElementId == appA.Id);
            Assert.Null(assess.ManualRecommendation);
        }

        // Two distinct new elements with the same (ElementType, Title) in one merge XML must not collapse into each other
        const string sameNamePairXml = """
            <?xml version="1.0" encoding="utf-8"?>
            <model xmlns="http://www.opengroup.org/xsd/archimate/3.0/"
                   xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
                   identifier="model-pair">
              <elements>
                <element identifier="pair-1" xsi:type="ApplicationService"><name>Shared API</name></element>
                <element identifier="pair-2" xsi:type="ApplicationService"><name>Shared API</name></element>
              </elements>
              <relationships>
                <relationship identifier="pair-rel" source="pair-1" target="pair-2" xsi:type="Triggering"/>
              </relationships>
            </model>
            """;
        var pairResp = await alice.PostAsync($"/api/projects/{ws.Id}/import/archimate?mode=merge", XmlContent(sameNamePairXml));
        Assert.Equal(HttpStatusCode.OK, pairResp.StatusCode);
        var pairRes = (await pairResp.Content.ReadFromJsonAsync<ArchiMateImportResultDto>(JsonOptions))!;
        Assert.Equal(2, pairRes.ElementsImported);
        Assert.Equal(1, pairRes.RelationshipsImported);
        Assert.Equal(0, pairRes.SkippedRelationships);

        _ = existingRelId;
    }

    [Fact]
    public async Task MergeImport_EnforcesPackageOwnershipReadonly_WhenSharedEditorLacksAuthority()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var ownerTeam = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Owner Team"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var foreignTeam = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Fremde Abteilung"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var sharedTeam = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Geteiltes Team"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        var ownerUser = (await (await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("owner.pkg@example.com", "Owner Pkg", "Password123!", false, ownerTeam.Id, TeamRoles.Editor)))
            .Content.ReadFromJsonAsync<AdminUserDto>(JsonOptions))!;
        var sharedUser = (await (await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("shared.pkg@example.com", "Shared Pkg", "Password123!", false, sharedTeam.Id, TeamRoles.Editor)))
            .Content.ReadFromJsonAsync<AdminUserDto>(JsonOptions))!;

        var (ownerClient, _) = await LoginAsync(factory, ownerUser.Email, "Password123!");
        var ws = (await (await ownerClient.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Ownership Merge Test", null, ownerTeam.Id)))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        (await ownerClient.PutAsJsonAsync($"/api/projects/{ws.Id}/shares/{sharedTeam.Id}",
            new UpsertProjectTeamShareRequest(TeamRoles.Editor))).EnsureSuccessStatusCode();
        (await ownerClient.PutAsJsonAsync($"/api/projects/{ws.Id}/shares/{foreignTeam.Id}",
            new UpsertProjectTeamShareRequest(TeamRoles.Editor))).EnsureSuccessStatusCode();

        var root = (await (await ownerClient.PostAsJsonAsync($"/api/projects/{ws.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate", ModelNotations.ArchiMate)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var foreignPkgResp = await ownerClient.PostAsJsonAsync($"/api/projects/{ws.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Fremd-Package", OwnerTeamId: foreignTeam.Id));
        foreignPkgResp.EnsureSuccessStatusCode();
        var foreignPkg = (await foreignPkgResp.Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var protectedElResp = await ownerClient.PostAsJsonAsync($"/api/projects/{ws.Id}/elements",
            new CreateElementRequest(foreignPkg.Id, ElementTypes.ArchiMateCapability, "Geschützte Capability", Description: "Original"));
        protectedElResp.EnsureSuccessStatusCode();
        var protectedEl = (await protectedElResp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        var xml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <model xmlns="http://www.opengroup.org/xsd/archimate/3.0/"
                   xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
                   identifier="model-own">
              <elements>
                <element identifier="el-{protectedEl.Id:N}" xsi:type="Capability">
                  <name xml:lang="de">Überschriebener Name</name>
                  <documentation xml:lang="de">Darf nicht greifen</documentation>
                </element>
              </elements>
            </model>
            """;

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();
        db.ActiveTenantId = Tenant.InitialTenantId;
        var accessSvc = scope.ServiceProvider.GetRequiredService<ProjectAccessService>();
        var importSvc = scope.ServiceProvider.GetRequiredService<ArchiMateExchangeImportService>();
        var sharedAccess = await accessSvc.GetProjectAccessAsync(sharedUser.Id, ws.Id);
        Assert.False(sharedAccess.IsProjectOwnerEditor);

        var outcome = await importSvc.ImportToWorkspaceAsync(
            ws.Id, xml, "merge", "update", strict: false, dryRun: false, sharedAccess, sharedUser.Id);
        Assert.Equal(200, outcome.StatusCode);
        Assert.NotNull(outcome.Result);
        Assert.Contains(outcome.Result!.Warnings, w => w.Code == "PACKAGE_OWNERSHIP_READONLY");

        var elAfter = await db.ModelElements.AsNoTracking().SingleAsync(e => e.Id == protectedEl.Id);
        Assert.Equal("Geschützte Capability", elAfter.Title);
        Assert.Equal("Original", elAfter.Description);
        _ = ownerUser;
    }

    [Fact]
    public async Task TenantImport_SupportsSplitSingleFallbackAndValidatesTeam()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var taUser = (await (await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("ta.imp@example.com", "TA Import", "Password123!")))
            .Content.ReadFromJsonAsync<AdminUserDto>(JsonOptions))!;
        var tenantA = (await (await admin.PostAsJsonAsync("/api/tenants", new { name = "Mandant Import A", administratorUserId = taUser.Id }))
            .Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("id").GetGuid();
        var tenantB = (await (await admin.PostAsJsonAsync("/api/tenants", new { name = "Mandant Import B", administratorUserId = taUser.Id }))
            .Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("id").GetGuid();

        var teamA = (await (await admin.PostAsJsonAsync($"/api/tenants/{tenantA}/teams", new CreateTeamRequest("Zielteam A")))
            .Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var teamB = (await (await admin.PostAsJsonAsync($"/api/tenants/{tenantB}/teams", new CreateTeamRequest("Fremdteam B")))
            .Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        (await admin.PutAsJsonAsync($"/api/tenants/{tenantA}/teams/{teamA.Id}/members/{taUser.Id}",
            new UpsertTeamMemberRequest(TeamRoles.Editor))).EnsureSuccessStatusCode();

        var (taClient, _) = await LoginAsync(factory, taUser.Email, "Password123!");
        taClient.DefaultRequestHeaders.Add("X-Tenant-Id", tenantA.ToString());

        // Pre-create workspace named "Alpha" in Tenant A to verify collision suffix & non-overwrite
        var existingAlpha = (await (await taClient.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Alpha", "Bestehend", teamA.Id)))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var wsId1 = Guid.NewGuid();
        var wsId2 = Guid.NewGuid();
        var rootId1 = Guid.NewGuid();
        var rootId2 = Guid.NewGuid();
        var pkgId1 = Guid.NewGuid();
        var pkgId2 = Guid.NewGuid();
        var elId1 = Guid.NewGuid();
        var elId2 = Guid.NewGuid();
        var viewId1 = Guid.NewGuid();

        var splitXml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <model xmlns="http://www.opengroup.org/xsd/archimate/3.0/"
                   xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
                   identifier="model-tenant">
              <name xml:lang="de">Mandantenmodell</name>
              <elements>
                <element identifier="el-{elId1:N}" xsi:type="ApplicationComponent">
                  <name xml:lang="de">App Alpha</name>
                </element>
                <element identifier="el-{elId2:N}" xsi:type="BusinessProcess">
                  <name xml:lang="de">Prozess Beta</name>
                </element>
              </elements>
              <relationships>
                <relationship identifier="rel-cross" source="el-{elId1:N}" target="el-{elId2:N}" xsi:type="Serving">
                  <name xml:lang="de">bedient</name>
                </relationship>
              </relationships>
              <organizations>
                <item identifier="org-ws-{wsId1:N}">
                  <label xml:lang="de">Alpha</label>
                  <item identifier="org-root-{rootId1:N}">
                    <label xml:lang="de">ArchiMate</label>
                    <item identifier="org-pkg-{pkgId1:N}">
                      <label xml:lang="de">Core</label>
                      <item identifierRef="el-{elId1:N}"/>
                    </item>
                  </item>
                </item>
                <item identifier="org-ws-{wsId2:N}">
                  <label xml:lang="de">Beta</label>
                  <item identifier="org-root-{rootId2:N}">
                    <label xml:lang="de">ArchiMate</label>
                    <item identifier="org-pkg-{pkgId2:N}">
                      <label xml:lang="de">Business</label>
                      <item identifierRef="el-{elId2:N}"/>
                    </item>
                  </item>
                </item>
                <item identifier="org-views-root">
                  <label xml:lang="de">Views</label>
                  <item identifier="org-views-ws-{wsId1:N}">
                    <label xml:lang="de">Alpha</label>
                    <item identifier="org-views-pkg-{pkgId1:N}">
                      <label xml:lang="de">Core</label>
                      <item identifierRef="view-{viewId1:N}"/>
                    </item>
                  </item>
                </item>
              </organizations>
              <views>
                <diagrams>
                  <view identifier="view-{viewId1:N}" xsi:type="Diagram" viewpoint="Application Cooperation">
                    <name xml:lang="de">Alpha View</name>
                    <node identifier="node-1" elementRef="el-{elId1:N}" xsi:type="Element" x="20" y="20" w="200" h="80"/>
                  </view>
                </diagrams>
              </views>
            </model>
            """;

        // Invalid teamId from foreign tenant -> 400 Bad Request
        var badTeamResp = await taClient.PostAsync(
            $"/api/tenants/{tenantA}/import/archimate?teamId={teamB.Id}&workspaceMode=split",
            XmlContent(splitXml));
        Assert.Equal(HttpStatusCode.BadRequest, badTeamResp.StatusCode);

        // Split import via primary route
        var splitResp = await taClient.PostAsync(
            $"/api/tenants/{tenantA}/import/archimate?teamId={teamA.Id}&workspaceMode=split",
            XmlContent(splitXml));
        Assert.Equal(HttpStatusCode.OK, splitResp.StatusCode);
        var splitRes = (await splitResp.Content.ReadFromJsonAsync<TenantArchiMateImportResultDto>(JsonOptions))!;
        Assert.False(splitRes.DryRun);
        Assert.Equal("split", splitRes.WorkspaceMode);
        Assert.Equal(2, splitRes.WorkspacesCreated.Count);
        Assert.Contains(splitRes.WorkspacesCreated, w => w.Name == "Alpha (Import)");
        Assert.Contains(splitRes.WorkspacesCreated, w => w.Name == "Beta");
        Assert.Contains(splitRes.Warnings, w => w.Code == "CROSS_WORKSPACE_RELATIONSHIP_SKIPPED");

        // Original "Alpha" workspace remains empty & untouched
        var existingAlphaWs = (await taClient.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{existingAlpha.Id}/workspace", JsonOptions))!;
        Assert.Empty(existingAlphaWs.Elements);

        // Single mode via admin alias route
        var singleResp = await taClient.PostAsync(
            $"/api/admin/tenants/{tenantA}/import/archimate?teamId={teamA.Id}&workspaceMode=single",
            XmlContent(splitXml));
        Assert.Equal(HttpStatusCode.OK, singleResp.StatusCode);
        var singleRes = (await singleResp.Content.ReadFromJsonAsync<TenantArchiMateImportResultDto>(JsonOptions))!;
        var singleWs = Assert.Single(singleRes.WorkspacesCreated);
        Assert.Equal(2, singleWs.Result.ElementsImported);
        Assert.Equal(1, singleWs.Result.RelationshipsImported);

        // Split fallback without org-ws-* (Archi-style XML) -> SINGLE_WORKSPACE_FALLBACK
        var plainArchiXml = """
            <?xml version="1.0" encoding="utf-8"?>
            <model xmlns="http://www.opengroup.org/xsd/archimate/3.0/"
                   xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
                   identifier="m-plain">
              <name>Archi Plain</name>
              <elements>
                <element identifier="id-1" xsi:type="Capability"><name>Cap 1</name></element>
              </elements>
            </model>
            """;
        var fallbackResp = await taClient.PostAsync(
            $"/api/tenants/{tenantA}/import/archimate?teamId={teamA.Id}&workspaceMode=split",
            XmlContent(plainArchiXml));
        Assert.Equal(HttpStatusCode.OK, fallbackResp.StatusCode);
        var fallbackRes = (await fallbackResp.Content.ReadFromJsonAsync<TenantArchiMateImportResultDto>(JsonOptions))!;
        Assert.Single(fallbackRes.WorkspacesCreated);
        Assert.Contains(fallbackRes.Warnings, w => w.Code == "SINGLE_WORKSPACE_FALLBACK");
    }

    [Fact]
    public async Task ExternalToolCompatibility_HandlesPrefixesSuffixesSlugsJunctionsVisualsAndStrictness()
    {
        using var factory = new TestWebApplicationFactory();
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");

        var ws = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Fremdtools Compat")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var externalXml = """
            <?xml version="1.0" encoding="utf-8"?>
            <archimate:model xmlns:archimate="http://www.opengroup.org/xsd/archimate/3.0/"
                             xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
                             identifier="id-model-archi">
              <archimate:name xml:lang="en">Foreign Model EN</archimate:name>
              <archimate:name xml:lang="de">Fremdmodell DE</archimate:name>
              <archimate:elements>
                <archimate:element identifier="id-app-1" xsi:type="archimate:ApplicationComponent">
                  <archimate:name xml:lang="en">Billing EN</archimate:name>
                  <archimate:name xml:lang="de-CH">Abrechnung</archimate:name>
                  <archimate:documentation>Neutral Doc</archimate:documentation>
                </archimate:element>
                <archimate:element identifier="id-data-1" xsi:type="archimate:DataObject">
                  <archimate:name>Rechnung</archimate:name>
                </archimate:element>
                <archimate:element identifier="id-junc-1" xsi:type="archimate:AndJunction">
                  <archimate:name>AND</archimate:name>
                </archimate:element>
                <archimate:element identifier="id-goal-1" xsi:type="archimate:Goal">
                  <archimate:name xml:lang="fr">Objectif FR</archimate:name>
                </archimate:element>
              </archimate:elements>
              <archimate:relationships>
                <archimate:relationship identifier="id-rel-to-rel" source="id-rel-access" target="id-data-1" xsi:type="archimate:AssociationRelationship"/>
                <archimate:relationship identifier="id-rel-access" source="id-app-1" target="id-data-1" xsi:type="archimate:AccessRelationship" accessType="ReadWrite">
                  <archimate:name>liest/schreibt</archimate:name>
                </archimate:relationship>
                <archimate:relationship identifier="id-rel-junc" source="id-app-1" target="id-junc-1" xsi:type="archimate:TriggeringRelationship"/>
                <archimate:relationship identifier="id-rel-invalid-matrix" source="id-data-1" target="id-app-1" xsi:type="archimate:AssignmentRelationship"/>
              </archimate:relationships>
              <archimate:views>
                <archimate:diagrams>
                  <archimate:view identifier="id-v-app" xsi:type="archimate:Diagram" viewpoint="application_cooperation">
                    <archimate:name xml:lang="de">App Coop</archimate:name>
                    <archimate:node identifier="id-cont" xsi:type="archimate:Container" x="50" y="50" w="600" h="400">
                      <archimate:node identifier="id-n-app" elementRef="id-app-1" xsi:type="archimate:Element" x="120" y="90" w="200" h="80">
                        <archimate:node identifier="id-n-data" elementRef="id-data-1" xsi:type="archimate:Element" x="150" y="120" w="0" h="-5"/>
                      </archimate:node>
                      <archimate:node identifier="id-n-junc" elementRef="id-junc-1" xsi:type="archimate:Element" x="400" y="100" w="20" h="20"/>
                    </archimate:node>
                    <archimate:node identifier="id-n-label" xsi:type="archimate:Label" x="10" y="10" w="100" h="40"/>
                    <archimate:connection identifier="id-c-link" source="id-c-nest" target="id-n-data" relationshipRef="id-rel-to-rel" xsi:type="archimate:Relationship"/>
                    <archimate:connection identifier="id-c-nest" source="id-n-app" target="id-n-data" relationshipRef="id-rel-access" xsi:type="archimate:NestingRelationship">
                      <archimate:bendpoint x="220" y="150"/>
                    </archimate:connection>
                    <archimate:connection identifier="id-c-line" source="id-n-app" target="id-n-label" xsi:type="archimate:Line"/>
                  </archimate:view>
                  <archimate:view identifier="id-v-mig" xsi:type="archimate:Diagram" viewpoint="implementation_migration">
                    <archimate:name>Migration</archimate:name>
                  </archimate:view>
                </archimate:diagrams>
              </archimate:views>
            </archimate:model>
            """;

        // strict=true -> 400 Bad Request because of matrix violation
        var strictResp = await alice.PostAsync($"/api/projects/{ws.Id}/import/archimate?mode=empty&strict=true", XmlContent(externalXml));
        Assert.Equal(HttpStatusCode.BadRequest, strictResp.StatusCode);

        // Tolerant import retains the incomplete connector and skips invalid constructs.
        var tolerantResp = await alice.PostAsync($"/api/projects/{ws.Id}/import/archimate?mode=empty&strict=false", XmlContent(externalXml));
        Assert.Equal(HttpStatusCode.OK, tolerantResp.StatusCode);
        var res = (await tolerantResp.Content.ReadFromJsonAsync<ArchiMateImportResultDto>(JsonOptions))!;

        Assert.Equal(4, res.ElementsImported);
        Assert.Equal(0, res.SkippedElements);
        Assert.Equal(3, res.RelationshipsImported);
        Assert.Equal(1, res.SkippedRelationships);
        Assert.Equal(2, res.ViewsImported);
        Assert.Equal(3, res.NodesImported);
        Assert.Equal(2, res.SkippedNodes);
        Assert.Equal(2, res.EdgesImported);
        Assert.Equal(1, res.SkippedEdges);

        Assert.Contains(res.Warnings, w => w.Code == "JUNCTION_INCOMPLETE");
        Assert.DoesNotContain(res.Warnings, w => w.Code == "RELATIONSHIP_TO_RELATIONSHIP_SKIPPED");
        Assert.Contains(res.Warnings, w => w.Code == "MATRIX_VIOLATION_SKIPPED");
        Assert.Contains(res.Warnings, w => w.Code == "VISUAL_NODE_SKIPPED");
        Assert.Contains(res.Warnings, w => w.Code == "VISUAL_LINE_SKIPPED");

        var wsData = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{ws.Id}/workspace", JsonOptions))!;
        Assert.Contains(wsData.Packages, p => p.Name == "Importierte Elemente");
        Assert.Contains(wsData.Packages, p => p.Name == "Importierte Views");

        var appEl = wsData.Elements.Single(e => e.Title == "Abrechnung");
        Assert.Equal("Neutral Doc", appEl.Description);
        Assert.Contains(wsData.Elements, e => e.Title == "Objectif FR");

        var appView = wsData.Views.Single(v => v.Name == "App Coop");
        Assert.Equal(ViewTypes.ArchiMateApplication, appView.ViewType);
        Assert.Equal(ViewTypes.ArchiMateImplementationMigration, wsData.Views.Single(v => v.Name == "Migration").ViewType);

        // Lifted from visual Container: appNode at (120, 90), child dataNode relative (150-120=30, 120-90=30) with fallback size 220x100
        var nApp = appView.Nodes.Single(n => n.ElementId == appEl.Id);
        Assert.Null(nApp.ParentNodeId);
        Assert.Equal(120d, nApp.X);
        Assert.Equal(90d, nApp.Y);

        var dataEl = wsData.Elements.Single(e => e.ElementType == ElementTypes.ArchiMateDataObject);
        var nData = appView.Nodes.Single(n => n.ElementId == dataEl.Id);
        Assert.Equal(nApp.Id, nData.ParentNodeId);
        Assert.Equal(30d, nData.X);
        Assert.Equal(30d, nData.Y);
        Assert.Equal(220d, nData.Width);
        Assert.Equal(100d, nData.Height);
    }

    [Fact]
    public async Task JunctionsRoundTripThroughArchiMateXmlAndWorkspaceJson()
    {
        using var factory = new TestWebApplicationFactory();
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");
        async Task<Guid> CreateWorkspace(string name)
        {
            using var response = await alice.PostAsJsonAsync("/api/projects", new CreateProjectRequest(name));
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!.Id;
        }

        var source = await CreateWorkspace("Konnektoren");
        const string xml = """
            <model xmlns="http://www.opengroup.org/xsd/archimate/3.0/" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" identifier="model">
              <name>Konnektoren</name>
              <elements>
                <element identifier="a" xsi:type="BusinessProcess"><name>Start</name></element>
                <element identifier="b" xsi:type="BusinessProcess"><name>Ziel</name></element>
                <element identifier="j1" xsi:type="AndJunction"/>
                <element identifier="j2" xsi:type="OrJunction"><name>Entscheid</name></element>
              </elements>
              <relationships>
                <relationship identifier="r1" source="a" target="j1" xsi:type="Triggering"/>
                <relationship identifier="r2" source="j1" target="j2" xsi:type="Triggering"/>
                <relationship identifier="r3" source="j2" target="b" xsi:type="Triggering"/>
              </relationships>
              <views><diagrams><view identifier="v" xsi:type="Diagram">
                <name>Prozess</name>
                <node identifier="n1" elementRef="a" xsi:type="Element" x="0" y="0" w="100" h="80"/>
                <node identifier="n2" elementRef="j1" xsi:type="Element" x="130" y="30" w="15" h="15"/>
                <node identifier="n3" elementRef="j2" xsi:type="Element" x="170" y="30" w="20" h="20"/>
                <node identifier="n4" elementRef="b" xsi:type="Element" x="220" y="0" w="100" h="80"/>
                <connection identifier="c1" source="n1" target="n2" relationshipRef="r1" xsi:type="Relationship"/>
                <connection identifier="c2" source="n2" target="n3" relationshipRef="r2" xsi:type="Relationship"/>
                <connection identifier="c3" source="n3" target="n4" relationshipRef="r3" xsi:type="Relationship"/>
              </view></diagrams></views>
            </model>
            """;

        using var invalidImport = await alice.PostAsync($"/api/projects/{source}/import/archimate?strict=true",
            XmlContent(xml.Replace("target=\"j2\" xsi:type=\"Triggering\"", "target=\"j2\" xsi:type=\"Flow\"")));
        Assert.Equal(HttpStatusCode.BadRequest, invalidImport.StatusCode);
        using var import = await alice.PostAsync($"/api/projects/{source}/import/archimate?strict=true", XmlContent(xml));
        Assert.True(import.IsSuccessStatusCode, await import.Content.ReadAsStringAsync());
        var result = (await import.Content.ReadFromJsonAsync<ArchiMateImportResultDto>(JsonOptions))!;
        Assert.Equal(0, result.SkippedRelationships);
        Assert.DoesNotContain(result.Warnings, warning => warning.Code == "JUNCTION_INCOMPLETE");

        var original = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{source}/workspace", JsonOptions))!;
        var originalAnd = original.Elements.Single(element => element.ElementType == ElementTypes.ArchiMateAndJunction);
        var originalOr = original.Elements.Single(element => element.ElementType == ElementTypes.ArchiMateOrJunction);
        using var rejected = await alice.PostAsJsonAsync($"/api/projects/{source}/relationships",
            new CreateRelationshipRequest(originalOr.Id, originalAnd.Id, RelationshipTypes.Flow));
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Contains("JUNCTION_MIXED_RELATIONSHIP_TYPES", await rejected.Content.ReadAsStringAsync());

        var xmlTarget = await CreateWorkspace("XML-Roundtrip");
        var exportedXml = await alice.GetStringAsync($"/api/projects/{source}/export/archimate");
        using var reimportXml = await alice.PostAsync($"/api/projects/{xmlTarget}/import/archimate?strict=true", XmlContent(exportedXml));
        Assert.True(reimportXml.IsSuccessStatusCode, await reimportXml.Content.ReadAsStringAsync());

        var jsonTarget = await CreateWorkspace("JSON-Roundtrip");
        var exportedJson = await alice.GetStringAsync($"/api/projects/{source}/export");
        using var reimportJson = await alice.PostAsync($"/api/projects/{jsonTarget}/import",
            new StringContent(exportedJson, Encoding.UTF8, "application/json"));
        Assert.True(reimportJson.IsSuccessStatusCode, await reimportJson.Content.ReadAsStringAsync());

        foreach (var target in new[] { xmlTarget, jsonTarget })
        {
            var workspace = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{target}/workspace", JsonOptions))!;
            var and = workspace.Elements.Single(element => element.ElementType == ElementTypes.ArchiMateAndJunction);
            var or = workspace.Elements.Single(element => element.ElementType == ElementTypes.ArchiMateOrJunction);
            Assert.Empty(and.Title);
            Assert.Equal("Entscheid", or.Title);
            Assert.Equal(3, workspace.Relationships.Count);
            Assert.All(workspace.Relationships, relationship => Assert.Equal(RelationshipTypes.Triggering, relationship.RelationshipType));
            Assert.Contains(workspace.Relationships, relationship => relationship.SourceElementId == and.Id && relationship.TargetElementId == or.Id);
            var view = Assert.Single(workspace.Views);
            Assert.Equal(3, view.Edges.Count);
            Assert.Equal(15d, Assert.Single(view.Nodes, node => node.ElementId == and.Id).Width);
            Assert.Contains(view.Nodes, node => node.ElementId == or.Id);
        }
    }

    [Fact]
    public async Task DryRun_AcrossAllThreeLevels_ReturnsExpectedCountsWithoutPersisting()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");
        var (alice, aliceAuth) = await LoginAsync(factory, "alice@example.com", "Demo1234!");

        var emptyWs = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("DryRun Empty")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var sampleXml = """
            <?xml version="1.0" encoding="utf-8"?>
            <model xmlns="http://www.opengroup.org/xsd/archimate/3.0/"
                   xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
                   identifier="m-dry">
              <name>DryRun</name>
              <elements>
                <element identifier="d-1" xsi:type="ApplicationComponent"><name>App Dry</name></element>
                <element identifier="d-j" xsi:type="OrJunction"><name>Or</name></element>
              </elements>
              <views>
                <diagrams>
                  <view identifier="v-dry" xsi:type="Diagram" viewpoint="layered">
                    <name>Dry View</name>
                    <node identifier="dn-1" elementRef="d-1" xsi:type="Element" x="10" y="10" w="200" h="80"/>
                  </view>
                </diagrams>
              </views>
            </model>
            """;

        // 1. Empty workspace dryRun
        var dryEmptyResp = await alice.PostAsync($"/api/projects/{emptyWs.Id}/import/archimate?mode=empty&dryRun=true", XmlContent(sampleXml));
        Assert.Equal(HttpStatusCode.OK, dryEmptyResp.StatusCode);
        var dryEmpty = (await dryEmptyResp.Content.ReadFromJsonAsync<ArchiMateImportResultDto>(JsonOptions))!;
        Assert.True(dryEmpty.DryRun);
        Assert.Equal(2, dryEmpty.ElementsImported);
        Assert.Equal(0, dryEmpty.SkippedElements);
        Assert.Equal(1, dryEmpty.ViewsImported);

        var wsAfterEmptyDry = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{emptyWs.Id}/workspace", JsonOptions))!;
        Assert.Empty(wsAfterEmptyDry.Elements);
        Assert.Empty(wsAfterEmptyDry.Views);

        // 2. Merge dryRun on populated workspace
        var root = (await (await alice.PostAsJsonAsync($"/api/projects/{emptyWs.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate", ModelNotations.ArchiMate)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await alice.PostAsJsonAsync($"/api/projects/{emptyWs.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Core")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        (await alice.PostAsJsonAsync($"/api/projects/{emptyWs.Id}/elements",
            new CreateElementRequest(pkg.Id, ElementTypes.ArchiMateApplicationComponent, "App Dry"))).EnsureSuccessStatusCode();

        var dryMergeResp = await alice.PostAsync($"/api/projects/{emptyWs.Id}/import/archimate?mode=merge&dryRun=true", XmlContent(sampleXml));
        Assert.Equal(HttpStatusCode.OK, dryMergeResp.StatusCode);
        var dryMerge = (await dryMergeResp.Content.ReadFromJsonAsync<ArchiMateImportResultDto>(JsonOptions))!;
        Assert.True(dryMerge.DryRun);
        Assert.Equal(1, dryMerge.ElementsMatched);
        Assert.Equal(1, dryMerge.ElementsImported);
        Assert.Equal(1, dryMerge.ViewsImported);

        var wsAfterMergeDry = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{emptyWs.Id}/workspace", JsonOptions))!;
        Assert.Single(wsAfterMergeDry.Elements);
        Assert.Empty(wsAfterMergeDry.Views);

        // 3. Tenant dryRun
        var tenantId = (await (await admin.PostAsJsonAsync("/api/tenants",
            new { name = "DryRun Mandant", administratorUserId = aliceAuth.User.Id }))
            .Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("id").GetGuid();
        var team = (await (await admin.PostAsJsonAsync($"/api/tenants/{tenantId}/teams", new CreateTeamRequest("DryRun Team")))
            .Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        (await admin.PutAsJsonAsync($"/api/tenants/{tenantId}/teams/{team.Id}/members/{aliceAuth.User.Id}",
            new UpsertTeamMemberRequest(TeamRoles.Editor))).EnsureSuccessStatusCode();

        var aliceTenantClient = factory.CreateClient();
        aliceTenantClient.DefaultRequestHeaders.Authorization = alice.DefaultRequestHeaders.Authorization;
        aliceTenantClient.DefaultRequestHeaders.Add("X-Tenant-Id", tenantId.ToString());

        var dryTenantResp = await aliceTenantClient.PostAsync(
            $"/api/tenants/{tenantId}/import/archimate?teamId={team.Id}&workspaceMode=split&dryRun=true",
            XmlContent(sampleXml));
        Assert.Equal(HttpStatusCode.OK, dryTenantResp.StatusCode);
        var dryTenant = (await dryTenantResp.Content.ReadFromJsonAsync<TenantArchiMateImportResultDto>(JsonOptions))!;
        Assert.True(dryTenant.DryRun);
        Assert.Single(dryTenant.WorkspacesCreated);
        Assert.Equal(Guid.Empty, dryTenant.WorkspacesCreated[0].ProjectId);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();
        Assert.Equal(0, await db.Projects.IgnoreQueryFilters().CountAsync(p => p.TenantId == tenantId));
    }

    [Fact]
    public async Task SecurityErrorsAndRbac_EnforcesXxeRejection21RejectionConflictAndPermissions()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var taA = (await (await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("sec.taa@example.com", "TA A", "Password123!")))
            .Content.ReadFromJsonAsync<AdminUserDto>(JsonOptions))!;
        var editorA = (await (await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("sec.eda@example.com", "Editor A", "Password123!")))
            .Content.ReadFromJsonAsync<AdminUserDto>(JsonOptions))!;
        var commenterA = (await (await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("sec.coma@example.com", "Commenter A", "Password123!")))
            .Content.ReadFromJsonAsync<AdminUserDto>(JsonOptions))!;
        var viewerA = (await (await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("sec.viewa@example.com", "Viewer A", "Password123!")))
            .Content.ReadFromJsonAsync<AdminUserDto>(JsonOptions))!;
        var sharedEditorA = (await (await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("sec.sharea@example.com", "Shared Editor A", "Password123!")))
            .Content.ReadFromJsonAsync<AdminUserDto>(JsonOptions))!;
        var outsiderB = (await (await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("sec.outb@example.com", "Outsider B", "Password123!")))
            .Content.ReadFromJsonAsync<AdminUserDto>(JsonOptions))!;

        var tenantA = (await (await admin.PostAsJsonAsync("/api/tenants", new { name = "Sec Tenant A", administratorUserId = taA.Id }))
            .Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("id").GetGuid();
        var tenantB = (await (await admin.PostAsJsonAsync("/api/tenants", new { name = "Sec Tenant B", administratorUserId = outsiderB.Id }))
            .Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("id").GetGuid();

        var ownerTeam = (await (await admin.PostAsJsonAsync($"/api/tenants/{tenantA}/teams", new CreateTeamRequest("Owner Team")))
            .Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var sharedTeam = (await (await admin.PostAsJsonAsync($"/api/tenants/{tenantA}/teams", new CreateTeamRequest("Shared Team")))
            .Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        (await admin.PutAsJsonAsync($"/api/tenants/{tenantA}/teams/{ownerTeam.Id}/members/{taA.Id}", new UpsertTeamMemberRequest(TeamRoles.Editor))).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"/api/tenants/{tenantA}/teams/{ownerTeam.Id}/members/{editorA.Id}", new UpsertTeamMemberRequest(TeamRoles.Editor))).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"/api/tenants/{tenantA}/teams/{ownerTeam.Id}/members/{commenterA.Id}", new UpsertTeamMemberRequest(TeamRoles.Commenter))).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"/api/tenants/{tenantA}/teams/{ownerTeam.Id}/members/{viewerA.Id}", new UpsertTeamMemberRequest(TeamRoles.Viewer))).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"/api/tenants/{tenantA}/teams/{sharedTeam.Id}/members/{sharedEditorA.Id}", new UpsertTeamMemberRequest(TeamRoles.Editor))).EnsureSuccessStatusCode();

        var (clientTaA, _) = await LoginAsync(factory, taA.Email, "Password123!");
        clientTaA.DefaultRequestHeaders.Add("X-Tenant-Id", tenantA.ToString());
        var (clientEditorA, _) = await LoginAsync(factory, editorA.Email, "Password123!");
        clientEditorA.DefaultRequestHeaders.Add("X-Tenant-Id", tenantA.ToString());
        var (clientCommenterA, _) = await LoginAsync(factory, commenterA.Email, "Password123!");
        clientCommenterA.DefaultRequestHeaders.Add("X-Tenant-Id", tenantA.ToString());
        var (clientViewerA, _) = await LoginAsync(factory, viewerA.Email, "Password123!");
        clientViewerA.DefaultRequestHeaders.Add("X-Tenant-Id", tenantA.ToString());
        var (clientSharedEditorA, _) = await LoginAsync(factory, sharedEditorA.Email, "Password123!");
        clientSharedEditorA.DefaultRequestHeaders.Add("X-Tenant-Id", tenantA.ToString());
        var (clientOutsiderB, _) = await LoginAsync(factory, outsiderB.Email, "Password123!");
        clientOutsiderB.DefaultRequestHeaders.Add("X-Tenant-Id", tenantB.ToString());

        var ws = (await (await clientTaA.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Sec WS", null, ownerTeam.Id)))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        (await clientTaA.PutAsJsonAsync($"/api/projects/{ws.Id}/shares/{sharedTeam.Id}",
            new UpsertProjectTeamShareRequest(TeamRoles.Editor))).EnsureSuccessStatusCode();

        const string validXml = """
            <?xml version="1.0" encoding="utf-8"?>
            <model xmlns="http://www.opengroup.org/xsd/archimate/3.0/"
                   xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
                   identifier="m-sec">
              <elements>
                <element identifier="s-1" xsi:type="Capability"><name>Sec Cap</name></element>
              </elements>
            </model>
            """;

        // 1. XXE rejection
        const string xxeXml = """
            <?xml version="1.0" encoding="utf-8"?>
            <!DOCTYPE foo [<!ENTITY xxe SYSTEM "file:///etc/passwd">]>
            <model xmlns="http://www.opengroup.org/xsd/archimate/3.0/">
              <name>&xxe;</name>
            </model>
            """;
        var xxeResp = await clientEditorA.PostAsync($"/api/projects/{ws.Id}/import/archimate", XmlContent(xxeXml));
        Assert.Equal(HttpStatusCode.BadRequest, xxeResp.StatusCode);

        // 2. ArchiMate 2.1 rejection
        const string v21Xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <model xmlns="http://www.opengroup.org/xsd/archimate" identifier="m-21">
              <name>Legacy 2.1</name>
            </model>
            """;
        var v21Resp = await clientEditorA.PostAsync($"/api/projects/{ws.Id}/import/archimate", XmlContent(v21Xml));
        Assert.Equal(HttpStatusCode.BadRequest, v21Resp.StatusCode);

        // 3. RBAC on Workspace import
        Assert.Equal(HttpStatusCode.Forbidden, (await clientViewerA.PostAsync($"/api/projects/{ws.Id}/import/archimate", XmlContent(validXml))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await clientCommenterA.PostAsync($"/api/projects/{ws.Id}/import/archimate", XmlContent(validXml))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await clientSharedEditorA.PostAsync($"/api/projects/{ws.Id}/import/archimate", XmlContent(validXml))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientOutsiderB.PostAsync($"/api/projects/{ws.Id}/import/archimate", XmlContent(validXml))).StatusCode);

        // 4. Owner Editor succeeds on empty workspace; subsequent mode=empty returns 409 Conflict (even for dryRun=true)
        Assert.Equal(HttpStatusCode.OK, (await clientEditorA.PostAsync($"/api/projects/{ws.Id}/import/archimate?mode=empty", XmlContent(validXml))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await clientEditorA.PostAsync($"/api/projects/{ws.Id}/import/archimate?mode=empty&dryRun=false", XmlContent(validXml))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await clientEditorA.PostAsync($"/api/projects/{ws.Id}/import/archimate?mode=empty&dryRun=true", XmlContent(validXml))).StatusCode);

        // 5. RBAC on Tenant import (SuperAdmin + TenantAdmin -> 200 OK; regular member -> 403; outsider -> 404)
        Assert.Equal(HttpStatusCode.Forbidden, (await clientEditorA.PostAsync($"/api/tenants/{tenantA}/import/archimate?teamId={ownerTeam.Id}", XmlContent(validXml))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientOutsiderB.PostAsync($"/api/tenants/{tenantA}/import/archimate?teamId={ownerTeam.Id}", XmlContent(validXml))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await clientTaA.PostAsync($"/api/tenants/{tenantA}/import/archimate?teamId={ownerTeam.Id}", XmlContent(validXml))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/api/admin/tenants/{tenantA}/import/archimate?teamId={ownerTeam.Id}", XmlContent(validXml))).StatusCode);
    }
}
