using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using Microsoft.Extensions.AI;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class AiDiagramTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static async Task<HttpClient> CreateAuthenticatedClientAsync(TestWebApplicationFactory factory)
    {
        var client = factory.CreateClient();
        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("alice@example.com", "Demo1234!"));
        loginResp.EnsureSuccessStatusCode();
        var auth = (await loginResp.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions))!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return client;
    }

    private static string FindRepoFile(params string[] relativeSegments)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(new[] { dir.FullName }.Concat(relativeSegments).ToArray());
            if (File.Exists(candidate))
            {
                return candidate;
            }
            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate {Path.Combine(relativeSegments)}.");
    }

    private static async Task<Guid> CreateProjectAndImportSampleAsync(HttpClient client, string sampleFileName)
    {
        var projResp = await client.PostAsJsonAsync("/api/projects", new CreateProjectRequest($"AI Test {sampleFileName}", "Test"));
        Assert.Equal(HttpStatusCode.Created, projResp.StatusCode);
        var project = (await projResp.Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var sampleJson = await File.ReadAllTextAsync(FindRepoFile("samples", sampleFileName));
        using var content = new StringContent(sampleJson, Encoding.UTF8, "application/json");
        var importResp = await client.PostAsync($"/api/projects/{project.Id}/import", content);
        Assert.Equal(HttpStatusCode.OK, importResp.StatusCode);

        return project.Id;
    }

    [Fact]
    public async Task GenerateDiagram_ReusesExistingElementsByIdTitleAndAlias_WithoutModifyingDatabase()
    {
        // Fake LLM:
        // - reuses Zeitreihenmanagement by UUID (30000000-0000-4000-8000-000000000002)
        // - mistakenly tries to "create" GPM using only its Alias "GPM" -> backend MUST deduplicate to existing UUID ...0001
        // - creates one genuinely new ApplicationComponent "Bilanzkreisabrechnung"
        var fakeLlmJson = """
        {
          "viewName": "Gasportfolio & Bilanzkreis",
          "viewType": "ArchiMateApplication",
          "viewDescription": "Anwendungssicht mit Bestandselementen und neuer Abrechnung",
          "elements": [
            {
              "action": "reuse",
              "existingElementId": "30000000-0000-4000-8000-000000000002"
            },
            {
              "action": "create",
              "tempId": "dup-gpm",
              "elementType": "ArchiMate_ApplicationComponent",
              "title": "GPM",
              "description": "Sollte automatisch auf bestehendes Gasportfoliomanagement gematcht werden"
            },
            {
              "action": "create",
              "tempId": "new-bka",
              "elementType": "ArchiMate_ApplicationComponent",
              "title": "Bilanzkreisabrechnung",
              "alias": "BKA",
              "description": "Neue Fachanwendung für Bilanzkreisabrechnung"
            }
          ],
          "relationships": [
            {
              "sourceRef": "dup-gpm",
              "targetRef": "new-bka",
              "relationshipType": "Flow",
              "name": "Fahrpläne"
            }
          ]
        }
        """;

        var fakeClient = new FakeChatClient(fakeLlmJson);
        using var factory = new TestWebApplicationFactory(fakeClient);
        var alice = await CreateAuthenticatedClientAsync(factory);

        var projectId = await CreateProjectAndImportSampleAsync(alice, "gasportfolio-example.v1.json");

        var wsBefore = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{projectId}/workspace", JsonOptions))!;
        var elementCountBefore = wsBefore.Elements.Count;
        var viewCountBefore = wsBefore.Views.Count;

        var genResp = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/ai/generate-diagram",
            new GenerateAiDiagramRequest(
                Prompt: "Zeige GPM, Zeitreihenmanagement und eine neue Bilanzkreisabrechnung",
                Mode: "createView",
                Notation: ModelNotations.ArchiMate,
                ViewType: ViewTypes.ArchiMateApplication));

        Assert.Equal(HttpStatusCode.OK, genResp.StatusCode);
        var draft = (await genResp.Content.ReadFromJsonAsync<AiDiagramDraftResponse>(JsonOptions))!;

        Assert.Equal(2, draft.Stats.ReusedElements);
        Assert.Equal(1, draft.Stats.NewElements);
        Assert.Equal(0, draft.Stats.RepairAttempts);

        // Verify GPM alias was deduplicated to existing UUID 30000000-0000-4000-8000-000000000001
        var gpmEl = Assert.Single(draft.Elements, e => e.ExistingElementId == Guid.Parse("30000000-0000-4000-8000-000000000001"));
        Assert.True(gpmEl.IsExisting);
        Assert.Equal("Gasportfoliomanagement", gpmEl.Title);
        Assert.Equal("alias", gpmEl.MatchedBy);

        // Verify existing Serving relationship (ZRM -> GPM) was automatically surfaced from repository!
        Assert.Contains(draft.Relationships, r =>
            r.IsExisting &&
            r.RelationshipType == RelationshipTypes.Serving &&
            r.SourceRefId == "30000000-0000-4000-8000-000000000002" &&
            r.TargetRefId == "30000000-0000-4000-8000-000000000001");

        // Verify new Flow relationship points from resolved existing GPM UUID -> new-bka
        Assert.Contains(draft.Relationships, r =>
            !r.IsExisting &&
            r.RelationshipType == RelationshipTypes.Flow &&
            r.SourceRefId == "30000000-0000-4000-8000-000000000001" &&
            r.TargetRefId == "new-bka");

        // Database MUST remain completely unchanged before clicking "Übernehmen"
        var wsAfter = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{projectId}/workspace", JsonOptions))!;
        Assert.Equal(elementCountBefore, wsAfter.Elements.Count);
        Assert.Equal(viewCountBefore, wsAfter.Views.Count);

        // Also verify ReuseOnly = true omits new elements cleanly
        fakeClient.Enqueue(fakeLlmJson);
        var reuseOnlyResp = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/ai/generate-diagram",
            new GenerateAiDiagramRequest(
                Prompt: "Zeige nur bestehende Elemente",
                Mode: "createView",
                Notation: ModelNotations.ArchiMate,
                ReuseOnly: true));
        Assert.Equal(HttpStatusCode.OK, reuseOnlyResp.StatusCode);
        var reuseOnlyDraft = (await reuseOnlyResp.Content.ReadFromJsonAsync<AiDiagramDraftResponse>(JsonOptions))!;
        Assert.Equal(2, reuseOnlyDraft.Stats.ReusedElements);
        Assert.Equal(0, reuseOnlyDraft.Stats.NewElements);
        Assert.NotEmpty(reuseOnlyDraft.Warnings);
    }

    [Fact]
    public async Task GenerateDiagram_InvalidUmlRelationship_TriggersSelfRepairAndValidatesMatrix()
    {
        // Attempt 1: Invalid UML relationship (Include between UML_Actor and UML_UseCase; Include is only valid UseCase -> UseCase)
        var invalidFirstAttempt = """
        {
          "viewName": "Bestell-Anwendungsfälle",
          "viewType": "UmlUseCase",
          "viewDescription": "Use Cases für Online-Shop",
          "elements": [
            { "action": "create", "tempId": "actor-1", "elementType": "UML_Actor", "title": "Kunde" },
            { "action": "create", "tempId": "uc-1", "elementType": "UML_UseCase", "title": "Bestellung aufgeben" }
          ],
          "relationships": [
            { "sourceRef": "actor-1", "targetRef": "uc-1", "relationshipType": "Include", "name": "nutzt" }
          ]
        }
        """;

        // Attempt 2 (Self-Repair): Repaired to valid Association
        var repairedSecondAttempt = """
        {
          "viewName": "Bestell-Anwendungsfälle",
          "viewType": "UmlUseCase",
          "viewDescription": "Use Cases für Online-Shop",
          "elements": [
            { "action": "create", "tempId": "actor-1", "elementType": "UML_Actor", "title": "Kunde" },
            { "action": "create", "tempId": "uc-1", "elementType": "UML_UseCase", "title": "Bestellung aufgeben" }
          ],
          "relationships": [
            { "sourceRef": "actor-1", "targetRef": "uc-1", "relationshipType": "Association", "name": "führt aus" }
          ]
        }
        """;

        var fakeClient = new FakeChatClient(invalidFirstAttempt, repairedSecondAttempt);
        using var factory = new TestWebApplicationFactory(fakeClient);
        var alice = await CreateAuthenticatedClientAsync(factory);

        var projResp = await alice.PostAsJsonAsync("/api/projects", new CreateProjectRequest("UML Repair Test", ""));
        var project = (await projResp.Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var genResp = await alice.PostAsJsonAsync(
            $"/api/projects/{project.Id}/ai/generate-diagram",
            new GenerateAiDiagramRequest(
                Prompt: "Kunde gibt Bestellung auf",
                Mode: "createView",
                Notation: ModelNotations.Uml,
                ViewType: ViewTypes.UmlUseCase));

        Assert.Equal(HttpStatusCode.OK, genResp.StatusCode);
        var draft = (await genResp.Content.ReadFromJsonAsync<AiDiagramDraftResponse>(JsonOptions))!;

        Assert.Equal(1, draft.Stats.RepairAttempts);
        Assert.Equal(2, fakeClient.CallCount);
        Assert.Contains("Association", fakeClient.LastPromptText);
        var rel = Assert.Single(draft.Relationships);
        Assert.Equal(RelationshipTypes.Association, rel.RelationshipType);
    }

    [Fact]
    public async Task GenerateAndApplyBpmnCollaboration_PreservesPoolLaneContainment_AndLinksExistingArchiMateApp()
    {
        // Fake LLM generates a BPMN 2.0.2 Collaboration:
        // - Black-Box Pool "Externer Partner"
        // - White-Box Pool "Unternehmen" -> Lane "Betrieb" -> StartEvent, ServiceTask + BoundaryEvent, EndEvent
        // - Links existing ArchiMate_ApplicationComponent "SAP S/4HANA ERP" (b3000000-...-0014) to the BPMN ServiceTask
        // - Deliberately outputs SequenceFlow across pools (Partner -> StartEvent) to verify auto-correction to MessageFlow!
        var bpmnDraftJson = """
        {
          "viewName": "Rechnungsprüfung (KI)",
          "viewType": "BpmnCollaboration",
          "viewDescription": "KI-generierte BPMN 2.0.2 Kollaboration mit ERP-Verknüpfung",
          "elements": [
            { "action": "create", "tempId": "p-ext", "elementType": "BPMN_Pool", "title": "Lieferant", "bpmnIsExpanded": false },
            { "action": "create", "tempId": "p-int", "elementType": "BPMN_Pool", "title": "Finanzabteilung", "bpmnIsExpanded": true },
            { "action": "create", "tempId": "l-1", "parentRefId": "p-int", "elementType": "BPMN_Lane", "title": "Buchhaltung" },
            { "action": "create", "tempId": "ev-start", "parentRefId": "l-1", "elementType": "BPMN_StartEvent", "title": "Rechnung erhalten", "bpmnEventDefinition": "Message" },
            { "action": "create", "tempId": "t-book", "parentRefId": "l-1", "elementType": "BPMN_ServiceTask", "title": "Rechnung buchen" },
            { "action": "create", "tempId": "ev-bound", "parentRefId": "t-book", "elementType": "BPMN_BoundaryEvent", "title": "Timeout 2h", "bpmnEventDefinition": "Timer", "bpmnIsInterrupting": false },
            { "action": "create", "tempId": "ev-end", "parentRefId": "l-1", "elementType": "BPMN_EndEvent", "title": "Gebucht", "bpmnEventDefinition": "None" },
            { "action": "reuse", "existingElementId": "b3000000-0000-4000-8000-000000000014" }
          ],
          "relationships": [
            { "sourceRef": "p-ext", "targetRef": "ev-start", "relationshipType": "SequenceFlow", "name": "Rechnung" },
            { "sourceRef": "ev-start", "targetRef": "t-book", "relationshipType": "SequenceFlow" },
            { "sourceRef": "t-book", "targetRef": "ev-end", "relationshipType": "SequenceFlow" },
            { "sourceRef": "b3000000-0000-4000-8000-000000000014", "targetRef": "t-book", "relationshipType": "Serving", "name": "verbucht in ERP" }
          ]
        }
        """;

        var fakeClient = new FakeChatClient(bpmnDraftJson);
        using var factory = new TestWebApplicationFactory(fakeClient);
        var alice = await CreateAuthenticatedClientAsync(factory);

        var projectId = await CreateProjectAndImportSampleAsync(alice, "order-fulfillment-bpmn.v1.json");

        var genResp = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/ai/generate-diagram",
            new GenerateAiDiagramRequest(
                Prompt: "Erstelle einen BPMN-Kollaborationsprozess zur Rechnungsprüfung mit Lieferant, Buchhaltung und SAP S/4HANA ERP",
                Mode: "createView",
                Notation: ModelNotations.Bpmn,
                ViewType: ViewTypes.BpmnCollaboration));

        Assert.Equal(HttpStatusCode.OK, genResp.StatusCode);
        var draft = (await genResp.Content.ReadFromJsonAsync<AiDiagramDraftResponse>(JsonOptions))!;

        Assert.Equal(ViewTypes.BpmnCollaboration, draft.ProposedViewType);
        Assert.Equal(1, draft.Stats.ReusedElements);
        Assert.Equal(7, draft.Stats.NewElements);

        // Verify cross-pool SequenceFlow was automatically fixed to MessageFlow
        Assert.Contains(draft.Relationships, r =>
            r.SourceRefId == "p-ext" &&
            r.TargetRefId == "ev-start" &&
            r.RelationshipType == RelationshipTypes.MessageFlow);

        // Apply the draft atomically (passing nodes in reverse order to prove topological ParentNodeId sorting!)
        var applyNodes = draft.Elements
            .Reverse()
            .Select((el, idx) => new ApplyAiNodeRequest(
                RefId: el.RefId,
                IsExisting: el.IsExisting,
                ExistingElementId: el.ExistingElementId,
                AlreadyOnTargetView: el.AlreadyOnTargetView,
                ExistingViewNodeId: el.ExistingViewNodeId,
                ParentRefId: el.ParentRefId,
                PackageId: el.PackageId,
                ElementType: el.ElementType,
                Title: el.Title,
                Alias: el.Alias,
                Description: el.Description,
                X: 60 + idx * 40,
                Y: 40 + idx * 20,
                Width: el.ElementType == ElementTypes.BpmnPool ? 800 : 160,
                Height: el.ElementType == ElementTypes.BpmnPool ? 220 : 80,
                Stereotype: el.Stereotype,
                Attributes: el.Attributes,
                Operations: el.Operations,
                BpmnEventDefinition: el.BpmnEventDefinition,
                BpmnIsInterrupting: el.BpmnIsInterrupting,
                BpmnLoopCharacteristic: el.BpmnLoopCharacteristic,
                BpmnIsForCompensation: el.BpmnIsForCompensation,
                BpmnIsAdHoc: el.BpmnIsAdHoc,
                BpmnIsExpanded: el.BpmnIsExpanded,
                BpmnIsCollection: el.BpmnIsCollection,
                BpmnDataState: el.BpmnDataState))
            .ToList();

        var applyEdges = draft.Relationships
            .Select(r => new ApplyAiEdgeRequest(
                RefId: r.RefId,
                IsExisting: r.IsExisting,
                ExistingRelationshipId: r.ExistingRelationshipId,
                AlreadyOnTargetView: r.AlreadyOnTargetView,
                SourceRefId: r.SourceRefId,
                TargetRefId: r.TargetRefId,
                RelationshipType: r.RelationshipType,
                Name: r.Name,
                Description: r.Description,
                SourceHandle: "right",
                TargetHandle: "left"))
            .ToList();

        var applyResp = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/ai/apply-diagram",
            new ApplyAiDiagramRequest(
                Mode: draft.Mode,
                TargetViewId: draft.TargetViewId,
                ViewName: draft.ProposedViewName,
                ViewType: draft.ProposedViewType,
                ViewDescription: draft.ProposedViewDescription,
                TargetPackageId: draft.TargetPackageId,
                SuggestedModelRootName: draft.SuggestedModelRootName,
                SuggestedModelNotation: draft.SuggestedModelNotation,
                SuggestedPackageName: draft.SuggestedPackageName,
                Nodes: applyNodes,
                Edges: applyEdges));

        Assert.Equal(HttpStatusCode.OK, applyResp.StatusCode);
        var applied = (await applyResp.Content.ReadFromJsonAsync<ApplyAiDiagramResponse>(JsonOptions))!;

        Assert.Equal(7, applied.CreatedElements.Count); // Existing SAP ERP was NOT duplicated!
        Assert.Equal(8, applied.View.Nodes.Count);
        Assert.Equal(4, applied.View.Edges.Count);

        // Verify ParentNodeId hierarchy persisted cleanly (Pool -> Lane -> ServiceTask -> BoundaryEvent)
        var erpId = Guid.Parse("b3000000-0000-4000-8000-000000000014");
        Assert.Contains(applied.View.Nodes, n => n.ElementId == erpId);

        var poolEl = Assert.Single(applied.CreatedElements, e => e.Title == "Finanzabteilung");
        var laneEl = Assert.Single(applied.CreatedElements, e => e.Title == "Buchhaltung");
        var taskEl = Assert.Single(applied.CreatedElements, e => e.Title == "Rechnung buchen");
        var boundEl = Assert.Single(applied.CreatedElements, e => e.Title == "Timeout 2h");

        var poolNode = Assert.Single(applied.View.Nodes, n => n.ElementId == poolEl.Id);
        var laneNode = Assert.Single(applied.View.Nodes, n => n.ElementId == laneEl.Id);
        var taskNode = Assert.Single(applied.View.Nodes, n => n.ElementId == taskEl.Id);
        var boundNode = Assert.Single(applied.View.Nodes, n => n.ElementId == boundEl.Id);

        Assert.Null(poolNode.ParentNodeId);
        Assert.Equal(poolNode.Id, laneNode.ParentNodeId);
        Assert.Equal(laneNode.Id, taskNode.ParentNodeId);
        Assert.Equal(taskNode.Id, boundNode.ParentNodeId);
    }

    [Fact]
    public async Task ApplyDiagram_EmptyProjectAutoCreatesRootAndPackage_AndExtendViewPreservesExistingNodes()
    {
        var initialDraftJson = """
        {
          "viewName": "Kernarchitektur",
          "viewType": "ArchiMateLayered",
          "viewDescription": "Initiale Sicht",
          "elements": [
            { "action": "create", "tempId": "c1", "elementType": "ArchiMate_ApplicationComponent", "title": "Order Hub" }
          ],
          "relationships": []
        }
        """;

        var fakeClient = new FakeChatClient(initialDraftJson);
        using var factory = new TestWebApplicationFactory(fakeClient);
        var alice = await CreateAuthenticatedClientAsync(factory);

        var projResp = await alice.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Leeres KI Projekt", ""));
        var project = (await projResp.Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var gen1 = await (await alice.PostAsJsonAsync(
            $"/api/projects/{project.Id}/ai/generate-diagram",
            new GenerateAiDiagramRequest("Erstelle Order Hub", "createView", ModelNotations.ArchiMate)))
            .Content.ReadFromJsonAsync<AiDiagramDraftResponse>(JsonOptions);
        Assert.NotNull(gen1);
        Assert.Null(gen1!.TargetPackageId);

        var apply1Resp = await alice.PostAsJsonAsync(
            $"/api/projects/{project.Id}/ai/apply-diagram",
            new ApplyAiDiagramRequest(
                Mode: "createView",
                TargetViewId: null,
                ViewName: gen1.ProposedViewName,
                ViewType: gen1.ProposedViewType,
                ViewDescription: gen1.ProposedViewDescription,
                TargetPackageId: null,
                SuggestedModelRootName: gen1.SuggestedModelRootName,
                SuggestedModelNotation: gen1.SuggestedModelNotation,
                SuggestedPackageName: gen1.SuggestedPackageName,
                Nodes:
                [
                    new ApplyAiNodeRequest(
                        "c1", false, null, false, null, null, null,
                        ElementTypes.ArchiMateApplicationComponent, "Order Hub", "", "", 100, 100, 220, 100)
                ],
                Edges: []));

        Assert.Equal(HttpStatusCode.OK, apply1Resp.StatusCode);
        var applied1 = (await apply1Resp.Content.ReadFromJsonAsync<ApplyAiDiagramResponse>(JsonOptions))!;
        Assert.Single(applied1.CreatedModelRoots);
        Assert.Single(applied1.CreatedPackages);
        var orderHubEl = Assert.Single(applied1.CreatedElements);
        var orderHubNode = Assert.Single(applied1.View.Nodes);

        // Now extend that exact view with a new DataObject linked via Access
        var extendJson = $$"""
        {
          "viewName": "Kernarchitektur",
          "viewType": "ArchiMateLayered",
          "elements": [
            { "action": "reuse", "existingElementId": "{{orderHubEl.Id:D}}" },
            { "action": "create", "tempId": "d1", "elementType": "ArchiMate_DataObject", "title": "Bestelldaten" }
          ],
          "relationships": [
            { "sourceRef": "{{orderHubEl.Id:D}}", "targetRef": "d1", "relationshipType": "Access", "accessType": "ReadWrite", "name": "speichert" }
          ]
        }
        """;
        fakeClient.Enqueue(extendJson);

        var gen2 = await (await alice.PostAsJsonAsync(
            $"/api/projects/{project.Id}/ai/generate-diagram",
            new GenerateAiDiagramRequest(
                Prompt: "Ergänze Bestelldaten",
                Mode: "extendView",
                TargetViewId: applied1.View.Id)))
            .Content.ReadFromJsonAsync<AiDiagramDraftResponse>(JsonOptions);
        Assert.NotNull(gen2);

        var reusedOnView = Assert.Single(gen2!.Elements, e => e.ExistingElementId == orderHubEl.Id);
        Assert.True(reusedOnView.AlreadyOnTargetView);
        Assert.Equal(orderHubNode.Id, reusedOnView.ExistingViewNodeId);

        var apply2Resp = await alice.PostAsJsonAsync(
            $"/api/projects/{project.Id}/ai/apply-diagram",
            new ApplyAiDiagramRequest(
                Mode: "extendView",
                TargetViewId: applied1.View.Id,
                ViewName: gen2.ProposedViewName,
                ViewType: gen2.ProposedViewType,
                ViewDescription: gen2.ProposedViewDescription,
                TargetPackageId: gen2.TargetPackageId,
                SuggestedModelRootName: null,
                SuggestedModelNotation: null,
                SuggestedPackageName: null,
                Nodes:
                [
                    new ApplyAiNodeRequest(
                        reusedOnView.RefId, true, orderHubEl.Id, true, orderHubNode.Id, null, orderHubEl.PackageId,
                        orderHubEl.ElementType, orderHubEl.Title, "", "", 100, 100, 220, 100),
                    new ApplyAiNodeRequest(
                        "d1", false, null, false, null, null, gen2.TargetPackageId,
                        ElementTypes.ArchiMateDataObject, "Bestelldaten", "", "", 420, 100, 220, 90)
                ],
                Edges:
                [
                    new ApplyAiEdgeRequest(
                        "new-rel-1", false, null, false, reusedOnView.RefId, "d1",
                        RelationshipTypes.Access, "speichert", "", "right", "left", AccessTypes.ReadWrite)
                ]));

        Assert.Equal(HttpStatusCode.OK, apply2Resp.StatusCode);
        var applied2 = (await apply2Resp.Content.ReadFromJsonAsync<ApplyAiDiagramResponse>(JsonOptions))!;

        // Original node was preserved (total 2 nodes, only 1 newly created node and 1 newly created element)
        Assert.Equal(2, applied2.View.Nodes.Count);
        Assert.Single(applied2.CreatedViewNodes);
        Assert.Single(applied2.CreatedElements);
        Assert.Single(applied2.View.Edges);
    }

    [Fact]
    public async Task GenerateDiagramJob_StreamsThinkingAndProgress_AndCompletesAsynchronously()
    {
        var draftJson = """
        {
          "viewName": "Value Stream Test",
          "viewType": "ArchiMateLayered",
          "elements": [
            { "action": "reuse", "existingElementId": "30000000-0000-4000-8000-000000000001" },
            { "action": "create", "tempId": "vs-1", "elementType": "ArchiMate_ValueStream", "title": "Messdaten erfassen" }
          ],
          "relationships": [
            { "sourceRef": "30000000-0000-4000-8000-000000000001", "targetRef": "vs-1", "relationshipType": "Realization", "name": "realisiert" }
          ]
        }
        """;

        var fakeClient = new FakeChatClient(draftJson) { SimulatedThinking = "Prüfe bestehende GPM-Komponente und verknüpfe sie mit Value Stream..." };
        using var factory = new TestWebApplicationFactory(fakeClient);
        var alice = await CreateAuthenticatedClientAsync(factory);
        var projectId = await CreateProjectAndImportSampleAsync(alice, "gasportfolio-example.v1.json");

        var startResp = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/ai/generate-diagram/jobs",
            new GenerateAiDiagramRequest("Value Stream Messdaten mit GPM", "createView", ModelNotations.ArchiMate, ReasoningEffort: "low"));

        Assert.Equal(HttpStatusCode.Accepted, startResp.StatusCode);
        var job = (await startResp.Content.ReadFromJsonAsync<AiDiagramJobStatusResponse>(JsonOptions))!;
        Assert.NotEqual(Guid.Empty, job.JobId);

        for (var i = 0; i < 40 && job.Status is "queued" or "running"; i++)
        {
            await Task.Delay(50);
            var pollResp = await alice.GetAsync($"/api/projects/{projectId}/ai/generate-diagram/jobs/{job.JobId}");
            Assert.Equal(HttpStatusCode.OK, pollResp.StatusCode);
            job = (await pollResp.Content.ReadFromJsonAsync<AiDiagramJobStatusResponse>(JsonOptions))!;
        }

        Assert.Equal("completed", job.Status);
        Assert.NotNull(job.Result);
        Assert.Equal(1, job.Result!.Stats.ReusedElements);
        Assert.Equal(1, job.Result.Stats.NewElements);
        Assert.Contains("Prüfe bestehende GPM-Komponente", job.ThinkingPreview ?? "");
        Assert.NotEmpty(job.Steps);
        Assert.Contains(job.DiscoveredTitles, t => t.Contains("Gasportfoliomanagement") || t.Contains("Messdaten erfassen"));
    }

    [Fact]
    public async Task OptimizeLayoutJob_ResolvesCollisionsAndMissingNodes_AndBatchUpdatesViewLayout()
    {
        var fakeClient = new FakeChatClient();
        using var factory = new TestWebApplicationFactory(fakeClient);
        var alice = await CreateAuthenticatedClientAsync(factory);
        var projectId = await CreateProjectAndImportSampleAsync(alice, "gasportfolio-example.v1.json");

        var ws = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{projectId}/workspace", JsonOptions))!;
        var view = Assert.Single(ws.Views, v => v.Name == "Nach Medium");
        Assert.True(view.Nodes.Count >= 3);

        var n0 = view.Nodes[0].Id.ToString("D");
        var n1 = view.Nodes[1].Id.ToString("D");
        var e0 = view.Edges[0].Id.ToString("D");

        // Deliberately return a colliding cell (both n0 and n1 at row=0,col=0) and omit remaining nodes to verify collision & completeness guardrails
        var fakeLayoutJson = $$"""
        {
          "strategy": "layered-grid",
          "rationale": "Anwendungen in Zeile 0, Datenobjekte darunter.",
          "placements": [
            { "nodeId": "{{n0}}", "row": 0, "col": 0, "colSpan": 1 },
            { "nodeId": "{{n1}}", "row": 0, "col": 0, "colSpan": 1 }
          ],
          "edgeHandles": [
            { "edgeId": "{{e0}}", "sourceHandle": "right", "targetHandle": "left" }
          ]
        }
        """;
        fakeClient.Enqueue(fakeLayoutJson);

        var startResp = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/ai/optimize-layout/jobs",
            new OptimizeAiLayoutRequest(
                ViewType: view.ViewType,
                ViewName: view.Name,
                Nodes: view.Nodes.Select(n => new AiLayoutNodeInput(
                    n.Id.ToString("D"),
                    ws.Elements.Single(el => el.Id == n.ElementId).ElementType,
                    ws.Elements.Single(el => el.Id == n.ElementId).Title)).ToList(),
                Edges: view.Edges.Select(e => new AiLayoutEdgeInput(
                    e.Id.ToString("D"),
                    e.SourceNodeId!.Value.ToString("D"),
                    e.TargetNodeId!.Value.ToString("D"),
                    ws.Relationships.Single(r => r.Id == e.RelationshipId).RelationshipType)).ToList(),
                ReasoningEffort: "low"));

        Assert.Equal(HttpStatusCode.Accepted, startResp.StatusCode);
        var job = (await startResp.Content.ReadFromJsonAsync<AiLayoutJobStatusResponse>(JsonOptions))!;

        for (var i = 0; i < 40 && job.Status is "queued" or "running"; i++)
        {
            await Task.Delay(50);
            var pollResp = await alice.GetAsync($"/api/projects/{projectId}/ai/optimize-layout/jobs/{job.JobId}");
            Assert.Equal(HttpStatusCode.OK, pollResp.StatusCode);
            job = (await pollResp.Content.ReadFromJsonAsync<AiLayoutJobStatusResponse>(JsonOptions))!;
        }

        Assert.Equal("completed", job.Status);
        Assert.NotNull(job.Result);

        // Every node in the view MUST be placed with zero duplicate (row, col) cells
        Assert.Equal(view.Nodes.Count, job.Result!.Placements.Count);
        var uniqueCells = job.Result.Placements.Select(p => (p.Row, p.Col)).Distinct().Count();
        Assert.Equal(view.Nodes.Count, uniqueCells);

        // Now persist batch layout via PUT /views/{viewId}/layout and verify coordinates & handles persisted
        var batchResp = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/views/{view.Id}/layout",
            new BatchUpdateViewLayoutRequest(
                Nodes: view.Nodes.Select((n, i) => new BatchViewNodeLayoutItem(n.Id, 100 + i * 400, 120)).ToList(),
                Edges: [new BatchViewEdgeRoutingItem(view.Edges[0].Id, "right", "left", [])]));

        Assert.Equal(HttpStatusCode.OK, batchResp.StatusCode);
        var updatedView = (await batchResp.Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        Assert.Equal(100, updatedView.Nodes.Single(n => n.Id == view.Nodes[0].Id).X);
        Assert.Equal("right", updatedView.Edges.Single(e => e.Id == view.Edges[0].Id).SourceHandle);
        Assert.Equal("left", updatedView.Edges.Single(e => e.Id == view.Edges[0].Id).TargetHandle);
    }

    [Fact]
    public async Task GenerateAndApplyArchiMate_StripsNonBpmnParentRefId_AndConvertsUnlinkedHierarchyToComposition()
    {
        // Fake LLM mistakenly sets parentRefId on ArchiMate ValueStream stages (mirroring real-world LLM behavior):
        // - stage-1 has parentRefId = vs-main and NO explicit relationship -> must strip parentRefId AND add Composition
        // - stage-2 has parentRefId = vs-main AND an explicit Composition -> must strip parentRefId WITHOUT duplicating Composition
        var archiDraftJson = """
        {
          "viewName": "Value Stream Dynamische Energieabrechnung",
          "viewType": "ArchiMateStrategy",
          "viewDescription": "Value Stream mit Unterstufen",
          "elements": [
            { "action": "create", "tempId": "vs-main", "elementType": "ArchiMate_ValueStream", "title": "Dynamische Energieabrechnung" },
            { "action": "create", "tempId": "stage-1", "parentRefId": "vs-main", "elementType": "ArchiMate_ValueStream", "title": "Messdaten erfassen" },
            { "action": "create", "tempId": "stage-2", "parentRefId": "vs-main", "elementType": "ArchiMate_ValueStream", "title": "Tarife abrechnen" }
          ],
          "relationships": [
            { "sourceRef": "vs-main", "targetRef": "stage-2", "relationshipType": "Composition", "name": "umfasst" },
            { "sourceRef": "stage-1", "targetRef": "stage-2", "relationshipType": "Triggering" }
          ]
        }
        """;

        var fakeClient = new FakeChatClient(archiDraftJson);
        using var factory = new TestWebApplicationFactory(fakeClient);
        var alice = await CreateAuthenticatedClientAsync(factory);

        var projResp = await alice.PostAsJsonAsync("/api/projects", new CreateProjectRequest("ArchiMate ParentRef Guardrail Test", ""));
        var project = (await projResp.Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var genResp = await alice.PostAsJsonAsync(
            $"/api/projects/{project.Id}/ai/generate-diagram",
            new GenerateAiDiagramRequest(
                Prompt: "Erstelle einen Value Stream Dynamische Energieabrechnung mit Messdaten erfassen und Tarife abrechnen",
                Mode: "createView",
                Notation: ModelNotations.ArchiMate,
                ViewType: ViewTypes.ArchiMateStrategy));

        Assert.Equal(HttpStatusCode.OK, genResp.StatusCode);
        var draft = (await genResp.Content.ReadFromJsonAsync<AiDiagramDraftResponse>(JsonOptions))!;

        // System prompt for ArchiMate restricts parentRefId to visual containers and forbids Grouping membership edges
        Assert.Contains("`ArchiMate_Grouping`, `ArchiMate_Location`, `ArchiMate_Node` und `ArchiMate_Plateau`", fakeClient.LastPromptText);
        Assert.Contains("KEINE `Composition`- oder `Aggregation`-Beziehung von einem `ArchiMate_Grouping`", fakeClient.LastPromptText);
        Assert.Contains("\"parentRefId\": null", fakeClient.LastPromptText);

        // A ValueStream is no container: no ArchiMate element may retain a ParentRefId in the draft
        Assert.All(draft.Elements, el => Assert.Null(el.ParentRefId));

        // stage-1 was converted to Composition (vs-main -> stage-1); stage-2 kept its single explicit Composition
        Assert.Single(draft.Relationships, r =>
            r.SourceRefId == "vs-main" && r.TargetRefId == "stage-1" && r.RelationshipType == RelationshipTypes.Composition);
        Assert.Single(draft.Relationships, r =>
            r.SourceRefId == "vs-main" && r.TargetRefId == "stage-2" && r.RelationshipType == RelationshipTypes.Composition);

        // Even if a client sends a non-BPMN parentRefId directly to ApplyDraftAsync, the backend MUST reject/clear it
        var applyResp = await alice.PostAsJsonAsync(
            $"/api/projects/{project.Id}/ai/apply-diagram",
            new ApplyAiDiagramRequest(
                Mode: "createView",
                TargetViewId: null,
                ViewName: draft.ProposedViewName,
                ViewType: draft.ProposedViewType,
                ViewDescription: draft.ProposedViewDescription,
                TargetPackageId: draft.TargetPackageId,
                SuggestedModelRootName: draft.SuggestedModelRootName,
                SuggestedModelNotation: draft.SuggestedModelNotation,
                SuggestedPackageName: draft.SuggestedPackageName,
                Nodes:
                [
                    new ApplyAiNodeRequest("vs-main", false, null, false, null, null, null, ElementTypes.ArchiMateValueStream, "Dynamische Energieabrechnung", "", "", 100, 100, 220, 100),
                    new ApplyAiNodeRequest("stage-1", false, null, false, null, "vs-main", null, ElementTypes.ArchiMateValueStream, "Messdaten erfassen", "", "", 100, 280, 220, 100),
                    new ApplyAiNodeRequest("stage-2", false, null, false, null, "vs-main", null, ElementTypes.ArchiMateValueStream, "Tarife abrechnen", "", "", 400, 280, 220, 100)
                ],
                Edges: draft.Relationships.Select(r => new ApplyAiEdgeRequest(
                    r.RefId, r.IsExisting, r.ExistingRelationshipId, r.AlreadyOnTargetView,
                    r.SourceRefId, r.TargetRefId, r.RelationshipType, r.Name, r.Description, null, null)).ToList()));

        Assert.Equal(HttpStatusCode.OK, applyResp.StatusCode);
        var applied = (await applyResp.Content.ReadFromJsonAsync<ApplyAiDiagramResponse>(JsonOptions))!;
        Assert.Equal(3, applied.View.Nodes.Count);
        Assert.All(applied.View.Nodes, n => Assert.Null(n.ParentNodeId));
    }

    [Fact]
    public async Task GenerateArchiMate_GroupingMembers_AreNestedVisually_WithoutMembershipRelationships()
    {
        // - erp: parentRefId = grp AND a redundant Aggregation grp -> erp  -> keep nesting, drop the edge
        // - crm: no parentRefId but Composition grp -> crm (old prompt style) -> converted into nesting
        // - proc: Serving edge stays a regular relationship
        var archiDraftJson = """
        {
          "viewName": "Kernsysteme",
          "viewType": "ArchiMateLayered",
          "viewDescription": "",
          "elements": [
            { "action": "create", "tempId": "grp", "elementType": "ArchiMate_Grouping", "title": "Kernsysteme" },
            { "action": "create", "tempId": "erp", "parentRefId": "grp", "elementType": "ArchiMate_ApplicationComponent", "title": "ERP" },
            { "action": "create", "tempId": "crm", "elementType": "ArchiMate_ApplicationComponent", "title": "CRM" },
            { "action": "create", "tempId": "proc", "elementType": "ArchiMate_BusinessProcess", "title": "Verkauf" }
          ],
          "relationships": [
            { "sourceRef": "grp", "targetRef": "erp", "relationshipType": "Aggregation" },
            { "sourceRef": "grp", "targetRef": "crm", "relationshipType": "Composition" },
            { "sourceRef": "crm", "targetRef": "proc", "relationshipType": "Serving" }
          ]
        }
        """;

        var fakeClient = new FakeChatClient(archiDraftJson);
        using var factory = new TestWebApplicationFactory(fakeClient);
        var alice = await CreateAuthenticatedClientAsync(factory);

        var projResp = await alice.PostAsJsonAsync("/api/projects", new CreateProjectRequest("ArchiMate Grouping Nesting Test", ""));
        var project = (await projResp.Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var genResp = await alice.PostAsJsonAsync(
            $"/api/projects/{project.Id}/ai/generate-diagram",
            new GenerateAiDiagramRequest(
                Prompt: "Zeige ERP und CRM als Kernsysteme gruppiert",
                Mode: "createView",
                Notation: ModelNotations.ArchiMate,
                ViewType: ViewTypes.ArchiMateLayered));

        Assert.Equal(HttpStatusCode.OK, genResp.StatusCode);
        var draft = (await genResp.Content.ReadFromJsonAsync<AiDiagramDraftResponse>(JsonOptions))!;

        Assert.Equal("grp", draft.Elements.Single(e => e.RefId == "erp").ParentRefId);
        Assert.Equal("grp", draft.Elements.Single(e => e.RefId == "crm").ParentRefId);
        Assert.Null(draft.Elements.Single(e => e.RefId == "proc").ParentRefId);

        Assert.DoesNotContain(draft.Relationships, r => r.SourceRefId == "grp");
        Assert.Single(draft.Relationships, r =>
            r.SourceRefId == "crm" && r.TargetRefId == "proc" && r.RelationshipType == RelationshipTypes.Serving);

        // Visual nesting never becomes a structural parent: the grouped nodes stay top-level on apply
        var applyResp = await alice.PostAsJsonAsync(
            $"/api/projects/{project.Id}/ai/apply-diagram",
            new ApplyAiDiagramRequest(
                Mode: "createView",
                TargetViewId: null,
                ViewName: draft.ProposedViewName,
                ViewType: draft.ProposedViewType,
                ViewDescription: draft.ProposedViewDescription,
                TargetPackageId: draft.TargetPackageId,
                SuggestedModelRootName: draft.SuggestedModelRootName,
                SuggestedModelNotation: draft.SuggestedModelNotation,
                SuggestedPackageName: draft.SuggestedPackageName,
                Nodes:
                [
                    new ApplyAiNodeRequest("grp", false, null, false, null, null, null, ElementTypes.ArchiMateGrouping, "Kernsysteme", "", "", 80, 80, 720, 260),
                    new ApplyAiNodeRequest("erp", false, null, false, null, "grp", null, ElementTypes.ArchiMateApplicationComponent, "ERP", "", "", 120, 140, 280, 140),
                    new ApplyAiNodeRequest("crm", false, null, false, null, "grp", null, ElementTypes.ArchiMateApplicationComponent, "CRM", "", "", 480, 140, 280, 140),
                    new ApplyAiNodeRequest("proc", false, null, false, null, null, null, ElementTypes.ArchiMateBusinessProcess, "Verkauf", "", "", 480, 460, 280, 140)
                ],
                Edges: draft.Relationships.Select(r => new ApplyAiEdgeRequest(
                    r.RefId, r.IsExisting, r.ExistingRelationshipId, r.AlreadyOnTargetView,
                    r.SourceRefId, r.TargetRefId, r.RelationshipType, r.Name, r.Description, null, null)).ToList()));

        Assert.Equal(HttpStatusCode.OK, applyResp.StatusCode);
        var applied = (await applyResp.Content.ReadFromJsonAsync<ApplyAiDiagramResponse>(JsonOptions))!;
        Assert.Equal(4, applied.View.Nodes.Count);
        Assert.All(applied.View.Nodes, n => Assert.Null(n.ParentNodeId));
        Assert.Single(applied.View.Edges);
    }

    private sealed class FakeChatClient : IChatClient
    {
        private readonly Queue<string> _responses = new();

        public int CallCount { get; private set; }
        public string LastPromptText { get; private set; } = string.Empty;
        public string? SimulatedThinking { get; set; }

        public FakeChatClient(params string[] responses)
        {
            foreach (var r in responses)
            {
                _responses.Enqueue(r);
            }
        }

        public void Enqueue(string response) => _responses.Enqueue(response);

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            LastPromptText = string.Join("\n", messages.Select(m => m.Text));
            var next = _responses.Count > 0 ? _responses.Dequeue() : "{}";
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, next)));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            if (!string.IsNullOrEmpty(SimulatedThinking))
            {
                yield return new ChatResponseUpdate
                {
                    Role = ChatRole.Assistant,
                    Contents = [new TextReasoningContent(SimulatedThinking)]
                };
            }
            var resp = await GetResponseAsync(messages, options, cancellationToken);
            yield return new ChatResponseUpdate(ChatRole.Assistant, resp.Text);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceKey is null && serviceType == typeof(IChatClient) ? this : null;

        public void Dispose()
        {
        }
    }
}
