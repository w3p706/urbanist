using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class ArchiMateExportTests
{
    private const string ArchiNs = "http://www.opengroup.org/xsd/archimate/3.0/";
    private const string XsiNs = "http://www.w3.org/2001/XMLSchema-instance";

    private static readonly XNamespace Ns = ArchiNs;
    private static readonly XNamespace Xsi = XsiNs;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly Lazy<XmlSchemaSet> ArchiMateSchemaSet = new(BuildOfflineSchemaSet);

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

    private static XmlSchemaSet BuildOfflineSchemaSet()
    {
        var xsdDir = FindRepoPath("docs", "specs", "xsd");
        var resolver = new OfflineArchiMateXmlResolver(xsdDir);
        var set = new XmlSchemaSet { XmlResolver = resolver };
        set.ValidationEventHandler += (_, args) =>
        {
            if (args.Severity == XmlSeverityType.Error)
            {
                throw new InvalidOperationException($"XSD schema compilation error: {args.Message}");
            }
        };

        using (var diagramReader = XmlReader.Create(Path.Combine(xsdDir, "archimate3_Diagram.xsd"),
                   new XmlReaderSettings { XmlResolver = resolver }))
        {
            set.Add(ArchiNs, diagramReader);
        }

        using (var dcReader = XmlReader.Create(Path.Combine(xsdDir, "dc.xsd"),
                   new XmlReaderSettings { XmlResolver = resolver }))
        {
            set.Add("http://purl.org/dc/elements/1.1/", dcReader);
        }

        set.Compile();
        return set;
    }

    private static XDocument ParseAndValidateXsd(string xmlContent)
    {
        var doc = XDocument.Parse(xmlContent);
        var errors = new List<string>();
        doc.Validate(ArchiMateSchemaSet.Value, (_, args) =>
        {
            errors.Add($"[{args.Severity}] {args.Message}");
        }, addSchemaInfo: false);

        Assert.True(errors.Count == 0,
            $"ArchiMate XSD validation failed with {errors.Count} error(s):\n{string.Join("\n", errors)}\n\nXML:\n{xmlContent}");
        return doc;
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

    private static (int Elements, int Relationships, int Views) ReadSkipHeaders(HttpResponseMessage resp)
    {
        int Parse(string name)
        {
            Assert.True(resp.Headers.TryGetValues(name, out var values), $"Missing header {name}");
            return int.Parse(values!.Single());
        }

        return (
            Parse("X-Export-Skipped-Elements"),
            Parse("X-Export-Skipped-Relationships"),
            Parse("X-Export-Skipped-Views"));
    }

    [Fact]
    public async Task ExportProjectArchiMate_GasPortfolioSample_ConformsToXsd()
    {
        using var factory = new TestWebApplicationFactory();
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");

        var project = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Gasportfolio AMEFF", "Referenzmodell")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var sampleJson = await File.ReadAllTextAsync(FindRepoPath("samples", "gasportfolio-example.v1.json"), Encoding.UTF8);
        using (var importContent = new StringContent(sampleJson, Encoding.UTF8, "application/json"))
        {
            var importResp = await alice.PostAsync($"/api/projects/{project.Id}/import", importContent);
            Assert.Equal(HttpStatusCode.OK, importResp.StatusCode);
        }

        var ws = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{project.Id}/workspace", JsonOptions))!;

        var exportResp = await alice.GetAsync($"/api/projects/{project.Id}/export/archimate");
        Assert.Equal(HttpStatusCode.OK, exportResp.StatusCode);
        Assert.Equal("application/xml", exportResp.Content.Headers.ContentType?.MediaType);

        var cd = exportResp.Content.Headers.ContentDisposition;
        var fileName = cd?.FileNameStar ?? cd?.FileName?.Trim('"');
        Assert.NotNull(fileName);
        Assert.EndsWith(".archimate.xml", fileName!, StringComparison.OrdinalIgnoreCase);

        var skipped = ReadSkipHeaders(exportResp);
        Assert.Equal((2, 2, 0), skipped);

        var xml = await exportResp.Content.ReadAsStringAsync();
        var doc = ParseAndValidateXsd(xml);

        var archiElementCount = ws.Elements.Count(e => e.ElementType.StartsWith("ArchiMate_", StringComparison.Ordinal));
        var archiRelCount = ws.Relationships.Count(r =>
            ws.Elements.Any(e => e.Id == r.SourceElementId && e.ElementType.StartsWith("ArchiMate_", StringComparison.Ordinal)) &&
            ws.Elements.Any(e => e.Id == r.TargetElementId && e.ElementType.StartsWith("ArchiMate_", StringComparison.Ordinal)));
        Assert.Equal(archiElementCount, doc.Descendants(Ns + "element").Count());
        Assert.Equal(archiRelCount, doc.Descendants(Ns + "relationship").Count());
        Assert.Equal(ws.Views.Count, doc.Descendants(Ns + "view").Count());
        Assert.NotEmpty(doc.Descendants(Ns + "organizations"));
    }

    [Fact]
    public async Task ExportProjectArchiMate_All62ElementTypes11Relationships7Viewpoints_ConformsToXsd()
    {
        using var factory = new TestWebApplicationFactory();
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");

        var project = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Vollständiges Metamodell")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var root = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate Modell", ModelNotations.ArchiMate)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;

        var pkg = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Alle Konzepte")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        var archiElementTypes = ElementTypes.Allowed
            .Where(t => t.StartsWith("ArchiMate_", StringComparison.Ordinal))
            .OrderBy(t => t, StringComparer.Ordinal)
            .ToList();
        Assert.Equal(62, archiElementTypes.Count);

        var createdElements = new Dictionary<string, ModelElementDto>(StringComparer.Ordinal);
        foreach (var elType in archiElementTypes)
        {
            var resp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
                new CreateElementRequest(
                    PackageId: pkg.Id,
                    ElementType: elType,
                    Title: elType == ElementTypes.ArchiMateAndJunction ? "" : $"Elem {elType}",
                    Description: $"Beschreibung für {elType}",
                    Notes: $"Notiz für {elType}"));
            resp.EnsureSuccessStatusCode();
            createdElements[elType] = (await resp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        }

        // Seed all 11 ArchiMate relationships directly in DB so every valid metamodel pair is covered cleanly
        var appComp = createdElements[ElementTypes.ArchiMateApplicationComponent];
        var appFunc = createdElements[ElementTypes.ArchiMateApplicationFunction];
        var appSvc = createdElements[ElementTypes.ArchiMateApplicationService];
        var dataObj = createdElements[ElementTypes.ArchiMateDataObject];
        var busProc = createdElements[ElementTypes.ArchiMateBusinessProcess];
        var busRole = createdElements[ElementTypes.ArchiMateBusinessRole];
        var goal = createdElements[ElementTypes.ArchiMateGoal];
        var driver = createdElements[ElementTypes.ArchiMateDriver];
        var node = createdElements[ElementTypes.ArchiMateNode];
        var device = createdElements[ElementTypes.ArchiMateDevice];

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();
            db.ModelRelationships.AddRange(
                new ModelRelationship { Id = Guid.NewGuid(), ProjectId = project.Id, SourceElementId = node.Id, TargetElementId = device.Id, RelationshipType = RelationshipTypes.Composition, Name = "comp" },
                new ModelRelationship { Id = Guid.NewGuid(), ProjectId = project.Id, SourceElementId = appComp.Id, TargetElementId = appFunc.Id, RelationshipType = RelationshipTypes.Aggregation, Name = "agg" },
                new ModelRelationship { Id = Guid.NewGuid(), ProjectId = project.Id, SourceElementId = busRole.Id, TargetElementId = busProc.Id, RelationshipType = RelationshipTypes.Assignment, Name = "assign" },
                new ModelRelationship { Id = Guid.NewGuid(), ProjectId = project.Id, SourceElementId = appFunc.Id, TargetElementId = appSvc.Id, RelationshipType = RelationshipTypes.Realization, Name = "real" },
                new ModelRelationship { Id = Guid.NewGuid(), ProjectId = project.Id, SourceElementId = appSvc.Id, TargetElementId = busProc.Id, RelationshipType = RelationshipTypes.Serving, Name = "serv" },
                new ModelRelationship { Id = Guid.NewGuid(), ProjectId = project.Id, SourceElementId = appFunc.Id, TargetElementId = dataObj.Id, RelationshipType = RelationshipTypes.Access, AccessType = AccessTypes.ReadWrite, Name = "acc" },
                new ModelRelationship { Id = Guid.NewGuid(), ProjectId = project.Id, SourceElementId = driver.Id, TargetElementId = goal.Id, RelationshipType = RelationshipTypes.Influence, InfluenceModifier = "++", Name = "infl" },
                new ModelRelationship { Id = Guid.NewGuid(), ProjectId = project.Id, SourceElementId = busProc.Id, TargetElementId = appFunc.Id, RelationshipType = RelationshipTypes.Triggering, Name = "trig" },
                new ModelRelationship { Id = Guid.NewGuid(), ProjectId = project.Id, SourceElementId = appComp.Id, TargetElementId = appSvc.Id, RelationshipType = RelationshipTypes.Flow, Name = "flow" },
                new ModelRelationship { Id = Guid.NewGuid(), ProjectId = project.Id, SourceElementId = device.Id, TargetElementId = node.Id, RelationshipType = RelationshipTypes.Specialization, Name = "spec" },
                new ModelRelationship { Id = Guid.NewGuid(), ProjectId = project.Id, SourceElementId = goal.Id, TargetElementId = busProc.Id, RelationshipType = RelationshipTypes.Association, IsDirected = true, Name = "assoc" }
            );
            await db.SaveChangesAsync();
        }

        // Create all 7 ArchiMate viewpoints
        var archiViewTypes = new[]
        {
            ViewTypes.ArchiMateLayered,
            ViewTypes.ArchiMateApplication,
            ViewTypes.ArchiMateBusiness,
            ViewTypes.ArchiMateTechnology,
            ViewTypes.ArchiMateStrategy,
            ViewTypes.ArchiMateMotivation,
            ViewTypes.ArchiMateImplementationMigration
        };
        foreach (var vt in archiViewTypes)
        {
            var vResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views",
                new CreateViewRequest(pkg.Id, $"View {vt}", vt));
            vResp.EnsureSuccessStatusCode();
        }

        var exportResp = await alice.GetAsync($"/api/projects/{project.Id}/export/archimate");
        Assert.Equal(HttpStatusCode.OK, exportResp.StatusCode);

        var xml = await exportResp.Content.ReadAsStringAsync();
        var doc = ParseAndValidateXsd(xml);

        var exportedElementTypes = doc.Descendants(Ns + "element")
            .Select(e => e.Attribute(Xsi + "type")?.Value)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(62, exportedElementTypes.Count);
        foreach (var elType in archiElementTypes)
        {
            Assert.Contains(elType["ArchiMate_".Length..], exportedElementTypes);
        }

        var rels = doc.Descendants(Ns + "relationship").ToList();
        Assert.Equal(11, rels.Count);
        Assert.Equal("ReadWrite", rels.Single(r => r.Attribute(Xsi + "type")?.Value == "Access").Attribute("accessType")?.Value);
        Assert.Equal("++", rels.Single(r => r.Attribute(Xsi + "type")?.Value == "Influence").Attribute("modifier")?.Value);
        Assert.Equal("true", rels.Single(r => r.Attribute(Xsi + "type")?.Value == "Association").Attribute("isDirected")?.Value);

        var viewpoints = doc.Descendants(Ns + "view")
            .Select(v => v.Attribute("viewpoint")?.Value)
            .Where(vp => vp is not null)
            .Select(vp => vp!)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(
            new[]
            {
                "Layered",
                "Application Cooperation",
                "Business Process Cooperation",
                "Technology",
                "Strategy",
                "Motivation",
                "Implementation and Migration"
            }.ToHashSet(),
            viewpoints);

        Assert.Contains("Beschreibung für ArchiMate_ApplicationComponent\n\nNotiz für ArchiMate_ApplicationComponent",
            doc.Descendants(Ns + "element")
                .Single(e => e.Attribute(Xsi + "type")?.Value == "ApplicationComponent")
                .Element(Ns + "documentation")?.Value);
    }

    [Fact]
    public async Task ExportProjectArchiMate_TagsAndUrbanistScalarFields_ExportsTypedPropertyDefinitions()
    {
        using var factory = new TestWebApplicationFactory();
        var (alice, aliceAuth) = await LoginAsync(factory, "alice@example.com", "Demo1234!");

        var project = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Properties Test")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var root = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate", ModelNotations.ArchiMate)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;

        var pkg = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Portfolio & Governance")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        var app = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(
                PackageId: pkg.Id,
                ElementType: ElementTypes.ArchiMateApplicationComponent,
                Title: "SAP ERP",
                Alias: "ERP",
                Stereotype: "«core»",
                ExternalUrl: "https://wiki.firma.ch/systems/sap-erp",
                OwnerUserId: aliceAuth.User.Id,
                Tags:
                [
                    new ElementTagDto("costCenter", "CC-4711"),
                    new ElementTagDto("urbanist:alias", "CollidingAliasTag")
                ])))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        var tech = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(pkg.Id, ElementTypes.ArchiMateSystemSoftware, "PostgreSQL 16")))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        var dataObj = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(pkg.Id, ElementTypes.ArchiMateDataObject, "Kundenstamm")))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        var cap = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(pkg.Id, ElementTypes.ArchiMateCapability, "Kundenmanagement")))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        var view = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views",
            new CreateViewRequest(pkg.Id, "Applikationslandschaft", ViewTypes.ArchiMateApplication, "Übersicht",
                ViewStatuses.Approved, aliceAuth.User.Id)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        var rel = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(
                SourceElementId: app.Id,
                TargetElementId: dataObj.Id,
                RelationshipType: RelationshipTypes.Access,
                AccessType: AccessTypes.ReadWrite,
                Stereotype: "«master»",
                CrudFlags: "CRU",
                IsSystemOfRecord: true)))
            .Content.ReadFromJsonAsync<CreateRelationshipResponse>(JsonOptions))!.Relationship;

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();

            var appDb = await db.ModelElements.FindAsync(app.Id);
            appDb!.LastReviewedAt = new DateOnly(2026, 11, 15);

            var techDb = await db.ModelElements.FindAsync(tech.Id);
            techDb!.VendorSupportEndDate = new DateOnly(2029, 11, 30);
            techDb.TechnologyAnnualCost = 24500.50m;
            techDb.TechnologyStandardStatus = TechnologyStandardStatuses.Approved;

            var dataDb = await db.ModelElements.FindAsync(dataObj.Id);
            dataDb!.DataGranularity = DataGranularities.CoreBusinessObject;
            dataDb.DataClassification = DataClassifications.Confidential;
            dataDb.DataContainsPersonalData = true;
            dataDb.DataIsSensitive = false;
            dataDb.DataLegalBasis = DataLegalBases.Contract;
            dataDb.DataRetentionMonths = 120;
            dataDb.DataRetentionTrigger = "Vertragsende";
            dataDb.DataDeletionMechanism = "Anonymisierung";
            dataDb.DataResidency = DataResidencies.CH;
            dataDb.DataConfidentiality = ProtectionLevels.High;
            dataDb.DataIntegrity = ProtectionLevels.VeryHigh;
            dataDb.DataAvailability = ProtectionLevels.Normal;

            db.ApplicationAssessments.Add(new ApplicationAssessment
            {
                Id = Guid.NewGuid(),
                ProjectId = project.Id,
                ElementId = app.Id,
                ManualRecommendation = PortfolioRecommendations.Invest,
                ManualJustification = "Strategisches Kernsystem",
                AnnualOperatingCost = 180000m,
                BusinessCriticality = PortfolioCriticalities.VeryHigh,
                LifecycleStatus = PortfolioLifecycleStatuses.Active,
                OrganizationalUnit = "IT Core",
                ApplicationCategory = "ERP",
                EndOfLifeDate = new DateOnly(2032, 12, 31),
                ActualIntroductionDate = new DateOnly(2021, 3, 1),
                RetiredWithoutSuccessor = false,
                LastAssessedAt = new DateTime(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc)
            });

            db.CapabilityAssessments.Add(new CapabilityAssessment
            {
                Id = Guid.NewGuid(),
                ProjectId = project.Id,
                ElementId = cap.Id,
                DomainRole = CapabilityDomainRoles.Core,
                Differentiation = CapabilityDifferentiations.Differentiating,
                PaceLayer = CapabilityPaceLayers.Differentiation,
                SourcingStrategy = CapabilitySourcingStrategies.BuySaaS,
                StrategicImportance = 5,
                ProcessMaturity = 4,
                TargetProcessMaturity = 5,
                DataQualityMaturity = 3,
                TargetDataQualityMaturity = 4
            });

            await db.SaveChangesAsync();
        }

        var exportResp = await alice.GetAsync($"/api/projects/{project.Id}/export/archimate");
        Assert.Equal(HttpStatusCode.OK, exportResp.StatusCode);

        var xml = await exportResp.Content.ReadAsStringAsync();
        var doc = ParseAndValidateXsd(xml);

        var propDefs = doc.Descendants(Ns + "propertyDefinition")
            .ToDictionary(
                d => d.Element(Ns + "name")!.Value,
                d => (Id: d.Attribute("identifier")!.Value, Type: d.Attribute("type")!.Value));

        // Verify exact data types & deduplication
        Assert.Equal("string", propDefs["costCenter"].Type);
        Assert.Equal("string", propDefs["urbanist:alias"].Type);
        Assert.Equal("string", propDefs["urbanist:externalUrl"].Type);
        Assert.Equal("string", propDefs["urbanist:owner"].Type);
        Assert.Equal("date", propDefs["urbanist:lastReviewedAt"].Type);
        Assert.Equal("date", propDefs["urbanist:vendorSupportEndDate"].Type);
        Assert.Equal("currency", propDefs["urbanist:technologyAnnualCost"].Type);
        Assert.Equal("currency", propDefs["urbanist:annualOperatingCost"].Type);
        Assert.Equal("boolean", propDefs["urbanist:dataContainsPersonalData"].Type);
        Assert.Equal("number", propDefs["urbanist:dataRetentionMonths"].Type);
        Assert.Equal("number", propDefs["urbanist:strategicImportance"].Type);
        Assert.Equal("boolean", propDefs["urbanist:isSystemOfRecord"].Type);
        Assert.Equal("string", propDefs["urbanist:shortCode"].Type);

        // No duplicate propertyDefinition for urbanist:alias
        Assert.Single(doc.Descendants(Ns + "propertyDefinition"), d => d.Element(Ns + "name")!.Value == "urbanist:alias");

        string? ReadProp(XElement parent, string propName)
        {
            var defId = propDefs[propName].Id;
            return parent.Element(Ns + "properties")?
                .Elements(Ns + "property")
                .FirstOrDefault(p => p.Attribute("propertyDefinitionRef")?.Value == defId)?
                .Element(Ns + "value")?.Value;
        }

        var appXml = doc.Descendants(Ns + "element").Single(e => e.Attribute("identifier")?.Value == $"el-{app.Id:N}");
        Assert.Equal("ERP", ReadProp(appXml, "urbanist:alias"));
        Assert.Equal("https://wiki.firma.ch/systems/sap-erp", ReadProp(appXml, "urbanist:externalUrl"));
        Assert.Equal("CC-4711", ReadProp(appXml, "costCenter"));
        Assert.Equal(aliceAuth.User.DisplayName, ReadProp(appXml, "urbanist:owner"));
        Assert.Equal("2026-11-15", ReadProp(appXml, "urbanist:lastReviewedAt"));
        Assert.Equal("Invest", ReadProp(appXml, "urbanist:timeRecommendation"));
        Assert.Equal("180000", ReadProp(appXml, "urbanist:annualOperatingCost"));

        var techXml = doc.Descendants(Ns + "element").Single(e => e.Attribute("identifier")?.Value == $"el-{tech.Id:N}");
        Assert.Equal("2029-11-30", ReadProp(techXml, "urbanist:vendorSupportEndDate"));
        Assert.Equal("24500.5", ReadProp(techXml, "urbanist:technologyAnnualCost"));
        Assert.Equal("Approved", ReadProp(techXml, "urbanist:technologyStandardStatus"));

        var dataXml = doc.Descendants(Ns + "element").Single(e => e.Attribute("identifier")?.Value == $"el-{dataObj.Id:N}");
        Assert.Equal("true", ReadProp(dataXml, "urbanist:dataContainsPersonalData"));
        Assert.Equal("false", ReadProp(dataXml, "urbanist:dataIsSensitive"));
        Assert.Equal("120", ReadProp(dataXml, "urbanist:dataRetentionMonths"));

        var capXml = doc.Descendants(Ns + "element").Single(e => e.Attribute("identifier")?.Value == $"el-{cap.Id:N}");
        Assert.Equal("Core", ReadProp(capXml, "urbanist:domainRole"));
        Assert.Equal("5", ReadProp(capXml, "urbanist:strategicImportance"));

        var relXml = doc.Descendants(Ns + "relationship").Single(r => r.Attribute("identifier")?.Value == $"rel-{rel.Id:N}");
        Assert.Equal("«master»", ReadProp(relXml, "urbanist:stereotype"));
        Assert.Equal("CRU", ReadProp(relXml, "urbanist:crudFlags"));
        Assert.Equal("true", ReadProp(relXml, "urbanist:isSystemOfRecord"));

        var viewXml = doc.Descendants(Ns + "view").Single(v => v.Attribute("identifier")?.Value == $"view-{view.Id:N}");
        Assert.Equal("Approved", ReadProp(viewXml, "urbanist:status"));
        Assert.Equal(aliceAuth.User.DisplayName, ReadProp(viewXml, "urbanist:owner"));
        Assert.False(string.IsNullOrWhiteSpace(ReadProp(viewXml, "urbanist:shortCode")));
    }

    [Fact]
    public async Task ExportProjectArchiMate_GeometryNestingAndNegativeCoords_NormalizesAndLiftsFromNonArchiParent()
    {
        using var factory = new TestWebApplicationFactory();
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");

        var project = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Geometrie Test")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var root = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("Mixed", ModelNotations.Mixed)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;

        var pkg = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Geometrie")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        var view = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views",
            new CreateViewRequest(pkg.Id, "Nesting View", ViewTypes.ArchiMateLayered)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        var grouping = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views/{view.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg.Id, ElementTypes.ArchiMateGrouping, "Zone", X: -120, Y: -60, Width: 320, Height: 220)))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;

        var childInGrouping = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views/{view.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg.Id, ElementTypes.ArchiMateApplicationComponent, "App Inside",
                X: 30, Y: 40, Width: 180, Height: 80, ParentNodeId: grouping.Node.Id)))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;

        var umlParent = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views/{view.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg.Id, ElementTypes.UmlPackage, "UML Container", X: 200, Y: 100, Width: 260, Height: 180)))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;

        var liftedChild = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views/{view.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg.Id, ElementTypes.ArchiMateBusinessProcess, "Lifted Process",
                X: 15, Y: 25, Width: 160, Height: 70, ParentNodeId: umlParent.Node.Id)))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;

        var relResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(
                SourceElementId: childInGrouping.Element.Id,
                TargetElementId: liftedChild.Element.Id,
                RelationshipType: RelationshipTypes.Serving,
                ViewId: view.Id,
                SourceNodeId: childInGrouping.Node.Id,
                TargetNodeId: liftedChild.Node.Id,
                Waypoints: [new EdgeWaypointDto(-150, -80)]));
        Assert.Equal(HttpStatusCode.Created, relResp.StatusCode);

        var exportResp = await alice.GetAsync($"/api/projects/{project.Id}/export/archimate");
        Assert.Equal(HttpStatusCode.OK, exportResp.StatusCode);
        var skipped = ReadSkipHeaders(exportResp);
        Assert.Equal((1, 0, 0), skipped);

        var xml = await exportResp.Content.ReadAsStringAsync();
        var doc = ParseAndValidateXsd(xml);

        // minX = -150 (bendpoint) -> offsetX = 170; minY = -80 (bendpoint) -> offsetY = 100
        var viewXml = Assert.Single(doc.Descendants(Ns + "view"));
        var topNodes = viewXml.Elements(Ns + "node").ToList();
        Assert.Equal(2, topNodes.Count); // grouping + liftedChild

        var groupingXml = topNodes.Single(n => n.Attribute("identifier")?.Value == $"node-{grouping.Node.Id:N}");
        Assert.Equal("50", groupingXml.Attribute("x")?.Value);  // -120 + 170
        Assert.Equal("40", groupingXml.Attribute("y")?.Value);  // -60 + 100

        var nestedChildXml = Assert.Single(groupingXml.Elements(Ns + "node"));
        Assert.Equal($"node-{childInGrouping.Node.Id:N}", nestedChildXml.Attribute("identifier")?.Value);
        Assert.Equal("80", nestedChildXml.Attribute("x")?.Value);  // (-120 + 30) + 170
        Assert.Equal("80", nestedChildXml.Attribute("y")?.Value);  // (-60 + 40) + 100

        var liftedXml = topNodes.Single(n => n.Attribute("identifier")?.Value == $"node-{liftedChild.Node.Id:N}");
        Assert.Equal("385", liftedXml.Attribute("x")?.Value); // (200 + 15) + 170
        Assert.Equal("225", liftedXml.Attribute("y")?.Value); // (100 + 25) + 100

        var bendpoint = Assert.Single(doc.Descendants(Ns + "bendpoint"));
        Assert.Equal("20", bendpoint.Attribute("x")?.Value); // -150 + 170
        Assert.Equal("20", bendpoint.Attribute("y")?.Value); // -80 + 100
    }

    [Fact]
    public async Task ExportViewArchiMate_ExportsOnlyPlacedElementsAndDrawnEdges_AndEnforces400And404()
    {
        using var factory = new TestWebApplicationFactory();
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");

        var proj1 = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("View Scope Projekt 1")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var proj2 = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("View Scope Projekt 2")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var root1 = (await (await alice.PostAsJsonAsync($"/api/projects/{proj1.Id}/model-roots",
            new CreateModelRootRequest("Mixed", ModelNotations.Mixed)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg1 = (await (await alice.PostAsJsonAsync($"/api/projects/{proj1.Id}/packages",
            new CreatePackageRequest(root1.Id, null, "Pkg 1")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        var view1 = (await (await alice.PostAsJsonAsync($"/api/projects/{proj1.Id}/views",
            new CreateViewRequest(pkg1.Id, "Gezeichnete Sicht", ViewTypes.ArchiMateApplication)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        var elA = (await (await alice.PostAsJsonAsync($"/api/projects/{proj1.Id}/views/{view1.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg1.Id, ElementTypes.ArchiMateApplicationComponent, "App A", X: 40, Y: 40)))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;
        var elB = (await (await alice.PostAsJsonAsync($"/api/projects/{proj1.Id}/views/{view1.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg1.Id, ElementTypes.ArchiMateApplicationComponent, "App B", X: 300, Y: 40)))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;
        var elC = (await (await alice.PostAsJsonAsync($"/api/projects/{proj1.Id}/views/{view1.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg1.Id, ElementTypes.ArchiMateApplicationComponent, "App C", X: 560, Y: 40)))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;
        var unplaced = (await (await alice.PostAsJsonAsync($"/api/projects/{proj1.Id}/elements",
            new CreateElementRequest(pkg1.Id, ElementTypes.ArchiMateApplicationComponent, "Unplaced App")))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        // Drawn edge A -> B
        (await alice.PostAsJsonAsync($"/api/projects/{proj1.Id}/relationships",
            new CreateRelationshipRequest(elA.Element.Id, elB.Element.Id, RelationshipTypes.Flow,
                Name: "drawn", ViewId: view1.Id, SourceNodeId: elA.Node.Id, TargetNodeId: elB.Node.Id))).EnsureSuccessStatusCode();

        // Semantic-only relationship B -> C (NOT drawn on view1)
        (await alice.PostAsJsonAsync($"/api/projects/{proj1.Id}/relationships",
            new CreateRelationshipRequest(elB.Element.Id, elC.Element.Id, RelationshipTypes.Flow,
                Name: "undrawn"))).EnsureSuccessStatusCode();

        var viewExportResp = await alice.GetAsync($"/api/projects/{proj1.Id}/views/{view1.Id}/export/archimate");
        Assert.Equal(HttpStatusCode.OK, viewExportResp.StatusCode);
        Assert.Equal((0, 0, 0), ReadSkipHeaders(viewExportResp));

        var doc = ParseAndValidateXsd(await viewExportResp.Content.ReadAsStringAsync());
        var exportedElIds = doc.Descendants(Ns + "element").Select(e => e.Attribute("identifier")!.Value).ToHashSet();
        Assert.Equal(3, exportedElIds.Count);
        Assert.DoesNotContain($"el-{unplaced.Id:N}", exportedElIds);

        var exportedRel = Assert.Single(doc.Descendants(Ns + "relationship"));
        Assert.Equal("drawn", exportedRel.Element(Ns + "name")?.Value);
        Assert.Single(doc.Descendants(Ns + "connection"));

        // Pure UML view -> 400 Bad Request
        var umlView = (await (await alice.PostAsJsonAsync($"/api/projects/{proj1.Id}/views",
            new CreateViewRequest(pkg1.Id, "UML View", ViewTypes.UmlClass)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        (await alice.PostAsJsonAsync($"/api/projects/{proj1.Id}/views/{umlView.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg1.Id, ElementTypes.UmlClass, "Order", X: 50, Y: 50))).EnsureSuccessStatusCode();

        var umlViewResp = await alice.GetAsync($"/api/projects/{proj1.Id}/views/{umlView.Id}/export/archimate");
        Assert.Equal(HttpStatusCode.BadRequest, umlViewResp.StatusCode);

        // View belonging to another workspace -> 404 Not Found
        var root2 = (await (await alice.PostAsJsonAsync($"/api/projects/{proj2.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate", ModelNotations.ArchiMate)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg2 = (await (await alice.PostAsJsonAsync($"/api/projects/{proj2.Id}/packages",
            new CreatePackageRequest(root2.Id, null, "Pkg 2")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var view2 = (await (await alice.PostAsJsonAsync($"/api/projects/{proj2.Id}/views",
            new CreateViewRequest(pkg2.Id, "Other View", ViewTypes.ArchiMateLayered)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        var crossViewResp = await alice.GetAsync($"/api/projects/{proj1.Id}/views/{view2.Id}/export/archimate");
        Assert.Equal(HttpStatusCode.NotFound, crossViewResp.StatusCode);
    }

    [Fact]
    public async Task ExportProjectArchiMate_MixedModelsAndPureBpmn_ReportsAccurateSkipCounts()
    {
        using var factory = new TestWebApplicationFactory();
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");

        var mixedProject = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Mixed Skip Test")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var root = (await (await alice.PostAsJsonAsync($"/api/projects/{mixedProject.Id}/model-roots",
            new CreateModelRootRequest("Mixed", ModelNotations.Mixed)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await alice.PostAsJsonAsync($"/api/projects/{mixedProject.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Mixed Pkg")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        var archiView = (await (await alice.PostAsJsonAsync($"/api/projects/{mixedProject.Id}/views",
            new CreateViewRequest(pkg.Id, "Archi View", ViewTypes.ArchiMateLayered)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        var bpmnView = (await (await alice.PostAsJsonAsync($"/api/projects/{mixedProject.Id}/views",
            new CreateViewRequest(pkg.Id, "BPMN View", ViewTypes.BpmnProcess)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        var archiApp = (await (await alice.PostAsJsonAsync($"/api/projects/{mixedProject.Id}/views/{archiView.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg.Id, ElementTypes.ArchiMateApplicationComponent, "Archi App", X: 40, Y: 40)))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;
        var umlCls = (await (await alice.PostAsJsonAsync($"/api/projects/{mixedProject.Id}/views/{archiView.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg.Id, ElementTypes.UmlClass, "UmlEntity", X: 300, Y: 40)))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;
        var bpmnTask = (await (await alice.PostAsJsonAsync($"/api/projects/{mixedProject.Id}/views/{bpmnView.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg.Id, ElementTypes.BpmnUserTask, "Approve Task", X: 80, Y: 80)))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;

        // Cross-notation relationship (ArchiMate -> UML) -> must be skipped
        (await alice.PostAsJsonAsync($"/api/projects/{mixedProject.Id}/relationships",
            new CreateRelationshipRequest(archiApp.Element.Id, umlCls.Element.Id, RelationshipTypes.Realization))).EnsureSuccessStatusCode();

        // View export skips the UML node + cross-notation edge if drawn (here 1 UML node on archiView)
        var viewResp = await alice.GetAsync($"/api/projects/{mixedProject.Id}/views/{archiView.Id}/export/archimate");
        Assert.Equal(HttpStatusCode.OK, viewResp.StatusCode);
        Assert.Equal((1, 0, 0), ReadSkipHeaders(viewResp));
        ParseAndValidateXsd(await viewResp.Content.ReadAsStringAsync());

        // Workspace export skips 2 non-ArchiMate elements (umlCls, bpmnTask), 1 cross-notation rel, 1 pure BPMN view
        var wsResp = await alice.GetAsync($"/api/projects/{mixedProject.Id}/export/archimate");
        Assert.Equal(HttpStatusCode.OK, wsResp.StatusCode);
        Assert.Equal((2, 1, 1), ReadSkipHeaders(wsResp));
        var wsDoc = ParseAndValidateXsd(await wsResp.Content.ReadAsStringAsync());
        Assert.Single(wsDoc.Descendants(Ns + "element"));
        Assert.Empty(wsDoc.Descendants(Ns + "relationship"));
        Assert.Single(wsDoc.Descendants(Ns + "view"));

        // Pure BPMN workspace -> 400 Bad Request
        var bpmnOnlyProject = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Pure BPMN")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var bpmnRoot = (await (await alice.PostAsJsonAsync($"/api/projects/{bpmnOnlyProject.Id}/model-roots",
            new CreateModelRootRequest("BPMN", ModelNotations.Bpmn)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var bpmnPkg = (await (await alice.PostAsJsonAsync($"/api/projects/{bpmnOnlyProject.Id}/packages",
            new CreatePackageRequest(bpmnRoot.Id, null, "Prozess")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        (await alice.PostAsJsonAsync($"/api/projects/{bpmnOnlyProject.Id}/elements",
            new CreateElementRequest(bpmnPkg.Id, ElementTypes.BpmnTask, "Rechnung prüfen"))).EnsureSuccessStatusCode();
        var bpmnExportResp = await alice.GetAsync($"/api/projects/{bpmnOnlyProject.Id}/export/archimate");
        Assert.Equal(HttpStatusCode.BadRequest, bpmnExportResp.StatusCode);
    }

    [Fact]
    public async Task ExportTenantArchiMate_MergesWorkspacesAndCatalogProvenance_ConformsToXsd()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var taUser = (await (await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("ta.ameff@example.com", "TenantAdmin AMEFF", "Password123!")))
            .Content.ReadFromJsonAsync<AdminUserDto>(JsonOptions))!;

        var createTenantResp = await admin.PostAsJsonAsync("/api/tenants", new { name = "Energie AG", administratorUserId = taUser.Id });
        createTenantResp.EnsureSuccessStatusCode();
        var tenantId = (await createTenantResp.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("id").GetGuid();

        var teamResp = await admin.PostAsJsonAsync($"/api/tenants/{tenantId}/teams", new CreateTeamRequest("EA Team"));
        teamResp.EnsureSuccessStatusCode();
        var team = (await teamResp.Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        (await admin.PutAsJsonAsync($"/api/tenants/{tenantId}/teams/{team.Id}/members/{taUser.Id}",
            new UpsertTeamMemberRequest(TeamRoles.Editor))).EnsureSuccessStatusCode();

        var (taClient, _) = await LoginAsync(factory, taUser.Email, "Password123!");
        taClient.DefaultRequestHeaders.Add("X-Tenant-Id", tenantId.ToString());

        // Workspace 1: Source workspace with published catalog element
        var ws1 = (await (await taClient.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Kern-Architektur", null, team.Id)))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root1 = (await (await taClient.PostAsJsonAsync($"/api/projects/{ws1.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate", ModelNotations.ArchiMate)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg1 = (await (await taClient.PostAsJsonAsync($"/api/projects/{ws1.Id}/packages",
            new CreatePackageRequest(root1.Id, null, "Core")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var view1 = (await (await taClient.PostAsJsonAsync($"/api/projects/{ws1.Id}/views",
            new CreateViewRequest(pkg1.Id, "Kern View", ViewTypes.ArchiMateLayered)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        var srcApp = (await (await taClient.PostAsJsonAsync($"/api/projects/{ws1.Id}/views/{view1.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg1.Id, ElementTypes.ArchiMateApplicationComponent, "Identity Service", X: 60, Y: 60)))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;

        var pubResp = await taClient.PostAsJsonAsync($"/api/projects/{ws1.Id}/elements/{srcApp.Element.Id}/publications",
            new { title = "Identity Service", alias = "IDP", description = "Zentraler IdP", category = "CoreSystem", expectedVersion = 0 });
        pubResp.EnsureSuccessStatusCode();
        var catalogEntryId = (await pubResp.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("id").GetGuid();

        // Workspace 2: Adopted catalog reference + BPMN element & view
        var ws2 = (await (await taClient.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Vertrieb", null, team.Id)))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root2 = (await (await taClient.PostAsJsonAsync($"/api/projects/{ws2.Id}/model-roots",
            new CreateModelRootRequest("Mixed", ModelNotations.Mixed)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg2 = (await (await taClient.PostAsJsonAsync($"/api/projects/{ws2.Id}/packages",
            new CreatePackageRequest(root2.Id, null, "Vertrieb Pkg")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var view2 = (await (await taClient.PostAsJsonAsync($"/api/projects/{ws2.Id}/views",
            new CreateViewRequest(pkg2.Id, "Vertrieb Archi View", ViewTypes.ArchiMateApplication)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        var adoptResp = await taClient.PostAsJsonAsync($"/api/projects/{ws2.Id}/catalog-references",
            new { entryId = catalogEntryId, packageId = pkg2.Id, viewId = view2.Id, x = 80, y = 80 });
        adoptResp.EnsureSuccessStatusCode();
        var adoptedElId = (await adoptResp.Content.ReadFromJsonAsync<JsonElement>(JsonOptions))
            .GetProperty("element").GetProperty("id").GetGuid();

        var bpmnOnlyView = (await (await taClient.PostAsJsonAsync($"/api/projects/{ws2.Id}/views",
            new CreateViewRequest(pkg2.Id, "Nur BPMN", ViewTypes.BpmnProcess)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        (await taClient.PostAsJsonAsync($"/api/projects/{ws2.Id}/views/{bpmnOnlyView.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg2.Id, ElementTypes.BpmnTask, "Auftrag prüfen", X: 50, Y: 50))).EnsureSuccessStatusCode();

        // Workspace 3: Pure UML (completely skipped)
        var ws3 = (await (await taClient.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Nur UML", null, team.Id)))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root3 = (await (await taClient.PostAsJsonAsync($"/api/projects/{ws3.Id}/model-roots",
            new CreateModelRootRequest("UML", ModelNotations.Uml)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg3 = (await (await taClient.PostAsJsonAsync($"/api/projects/{ws3.Id}/packages",
            new CreatePackageRequest(root3.Id, null, "UML Pkg")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        (await taClient.PostAsJsonAsync($"/api/projects/{ws3.Id}/elements",
            new CreateElementRequest(pkg3.Id, ElementTypes.UmlClass, "Kunde"))).EnsureSuccessStatusCode();

        // Export tenant AMEFF XML as TenantAdmin
        var tenantResp = await taClient.GetAsync($"/api/tenants/{tenantId}/export/archimate");
        Assert.Equal(HttpStatusCode.OK, tenantResp.StatusCode);
        Assert.Equal("application/xml", tenantResp.Content.Headers.ContentType?.MediaType);
        Assert.Equal((2, 0, 1), ReadSkipHeaders(tenantResp));

        var doc = ParseAndValidateXsd(await tenantResp.Content.ReadAsStringAsync());

        // Both ws1 element and ws2 catalog reference exist as standalone elements
        Assert.Equal(2, doc.Descendants(Ns + "element").Count());
        Assert.Equal(2, doc.Descendants(Ns + "view").Count());

        // Top-level workspace items in organizations & under Views
        var orgTopItems = doc.Element(Ns + "model")!.Element(Ns + "organizations")!.Elements(Ns + "item").ToList();
        Assert.Contains(orgTopItems, i => i.Attribute("identifier")?.Value == $"org-ws-{ws1.Id:N}");
        Assert.Contains(orgTopItems, i => i.Attribute("identifier")?.Value == $"org-ws-{ws2.Id:N}");
        Assert.DoesNotContain(orgTopItems, i => i.Attribute("identifier")?.Value == $"org-ws-{ws3.Id:N}");

        var viewsOrg = orgTopItems.Single(i => i.Attribute("identifier")?.Value == "org-views-root");
        Assert.Contains(viewsOrg.Elements(Ns + "item"), i => i.Attribute("identifier")?.Value == $"org-views-ws-{ws1.Id:N}");
        Assert.Contains(viewsOrg.Elements(Ns + "item"), i => i.Attribute("identifier")?.Value == $"org-views-ws-{ws2.Id:N}");

        // Check catalog provenance and workspace properties on adopted element
        var propDefs = doc.Descendants(Ns + "propertyDefinition")
            .ToDictionary(d => d.Element(Ns + "name")!.Value, d => d.Attribute("identifier")!.Value);
        var adoptedXml = doc.Descendants(Ns + "element").Single(e => e.Attribute("identifier")?.Value == $"el-{adoptedElId:N}");
        var adoptedProps = adoptedXml.Element(Ns + "properties")!.Elements(Ns + "property")
            .ToDictionary(p => p.Attribute("propertyDefinitionRef")!.Value, p => p.Element(Ns + "value")!.Value);

        Assert.Equal(catalogEntryId.ToString("D"), adoptedProps[propDefs["urbanist:catalogEntryId"]]);
        Assert.Equal("1", adoptedProps[propDefs["urbanist:catalogVersion"]]);
        Assert.Equal("false", adoptedProps[propDefs["urbanist:catalogDeprecated"]]);
        Assert.Equal("Vertrieb", adoptedProps[propDefs["urbanist:workspace"]]);
    }

    [Fact]
    public async Task ExportArchiMate_EnforcesRbacAndCrossTenantIsolation()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var taA = (await (await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("rb.taa@example.com", "TA A", "Password123!")))
            .Content.ReadFromJsonAsync<AdminUserDto>(JsonOptions))!;
        var memberViewerA = (await (await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("rb.viewa@example.com", "Viewer A", "Password123!")))
            .Content.ReadFromJsonAsync<AdminUserDto>(JsonOptions))!;
        var taB = (await (await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("rb.tab@example.com", "TA B", "Password123!")))
            .Content.ReadFromJsonAsync<AdminUserDto>(JsonOptions))!;

        var tenantA = (await (await admin.PostAsJsonAsync("/api/tenants", new { name = "Tenant A", administratorUserId = taA.Id }))
            .Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("id").GetGuid();
        var tenantB = (await (await admin.PostAsJsonAsync("/api/tenants", new { name = "Tenant B", administratorUserId = taB.Id }))
            .Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("id").GetGuid();

        var teamA = (await (await admin.PostAsJsonAsync($"/api/tenants/{tenantA}/teams", new CreateTeamRequest("Team A")))
            .Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        (await admin.PutAsJsonAsync($"/api/tenants/{tenantA}/teams/{teamA.Id}/members/{taA.Id}",
            new UpsertTeamMemberRequest(TeamRoles.Editor))).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"/api/tenants/{tenantA}/teams/{teamA.Id}/members/{memberViewerA.Id}",
            new UpsertTeamMemberRequest(TeamRoles.Viewer))).EnsureSuccessStatusCode();

        var (clientTaA, _) = await LoginAsync(factory, taA.Email, "Password123!");
        clientTaA.DefaultRequestHeaders.Add("X-Tenant-Id", tenantA.ToString());
        var (clientViewerA, _) = await LoginAsync(factory, memberViewerA.Email, "Password123!");
        clientViewerA.DefaultRequestHeaders.Add("X-Tenant-Id", tenantA.ToString());
        var (clientTaB, _) = await LoginAsync(factory, taB.Email, "Password123!");

        var projA = (await (await clientTaA.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Workspace A", null, teamA.Id)))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var rootA = (await (await clientTaA.PostAsJsonAsync($"/api/projects/{projA.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate", ModelNotations.ArchiMate)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkgA = (await (await clientTaA.PostAsJsonAsync($"/api/projects/{projA.Id}/packages",
            new CreatePackageRequest(rootA.Id, null, "Pkg A")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var viewA = (await (await clientTaA.PostAsJsonAsync($"/api/projects/{projA.Id}/views",
            new CreateViewRequest(pkgA.Id, "View A", ViewTypes.ArchiMateLayered)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        (await clientTaA.PostAsJsonAsync($"/api/projects/{projA.Id}/views/{viewA.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkgA.Id, ElementTypes.ArchiMateCapability, "Cap A", X: 40, Y: 40))).EnsureSuccessStatusCode();

        // Viewer in Team A can export both View and Workspace
        Assert.Equal(HttpStatusCode.OK, (await clientViewerA.GetAsync($"/api/projects/{projA.Id}/views/{viewA.Id}/export/archimate")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await clientViewerA.GetAsync($"/api/projects/{projA.Id}/export/archimate")).StatusCode);

        // TenantAdmin A can call both tenant exports (primary + alias)
        Assert.Equal(HttpStatusCode.OK, (await clientTaA.GetAsync($"/api/tenants/{tenantA}/export/archimate")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await clientTaA.GetAsync($"/api/admin/tenants/{tenantA}/export/archimate")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await clientTaA.GetAsync($"/api/tenants/{tenantA}/export")).StatusCode);

        // Regular member (not TenantAdmin) gets 403 Forbidden on tenant exports
        Assert.Equal(HttpStatusCode.Forbidden, (await clientViewerA.GetAsync($"/api/tenants/{tenantA}/export/archimate")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await clientViewerA.GetAsync($"/api/tenants/{tenantA}/export")).StatusCode);

        // Tenant B outsider gets 404 Not Found on all Tenant A endpoints (no cross-tenant leakage)
        Assert.Equal(HttpStatusCode.NotFound, (await clientTaB.GetAsync($"/api/projects/{projA.Id}/views/{viewA.Id}/export/archimate")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientTaB.GetAsync($"/api/projects/{projA.Id}/export/archimate")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientTaB.GetAsync($"/api/tenants/{tenantA}/export/archimate")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientTaB.GetAsync($"/api/tenants/{tenantA}/export")).StatusCode);

        // Empty tenant B returns 400 Bad Request for SuperAdmin / TenantAdmin B
        Assert.Equal(HttpStatusCode.BadRequest, (await clientTaB.GetAsync($"/api/tenants/{tenantB}/export/archimate")).StatusCode);

        // Deactivate Tenant A: TenantAdmin A gets 404, SuperAdmin still gets 200 OK
        (await admin.PatchAsJsonAsync($"/api/admin/tenants/{tenantA}", new { isActive = false })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await clientTaA.GetAsync($"/api/tenants/{tenantA}/export/archimate")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/tenants/{tenantA}/export/archimate")).StatusCode);
    }

    private sealed class OfflineArchiMateXmlResolver : XmlResolver
    {
        private const string XmlXsdStub = """
            <?xml version="1.0" encoding="UTF-8"?>
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"
                       targetNamespace="http://www.w3.org/XML/1998/namespace"
                       xml:lang="en">
              <xs:attribute name="lang">
                <xs:simpleType>
                  <xs:union memberTypes="xs:language">
                    <xs:simpleType>
                      <xs:restriction base="xs:string">
                        <xs:enumeration value=""/>
                      </xs:restriction>
                    </xs:simpleType>
                  </xs:union>
                </xs:simpleType>
              </xs:attribute>
              <xs:attribute name="space">
                <xs:simpleType>
                  <xs:restriction base="xs:NCName">
                    <xs:enumeration value="default"/>
                    <xs:enumeration value="preserve"/>
                  </xs:restriction>
                </xs:simpleType>
              </xs:attribute>
              <xs:attribute name="base" type="xs:anyURI"/>
              <xs:attribute name="id" type="xs:ID"/>
            </xs:schema>
            """;

        private readonly string _xsdDir;

        public OfflineArchiMateXmlResolver(string xsdDir)
        {
            _xsdDir = xsdDir;
        }

        public override ICredentials Credentials { set { } }

        public override Uri ResolveUri(Uri? baseUri, string? relativeUri)
        {
            if (relativeUri is not null && Uri.TryCreate(relativeUri, UriKind.Absolute, out var abs))
            {
                return abs;
            }
            if (!string.IsNullOrEmpty(relativeUri))
            {
                return new Uri(Path.Combine(_xsdDir, relativeUri));
            }
            return base.ResolveUri(baseUri, relativeUri);
        }

        public override object? GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn)
        {
            var url = absoluteUri.AbsoluteUri;
            if (url.EndsWith("/xml.xsd", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(url, "http://www.w3.org/2001/xml.xsd", StringComparison.OrdinalIgnoreCase))
            {
                return new MemoryStream(Encoding.UTF8.GetBytes(XmlXsdStub));
            }

            var fileName = Path.GetFileName(absoluteUri.LocalPath);
            var localPath = Path.Combine(_xsdDir, fileName);
            if (File.Exists(localPath))
            {
                return File.OpenRead(localPath);
            }

            throw new FileNotFoundException($"Offline XSD resolver blocked or missing resource: {absoluteUri}");
        }
    }
}
