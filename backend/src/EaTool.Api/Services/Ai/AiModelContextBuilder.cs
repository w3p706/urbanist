using System.Text;
using System.Text.RegularExpressions;
using EaTool.Api.Domain;
using EaTool.Api.Contracts;

namespace EaTool.Api.Services.Ai;

public sealed record AiProjectSnapshot(
    Guid ProjectId,
    string ProjectName,
    IReadOnlyList<ModelRoot> ModelRoots,
    IReadOnlyList<Package> Packages,
    IReadOnlyList<ModelElement> Elements,
    IReadOnlyList<ModelRelationship> Relationships,
    DiagramView? ActiveView,
    IReadOnlyDictionary<Guid, string> PackagePaths,
    ViewpointDto? ActiveViewpoint = null);

public sealed class AiModelContextBuilder
{
    private const int FullCatalogThreshold = 450;
    private const int MaxCatalogElements = 450;
    private const int MaxCatalogRelationships = 350;

    private static readonly Regex TokenRegex = new(@"[\p{L}\p{N}_]+", RegexOptions.Compiled);

    public static string InferNotationFromViewType(string? viewType)
    {
        if (string.IsNullOrWhiteSpace(viewType))
        {
            return ModelNotations.ArchiMate;
        }

        if (viewType.StartsWith("Uml", StringComparison.Ordinal))
        {
            return ModelNotations.Uml;
        }

        if (viewType.StartsWith("Bpmn", StringComparison.Ordinal))
        {
            return ModelNotations.Bpmn;
        }

        return ModelNotations.ArchiMate;
    }

    public static string DefaultViewTypeForNotation(string notation) => notation switch
    {
        ModelNotations.Uml => ViewTypes.UmlClass,
        ModelNotations.Bpmn => ViewTypes.BpmnCollaboration,
        _ => ViewTypes.ArchiMateLayered
    };

    public static IReadOnlyList<string> GetViewTypesForNotation(string notation) => notation switch
    {
        ModelNotations.Uml =>
        [
            ViewTypes.UmlClass, ViewTypes.UmlObject, ViewTypes.UmlComponent,
            ViewTypes.UmlCompositeStructure, ViewTypes.UmlDeployment, ViewTypes.UmlPackage, ViewTypes.UmlProfile,
            ViewTypes.UmlUseCase, ViewTypes.UmlActivity, ViewTypes.UmlStateMachine,
            ViewTypes.UmlSequence, ViewTypes.UmlCommunication, ViewTypes.UmlInteractionOverview, ViewTypes.UmlTiming
        ],
        ModelNotations.Bpmn =>
        [
            ViewTypes.BpmnProcess, ViewTypes.BpmnCollaboration
        ],
        _ =>
        [
            ViewTypes.ArchiMateLayered, ViewTypes.ArchiMateApplication, ViewTypes.ArchiMateBusiness,
            ViewTypes.ArchiMateTechnology, ViewTypes.ArchiMateStrategy, ViewTypes.ArchiMateMotivation,
            ViewTypes.ArchiMateImplementationMigration
        ]
    };

    public string BuildSystemPrompt(string notation, string? requestedViewType, bool reuseOnly, string mode)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Du bist ein hochpräziser Enterprise-Architecture- und Modellierungs-Assistent für Urbanist.");
        sb.AppendLine("Deine Aufgabe ist es, aus einer natürlichsprachlichen Textbeschreibung ein syntaktisch und semantisch normgerechtes Diagramm-Modell als striktes JSON zu erzeugen.");
        sb.AppendLine();
        sb.AppendLine("## OBERSTE REGEL: REUSE-FIRST (Wiederverwendung bestehender Modellelemente)");
        sb.AppendLine("1. Prüfe JEDES im Nutzertext erwähnte System, Objekt, Prozessschritt, Rolle, Komponente oder Akteur ZUERST gegen die übergebene Liste `EXISTING_ELEMENTS`.");
        sb.AppendLine("2. Wenn ein passendes Element bereits im Modell existiert (per Titel, Alias, Abkürzung oder eindeutigem Synonym), MUSST du `\"action\": \"reuse\"` und dessen exakte `existingElementId` verwenden, statt ein neues Element anzulegen!");
        sb.AppendLine("3. Auch notationsübergreifende Wiederverwendung ist ausdrücklich erwünscht (z. B. wenn ein BPMN-ServiceTask von einer bestehenden `ArchiMate_ApplicationComponent` oder `UML_Component` unterstützt wird).");
        if (reuseOnly)
        {
            sb.AppendLine("4. STRIKTER BESTANDSMODUS AKTIV: Du darfst KEINE neuen Elemente anlegen (`\"action\": \"create\"` ist VERBOTEN). Verwende ausschliesslich Elemente aus `EXISTING_ELEMENTS`!");
        }
        else
        {
            sb.AppendLine("4. Nur für Konzepte, die wirklich noch NICHT in `EXISTING_ELEMENTS` vorkommen, verwende `\"action\": \"create\"` mit einer eindeutigen `tempId` (z. B. `\"new-1\"`, `\"new-2\"`).");
        }

        if (mode == "extendView")
        {
            sb.AppendLine("5. MODUS `extendView`: Die aktive View enthält bereits Elemente (`ACTIVE_VIEW_ELEMENTS`). Füge bestehende View-Elemente nur als `reuse` hinzu, wenn neue Beziehungen zu ihnen erstellt werden sollen, und ergänze die vom Nutzer gewünschten neuen oder weiteren bestehenden Elemente.");
        }

        sb.AppendLine();
        AppendNotationRules(sb, notation, requestedViewType);
        sb.AppendLine();
        AppendJsonOutputContract(sb, notation, requestedViewType);

        return sb.ToString();
    }

    public string BuildUserPrompt(
        AiProjectSnapshot snapshot,
        string userText,
        string notation,
        string? requestedViewType,
        string? requestedViewName,
        Guid? targetPackageId,
        string mode,
        IReadOnlySet<Guid>? editablePackageIds = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Workspace: {snapshot.ProjectName}");
        sb.AppendLine($"Modus: {mode}");
        sb.AppendLine($"Ziel-Notation: {notation}");
        sb.AppendLine($"Gewünschter ViewType: {(string.IsNullOrWhiteSpace(requestedViewType) ? "AUTO (passend zur Ziel-Notation wählen)" : requestedViewType)}");
        if (!string.IsNullOrWhiteSpace(requestedViewName))
        {
            sb.AppendLine($"Gewünschter View-Name: {requestedViewName}");
        }

        if (targetPackageId.HasValue && snapshot.PackagePaths.TryGetValue(targetPackageId.Value, out var pkgPath))
        {
            sb.AppendLine($"Ziel-Package: {targetPackageId.Value:D} ({pkgPath})");
        }

        sb.AppendLine();
        sb.AppendLine("### NUTZERTEXT / ANFORDERUNG:");
        sb.AppendLine(userText.Trim());
        sb.AppendLine();

        // Packages catalog
        var promptPackages = editablePackageIds is null
            ? snapshot.Packages
            : snapshot.Packages.Where(p => editablePackageIds.Contains(p.Id)).ToList();
        if (promptPackages.Count > 0)
        {
            sb.AppendLine("### PACKAGES (packageId | pfad):");
            foreach (var pkg in promptPackages.Take(100))
            {
                var path = snapshot.PackagePaths.TryGetValue(pkg.Id, out var p) ? p : pkg.Name;
                sb.AppendLine($"- {pkg.Id:D} | {path}");
            }
            sb.AppendLine();
        }

        // Active View elements when extending
        var activeViewElementIds = new HashSet<Guid>();
        if (snapshot.ActiveView is not null)
        {
            sb.AppendLine($"### AKTIVE VIEW: \"{snapshot.ActiveView.Name}\" (viewType={snapshot.ActiveView.ViewType})");
            if (snapshot.ActiveViewpoint is not null)
                sb.AppendLine(ViewpointService.PromptContext(snapshot.ActiveViewpoint));
            var elById = snapshot.Elements.ToDictionary(e => e.Id);
            foreach (var node in snapshot.ActiveView.Nodes)
            {
                activeViewElementIds.Add(node.ElementId);
                if (elById.TryGetValue(node.ElementId, out var el))
                {
                    var aliasPart = string.IsNullOrWhiteSpace(el.Alias) ? "" : $" [Alias: {el.Alias}]";
                    sb.AppendLine($"- {el.Id:D} | {el.ElementType} | {el.Title}{aliasPart}");
                }
            }
            sb.AppendLine();
        }

        // Select elements for catalog
        var selectedElements = SelectCatalogElements(snapshot, userText, notation, activeViewElementIds);
        var selectedIds = selectedElements.Select(e => e.Id).ToHashSet();

        sb.AppendLine($"### EXISTING_ELEMENTS ({selectedElements.Count} von {snapshot.Elements.Count} Elementen im Workspace):");
        if (selectedElements.Count == 0)
        {
            sb.AppendLine("(Der Workspace enthält noch keine Elemente.)");
        }
        else
        {
            foreach (var el in selectedElements)
            {
                var pkg = snapshot.PackagePaths.TryGetValue(el.PackageId, out var pp) ? pp : "";
                var aliasPart = string.IsNullOrWhiteSpace(el.Alias) ? "" : $" | alias={el.Alias}";
                var stereoPart = string.IsNullOrWhiteSpace(el.Stereotype) ? "" : $" | stereo={el.Stereotype}";
                var descPart = string.IsNullOrWhiteSpace(el.Description)
                    ? ""
                    : $" | desc={Truncate(el.Description, 70)}";
                sb.AppendLine($"- {el.Id:D} | {el.ElementType} | {el.Title}{aliasPart}{stereoPart} | pkg={pkg}{descPart}");
            }
        }
        sb.AppendLine();

        var relevantRelationships = snapshot.Relationships
            .Where(relationship =>
                (relationship.SourceElementId is not { } source || selectedIds.Contains(source)) &&
                (relationship.TargetElementId is not { } target || selectedIds.Contains(target)))
            .Take(MaxCatalogRelationships)
            .ToList();

        if (relevantRelationships.Count > 0)
        {
            var relationshipsById = snapshot.Relationships.ToDictionary(relationship => relationship.Id);
            var titles = snapshot.Elements.ToDictionary(element => element.Id, element => element.Title);
            string DescribeEndpoint(Guid? elementId, Guid? relationshipId, int depth = 0)
            {
                if (elementId is { } element)
                    return depth == 0 ? $"{element:D}" : titles.GetValueOrDefault(element) ?? $"{element:D}";
                if (relationshipId is not { } id || depth >= 16 || !relationshipsById.TryGetValue(id, out var relationship))
                    return $"{relationshipId:D}";
                var source = DescribeEndpoint(relationship.SourceElementId, relationship.SourceRelationshipId, depth + 1);
                var target = DescribeEndpoint(relationship.TargetElementId, relationship.TargetRelationshipId, depth + 1);
                return $"(Beziehung {relationship.RelationshipType}: {source} → {target}, {id:D})";
            }

            sb.AppendLine($"### EXISTING_RELATIONSHIPS ({relevantRelationships.Count}):");
            foreach (var rel in relevantRelationships)
            {
                var namePart = string.IsNullOrWhiteSpace(rel.Name) ? "" : $" \"{rel.Name}\"";
                var source = DescribeEndpoint(rel.SourceElementId, rel.SourceRelationshipId);
                var target = DescribeEndpoint(rel.TargetElementId, rel.TargetRelationshipId);
                sb.AppendLine($"- {rel.Id:D} | {source} --[{rel.RelationshipType}{namePart}]--> {target}");
            }
            sb.AppendLine();
        }

        sb.AppendLine("Antworte AUSSCHLIESSLICH mit einem validen JSON-Objekt gemäss dem vorgegebenen Schema (kein Markdown-Text ausserhalb des JSON).");
        return sb.ToString();
    }

    private static IReadOnlyList<ModelElement> SelectCatalogElements(
        AiProjectSnapshot snapshot,
        string userText,
        string notation,
        HashSet<Guid> activeViewElementIds)
    {
        if (snapshot.Elements.Count == 0)
        {
            return Array.Empty<ModelElement>();
        }

        var tokens = TokenRegex.Matches(userText.ToLowerInvariant())
            .Select(m => m.Value)
            .Where(t => t.Length >= 2)
            .Distinct()
            .ToList();

        var promptLower = userText.ToLowerInvariant();
        var scored = new List<(ModelElement Element, int Score)>(snapshot.Elements.Count);

        foreach (var el in snapshot.Elements)
        {
            var score = 0;
            if (activeViewElementIds.Contains(el.Id))
            {
                score += 1000;
            }

            var titleLower = el.Title.ToLowerInvariant();
            var aliasLower = el.Alias.ToLowerInvariant();
            var descLower = el.Description.ToLowerInvariant();

            if (!string.IsNullOrWhiteSpace(titleLower) && promptLower.Contains(titleLower, StringComparison.Ordinal))
            {
                score += 300;
            }

            if (!string.IsNullOrWhiteSpace(aliasLower) && aliasLower.Length >= 2 &&
                promptLower.Contains(aliasLower, StringComparison.Ordinal))
            {
                score += 260;
            }

            foreach (var token in tokens)
            {
                if (titleLower.Contains(token, StringComparison.Ordinal))
                {
                    score += 45;
                }
                else if (!string.IsNullOrWhiteSpace(aliasLower) && aliasLower.Contains(token, StringComparison.Ordinal))
                {
                    score += 40;
                }
                else if (descLower.Contains(token, StringComparison.Ordinal))
                {
                    score += 12;
                }
            }

            if (MatchesNotation(el.ElementType, notation))
            {
                score += 15;
            }

            scored.Add((el, score));
        }

        if (snapshot.Elements.Count <= FullCatalogThreshold)
        {
            return scored
                .OrderByDescending(s => s.Score)
                .ThenBy(s => s.Element.Title, StringComparer.OrdinalIgnoreCase)
                .Select(s => s.Element)
                .ToList();
        }

        // Large project (>450 elements): take top 320 + 1-hop neighbors up to MaxCatalogElements
        var topCore = scored
            .OrderByDescending(s => s.Score)
            .ThenBy(s => s.Element.Title, StringComparer.OrdinalIgnoreCase)
            .Take(320)
            .Select(s => s.Element)
            .ToList();

        var includedIds = topCore.Select(e => e.Id).ToHashSet();
        var elById = snapshot.Elements.ToDictionary(e => e.Id);
        var result = new List<ModelElement>(topCore);

        foreach (var rel in snapshot.Relationships)
        {
            if (result.Count >= MaxCatalogElements)
            {
                break;
            }

            if (!rel.IsElementToElement()) continue;
            if (includedIds.Contains(rel.SourceElementId!.Value) &&
                !includedIds.Contains(rel.TargetElementId!.Value) &&
                elById.TryGetValue(rel.TargetElementId!.Value, out var target))
            {
                includedIds.Add(target.Id);
                result.Add(target);
            }
            else if (includedIds.Contains(rel.TargetElementId!.Value) &&
                     !includedIds.Contains(rel.SourceElementId!.Value) &&
                     elById.TryGetValue(rel.SourceElementId!.Value, out var source))
            {
                includedIds.Add(source.Id);
                result.Add(source);
            }
        }

        return result;
    }

    private static bool MatchesNotation(string elementType, string notation) => notation switch
    {
        ModelNotations.Uml => elementType.StartsWith("UML_", StringComparison.Ordinal),
        ModelNotations.Bpmn => elementType.StartsWith("BPMN_", StringComparison.Ordinal),
        _ => elementType.StartsWith("ArchiMate_", StringComparison.Ordinal)
    };

    private static void AppendNotationRules(StringBuilder sb, string notation, string? requestedViewType)
    {
        if (notation == ModelNotations.Bpmn)
        {
            sb.AppendLine("## NOTATION: OMG BPMN 2.0.2");
            sb.AppendLine($"Erlaubte ViewTypes: {string.Join(", ", GetViewTypesForNotation(ModelNotations.Bpmn))}");
            sb.AppendLine("Erlaubte BPMN ElementTypes:");
            sb.AppendLine("- Swimlanes: BPMN_Pool (bpmnIsExpanded=true für White-Box-Pool, false für Black-Box-Pool), BPMN_Lane");
            sb.AppendLine("- Events: BPMN_StartEvent, BPMN_IntermediateCatchEvent, BPMN_IntermediateThrowEvent, BPMN_BoundaryEvent, BPMN_EndEvent");
            sb.AppendLine("- Activities: BPMN_Task, BPMN_UserTask, BPMN_ServiceTask, BPMN_ScriptTask, BPMN_SendTask, BPMN_ReceiveTask, BPMN_ManualTask, BPMN_BusinessRuleTask, BPMN_SubProcess, BPMN_EventSubProcess, BPMN_Transaction, BPMN_CallActivity");
            sb.AppendLine("- Gateways: BPMN_ExclusiveGateway, BPMN_ParallelGateway, BPMN_InclusiveGateway, BPMN_EventBasedGateway, BPMN_ComplexGateway");
            sb.AppendLine("- Data & Artifacts: BPMN_DataObject, BPMN_DataInput, BPMN_DataOutput, BPMN_DataStore, BPMN_TextAnnotation, BPMN_Group");
            sb.AppendLine();
            sb.AppendLine("WICHTIGE BPMN-2.0.2-REGELN:");
            sb.AppendLine("- Nutze `parentRefId` für echtes Containment: `BPMN_Lane` hat als `parentRefId` seinen `BPMN_Pool`; Flow-Elemente (Events, Tasks, Gateways, DataObjects) in einer Lane haben die `refId` der `BPMN_Lane` (oder direkt des White-Box-`BPMN_Pool`) als `parentRefId`.");
            sb.AppendLine("- Ein `BPMN_BoundaryEvent` MUSS eine Activity (Task/SubProcess/CallActivity) als `parentRefId` haben.");
            sb.AppendLine("- `SequenceFlow` darf NUR Flow-Elemente INNERHALB desselben Pools verbinden (StartEvent/Task/Gateway/IntermediateEvent -> Task/Gateway/IntermediateEvent/EndEvent).");
            sb.AppendLine("- `MessageFlow` verbindet Teilnehmer ZWISCHEN verschiedenen Pools (z. B. Black-Box-Pool -> StartEvent/ReceiveTask oder SendTask/EndEvent -> Black-Box-Pool).");
            sb.AppendLine("- `DataAssociation` verbindet DataObject/DataStore/DataInput/DataOutput mit Activities/Events.");
            sb.AppendLine("- `Association` verbindet TextAnnotation/Group mit Elementen.");
            sb.AppendLine("- Bei `SequenceFlow` an einem Gateway: Entweder `isDefaultFlow: true` (ohne `conditionExpression`) ODER `conditionExpression` setzen, niemals beides zugleich!");
            sb.AppendLine("- Erlaubte `bpmnEventDefinition`: None, Message, Timer, Error, Escalation, Cancel, Compensation, Conditional, Link, Signal, Terminate, Multiple, ParallelMultiple (jeweils passend zum Event-Typ).");
            sb.AppendLine("- Wenn bestehende `ArchiMate_ApplicationComponent` oder `UML_Component` Systeme aus `EXISTING_ELEMENTS` einen `BPMN_ServiceTask`/`BPMN_UserTask` ausführen, kannst du sie wiederverwenden (top-level ohne Pool-parentRefId) und per `Serving` mit dem Task verbinden!");
            return;
        }

        if (notation == ModelNotations.Uml)
        {
            sb.AppendLine("## NOTATION: OMG UML 2.5.1");
            sb.AppendLine($"Erlaubte ViewTypes: {string.Join(", ", GetViewTypesForNotation(ModelNotations.Uml))}");
            sb.AppendLine("Erlaubte UML ElementTypes:");
            sb.AppendLine("- Class & Structure: UML_Class, UML_AbstractClass, UML_Interface, UML_Enumeration, UML_DataType, UML_PrimitiveType, UML_Signal, UML_AssociationClass, UML_Object, UML_Collaboration");
            sb.AppendLine("- Component & Composite: UML_Component, UML_Port, UML_Part, UML_Subsystem, UML_InformationItem");
            sb.AppendLine("- Deployment: UML_Node, UML_Device, UML_ExecutionEnvironment, UML_Artifact, UML_DeploymentSpecification");
            sb.AppendLine("- Package & Profile: UML_Package, UML_Model, UML_Profile, UML_Stereotype, UML_Metaclass");
            sb.AppendLine("- Use Case: UML_Actor, UML_UseCase, UML_SystemBoundary");
            sb.AppendLine("- Activity: UML_Activity, UML_Action, UML_InitialNode, UML_ActivityFinalNode, UML_FlowFinalNode, UML_DecisionMergeNode, UML_ForkJoinNode, UML_ObjectNode, UML_ActivityPartition");
            sb.AppendLine("- State Machine: UML_StateMachine, UML_State, UML_InitialPseudostate, UML_FinalState, UML_ChoicePseudostate, UML_HistoryPseudostate");
            sb.AppendLine("- Interaction / Sequence: UML_Interaction, UML_Lifeline, UML_ExecutionSpecification, UML_CombinedFragment, UML_InteractionUse, UML_StateInvariant, UML_DurationConstraint");
            sb.AppendLine("- Common: UML_Note, UML_Constraint");
            sb.AppendLine();
            sb.AppendLine("WICHTIGE UML-2.5.1-REGELN:");
            sb.AppendLine("- Erlaubte Beziehungstypen: Association, Aggregation, Composition, Generalization, InterfaceRealization, Realization, Dependency, Usage, Abstraction, Substitution, Trace, Connector, CommunicationPath, Deployment, Manifestation, PackageImport, PackageMerge, ProfileApplication, Extension, Include, Extend, ControlFlow, ObjectFlow, Transition, SyncMessage, AsyncMessage, ReplyMessage, CreateMessage, DestroyMessage, Anchor.");
            sb.AppendLine("- `Generalization`: Unterklasse (source) -> Oberklasse (target).");
            sb.AppendLine("- `InterfaceRealization`: Klasse/Komponente (source) -> `UML_Interface` (target).");
            sb.AppendLine("- `Include` / `Extend`: Nur zwischen `UML_UseCase` und `UML_UseCase`. `UML_Actor` -> `UML_UseCase` nutzt `Association`.");
            sb.AppendLine("- `SyncMessage`, `AsyncMessage`, `ReplyMessage`, `CreateMessage`, `DestroyMessage`: Zwischen `UML_Lifeline` (oder `UML_Actor` in Sequenzdiagrammen -> nutze bevorzugt `UML_Lifeline` für alle Teilnehmer im `UmlSequence`-Diagramm).");
            sb.AppendLine("- Befülle bei `UML_Class`, `UML_AbstractClass`, `UML_Interface`, `UML_Enumeration` nach Möglichkeit sinnvolle `attributes` (z. B. `\"- id: UUID\"`) und `operations` (z. B. `\"+ calculate(): decimal\"`) sowie `sourceMultiplicity` / `targetMultiplicity` (nur bei Association, Aggregation, Composition, Connector, CommunicationPath).");
            sb.AppendLine("- WICHTIG: Verwende bei UML KEIN `parentRefId` (immer `null` bzw. weglassen). UML-Knoten werden nicht als visuelle Container verschachtelt – bilde Zugehörigkeiten immer als explizite Beziehungen (`Composition`, `Aggregation`, `Dependency`, `PackageImport` usw.) ab.");
            if (!string.IsNullOrWhiteSpace(requestedViewType))
            {
                sb.AppendLine($"- Verwende genau den gewünschten Diagrammtyp `{requestedViewType}` und wähle dafür typische UML-Elementtypen.");
            }
            return;
        }

        // Default: ArchiMate 3.2
        sb.AppendLine("## NOTATION: ArchiMate 3.2");
        sb.AppendLine($"Erlaubte ViewTypes: {string.Join(", ", GetViewTypesForNotation(ModelNotations.ArchiMate))}");
        sb.AppendLine("Erlaubte ArchiMate ElementTypes:");
        sb.AppendLine("- Strategy: ArchiMate_Resource, ArchiMate_Capability, ArchiMate_ValueStream, ArchiMate_CourseOfAction");
        sb.AppendLine("- Business: ArchiMate_BusinessActor, ArchiMate_BusinessRole, ArchiMate_BusinessCollaboration, ArchiMate_BusinessInterface, ArchiMate_BusinessProcess, ArchiMate_BusinessFunction, ArchiMate_BusinessInteraction, ArchiMate_BusinessEvent, ArchiMate_BusinessService, ArchiMate_BusinessObject, ArchiMate_Contract, ArchiMate_Representation, ArchiMate_Product");
        sb.AppendLine("- Application: ArchiMate_ApplicationComponent, ArchiMate_ApplicationCollaboration, ArchiMate_ApplicationInterface, ArchiMate_ApplicationFunction, ArchiMate_ApplicationInteraction, ArchiMate_ApplicationProcess, ArchiMate_ApplicationEvent, ArchiMate_ApplicationService, ArchiMate_DataObject");
        sb.AppendLine("- Technology & Physical: ArchiMate_Node, ArchiMate_Device, ArchiMate_SystemSoftware, ArchiMate_TechnologyCollaboration, ArchiMate_TechnologyInterface, ArchiMate_Path, ArchiMate_CommunicationNetwork, ArchiMate_TechnologyFunction, ArchiMate_TechnologyProcess, ArchiMate_TechnologyInteraction, ArchiMate_TechnologyEvent, ArchiMate_TechnologyService, ArchiMate_Artifact, ArchiMate_Equipment, ArchiMate_Facility, ArchiMate_DistributionNetwork, ArchiMate_Material");
        sb.AppendLine("- Motivation: ArchiMate_Stakeholder, ArchiMate_Driver, ArchiMate_Assessment, ArchiMate_Goal, ArchiMate_Outcome, ArchiMate_Principle, ArchiMate_Requirement, ArchiMate_Constraint, ArchiMate_Meaning, ArchiMate_Value");
        sb.AppendLine("- Implementation & Migration: ArchiMate_WorkPackage, ArchiMate_Deliverable, ArchiMate_ImplementationEvent, ArchiMate_Plateau, ArchiMate_Gap");
        sb.AppendLine("- Beziehungskonnektoren: ArchiMate_AndJunction und ArchiMate_OrJunction (Titel optional). Alle Kettenbeziehungen müssen denselben Typ haben. Dieser Typ muss für jedes verbundene Quelle-Ziel-Paar direkt erlaubt sein. Aggregation oder Composition von Plateau, Grouping oder Location zählt als Zugehörigkeit.");
        sb.AppendLine("- Composite: ArchiMate_Grouping, ArchiMate_Location");
        sb.AppendLine();
        sb.AppendLine("WICHTIGE ARCHIMATE-3.2-RICHTUNGSREGELN:");
        sb.AppendLine("- Erlaubte Beziehungstypen (nur diese 11!): Composition, Aggregation, Assignment, Realization, Serving, Access, Influence, Triggering, Flow, Specialization, Association.");
        sb.AppendLine("- `Serving`: Dienstanbieter (unten) -> Dienstnutzer (oben), z. B. ApplicationService -> BusinessProcess oder ApplicationComponent -> ApplicationComponent.");
        sb.AppendLine("- `Realization`: Konkreteres Element (unten) -> abstrakteres Element (oben), z. B. ApplicationComponent -> ApplicationService, DataObject -> BusinessObject, Artifact -> DataObject.");
        sb.AppendLine("- `Assignment`: Active Structure -> Behavior, z. B. BusinessRole -> BusinessProcess, ApplicationComponent -> ApplicationFunction.");
        sb.AppendLine("- `Access`: Behavior / Active Structure -> Passive Structure (BusinessObject / DataObject / Artifact), optional `accessType`: Access | Read | Write | ReadWrite.");
        sb.AppendLine("- `Flow` / `Triggering`: Datenfluss bzw. zeitliche/kausale Auslösung zwischen aktiven Struktur- oder Verhaltenselementen.");
        sb.AppendLine("- `Influence`: Quelle -> Motivationselement (Goal, Requirement, Principle, Driver, Outcome), optional `influenceModifier` wie \"+\", \"++\", \"-\".");
        sb.AppendLine("- Container: Lege Elemente über `parentRefId` (refId/tempId des Containers) optisch in einen Container. Erlaubte Container sind NUR `ArchiMate_Grouping`, `ArchiMate_Location`, `ArchiMate_Node` und `ArchiMate_Plateau`; bei allen anderen Elementen ist `parentRefId` immer `null`.");
        sb.AppendLine("- WICHTIG: Ziehe KEINE `Composition`- oder `Aggregation`-Beziehung von einem `ArchiMate_Grouping` zu den Elementen, die darin liegen – die Verschachtelung zeigt die Zugehörigkeit bereits. Verbinde ein Grouping nur dann mit Beziehungen, wenn es fachlich nötig ist.");
        sb.AppendLine("- Hierarchien ohne Container (z. B. übergeordneter ValueStream -> Teil-ValueStreams, Capability -> Teil-Capabilities) bildest du über explizite `Composition`- oder `Aggregation`-Beziehungen ab, nicht über `parentRefId`.");
        if (!string.IsNullOrWhiteSpace(requestedViewType))
        {
            sb.AppendLine($"- Verwende genau den gewünschten Diagrammtyp `{requestedViewType}`.");
        }
    }

    private static void AppendJsonOutputContract(StringBuilder sb, string notation, string? requestedViewType)
    {
        var exampleViewType = !string.IsNullOrWhiteSpace(requestedViewType)
            ? requestedViewType
            : DefaultViewTypeForNotation(notation);
        // BPMN (structural containment) and ArchiMate (visual containers); UML drafts stay flat
        var supportsParentRef = notation != ModelNotations.Uml;
        var reuseParentField = supportsParentRef ? ",\n      \"parentRefId\": null" : string.Empty;
        var createParentField = supportsParentRef ? "\n      \"parentRefId\": null," : string.Empty;

        sb.AppendLine("## AUSGABEFORMAT (STRIKTES JSON, KEINE KOORDINATEN)");
        sb.AppendLine("Gib KEINE x/y/width/height-Koordinaten aus – das Layout wird automatisch berechnet.");
        sb.AppendLine("Antworte exakt in folgender JSON-Struktur:");
        sb.AppendLine($$"""
        {
          "viewName": "Aussagekräftiger deutscher Diagrammtitel",
          "viewType": "{{exampleViewType}}",
          "viewDescription": "Kurze Beschreibung der Sicht",
          "elements": [
            {
              "action": "reuse",
              "existingElementId": "<exakte UUID aus EXISTING_ELEMENTS>"{{reuseParentField}}
            },
            {
              "action": "create",
              "tempId": "new-1",{{createParentField}}
              "elementType": "<exakter erlaubter ElementType>",
              "title": "Klarer Name",
              "alias": "",
              "description": "Kurze fachliche/technische Beschreibung",
              "packageId": null,
              "stereotype": null,
              "attributes": null,
              "operations": null,
              "bpmnEventDefinition": null,
              "bpmnIsInterrupting": null,
              "bpmnLoopCharacteristic": null,
              "bpmnIsForCompensation": null,
              "bpmnIsAdHoc": null,
              "bpmnIsExpanded": null,
              "bpmnIsCollection": null,
              "bpmnDataState": null
            }
          ],
          "relationships": [
            {
              "sourceRef": "<existingElementId oder tempId>",
              "targetRef": "<existingElementId oder tempId>",
              "relationshipType": "<exakter erlaubter RelationshipType>",
              "name": "Kurze Beschriftung",
              "description": "",
              "accessType": null,
              "influenceModifier": null,
              "isDirected": null,
              "sourceMultiplicity": null,
              "targetMultiplicity": null,
              "sourceRole": null,
              "targetRole": null,
              "stereotype": null,
              "isDefaultFlow": null,
              "conditionExpression": null
            }
          ]
        }
        """);
    }

    private static string Truncate(string value, int maxLen)
    {
        var cleaned = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return cleaned.Length <= maxLen ? cleaned : cleaned[..maxLen] + "...";
    }
}
