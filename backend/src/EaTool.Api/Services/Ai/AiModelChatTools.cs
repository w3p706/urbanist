using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Analysis;
using EaTool.Api.Services.Email;
using EaTool.Api.Services.Mcp;
using EaTool.Api.Services.Portfolio;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace EaTool.Api.Services.Ai;

/// <summary>
/// Scoped, RBAC-enforced tool suite for "Talk with your Model".
/// Every tool executes directly against the project's EF Core context, enforces metamodel validation,
/// broadcasts real-time SignalR updates on mutations, and records structured audit entries.
/// </summary>
public sealed partial class AiModelChatTools : IChatToolHost
{
    private const int MaxCommentBodyLength = 4000;

    private readonly EaToolDbContext _db;
    private readonly AiDiagramService _diagramService;
    private readonly CollaborationNotifier _notifier;
    private readonly CommentNotificationService _commentNotifications;
    private readonly TimeProvider _timeProvider;
    private readonly ProjectAccessService? _accessService;
    private readonly PortfolioService? _portfolioService;
    private readonly ModelAnalysisService? _analysisService;
    private readonly bool _projectPinned;
    private readonly Guid _projectId;
    private readonly Guid _userId;
    private readonly bool _canComment;
    private readonly bool _canEdit;
    private readonly bool _allowCommentMutations;
    private readonly bool _allowModelMutations;
    private readonly Guid? _activeViewId;
    private readonly string? _provider;
    private readonly string? _modelId;
    private readonly string? _reasoningEffort;
    private readonly string? _publicBaseUrl;
    private readonly Action<AiChatToolCallDto>? _onToolExecuted;
    private readonly Action<string>? _onDiagramProgress;
    private readonly Action<AiChatCardRefDto>? _onCardPresented;
    private readonly List<AiChatToolCallDto> _executedCalls = new();

    public AiModelChatTools(
        EaToolDbContext db,
        AiDiagramService diagramService,
        CollaborationNotifier notifier,
        CommentNotificationService commentNotifications,
        TimeProvider timeProvider,
        Guid projectId,
        Guid userId,
        string userRole,
        bool allowMutations,
        Guid? activeViewId = null,
        string? provider = null,
        string? modelId = null,
        string? reasoningEffort = null,
        Action<AiChatToolCallDto>? onToolExecuted = null,
        Action<string>? onDiagramProgress = null,
        bool? allowCommentMutations = null,
        bool? allowModelMutations = null,
        string? publicBaseUrl = null,
        ProjectAccessService? accessService = null,
        PortfolioService? portfolioService = null,
        ModelAnalysisService? analysisService = null,
        bool projectPinned = false,
        Action<AiChatCardRefDto>? onCardPresented = null)
    {
        _db = db;
        _diagramService = diagramService;
        _notifier = notifier;
        _commentNotifications = commentNotifications;
        _timeProvider = timeProvider;
        _accessService = accessService;
        _portfolioService = portfolioService;
        _analysisService = analysisService;
        _projectPinned = projectPinned;
        _projectId = projectId;
        _userId = userId;
        _canComment = TeamRoles.CanComment(userRole);
        _canEdit = TeamRoles.CanEdit(userRole);
        _allowCommentMutations = _canComment && (allowCommentMutations ?? allowMutations);
        _allowModelMutations = _canEdit && (allowModelMutations ?? allowMutations);
        _activeViewId = activeViewId;
        _provider = provider;
        _modelId = modelId;
        _reasoningEffort = reasoningEffort;
        _publicBaseUrl = string.IsNullOrWhiteSpace(publicBaseUrl) ? null : publicBaseUrl.Trim().TrimEnd('/');
        _onToolExecuted = onToolExecuted;
        _onDiagramProgress = onDiagramProgress;
        _onCardPresented = onCardPresented;
    }

    private string? BuildStudioViewUrl(string? shortCode) =>
        string.IsNullOrWhiteSpace(_publicBaseUrl) || string.IsNullOrWhiteSpace(shortCode)
            ? null
            : $"{_publicBaseUrl}/v/{Uri.EscapeDataString(shortCode.Trim().ToLowerInvariant())}";

    public IReadOnlyList<AiChatToolCallDto> ExecutedCalls => _executedCalls;
    public AiDiagramDraftResponse? GeneratedDiagramDraft { get; private set; }
    public string? GeneratedDiagramPrompt { get; private set; }

    private static readonly AIJsonSchemaCreateOptions ProviderSafeSchemaOptions = new()
    {
        TransformSchemaNode = (_, node) => SanitizeSchemaNode(node)
    };

    internal static AIFunction CreateTool(Delegate method, string name, string description) =>
        AIFunctionFactory.Create(method, new AIFunctionFactoryOptions
        {
            Name = name,
            Description = description,
            JsonSchemaCreateOptions = ProviderSafeSchemaOptions
        });

    /// <summary>
    /// Normalizes generated JSON Schema nodes to the strict OpenAPI-3.0 subset accepted by all
    /// providers (OpenAI, Azure OpenAI, Gemini OpenAI-compat, Anthropic, Ollama, OpenAI-compatible):
    /// - unwraps Draft-2020-12 nullable type unions (e.g. ["string", "null"] -> "string")
    /// - removes keywords rejected by Gemini's OpenAI compatibility layer ("additionalProperties", "default", "$schema")
    /// </summary>
    private static JsonNode SanitizeSchemaNode(JsonNode node)
    {
        if (node is not JsonObject obj)
        {
            return node;
        }

        obj.Remove("$schema");
        obj.Remove("additionalProperties");
        obj.Remove("default");

        if (obj["type"] is JsonArray typeArray)
        {
            string? primaryType = null;
            foreach (var item in typeArray)
            {
                var val = item?.GetValue<string>();
                if (!string.IsNullOrEmpty(val) && !string.Equals(val, "null", StringComparison.OrdinalIgnoreCase))
                {
                    primaryType = val;
                    break;
                }
            }

            if (primaryType is not null)
            {
                obj["type"] = primaryType;
            }
        }

        return obj;
    }

    IReadOnlyList<AIFunction> IChatToolHost.BuildFunctions() => BuildAllowedFunctions();

    public IReadOnlyList<AIFunction> BuildAllowedFunctions()
    {
        var list = new List<AIFunction>
        {
            CreateTool(
                GetModelOverviewAsync,
                "get_model_overview",
                "Liefert eine vollständige Strukturübersicht des Workspaces: Modelle, Package-Pfadbaum, alle Views sowie Element- und Beziehungsstatistiken nach Notation/Typ."),
            CreateTool(ListViewpointsAsync, "list_viewpoints", ListViewpointsDescription),
            CreateTool(
                SearchElementsAsync,
                "search_elements",
                "Sucht und filtert Modellelemente im Workspace nach Suchbegriff (Titel, Alias, Beschreibung, Notizen, Stereotyp, Tags), Elementtyp, Notation (ArchiMate/UML/BPMN), Package-ID oder Tag-Schlüssel/-Wert."),
            CreateTool(
                GetElementDetailsAsync,
                "get_element_details",
                "Lädt sämtliche Details eines einzelnen Elements (inkl. voller Beschreibung, Markdown-Notizen, externem Link, Tags, UML-Attribute/-Operationen, BPMN-Eigenschaften, aller ein-/ausgehenden Beziehungen und zugehöriger Views)."),
            CreateTool(
                SearchRelationshipsAsync,
                "search_relationships",
                "Sucht und filtert Beziehungen im Workspace nach Element-ID (ein-/ausgehend), Beziehungstyp oder Suchbegriff (Name, Beschreibung, Rollen, Bedingung)."),
            CreateTool(
                GetViewDetailsAsync,
                "get_view_details",
                "Lädt die Details einer View inkl. aller platzierten Elemente (inkl. Container-Hierarchie) und sichtbaren Beziehungen."),
            CreateTool(
                GetApplicationPortfolioAsync,
                "get_application_portfolio",
                "Lädt die Applikationsportfolio-Bewertung und Datenpflege des Workspaces inkl. Konfiguration, aktivem Zielbild-Plateau, allen Applikationen (TIME-Scores, EoL-/Einführungs-/Stilllegungsdaten, Zielbildstatus, Ausnahmen, Capabilities, Technologien, Flows, Application Interfaces, Review, fehlende Angaben), Technologien und Capability-Abdeckung."),
            CreateTool(
                GetTechnologyPortfolioAsync,
                "get_technology_portfolio",
                "Lädt alle relevanten Technologieelemente (ArchiMate System Software, Node, Technology Service) inkl. Hersteller-Supportende, Standardstatus (Freigegeben/Erprobung/Eingeschränkt/Ausgemustert), Review, verknüpften Applikationen und fehlenden Angaben."),
            CreateTool(
                GetDataPortfolioAsync,
                "get_data_portfolio",
                "Lädt das Datenportfolio des Workspaces (Business Objects und Data Objects) inkl. Klassifikation, Personendaten (DSG/DSGVO), Rechtsgrundlage, Aufbewahrung, Schutzbedarf (C/I/A), Datenstandort, Owner/Steward, führendem System (System of Record), Schreiber-/Leser-Anzahl, Qualitätsscore, Konflikten und Pflegebedarf. Filter für Personendaten, Klassifikation, Ebene, Konflikte und Pflegebedarf."),
            CreateTool(
                GetCrudMatrixAsync,
                "get_crud_matrix",
                "Lädt die CRUD-Matrix (Datenobjekte × Applikationen oder Prozesse) mit effektiven C/R/U/D-Rechten (explizit oder aus dem AccessType abgeleitet), führenden Systemen und Konflikten (Master-Konflikt, abgelöstes führendes System, widersprüchliche Quelle)."),
            CreateTool(
                GetCapabilityPortfolioAsync,
                "get_capability_portfolio",
                "Lädt das Capability Portfolio des Workspaces inkl. L1–L3-Hierarchie, Domänengruppe, Klassifikation, 6-dimensionalen Reifegraden (Ist/Soll inkl. abgeleiteter Technologie-Gesundheit), deduplizierten Applikations-/Kosten-Rollups, Wirkungskette (Ziele, Wertströme, Prozesse, Services, Daten), Plateau-Steuerungsentscheiden und Pflegebedarf."),
            CreateTool(
                CheckCapabilityDemandAsync,
                "check_capability_demand",
                "Prüft für einen fachlichen Bedarf passende Capabilities im Workspace und im Mandantenkatalog, zeigt bestehende Applikationen (TIME-Empfehlung, Lebenszyklus, Kosten), Ablösungen sowie offene Work Packages und gibt Hinweise zur Wiederverwendung."),
            CreateTool(
                GetModelReviewStatusAsync,
                "get_model_review_status",
                "Lädt den Review-Status aller Modellelemente (Datum des letzten Reviews, prüfende Person, letztes Bearbeitungsdatum), filterbar nach ungeprüften oder veralteten Elementen."),
            CreateTool(
                GetApplicationPortfolioHistoryAsync,
                "get_application_portfolio_history",
                "Lädt die Änderungshistorie des Applikationsportfolios inkl. Bewertungen, Metadaten, Zielbild-Plateaus, Ausnahmen, Technologiedaten und Reviews."),
            CreateTool(
                AnalyzeElementImpactAsync,
                "analyze_element_impact",
                "Führt eine mehrstufige Auswirkungs- oder Abhängigkeitsanalyse (Wirkungsbereich / Abhängigkeiten / Pfad-Fokus) ab einem beliebigen Element (UUID, Titel oder Alias) inkl. ArchiMate-3.2-Weakest-Link-Ableitung, Schicht-Quoten, gefährdeter Betriebskosten, Kritikalität und optionalem SLA-Ausfallbudget aus."),
            CreateTool(
                AnalyzeInformationFlowAsync,
                "analyze_information_flow",
                "Analysiert den konsolidierten Applikation-zu-Applikation-Informationsfluss über explizite Flow-Beziehungen, Application Interfaces/Services und CRUD-Zugriffe inkl. ausgetauschter Business/Data Objects, Erkennung versteckter Integrations-Hubs (Betweenness-Zentralität) und fragiler Punkt-zu-Punkt-Kopplungen."),
            CreateTool(
                GetOwnershipQualityOverviewAsync,
                "get_ownership_quality_overview",
                "Liefert die Owner und den einheitlichen Qualitätsscore (0–100 %, Ampel, konkrete Mängel) aller Owner-relevanten Elemente und Views, filterbar nach eigenen, unzugewiesenen oder kritischen Entitäten."),
            CreateTool(
                GetSynchronizationPointsAsync,
                "get_synchronization_points",
                "Listet alle Synchronisationspunkte (an ArchiMate Implementation Events dokumentierte Plateauwechsel Ausgangsplateau → Zielplateau) inkl. Solltermin, abnahmeverantwortlicher Person, Abnahmekriterien und Erfüllungsstatus (filterbar nach Event, Plateau oder offenen Kriterien) sowie verfügbare Plateaus, Deliverables und noch nicht gekennzeichnete Implementation Events."),
            CreateTool(
                CheckModelConsistencyAsync,
                "check_model_consistency",
                "Führt einen strukturellen, semantischen und Konsistenz-Check über den Workspace (oder ein Package/eine View) aus: Waisen-Elemente, View-Wiederverwendungsquote, Schichtenkopplung, Principles/Goals/Gaps, Single Points of Failure, Service-/Daten-Redundanzen, White-Spot-Capabilities, Portfolio-/Ausnahme-Widersprüche sowie versteckte Integrations-Hubs und fragile Punkt-zu-Punkt-Kopplungen."),
            CreateTool(
                ShowEntityCardsAsync,
                "show_entity_cards",
                ShowEntityCardsDescription)
        };

        if (_canComment)
        {
            list.Add(CreateTool(
                ListCommentsAsync,
                "list_comments",
                "Listet Kommentar-Threads und Antworten im Workspace (filterbar nach Zieltyp View/Element/Relationship, Ziel-ID, Status oder Suchtext) sowie die erwähnbaren Workspace-Mitglieder."));

            if (_allowCommentMutations)
            {
                list.Add(CreateTool(
                    CreateCommentAsync,
                    "create_comment",
                    "Erstellt im Namen des aktuellen Benutzers einen neuen Kommentar oder eine Antwort auf einen Wurzel-Kommentar an einer View, einem Element oder einer Beziehung. Unterstützt Erwähnungen (@Name) im Text."));
                list.Add(CreateTool(
                    ResolveCommentThreadAsync,
                    "resolve_comment_thread",
                    "Markiert einen bestehenden Wurzel-Kommentar-Thread als erledigt (isResolved=true) oder öffnet ihn wieder (isResolved=false)."));
            }
        }

        if (_allowModelMutations)
        {
            list.Add(CreateTool(
                UpdateElementFieldsAsync,
                "update_element_fields",
                "Bearbeitet gezielt Felder eines bestehenden Modellelements (Titel, Alias, Beschreibung, Markdown-Notizen komplett setzen oder anhängen, externen Link setzen/entfernen, Tags zusammenführen/ersetzen/entfernen, Stereotyp, Package, Elementtyp, UML-Attribute/-Operationen, BPMN-Felder). Nicht angegebene Parameter bleiben unverändert."));
            list.Add(CreateTool(
                UpdateRelationshipFieldsAsync,
                "update_relationship_fields",
                "Bearbeitet gezielt Felder einer bestehenden Beziehung (Name, Beschreibung, Beziehungstyp, AccessType, InfluenceModifier, IsDirected, CRUD-Flags/führende Quelle bei Access, exchangedObjectIds bei Flow, UML-Multiplizitäten/-Rollen/Stereotyp, BPMN DefaultFlow/ConditionExpression). Nicht angegebene Parameter bleiben unverändert."));
            list.Add(CreateTool(
                UpdateViewFieldsAsync,
                "update_view_fields",
                "Aktualisiert Name, Beschreibung, Status, verantwortlichen Owner und/oder Viewpoint einer bestehenden View."));
            list.Add(CreateTool(
                AlignViewRowsAsync,
                "align_view_rows",
                "Richtet eine gespeicherte View (standardmässig die aktuell geöffnete View) sofort aus wie „Anordnen → Zeilen ausrichten“: Zeilen nach Y-Position, einheitliche Abstände, zentrierte Zeilen, Mittelpunkte im 10-px-Raster und gerade Anschlüsse. Entfernt manuelle Knickpunkte. Nutze es, wenn der Benutzer ein aufgeräumteres Layout oder gerade Verbindungen möchte. Gilt nicht für einen noch nicht gespeicherten Entwurf."));
            list.Add(CreateTool(
                UpdatePackageFieldsAsync,
                "update_package_fields",
                "Aktualisiert Name und/oder Beschreibung eines bestehenden Packages."));
            list.Add(CreateTool(
                ProposeNewDiagramViewAsync,
                "propose_new_diagram_view",
                "Erzeugt einen neuen View-Entwurf (ArchiMate 3.2, OMG UML 2.5.1 oder OMG BPMN 2.0.2) inkl. Metamodell-Prüfung, automatischer Wiederverwendung bestehender Elemente und interaktiver Canvas-Vorschau (wird erst nach Bestätigung des Benutzers gespeichert)."));
            list.Add(CreateTool(
                ProposeExtendDiagramViewAsync,
                "propose_extend_diagram_view",
                "Erweitert eine bestehende View (standardmässig die aktuell geöffnete View) um zusätzliche Elemente und Beziehungen als interaktive Canvas-Vorschau (wird erst nach Bestätigung des Benutzers gespeichert)."));
            list.Add(CreateTool(
                AssessApplicationPortfolioAsync,
                "assess_application_portfolio",
                "Bewertet und pflegt eine Applikation (ArchiMate Application Component): Kriterienwerte (1–5 oder null), Eigenschaften (Betriebskosten, Kritikalität, Lebenszyklus, Org.-Einheit, Kategorie, Owner, EoL-, Einführungs-, Stilllegungsdatum, vier chronologische Plantermine, Ersatzlose Stilllegung), Zielbildstatus und/oder manuelle Handlungsempfehlung inkl. Historisierung & SignalR-Sync."));
            list.Add(CreateTool(
                UpdateApplicationPortfolioConfigAsync,
                "update_application_portfolio_config",
                "Aktualisiert die Applikationsportfolio-Konfiguration inkl. aktivem Zielbild-Plateau, Schwellenwerten, Kriterien & Gewichtungen, Kategorienamen, Währung und Bewertungsintervall (nur Mitglieder des Workspace-Owner-Teams mit der Rolle Bearbeiten)."));
            list.Add(CreateTool(
                SetApplicationTargetStatusAsync,
                "set_application_target_status",
                "Speichert oder leert den Zielbildstatus einer Applikation für das aktive oder ein angegebenes ArchiMate_Plateau (InTarget, Transition, OutOfTarget oder CLEAR) inkl. Historisierung & SignalR-Sync."));
            list.Add(CreateTool(
                ManageApplicationExceptionAsync,
                "manage_application_exception",
                "Erfasst, aktualisiert, schliesst (mit Abschlussdatum) oder löscht eine Architektur-Ausnahme an einer Applikation (inkl. optionaler Verknüpfung zu ArchiMate_Constraint oder ArchiMate_Assessment) inkl. Historisierung & SignalR-Sync."));
            list.Add(CreateTool(
                ManageApplicationSuccessionAsync,
                "manage_application_succession",
                "Ordnet einer Applikation Nachfolger-Applikationen zu («Wird abgelöst durch»), ändert Nachfolger bzw. übernommenen Aufgabenbereich oder entfernt Zuordnungen (create/update/delete) – mit Prüfung gegen Selbstverweise, Duplikate, Zyklen und «Ersatzlose Stilllegung» inkl. Historisierung & bidirektionalem SignalR-Sync."));
            list.Add(CreateTool(
                UpdateTechnologyGovernanceAsync,
                "update_technology_governance",
                "Pflegt Hersteller-Supportende (YYYY-MM-DD), Standardstatus (Approved, Trial, Restricted, Retired) und jährliche Betriebskosten direkt am semantischen Technologieelement (System Software, Node, Technology Service) inkl. Historisierung & SignalR-Sync. Die Kosten werden gleichmässig auf die nutzenden Applikationen umgelegt (ausgemusterte ausgenommen)."));
            list.Add(CreateTool(
                UpdateDataGovernanceAsync,
                "update_data_governance",
                "Pflegt die Datenangaben (Compliance und Schutzbedarf) eines Business Objects oder Data Objects: Granularität, Klassifikation (Public/Internal/Confidential/Secret), Personendaten, besonders schützenswerte Daten, Rechtsgrundlage, Aufbewahrungsfrist und Auslöser, Löschmechanismus, Datenstandort, Schutzbedarf (Vertraulichkeit/Integrität/Verfügbarkeit) und führendes System (Application Component) inkl. Historisierung & SignalR-Sync. Mit 'CLEAR' wird ein Feld geleert."));
            list.Add(CreateTool(
                AssessCapabilityPortfolioAsync,
                "assess_capability_portfolio",
                "Bewertet und pflegt eine Capability (ArchiMate Capability): Domänengruppe (Strategic/Core/Supporting), Differenzierung, Pace Layer, Sourcing, Strategische Wichtigkeit (1–5), 5 fachliche Reifegrade (Ist & Soll, 1–5), optionales Technologie-Override und Owner inkl. Historisierung & SignalR-Sync."));
            list.Add(CreateTool(
                SetCapabilityPlateauDecisionAsync,
                "set_capability_plateau_decision",
                "Legt für eine Capability und ein Zielbild-Plateau den Steuerungsentscheid fest (Start, Improve, Keep, Stop oder CLEAR) inkl. Begründung, Historisierung & SignalR-Sync."));
            list.Add(CreateTool(
                UpsertSynchronizationPointAsync,
                "upsert_synchronization_point",
                "Kennzeichnet ein ArchiMate Implementation Event als Synchronisationspunkt oder aktualisiert Ausgangs-/Zielplateau, Event-Titel, Solltermin (YYYY-MM-DD oder CLEAR) und abnahmeverantwortliche Person (Workspace-Mitglied, Freitext oder CLEAR) inkl. SignalR-Sync. Nicht angegebene Felder bleiben unverändert. Erfordert Pflegehoheit über das Package des Events."));
            list.Add(CreateTool(
                RemoveSynchronizationPointAsync,
                "remove_synchronization_point",
                "Hebt die Kennzeichnung eines Implementation Event als Synchronisationspunkt inkl. aller Abnahmekriterien auf, ohne das Element zu löschen (inkl. SignalR-Sync). Erfordert Pflegehoheit über das Package des Events."));
            list.Add(CreateTool(
                ManageSynchronizationCriterionAsync,
                "manage_synchronization_criterion",
                "Verwaltet Abnahmekriterien eines Synchronisationspunkts: create, update, confirm (als erfüllt markieren – Person und Zeitpunkt werden automatisch gespeichert), reopen oder delete; mit prüfbarer Bedingung, Abnahmeverantwortliche (Team, Workspace-Mitglied oder Freitext), Deliverable-Verweis und Abnahmenotiz. Für alle mit der Rolle Bearbeiten erlaubt."));
            list.Add(CreateTool(
                MarkElementReviewedAsync,
                "mark_element_reviewed",
                "Setzt oder entfernt das Review-Datum (lastReviewedAt) eines beliebigen Modellelements (unabhängig von normalen Änderungen und TIME-Bewertungen) inkl. Historisierung & SignalR-Sync."));
        }

        return list;
    }

    // =========================================================================
    // READ TOOLS (Viewer, Commenter, Editor)
    // =========================================================================

    private async Task<object> GetModelOverviewAsync(
        [Description("Optional: true um zusätzlich Element- und Beziehungstyp-Statistiken zurückzugeben (Standard: true).")] bool includeStatistics = true,
        CancellationToken ct = default)
    {
        var project = await _db.Projects
            .AsNoTracking()
            .Where(p => p.Id == _projectId)
            .Select(p => new { p.Id, p.Name, p.Description })
            .SingleOrDefaultAsync(ct);

        var roots = await _db.ModelRoots
            .AsNoTracking()
            .Where(r => r.ProjectId == _projectId)
            .OrderBy(r => r.SortOrder)
            .ThenBy(r => r.Name)
            .ToListAsync(ct);

        var packages = await _db.Packages
            .AsNoTracking()
            .Where(p => p.ProjectId == _projectId)
            .OrderBy(p => p.SortOrder)
            .ThenBy(p => p.Name)
            .ToListAsync(ct);

        var packagePaths = BuildPackagePaths(roots, packages);

        var elementTypes = await _db.ModelElements
            .AsNoTracking()
            .Where(e => e.ProjectId == _projectId)
            .Select(e => new { e.ElementType, e.PackageId })
            .ToListAsync(ct);

        var relTypes = await _db.ModelRelationships
            .AsNoTracking()
            .Where(r => r.ProjectId == _projectId)
            .Select(r => r.RelationshipType)
            .ToListAsync(ct);

        var views = await _db.DiagramViews
            .AsNoTracking()
            .Where(v => v.ProjectId == _projectId)
            .OrderBy(v => v.Name)
            .Select(v => new
            {
                v.Id,
                v.Name,
                v.ViewType,
                v.ViewpointId,
                v.Description,
                v.PackageId,
                v.ShortCode,
                v.Status,
                v.IsLocked,
                NodeCount = v.Nodes.Count,
                EdgeCount = v.Edges.Count
            })
            .ToListAsync(ct);

        var teamNamesById = await _db.Teams
            .AsNoTracking()
            .ToDictionaryAsync(t => t.Id, t => t.Name, ct);

        int? openCommentCount = null;
        if (_canComment)
        {
            openCommentCount = await _db.ModelComments
                .AsNoTracking()
                .CountAsync(c => c.ProjectId == _projectId && c.ParentCommentId == null && !c.IsResolved, ct);
        }

        var viewpointNames = views.Any(v => v.ViewpointId.HasValue)
            ? (await GetWorkspaceViewpointsAsync(ct)).ToDictionary(v => v.Id, v => v.Name)
            : new Dictionary<Guid, string>();

        RecordCall("get_model_overview", "read", "Modell-Übersicht geladen", true);

        return new
        {
            project,
            modelRoots = roots.Select(r => new { r.Id, r.Name, r.Notation }),
            packages = packages.Select(p => new
            {
                p.Id,
                p.Name,
                p.Description,
                p.ModelRootId,
                p.ParentPackageId,
                p.OwnerTeamId,
                ownerTeamName = p.OwnerTeamId.HasValue ? teamNamesById.GetValueOrDefault(p.OwnerTeamId.Value) : null,
                path = packagePaths.GetValueOrDefault(p.Id, p.Name),
                elementCount = elementTypes.Count(e => e.PackageId == p.Id)
            }),
            views = views.Select(v => new
            {
                v.Id,
                v.Name,
                v.ViewType,
                viewpointName = v.ViewpointId is { } id ? viewpointNames.GetValueOrDefault(id) : null,
                v.ShortCode,
                v.Status,
                v.IsLocked,
                viewUrl = BuildStudioViewUrl(v.ShortCode),
                v.Description,
                packagePath = packagePaths.GetValueOrDefault(v.PackageId, string.Empty),
                v.NodeCount,
                v.EdgeCount
            }),
            statistics = includeStatistics
                ? new
                {
                    elementCount = elementTypes.Count,
                    relationshipCount = relTypes.Count,
                    viewCount = views.Count,
                    openCommentCount,
                    elementsByNotation = new
                    {
                        ArchiMate = elementTypes.Count(e => e.ElementType.StartsWith("ArchiMate_", StringComparison.Ordinal)),
                        UML = elementTypes.Count(e => e.ElementType.StartsWith("UML_", StringComparison.Ordinal)),
                        BPMN = elementTypes.Count(e => e.ElementType.StartsWith("BPMN_", StringComparison.Ordinal))
                    },
                    topElementTypes = elementTypes
                        .GroupBy(e => e.ElementType)
                        .OrderByDescending(g => g.Count())
                        .Take(15)
                        .Select(g => new { elementType = g.Key, count = g.Count() }),
                    relationshipTypes = relTypes
                        .GroupBy(t => t)
                        .OrderByDescending(g => g.Count())
                        .Select(g => new { relationshipType = g.Key, count = g.Count() })
                }
                : null
        };
    }

    private async Task<object> SearchElementsAsync(
        [Description("Optionaler Suchbegriff (sucht in Titel, Alias, Beschreibung, Notizen, Stereotyp und Tags).")] string? query = null,
        [Description("Optionaler exakter Elementtyp, z. B. ArchiMate_ApplicationComponent, UML_Class, BPMN_ServiceTask.")] string? elementType = null,
        [Description("Optionale Notation: ArchiMate, UML oder BPMN.")] string? notation = null,
        [Description("Optionale Package-UUID zum Eingrenzen auf ein Package.")] string? packageId = null,
        [Description("Optionaler Tag-Schlüssel (exakter oder Teil-Treffer, Gross-/Kleinschreibung ignoriert).")] string? tagKey = null,
        [Description("Optionaler Tag-Wert (Teil-Treffer, Gross-/Kleinschreibung ignoriert).")] string? tagValue = null,
        [Description("Optionale Filterung auf Elemente ohne Beschreibung (true) oder mit Beschreibung (false).")] bool? missingDescription = null,
        [Description("Optionaler Owner-Filter: UUID, E-Mail oder Anzeigename des verantwortlichen Benutzers.")] string? ownerUserId = null,
        [Description("true, um nur Elemente zu liefern, deren Owner der aktuelle Benutzer ist.")] bool onlyOwnedByMe = false,
        [Description("true, um nur Owner-relevante Elemente ohne zugewiesenen Owner zu liefern.")] bool onlyUnassignedOwner = false,
        [Description("Maximale Trefferzahl (Standard 25, maximal 60).")] int limit = 25,
        CancellationToken ct = default)
    {
        var clampedLimit = Math.Clamp(limit <= 0 ? 25 : limit, 1, 60);
        Guid? ownerFilter = onlyOwnedByMe ? _userId : null;
        if (!onlyOwnedByMe && !string.IsNullOrWhiteSpace(ownerUserId))
        {
            var (resolvedOwner, _, ownerError) = await ResolveOwnerInputAsync(ownerUserId, ct);
            if (ownerError is not null)
            {
                return ToolError("search_elements", "read", ownerError);
            }
            ownerFilter = resolvedOwner;
        }
        Guid? parsedPkgId = null;
        if (!string.IsNullOrWhiteSpace(packageId))
        {
            if (!Guid.TryParse(packageId.Trim(), out var pid))
            {
                return ToolError("search_elements", "read", $"Ungültige packageId '{packageId}'.");
            }
            parsedPkgId = pid;
        }

        var roots = await _db.ModelRoots.AsNoTracking().Where(r => r.ProjectId == _projectId).ToListAsync(ct);
        var packages = await _db.Packages.AsNoTracking().Where(p => p.ProjectId == _projectId).ToListAsync(ct);
        var packagePaths = BuildPackagePaths(roots, packages);

        var dbQuery = _db.ModelElements
            .AsNoTracking()
            .Include(e => e.Tags)
            .Include(e => e.OwnerUser)
            .Where(e => e.ProjectId == _projectId);

        if (ownerFilter.HasValue)
        {
            dbQuery = dbQuery.Where(e => e.OwnerUserId == ownerFilter.Value);
        }
        else if (onlyUnassignedOwner)
        {
            dbQuery = dbQuery.Where(e => e.OwnerUserId == null && OwnerRelevantElementTypes.AllowedList.Contains(e.ElementType));
        }

        if (!string.IsNullOrWhiteSpace(elementType))
        {
            var et = elementType.Trim();
            dbQuery = dbQuery.Where(e => e.ElementType == et);
        }

        if (!string.IsNullOrWhiteSpace(notation))
        {
            var prefix = notation.Trim().ToUpperInvariant() switch
            {
                "ARCHIMATE" => "ArchiMate_",
                "UML" => "UML_",
                "BPMN" => "BPMN_",
                _ => null
            };
            if (prefix is not null)
            {
                dbQuery = dbQuery.Where(e => e.ElementType.StartsWith(prefix));
            }
        }

        if (parsedPkgId.HasValue)
        {
            dbQuery = dbQuery.Where(e => e.PackageId == parsedPkgId.Value);
        }

        var candidates = await dbQuery.OrderBy(e => e.Title).ToListAsync(ct);

        IEnumerable<ModelElement> filtered = candidates;

        if (missingDescription.HasValue)
        {
            filtered = missingDescription.Value
                ? filtered.Where(e => string.IsNullOrWhiteSpace(e.Description))
                : filtered.Where(e => !string.IsNullOrWhiteSpace(e.Description));
        }

        if (!string.IsNullOrWhiteSpace(tagKey))
        {
            var tk = tagKey.Trim();
            filtered = filtered.Where(e => e.Tags.Any(t => t.Key.Contains(tk, StringComparison.OrdinalIgnoreCase)));
        }

        if (!string.IsNullOrWhiteSpace(tagValue))
        {
            var tv = tagValue.Trim();
            filtered = filtered.Where(e => e.Tags.Any(t => t.Value.Contains(tv, StringComparison.OrdinalIgnoreCase)));
        }

        if (!string.IsNullOrWhiteSpace(query))
        {
            var q = query.Trim();
            filtered = filtered
                .Select(e => new { Element = e, Score = ScoreElementMatch(e, q) })
                .Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score)
                .ThenBy(x => x.Element.Title, StringComparer.OrdinalIgnoreCase)
                .Select(x => x.Element);
        }

        var matched = filtered.ToList();
        var page = matched.Take(clampedLimit).ToList();

        var summaryParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(query)) summaryParts.Add($"„{Truncate(query.Trim(), 30)}“");
        if (!string.IsNullOrWhiteSpace(elementType)) summaryParts.Add(elementType.Trim());
        if (!string.IsNullOrWhiteSpace(notation)) summaryParts.Add(notation.Trim());
        if (!string.IsNullOrWhiteSpace(tagKey)) summaryParts.Add($"Tag:{tagKey.Trim()}");
        var filterDesc = summaryParts.Count > 0 ? $" ({string.Join(", ", summaryParts)})" : string.Empty;

        RecordCall("search_elements", "read", $"Elementsuche{filterDesc}: {matched.Count} Treffer", true);

        return new
        {
            totalMatched = matched.Count,
            returned = page.Count,
            elements = page.Select(e => new
            {
                e.Id,
                e.Title,
                e.Alias,
                e.ElementType,
                e.PackageId,
                packagePath = packagePaths.GetValueOrDefault(e.PackageId, string.Empty),
                e.Stereotype,
                description = Truncate(e.Description, 220),
                hasNotes = !string.IsNullOrWhiteSpace(e.Notes),
                e.VendorSupportEndDate,
                e.TechnologyStandardStatus,
                e.TechnologyAnnualCost,
                e.LastReviewedAt,
                e.OwnerUserId,
                ownerDisplayName = e.OwnerUser?.DisplayName,
                tags = e.Tags.OrderBy(t => t.SortOrder).Select(t => new { t.Key, t.Value })
            })
        };
    }

    private async Task<object> GetElementDetailsAsync(
        [Description("UUID des Elements (oder exakter Titel/Alias falls UUID noch unbekannt).")] string elementIdOrTitle,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(elementIdOrTitle))
        {
            return ToolError("get_element_details", "read", "elementIdOrTitle darf nicht leer sein.");
        }

        ModelElement? element = null;
        if (Guid.TryParse(elementIdOrTitle.Trim(), out var parsedId))
        {
            element = await _db.ModelElements
                .AsNoTracking()
                .Include(e => e.Tags)
                .Include(e => e.LastReviewedByUser)
                .Include(e => e.OwnerUser)
                .SingleOrDefaultAsync(e => e.Id == parsedId && e.ProjectId == _projectId, ct);
        }
        else
        {
            var needle = elementIdOrTitle.Trim();
            var allMatches = await _db.ModelElements
                .AsNoTracking()
                .Include(e => e.Tags)
                .Include(e => e.LastReviewedByUser)
                .Include(e => e.OwnerUser)
                .Where(e => e.ProjectId == _projectId)
                .ToListAsync(ct);

            element = allMatches.FirstOrDefault(e =>
                          string.Equals(e.Title, needle, StringComparison.OrdinalIgnoreCase))
                      ?? allMatches.FirstOrDefault(e =>
                          !string.IsNullOrWhiteSpace(e.Alias) &&
                          string.Equals(e.Alias, needle, StringComparison.OrdinalIgnoreCase));
        }

        if (element is null)
        {
            return ToolError("get_element_details", "read", $"Element '{elementIdOrTitle}' wurde im Workspace nicht gefunden.");
        }

        var roots = await _db.ModelRoots.AsNoTracking().Where(r => r.ProjectId == _projectId).ToListAsync(ct);
        var packages = await _db.Packages.AsNoTracking().Where(p => p.ProjectId == _projectId).ToListAsync(ct);
        var packagePaths = BuildPackagePaths(roots, packages);

        var relationships = await _db.ModelRelationships
            .AsNoTracking()
            .Include(r => r.SourceElement)
            .Include(r => r.TargetElement)
            .Include(r => r.ExchangedObjects)
            .Where(r => r.ProjectId == _projectId &&
                        (r.SourceElementId == element.Id || r.TargetElementId == element.Id))
            .ToListAsync(ct);

        var viewRefs = await _db.ViewNodes
            .AsNoTracking()
            .Where(n => n.ElementId == element.Id && n.View != null && n.View.ProjectId == _projectId)
            .Select(n => new { n.View!.Id, n.View.Name, n.View.ViewType, n.View.ShortCode })
            .Distinct()
            .ToListAsync(ct);

        object? commentsPayload = null;
        if (_canComment)
        {
            var comments = await _db.ModelComments
                .AsNoTracking()
                .Include(c => c.AuthorUser)
                .Where(c => c.ProjectId == _projectId &&
                            c.TargetType == CommentTargetTypes.Element &&
                            c.TargetId == element.Id)
                .OrderBy(c => c.CreatedAt)
                .ToListAsync(ct);

            commentsPayload = comments.Select(c => new
            {
                c.Id,
                c.ParentCommentId,
                author = c.AuthorUser?.DisplayName ?? "Unbekannt",
                c.Body,
                c.IsResolved,
                c.CreatedAt
            });
        }

        object? portfolioPayload = null;
        object? technologyPayload = null;
        if (string.Equals(element.ElementType, ElementTypes.ArchiMateApplicationComponent, StringComparison.Ordinal))
        {
            var access = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
            var overview = await ResolvePortfolioService().GetOverviewAsync(_projectId, access, ct);
            var appItem = overview.Items.FirstOrDefault(i => i.ElementId == element.Id);
            if (appItem is not null)
            {
                portfolioPayload = new
                {
                    activePlateauElementId = overview.Config.ActivePlateauElementId,
                    activePlateauTitle = overview.Config.ActivePlateauTitle,
                    currencyCode = overview.Config.CurrencyCode,
                    appItem.BusinessScore,
                    appItem.TechnicalScore,
                    appItem.AutoRecommendation,
                    appItem.ManualRecommendation,
                    appItem.EffectiveRecommendation,
                    appItem.AnnualOperatingCost,
                    appItem.AllocatedTechnologyCost,
                    appItem.TotalAnnualCost,
                    appItem.TechnologyCostShares,
                    appItem.BusinessCriticality,
                    appItem.LifecycleStatus,
                    appItem.Owner,
                    appItem.EndOfLifeDate,
                    appItem.ActualIntroductionDate,
                    appItem.ActualRetirementDate,
                    appItem.PlannedIntroductionStartDate,
                    appItem.PlannedGoLiveDate,
                    appItem.PlannedPhaseOutStartDate,
                    appItem.PlannedRetirementDate,
                    appItem.RetiredWithoutSuccessor,
                    appItem.Successors,
                    appItem.Predecessors,
                    appItem.LastAssessedAt,
                    appItem.ActivePlateauTargetStatus,
                    appItem.PlateauStatuses,
                    appItem.Exceptions,
                    appItem.Capabilities,
                    appItem.Technologies,
                    appItem.ApplicationInterfaces,
                    appItem.Flows,
                    appItem.MissingFields
                };
            }
        }
        else if (TechnologyElementTypes.IsSupported(element.ElementType))
        {
            var access = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
            var overview = await ResolvePortfolioService().GetOverviewAsync(_projectId, access, ct);
            var techItem = overview.Technologies?.FirstOrDefault(t => t.ElementId == element.Id);
            if (techItem is not null)
            {
                technologyPayload = new
                {
                    techItem.VendorSupportEndDate,
                    techItem.TechnologyStandardStatus,
                    techItem.TechnologyAnnualCost,
                    techItem.CostSharingApplications,
                    techItem.LinkedApplications,
                    techItem.MissingFields
                };
            }
        }

        object? synchronizationPointPayload = null;
        if (string.Equals(element.ElementType, ElementTypes.ArchiMateImplementationEvent, StringComparison.Ordinal))
        {
            var syncPoint = await ResolveSynchronizationPointService().GetForElementAsync(_projectId, element.Id, ct);
            if (syncPoint is not null)
            {
                synchronizationPointPayload = ToSynchronizationPointPayload(syncPoint);
            }
        }

        RecordCall(
            "get_element_details",
            "read",
            $"Details zu „{element.Title}“ geladen",
            true,
            targetType: "Element",
            targetId: element.Id,
            targetLabel: element.Title);

        var endpointLabels = await LoadRelationshipEndpointLabelsAsync(relationships, ct);

        return new
        {
            id = element.Id,
            title = element.Title,
            alias = element.Alias,
            elementType = element.ElementType,
            packageId = element.PackageId,
            packagePath = packagePaths.GetValueOrDefault(element.PackageId, string.Empty),
            description = element.Description,
            notes = element.Notes,
            externalUrl = element.ExternalUrl,
            stereotype = element.Stereotype,
            vendorSupportEndDate = element.VendorSupportEndDate,
            technologyStandardStatus = element.TechnologyStandardStatus,
            technologyAnnualCost = element.TechnologyAnnualCost,
            lastReviewedAt = element.LastReviewedAt,
            lastReviewedByDisplayName = element.LastReviewedByUser?.DisplayName,
            ownerUserId = element.OwnerUserId,
            ownerDisplayName = element.OwnerUser?.DisplayName,
            isOwnerRelevant = OwnerRelevantElementTypes.IsSupported(element.ElementType),
            attributes = DtoMapper.DeserializeStringList(element.AttributesJson),
            operations = DtoMapper.DeserializeStringList(element.OperationsJson),
            bpmn = new
            {
                eventDefinition = element.BpmnEventDefinition,
                isInterrupting = element.BpmnIsInterrupting,
                loopCharacteristic = element.BpmnLoopCharacteristic,
                isForCompensation = element.BpmnIsForCompensation,
                isAdHoc = element.BpmnIsAdHoc,
                isExpanded = element.BpmnIsExpanded,
                isCollection = element.BpmnIsCollection,
                dataState = element.BpmnDataState
            },
            tags = element.Tags.OrderBy(t => t.SortOrder).Select(t => new { t.Key, t.Value }),
            updatedAt = element.UpdatedAt,
            portfolio = portfolioPayload,
            technologyGovernance = technologyPayload,
            synchronizationPoint = synchronizationPointPayload,
            views = viewRefs,
            outgoingRelationships = relationships
                .Where(r => r.SourceElementId == element.Id)
                .Select(r => new
                {
                    r.Id,
                    r.RelationshipType,
                    r.Name,
                    r.Description,
                    targetId = r.TargetElementId,
                    targetTitle = r.TargetRelationshipId is { } targetRelationship ? endpointLabels.GetValueOrDefault(targetRelationship) : r.TargetElement?.Title,
                    targetRelationshipId = r.TargetRelationshipId,
                    targetKind = r.TargetRelationshipId.HasValue ? "Relationship" : "Element",
                    targetType = r.TargetRelationshipId.HasValue ? "Relationship" : r.TargetElement?.ElementType,
                    r.AccessType,
                    r.InfluenceModifier,
                    r.IsDirected,
                    r.SourceMultiplicity,
                    r.TargetMultiplicity,
                    r.SourceRole,
                    r.TargetRole,
                    r.Stereotype,
                    r.IsDefaultFlow,
                    r.ConditionExpression,
                    exchangedObjectIds = r.ExchangedObjects.OrderBy(eo => eo.SortOrder).Select(eo => eo.ElementId).ToList()
                }),
            incomingRelationships = relationships
                .Where(r => r.TargetElementId == element.Id)
                .Select(r => new
                {
                    r.Id,
                    r.RelationshipType,
                    r.Name,
                    r.Description,
                    sourceId = r.SourceElementId,
                    sourceTitle = r.SourceRelationshipId is { } sourceRelationship ? endpointLabels.GetValueOrDefault(sourceRelationship) : r.SourceElement?.Title,
                    sourceRelationshipId = r.SourceRelationshipId,
                    sourceKind = r.SourceRelationshipId.HasValue ? "Relationship" : "Element",
                    sourceType = r.SourceRelationshipId.HasValue ? "Relationship" : r.SourceElement?.ElementType,
                    r.AccessType,
                    r.InfluenceModifier,
                    r.IsDirected,
                    r.SourceMultiplicity,
                    r.TargetMultiplicity,
                    r.SourceRole,
                    r.TargetRole,
                    r.Stereotype,
                    r.IsDefaultFlow,
                    r.ConditionExpression,
                    exchangedObjectIds = r.ExchangedObjects.OrderBy(eo => eo.SortOrder).Select(eo => eo.ElementId).ToList()
                }),
            comments = commentsPayload
        };
    }

    private async Task<object> SearchRelationshipsAsync(
        [Description("Optionale Element-UUID: zeigt nur Beziehungen, an denen dieses Element beteiligt ist.")] string? elementId = null,
        [Description("Optionale Richtung bei gesetzter elementId: 'both' (Standard), 'outgoing' oder 'incoming'.")] string? direction = "both",
        [Description("Optionaler exakter Beziehungstyp, z. B. Serving, Flow, Realization, SequenceFlow.")] string? relationshipType = null,
        [Description("Optionaler Suchbegriff über Name, Beschreibung, Rollen, Bedingung oder Elementtitel.")] string? query = null,
        [Description("Maximale Trefferzahl (Standard 30, maximal 80).")] int limit = 30,
        CancellationToken ct = default)
    {
        var clampedLimit = Math.Clamp(limit <= 0 ? 30 : limit, 1, 80);
        Guid? parsedElementId = null;
        if (!string.IsNullOrWhiteSpace(elementId))
        {
            if (!Guid.TryParse(elementId.Trim(), out var eid))
            {
                return ToolError("search_relationships", "read", $"Ungültige elementId '{elementId}'.");
            }
            parsedElementId = eid;
        }

        var dbQuery = _db.ModelRelationships
            .AsNoTracking()
            .Include(r => r.SourceElement)
            .Include(r => r.TargetElement)
            .Include(r => r.ExchangedObjects)
            .Where(r => r.ProjectId == _projectId);

        if (parsedElementId.HasValue)
        {
            var dir = (direction ?? "both").Trim().ToLowerInvariant();
            dbQuery = dir switch
            {
                "outgoing" => dbQuery.Where(r => r.SourceElementId == parsedElementId.Value),
                "incoming" => dbQuery.Where(r => r.TargetElementId == parsedElementId.Value),
                _ => dbQuery.Where(r => r.SourceElementId == parsedElementId.Value || r.TargetElementId == parsedElementId.Value)
            };
        }

        if (!string.IsNullOrWhiteSpace(relationshipType))
        {
            var rt = relationshipType.Trim();
            dbQuery = dbQuery.Where(r => r.RelationshipType == rt);
        }

        var items = await dbQuery.ToListAsync(ct);
        var endpointLabels = await LoadRelationshipEndpointLabelsAsync(items, ct);


        if (!string.IsNullOrWhiteSpace(query))
        {
            var q = query.Trim();
            items = items.Where(r =>
                r.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.Description.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.RelationshipType.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                (r.SourceElement?.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (r.SourceRelationshipId is { } sourceId && endpointLabels.GetValueOrDefault(sourceId)?.Contains(q, StringComparison.OrdinalIgnoreCase) == true) ||
                (r.TargetElement?.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (r.TargetRelationshipId is { } targetId && endpointLabels.GetValueOrDefault(targetId)?.Contains(q, StringComparison.OrdinalIgnoreCase) == true) ||
                (r.ConditionExpression?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (r.SourceRole?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (r.TargetRole?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();
        }

        var page = items.Take(clampedLimit).ToList();
        RecordCall("search_relationships", "read", $"Beziehungssuche: {items.Count} Treffer", true);

        return new
        {
            totalMatched = items.Count,
            returned = page.Count,
            relationships = page.Select(r => new
            {
                r.Id,
                r.RelationshipType,
                r.Name,
                r.Description,
                sourceId = r.SourceElementId,
                sourceTitle = r.SourceRelationshipId is { } sourceRelationship ? endpointLabels.GetValueOrDefault(sourceRelationship) : r.SourceElement?.Title,
                    sourceRelationshipId = r.SourceRelationshipId,
                    sourceKind = r.SourceRelationshipId.HasValue ? "Relationship" : "Element",
                sourceType = r.SourceRelationshipId.HasValue ? "Relationship" : r.SourceElement?.ElementType,
                targetId = r.TargetElementId,
                targetTitle = r.TargetRelationshipId is { } targetRelationship ? endpointLabels.GetValueOrDefault(targetRelationship) : r.TargetElement?.Title,
                    targetRelationshipId = r.TargetRelationshipId,
                    targetKind = r.TargetRelationshipId.HasValue ? "Relationship" : "Element",
                targetType = r.TargetRelationshipId.HasValue ? "Relationship" : r.TargetElement?.ElementType,
                r.AccessType,
                r.InfluenceModifier,
                r.IsDirected,
                r.SourceMultiplicity,
                r.TargetMultiplicity,
                r.SourceRole,
                r.TargetRole,
                r.Stereotype,
                r.IsDefaultFlow,
                r.ConditionExpression,
                exchangedObjectIds = r.ExchangedObjects.OrderBy(eo => eo.SortOrder).Select(eo => eo.ElementId).ToList()
            })
        };
    }

    private async Task<object> GetViewDetailsAsync(
        [Description("UUID der View (oder exakter View-Name).")] string viewIdOrName,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(viewIdOrName))
        {
            return ToolError("get_view_details", "read", "viewIdOrName darf nicht leer sein.");
        }

        DiagramView? view = null;
        if (Guid.TryParse(viewIdOrName.Trim(), out var parsedId))
        {
            view = await _db.DiagramViews
                .AsNoTracking()
                .AsSplitQuery()
                .Include(v => v.Nodes).ThenInclude(n => n.Element).ThenInclude(e => e!.Tags)
                .Include(v => v.Edges).ThenInclude(e => e.Relationship)
                .Include(v => v.OwnerUser)
                .SingleOrDefaultAsync(v => v.Id == parsedId && v.ProjectId == _projectId, ct);
        }
        else
        {
            var needle = viewIdOrName.Trim();
            var allViews = await _db.DiagramViews
                .AsNoTracking()
                .Where(v => v.ProjectId == _projectId)
                .Select(v => new { v.Id, v.Name })
                .ToListAsync(ct);

            var match = allViews.FirstOrDefault(v => string.Equals(v.Name, needle, StringComparison.OrdinalIgnoreCase))
                        ?? allViews.FirstOrDefault(v => v.Name.Contains(needle, StringComparison.OrdinalIgnoreCase));

            if (match is not null)
            {
                view = await _db.DiagramViews
                    .AsNoTracking()
                    .AsSplitQuery()
                    .Include(v => v.Nodes).ThenInclude(n => n.Element).ThenInclude(e => e!.Tags)
                    .Include(v => v.Edges).ThenInclude(e => e.Relationship)
                    .SingleOrDefaultAsync(v => v.Id == match.Id && v.ProjectId == _projectId, ct);
            }
        }

        if (view is null)
        {
            return ToolError("get_view_details", "read", $"View '{viewIdOrName}' wurde nicht gefunden.");
        }

        var viewpoint = await FindViewpointAsync(view.ViewpointId, ct);
        var deviatingElements = view.Nodes.Where(n => n.Element is not null && viewpoint is not null &&
                !viewpoint.ElementTypes.Contains(n.Element.ElementType))
            .Select(n => new { n.ElementId, n.Element!.Title, n.Element.ElementType }).Distinct().ToList();
        var deviatingEdgeCount = view.Edges.Count(e => e.Relationship is not null && viewpoint is not null &&
            !viewpoint.RelationshipTypes.Contains(e.Relationship.RelationshipType));

        var nodeById = view.Nodes.ToDictionary(n => n.Id);
        object? commentsPayload = null;
        if (_canComment)
        {
            var comments = await _db.ModelComments
                .AsNoTracking()
                .Include(c => c.AuthorUser)
                .Where(c => c.ProjectId == _projectId &&
                            c.TargetType == CommentTargetTypes.View &&
                            c.TargetId == view.Id)
                .OrderBy(c => c.CreatedAt)
                .ToListAsync(ct);

            commentsPayload = comments.Select(c => new
            {
                c.Id,
                c.ParentCommentId,
                author = c.AuthorUser?.DisplayName ?? "Unbekannt",
                c.Body,
                c.IsResolved,
                c.CreatedAt
            });
        }

        RecordCall(
            "get_view_details",
            "read",
            $"View „{view.Name}“ geladen ({view.Nodes.Count} Darstellungen, {view.Edges.Count} Beziehungen)",
            true,
            targetType: "View",
            targetId: view.Id,
            targetLabel: view.Name);

        return new
        {
            view.Id,
            view.Name,
            view.ViewType,
            viewpoint = viewpoint is null ? null : new { viewpoint.Id, viewpoint.Name, viewpoint.IsBuiltIn },
            viewpointDeviations = viewpoint is null ? null : new
            {
                elementCount = deviatingElements.Count,
                relationshipCount = deviatingEdgeCount,
                elements = deviatingElements.Take(20),
            },
            view.ShortCode,
            viewUrl = BuildStudioViewUrl(view.ShortCode),
            view.Description,
            view.PackageId,
            view.Status,
            view.OwnerUserId,
            ownerDisplayName = view.OwnerUserId.HasValue
                ? view.OwnerUser?.DisplayName ?? await _db.Users.AsNoTracking().Where(u => u.Id == view.OwnerUserId.Value).Select(u => u.DisplayName).SingleOrDefaultAsync(ct)
                : null,
            nodes = view.Nodes.Select(n => new
            {
                nodeId = n.Id,
                elementId = n.ElementId,
                title = n.Element?.Title ?? "?",
                alias = n.Element?.Alias ?? "",
                elementType = n.Element?.ElementType ?? "?",
                description = Truncate(n.Element?.Description ?? "", 180),
                parentElementId = n.ParentNodeId.HasValue && nodeById.TryGetValue(n.ParentNodeId.Value, out var parentNode)
                    ? (Guid?)parentNode.ElementId
                    : null,
                parentElementTitle = n.ParentNodeId.HasValue && nodeById.TryGetValue(n.ParentNodeId.Value, out var pNode)
                    ? pNode.Element?.Title
                    : null
            }),
            edges = view.Edges.Select(e => new
            {
                edgeId = e.Id,
                relationshipId = e.RelationshipId,
                relationshipType = e.Relationship?.RelationshipType ?? "?",
                name = e.Relationship?.Name ?? "",
                sourceElementId = e.Relationship?.SourceElementId,
                sourceRelationshipId = e.Relationship?.SourceRelationshipId,
                e.SourceNodeId,
                e.SourceEdgeId,
                sourceTitle = e.SourceNodeId is { } sourceNodeId && nodeById.TryGetValue(sourceNodeId, out var sn) ? sn.Element?.Title : null,
                targetElementId = e.Relationship?.TargetElementId,
                targetRelationshipId = e.Relationship?.TargetRelationshipId,
                e.TargetNodeId,
                e.TargetEdgeId,
                targetTitle = e.TargetNodeId is { } targetNodeId && nodeById.TryGetValue(targetNodeId, out var tn) ? tn.Element?.Title : null,
                conditionExpression = e.Relationship?.ConditionExpression,
                isDefaultFlow = e.Relationship?.IsDefaultFlow
            }),
            comments = commentsPayload
        };
    }

    // =========================================================================
    // COMMENT TOOLS (Commenter & Editor only)
    // =========================================================================

    private async Task<object> ListCommentsAsync(
        [Description("Optionaler Zieltyp: View, Element oder Relationship.")] string? targetType = null,
        [Description("Optionale UUID des Zielobjekts (View, Element oder Relationship).")] string? targetId = null,
        [Description("Auch erledigte Threads einschliessen (Standard: true).")] bool includeResolved = true,
        [Description("Optionaler Suchbegriff im Kommentartext oder Autorennamen.")] string? query = null,
        CancellationToken ct = default)
    {
        if (!_canComment)
        {
            return ToolError("list_comments", "read", "Keine Berechtigung zum Lesen von Kommentaren.");
        }

        if (!string.IsNullOrWhiteSpace(targetType) && !CommentTargetTypes.IsValid(targetType.Trim()))
        {
            return ToolError("list_comments", "read", $"Ungültiger targetType '{targetType}'. Erlaubt: View, Element, Relationship.");
        }

        Guid? parsedTargetId = null;
        if (!string.IsNullOrWhiteSpace(targetId))
        {
            if (!Guid.TryParse(targetId.Trim(), out var tid))
            {
                return ToolError("list_comments", "read", $"Ungültige targetId '{targetId}'.");
            }
            parsedTargetId = tid;
        }

        var dbQuery = _db.ModelComments
            .AsNoTracking()
            .Include(c => c.AuthorUser)
            .Include(c => c.ResolvedByUser)
            .Where(c => c.ProjectId == _projectId);

        if (!string.IsNullOrWhiteSpace(targetType))
        {
            var tt = targetType.Trim();
            dbQuery = dbQuery.Where(c => c.TargetType == tt);
        }

        if (parsedTargetId.HasValue)
        {
            dbQuery = dbQuery.Where(c => c.TargetId == parsedTargetId.Value);
        }

        var items = await dbQuery.OrderBy(c => c.CreatedAt).ThenBy(c => c.Id).ToListAsync(ct);

        if (!includeResolved)
        {
            var resolvedRoots = items.Where(c => c.ParentCommentId is null && c.IsResolved).Select(c => c.Id).ToHashSet();
            items = items.Where(c => !resolvedRoots.Contains(c.Id) &&
                                     (!c.ParentCommentId.HasValue || !resolvedRoots.Contains(c.ParentCommentId.Value)))
                .ToList();
        }

        if (!string.IsNullOrWhiteSpace(query))
        {
            var q = query.Trim();
            var matchingRoots = items
                .Where(c => c.Body.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                            (c.AuthorUser?.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false))
                .Select(c => c.ParentCommentId ?? c.Id)
                .ToHashSet();

            items = items.Where(c => matchingRoots.Contains(c.Id) ||
                                     (c.ParentCommentId.HasValue && matchingRoots.Contains(c.ParentCommentId.Value)))
                .ToList();
        }

        var mentionable = await _commentNotifications.GetMentionableUsersAsync(_projectId, ct);

        RecordCall("list_comments", "read", $"Kommentare geladen ({items.Count} Einträge)", true);

        return new
        {
            count = items.Count,
            comments = items.Take(80).Select(c => new
            {
                c.Id,
                c.TargetType,
                c.TargetId,
                c.ParentCommentId,
                author = c.AuthorUser?.DisplayName ?? "Unbekannt",
                c.Body,
                c.IsResolved,
                resolvedBy = c.ResolvedByUser?.DisplayName,
                c.CreatedAt
            }),
            mentionableUsers = mentionable.Select(u => new { u.Id, u.DisplayName, u.Email, u.Role })
        };
    }

    private async Task<object> CreateCommentAsync(
        [Description("Zieltyp des Kommentars: 'View', 'Element' oder 'Relationship'.")] string targetType,
        [Description("UUID der Ziel-View, des Ziel-Elements oder der Ziel-Beziehung.")] string targetId,
        [Description("Kommentartext (Markdown & Erwähnungen per @Anzeigename möglich, max. 4000 Zeichen).")] string body,
        [Description("Optionale UUID eines Wurzel-Kommentars, falls auf einen bestehenden Thread geantwortet wird.")] string? parentCommentId = null,
        CancellationToken ct = default)
    {
        if (!_allowCommentMutations)
        {
            return ToolError("create_comment", "comment", "Kommentare anlegen ist im aktuellen Modus oder für diese Rolle nicht erlaubt.");
        }

        var normalizedTargetType = targetType?.Trim() ?? string.Empty;
        if (!CommentTargetTypes.IsValid(normalizedTargetType))
        {
            return ToolError("create_comment", "comment", $"Ungültiger targetType '{targetType}'. Erlaubt: View, Element, Relationship.");
        }

        if (!Guid.TryParse(targetId?.Trim(), out var parsedTargetId))
        {
            return ToolError("create_comment", "comment", $"Ungültige targetId '{targetId}'.");
        }

        var trimmedBody = body?.Trim() ?? string.Empty;
        if (trimmedBody.Length == 0)
        {
            return ToolError("create_comment", "comment", "Kommentartext darf nicht leer sein.");
        }

        if (trimmedBody.Length > MaxCommentBodyLength)
        {
            return ToolError("create_comment", "comment", $"Kommentartext darf maximal {MaxCommentBodyLength} Zeichen umfassen.");
        }

        var targetLabel = await ResolveCommentTargetLabelAsync(normalizedTargetType, parsedTargetId, ct);
        if (targetLabel is null)
        {
            return ToolError("create_comment", "comment", $"Ziel ({normalizedTargetType} {parsedTargetId}) wurde im Workspace nicht gefunden.");
        }

        Guid? parsedParentId = null;
        if (!string.IsNullOrWhiteSpace(parentCommentId))
        {
            if (!Guid.TryParse(parentCommentId.Trim(), out var pid))
            {
                return ToolError("create_comment", "comment", $"Ungültige parentCommentId '{parentCommentId}'.");
            }

            var parent = await _db.ModelComments
                .AsNoTracking()
                .SingleOrDefaultAsync(c => c.Id == pid && c.ProjectId == _projectId, ct);

            if (parent is null)
            {
                return ToolError("create_comment", "comment", "Übergeordneter Kommentar wurde im Workspace nicht gefunden.");
            }

            if (parent.ParentCommentId.HasValue)
            {
                return ToolError("create_comment", "comment", "Verschachtelte Antworten auf Antworten werden nicht unterstützt – bitte auf den Wurzel-Kommentar antworten.");
            }

            if (!string.Equals(parent.TargetType, normalizedTargetType, StringComparison.Ordinal) ||
                parent.TargetId != parsedTargetId)
            {
                return ToolError("create_comment", "comment", "Antwort-Ziel muss mit dem Ziel des Wurzel-Kommentars übereinstimmen.");
            }

            parsedParentId = pid;
        }

        var comment = new ModelComment
        {
            Id = Guid.NewGuid(),
            ProjectId = _projectId,
            TargetType = normalizedTargetType,
            TargetId = parsedTargetId,
            ParentCommentId = parsedParentId,
            AuthorUserId = _userId,
            Body = trimmedBody,
            IsResolved = false,
            CreatedAt = _timeProvider.GetUtcNow().UtcDateTime
        };

        _db.ModelComments.Add(comment);
        await _commentNotifications.QueueForNewCommentAsync(comment, explicitMentionIds: null, ct);
        await _db.SaveChangesAsync(ct);

        var loaded = await _db.ModelComments
            .AsNoTracking()
            .Include(c => c.AuthorUser)
            .Include(c => c.ResolvedByUser)
            .SingleAsync(c => c.Id == comment.Id, ct);

        var dto = loaded.ToDto();
        await _notifier.CommentCreatedAsync(_projectId, dto, ct);
        await _commentNotifications.PublishInboxAsync(ct);

        var actionLabel = parsedParentId.HasValue
            ? $"Antwort im Kommentar-Thread an „{targetLabel}“ erfasst"
            : $"Kommentar an „{targetLabel}“ erfasst";

        RecordCall(
            "create_comment",
            "comment",
            actionLabel,
            true,
            targetType: normalizedTargetType,
            targetId: parsedTargetId,
            targetLabel: targetLabel);

        return new
        {
            created = true,
            commentId = dto.Id,
            dto.TargetType,
            dto.TargetId,
            targetLabel,
            dto.ParentCommentId,
            dto.AuthorDisplayName,
            dto.Body,
            dto.CreatedAt
        };
    }

    private async Task<object> ResolveCommentThreadAsync(
        [Description("UUID des Wurzel-Kommentar-Threads.")] string commentId,
        [Description("true = als erledigt markieren, false = wieder öffnen.")] bool isResolved,
        CancellationToken ct = default)
    {
        if (!_allowCommentMutations)
        {
            return ToolError("resolve_comment_thread", "comment", "Kommentar-Status ändern ist im aktuellen Modus oder für diese Rolle nicht erlaubt.");
        }

        if (!Guid.TryParse(commentId?.Trim(), out var parsedId))
        {
            return ToolError("resolve_comment_thread", "comment", $"Ungültige commentId '{commentId}'.");
        }

        var comment = await _db.ModelComments
            .Include(c => c.AuthorUser)
            .Include(c => c.ResolvedByUser)
            .SingleOrDefaultAsync(c => c.Id == parsedId && c.ProjectId == _projectId, ct);

        if (comment is null)
        {
            return ToolError("resolve_comment_thread", "comment", "Kommentar wurde nicht gefunden.");
        }

        if (comment.ParentCommentId.HasValue)
        {
            return ToolError("resolve_comment_thread", "comment", "Nur Wurzel-Kommentare können als erledigt markiert oder wieder geöffnet werden.");
        }

        comment.IsResolved = isResolved;
        if (isResolved)
        {
            comment.ResolvedAt = _timeProvider.GetUtcNow().UtcDateTime;
            comment.ResolvedByUserId = _userId;
        }
        else
        {
            comment.ResolvedAt = null;
            comment.ResolvedByUserId = null;
        }

        await _db.SaveChangesAsync(ct);

        var reloaded = await _db.ModelComments
            .AsNoTracking()
            .Include(c => c.AuthorUser)
            .Include(c => c.ResolvedByUser)
            .SingleAsync(c => c.Id == comment.Id, ct);

        var dto = reloaded.ToDto();
        await _notifier.CommentUpdatedAsync(_projectId, dto, ct);

        var targetLabel = await ResolveCommentTargetLabelAsync(dto.TargetType, dto.TargetId, ct) ?? dto.TargetType;
        RecordCall(
            "resolve_comment_thread",
            "comment",
            isResolved ? $"Kommentar an „{targetLabel}“ erledigt" : $"Kommentar an „{targetLabel}“ wieder geöffnet",
            true,
            targetType: dto.TargetType,
            targetId: dto.TargetId,
            targetLabel: targetLabel);

        return new
        {
            updated = true,
            commentId = dto.Id,
            dto.IsResolved,
            dto.TargetType,
            dto.TargetId
        };
    }

    // =========================================================================
    // MODEL EDIT TOOLS (Editor + allowMutations only)
    // =========================================================================

    private async Task<object> UpdateElementFieldsAsync(
        [Description("UUID des zu bearbeitenden Elements.")] string elementId,
        [Description("Neuer Titel (optional; weglassen zum Beibehalten).")] string? title = null,
        [Description("Neuer Alias / Kürzel (optional; leerer String zum Löschen).")] string? alias = null,
        [Description("Neue Beschreibung (optional).")] string? description = null,
        [Description("Vollständiger neuer Markdown-Notiztext (optional; überschreibt bestehende Notizen).")] string? notes = null,
        [Description("Optionaler Markdown-Text, der sauber an bestehende Notizen angehängt wird (statt zu überschreiben).")] string? appendNotes = null,
        [Description("Optionale Ziel-Package-UUID zum Verschieben des Elements.")] string? packageId = null,
        [Description("Optionaler neuer ElementType (wird gegen bestehende Beziehungen validiert).")] string? elementType = null,
        [Description("Optionaler neuer Stereotyp (z. B. 'service'); zum Entfernen clearStereotype=true setzen.")] string? stereotype = null,
        [Description("true, um den Stereotyp explizit zu entfernen.")] bool clearStereotype = false,
        [Description("Optionale Liste von Tags [{key, value}] zum Hinzufügen/Aktualisieren oder Ersetzen.")] List<ElementTagDto>? tags = null,
        [Description("Modus für 'tags': 'merge' (Standard: bestehende Tags behalten & nach Key aktualisieren/ergänzen) oder 'replace' (komplett ersetzen).")] string? tagsMode = "merge",
        [Description("Optionale Liste von Tag-Schlüsseln, die entfernt werden sollen.")] List<string>? removeTagKeys = null,
        [Description("Optionale neue Liste von UML-Attributzeilen (ersetzt bestehende Attribute).")] List<string>? attributes = null,
        [Description("Optionale neue Liste von UML-Operationszeilen (ersetzt bestehende Operationen).")] List<string>? operations = null,
        [Description("Optionale BPMN Event-Definition (None, Message, Timer, Error, ...).")] string? bpmnEventDefinition = null,
        [Description("Optionales BPMN Interrupting-Flag (für Start-/Boundary-Events).")] bool? bpmnIsInterrupting = null,
        [Description("Optionale BPMN Loop-Charakteristik (None, StandardLoop, MultiInstanceParallel, MultiInstanceSequential).")] string? bpmnLoopCharacteristic = null,
        [Description("Optionales BPMN Compensation-Flag.")] bool? bpmnIsForCompensation = null,
        [Description("Optionales BPMN Ad-hoc-Flag (Sub-Prozesse).")] bool? bpmnIsAdHoc = null,
        [Description("Optionales BPMN Expanded-Flag (Pool / Sub-Prozesse).")] bool? bpmnIsExpanded = null,
        [Description("Optionales BPMN Collection-Flag (Data Objects).")] bool? bpmnIsCollection = null,
        [Description("Optionaler BPMN DataState-Text.")] string? bpmnDataState = null,
        [Description("Optionaler neuer Owner (UUID, E-Mail oder Anzeigename eines aktiven Workspace-Mitglieds) oder 'CLEAR' zum Entfernen. Nur für Owner-relevante Elementtypen.")] string? ownerUserId = null,
        [Description("Optionaler externer Link (http:// oder https://, max. 2048 Zeichen); zum Entfernen clearExternalUrl=true setzen.")] string? externalUrl = null,
        [Description("true, um den externen Link explizit zu entfernen.")] bool clearExternalUrl = false,
        CancellationToken ct = default)
    {
        if (!_allowModelMutations)
        {
            return ToolError("update_element_fields", "edit", "Bearbeiten von Modellelementen ist im aktuellen Modus oder für diese Rolle nicht erlaubt.");
        }

        if (!Guid.TryParse(elementId?.Trim(), out var parsedId))
        {
            return ToolError("update_element_fields", "edit", $"Ungültige elementId '{elementId}'.");
        }

        await using var graphTransaction = elementType is not null
            ? await _db.Database.BeginTransactionAsync(ct) : null;
        if (graphTransaction is not null)
            await RelationshipRuleService.LockWorkspaceAsync(_db, _projectId, ct);

        var existing = await _db.ModelElements
            .AsNoTracking()
            .Include(e => e.Tags)
            .SingleOrDefaultAsync(e => e.Id == parsedId && e.ProjectId == _projectId, ct);

        if (existing is null)
        {
            return ToolError("update_element_fields", "edit", $"Element '{parsedId}' wurde im Workspace nicht gefunden.");
        }

        if (existing.CatalogEntryId.HasValue)
            return ToolError("update_element_fields", "edit", "Katalogreferenzen sind schreibgeschützt.");

        var (access, owners) = await ResolveAccessAndOwnersAsync(ct);
        var hasPackageAuthority = access.CanEditPackageOwner(owners.GetValueOrDefault(existing.PackageId));
        if (!hasPackageAuthority && !access.IsEntityOwner(existing.OwnerUserId))
        {
            return ToolError("update_element_fields", "edit", "Keine Schreibberechtigung: Dieses Stammelement wird von einer anderen Abteilung gepflegt.");
        }

        var ownerSpecified = !string.IsNullOrWhiteSpace(ownerUserId);
        Guid? newOwnerUserId = existing.OwnerUserId;
        if (ownerSpecified)
        {
            var (resolvedOwner, clearOwner, ownerError) = await ResolveOwnerInputAsync(ownerUserId!, ct);
            if (ownerError is not null)
            {
                return ToolError("update_element_fields", "edit", ownerError);
            }
            newOwnerUserId = clearOwner ? null : resolvedOwner;
            ownerSpecified = newOwnerUserId != existing.OwnerUserId;
        }

        if (!hasPackageAuthority &&
            (ownerSpecified ||
             !string.IsNullOrWhiteSpace(packageId) ||
             (!string.IsNullOrWhiteSpace(elementType) && !string.Equals(elementType.Trim(), existing.ElementType, StringComparison.Ordinal))))
        {
            return ToolError("update_element_fields", "edit", "Als Owner darfst du dieses Element inhaltlich pflegen, aber weder verschieben, den Typ ändern noch den Owner neu vergeben.");
        }

        var changedFields = new List<string>();

        var newTitle = existing.Title;
        if (title is not null)
        {
            if (string.IsNullOrWhiteSpace(title) && !ElementTypes.IsJunction(existing.ElementType))
            {
                return ToolError("update_element_fields", "edit", "Titel darf nicht leer sein.");
            }
            newTitle = title.Trim();
            changedFields.Add("Titel");
        }

        var newAlias = existing.Alias;
        if (alias is not null)
        {
            newAlias = alias.Trim();
            changedFields.Add("Alias");
        }

        var newDescription = existing.Description;
        if (description is not null)
        {
            newDescription = description;
            changedFields.Add("Beschreibung");
        }

        var notesChanged = false;
        var newNotes = existing.Notes;
        if (notes is not null)
        {
            newNotes = notes;
            notesChanged = true;
            changedFields.Add("Notizen");
        }
        else if (!string.IsNullOrWhiteSpace(appendNotes))
        {
            newNotes = string.IsNullOrWhiteSpace(existing.Notes)
                ? appendNotes.Trim()
                : $"{existing.Notes.TrimEnd()}\n\n{appendNotes.Trim()}";
            notesChanged = true;
            changedFields.Add("Notizen (+Ergänzung)");
        }

        var stereotypeSpecified = clearStereotype || stereotype is not null;
        var newStereotype = clearStereotype
            ? null
            : (stereotype is not null ? (string.IsNullOrWhiteSpace(stereotype) ? null : stereotype.Trim()) : existing.Stereotype);
        if (newStereotype is { Length: > 100 })
        {
            return ToolError("update_element_fields", "edit", "Stereotyp darf maximal 100 Zeichen lang sein.");
        }
        if (stereotypeSpecified) changedFields.Add("Stereotyp");

        var externalUrlSpecified = clearExternalUrl || externalUrl is not null;
        var newExternalUrl = existing.ExternalUrl;
        if (clearExternalUrl)
        {
            newExternalUrl = null;
        }
        else if (externalUrl is not null)
        {
            if (!ExternalUrlValidator.TryNormalize(externalUrl, out var normalizedExternalUrl, out var urlError))
            {
                return ToolError("update_element_fields", "edit", urlError ?? "Ungültiger Link.");
            }
            newExternalUrl = normalizedExternalUrl;
        }
        if (externalUrlSpecified) changedFields.Add("Link");

        if (!DtoMapper.AreCompartmentLinesValid(attributes, "attributes", out var attrError))
        {
            return ToolError("update_element_fields", "edit", attrError ?? "Ungültige Attribute.");
        }
        if (!DtoMapper.AreCompartmentLinesValid(operations, "operations", out var opError))
        {
            return ToolError("update_element_fields", "edit", opError ?? "Ungültige Operationen.");
        }

        var newAttributesJson = attributes is not null ? DtoMapper.SerializeStringList(attributes) : existing.AttributesJson;
        var newOperationsJson = operations is not null ? DtoMapper.SerializeStringList(operations) : existing.OperationsJson;
        if (attributes is not null) changedFields.Add("Attribute");
        if (operations is not null) changedFields.Add("Operationen");

        var newPackageId = existing.PackageId;
        var packageChanged = false;
        if (!string.IsNullOrWhiteSpace(packageId))
        {
            if (!Guid.TryParse(packageId.Trim(), out var pid))
            {
                return ToolError("update_element_fields", "edit", $"Ungültige packageId '{packageId}'.");
            }

            var pkgExists = await _db.Packages.AsNoTracking().AnyAsync(p => p.Id == pid && p.ProjectId == _projectId, ct);
            if (!pkgExists)
            {
                return ToolError("update_element_fields", "edit", $"Ziel-Package '{pid}' wurde im Workspace nicht gefunden.");
            }

            if (!access.CanEditPackageOwner(owners.GetValueOrDefault(pid)))
            {
                return ToolError("update_element_fields", "edit", "Keine Schreibberechtigung für das Ziel-Package.");
            }

            newPackageId = pid;
            packageChanged = true;
            changedFields.Add("Package");
        }

        var newElementType = existing.ElementType;
        var typeChanged = false;
        if (!string.IsNullOrWhiteSpace(elementType))
        {
            var trimmedType = elementType.Trim();
            if (!ElementTypes.IsValid(trimmedType))
            {
                return ToolError("update_element_fields", "edit", $"Ungültiger elementType '{trimmedType}'.");
            }

            if (!string.Equals(trimmedType, existing.ElementType, StringComparison.Ordinal))
            {
                if (ElementTypes.IsJunction(trimmedType) != ElementTypes.IsJunction(existing.ElementType))
                    return ToolError("update_element_fields", "edit", "Du kannst bei einem Konnektor nur zwischen And Junction und Or Junction wechseln.");

                typeChanged = true;
                var syncPointTypeError = await SynchronizationPointCleanupHelper.ValidateTypeChangeAsync(
                    _db, _projectId, parsedId, existing.ElementType, trimmedType, ct);
                if (syncPointTypeError is not null)
                {
                    return ToolError("update_element_fields", "edit", syncPointTypeError);
                }
                var endpointError = await RelationshipRuleService.ValidateElementTypeChangeForRelationshipEndpointsAsync(
                    _db, _projectId, parsedId, trimmedType, ct);
                if (endpointError is not null)
                    return ToolError("update_element_fields", "edit", endpointError);

                var incidentRels = await _db.ModelRelationships.ElementToElement()
                    .AsNoTracking()
                    .Where(r => r.ProjectId == _projectId && (r.SourceElementId == parsedId || r.TargetElementId == parsedId))
                    .Select(r => new
                    {
                        r.Id,
                        r.RelationshipType,
                        r.SourceElementId,
                        r.TargetElementId,
                        SourceType = r.SourceElement!.ElementType,
                        TargetType = r.TargetElement!.ElementType
                    })
                    .ToListAsync(ct);

                foreach (var rel in incidentRels)
                {
                    var effSrc = rel.SourceElementId == parsedId ? trimmedType : rel.SourceType;
                    var effTgt = rel.SourceElementId == parsedId ? rel.TargetType : trimmedType;
                    if (!ArchiMateRelationshipMatrix.IsRelationshipAllowed(effSrc, effTgt, rel.RelationshipType))
                    {
                        return ToolError("update_element_fields", "edit",
                            $"Elementtyp kann nicht auf '{trimmedType}' geändert werden, da bestehende Beziehung '{rel.RelationshipType}' ({effSrc} -> {effTgt}) laut Metamodell unzulässig wäre.");
                    }
                }

                var junctionEdges = incidentRels.Where(rel => ElementTypes.IsJunction(rel.SourceType) || ElementTypes.IsJunction(rel.TargetType))
                    .Select(rel => new JunctionGraphRelationship(rel.Id, rel.SourceElementId!.Value, rel.TargetElementId!.Value, rel.RelationshipType))
                    .ToList();
                if (junctionEdges.Count > 0)
                {
                    var rules = await RelationshipRuleService.ValidateJunctionChangesAsync(_db, _projectId, junctionEdges,
                        new Dictionary<Guid, string> { [parsedId] = trimmedType }, ct);
                    if (rules.Errors.FirstOrDefault() is { } violation)
                        return ToolError("update_element_fields", "edit", violation.Message);
                }

                newElementType = trimmedType;
                changedFields.Add("Elementtyp");
            }
        }

        var newBpmnEventDef = bpmnEventDefinition is not null
            ? (string.IsNullOrWhiteSpace(bpmnEventDefinition) ? null : bpmnEventDefinition.Trim())
            : (typeChanged && !BpmnRelationshipMatrix.EventElements.Contains(newElementType) ? null : existing.BpmnEventDefinition);

        var newBpmnIsInterrupting = bpmnIsInterrupting.HasValue
            ? bpmnIsInterrupting
            : (typeChanged && newElementType is not (ElementTypes.BpmnStartEvent or ElementTypes.BpmnBoundaryEvent) ? null : existing.BpmnIsInterrupting);

        var newBpmnLoop = bpmnLoopCharacteristic is not null
            ? (string.IsNullOrWhiteSpace(bpmnLoopCharacteristic) ? null : bpmnLoopCharacteristic.Trim())
            : (typeChanged && !BpmnRelationshipMatrix.ActivityElements.Contains(newElementType) ? null : existing.BpmnLoopCharacteristic);

        var newBpmnIsForCompensation = bpmnIsForCompensation.HasValue
            ? bpmnIsForCompensation
            : (typeChanged && !BpmnRelationshipMatrix.ActivityElements.Contains(newElementType) ? null : existing.BpmnIsForCompensation);

        var newBpmnIsAdHoc = bpmnIsAdHoc.HasValue
            ? bpmnIsAdHoc
            : (typeChanged && !BpmnRelationshipMatrix.SubProcessElements.Contains(newElementType) ? null : existing.BpmnIsAdHoc);

        var newBpmnIsExpanded = bpmnIsExpanded.HasValue
            ? bpmnIsExpanded
            : (typeChanged && !BpmnRelationshipMatrix.SubProcessElements.Contains(newElementType) && newElementType != ElementTypes.BpmnPool ? null : existing.BpmnIsExpanded);

        var newBpmnIsCollection = bpmnIsCollection.HasValue
            ? bpmnIsCollection
            : (typeChanged && newElementType is not (ElementTypes.BpmnDataObject or ElementTypes.BpmnDataInput or ElementTypes.BpmnDataOutput) ? null : existing.BpmnIsCollection);

        var newBpmnDataState = bpmnDataState is not null
            ? (string.IsNullOrWhiteSpace(bpmnDataState) ? null : bpmnDataState.Trim())
            : (typeChanged && !BpmnRelationshipMatrix.DataElements.Contains(newElementType) ? null : existing.BpmnDataState);

        var anyBpmnSpecified = bpmnEventDefinition is not null || bpmnIsInterrupting.HasValue ||
                               bpmnLoopCharacteristic is not null || bpmnIsForCompensation.HasValue ||
                               bpmnIsAdHoc.HasValue || bpmnIsExpanded.HasValue ||
                               bpmnIsCollection.HasValue || bpmnDataState is not null;
        if (anyBpmnSpecified) changedFields.Add("BPMN-Eigenschaften");

        if (!BpmnRelationshipMatrix.ValidateElementProperties(
                newElementType,
                newBpmnEventDef,
                newBpmnIsInterrupting,
                newBpmnLoop,
                newBpmnIsForCompensation,
                newBpmnIsAdHoc,
                newBpmnIsExpanded,
                newBpmnIsCollection,
                newBpmnDataState,
                out var bpmnError))
        {
            return ToolError("update_element_fields", "edit", bpmnError ?? "Ungültige BPMN-Eigenschaften.");
        }

        // Resolve tags (merge vs. replace + optional removals)
        var tagsModified = tags is not null || (removeTagKeys is { Count: > 0 });
        List<ElementTagDto>? resolvedTags = null;
        if (tagsModified)
        {
            if (tags is not null && tags.Any(t => string.IsNullOrWhiteSpace(t.Key)))
            {
                return ToolError("update_element_fields", "edit", "Alle Tags benötigen einen nicht-leeren Schlüssel (key).");
            }

            var replaceAll = string.Equals(tagsMode, "replace", StringComparison.OrdinalIgnoreCase);
            var working = replaceAll
                ? new List<ElementTagDto>()
                : existing.Tags.OrderBy(t => t.SortOrder).Select(t => new ElementTagDto(t.Key, t.Value)).ToList();

            if (removeTagKeys is { Count: > 0 })
            {
                var removeSet = removeTagKeys.Where(k => !string.IsNullOrWhiteSpace(k))
                    .Select(k => k.Trim())
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                working = working.Where(t => !removeSet.Contains(t.Key)).ToList();
            }

            if (tags is not null)
            {
                foreach (var incoming in tags)
                {
                    var key = incoming.Key.Trim();
                    var val = incoming.Value ?? string.Empty;
                    var idx = working.FindIndex(t => string.Equals(t.Key, key, StringComparison.OrdinalIgnoreCase));
                    if (idx >= 0)
                    {
                        working[idx] = new ElementTagDto(key, val);
                    }
                    else
                    {
                        working.Add(new ElementTagDto(key, val));
                    }
                }
            }

            resolvedTags = working;
            changedFields.Add("Tags");
        }

        if (ownerSpecified && newOwnerUserId.HasValue)
        {
            var ownerError = Governance.OwnershipService.ValidateOwnerElementType(newElementType);
            if (ownerError is not null)
            {
                return ToolError("update_element_fields", "edit", ownerError);
            }
        }
        if (ownerSpecified)
        {
            // Must be registered before the empty-change guard so an owner-only update is accepted.
            changedFields.Add("Owner");
        }

        if (changedFields.Count == 0)
        {
            return ToolError("update_element_fields", "edit", "Keine zu ändernden Felder angegeben.");
        }

        var clearOwnerDueToType = typeChanged && !OwnerRelevantElementTypes.IsSupported(newElementType) && newOwnerUserId.HasValue;
        if (clearOwnerDueToType)
        {
            newOwnerUserId = null;
        }

        var updatedAt = _timeProvider.GetUtcNow().UtcDateTime;

        async Task ExecuteUpdateAsync()
        {
            var query = _db.ModelElements.Where(e => e.Id == parsedId && e.ProjectId == _projectId);
            await query.ExecuteUpdateAsync(setters =>
            {
                setters.SetProperty(e => e.UpdatedAt, updatedAt);
                if (title is not null) setters.SetProperty(e => e.Title, newTitle);
                if (alias is not null) setters.SetProperty(e => e.Alias, newAlias);
                if (description is not null) setters.SetProperty(e => e.Description, newDescription);
                if (notesChanged) setters.SetProperty(e => e.Notes, newNotes);
                if (externalUrlSpecified) setters.SetProperty(e => e.ExternalUrl, newExternalUrl);
                if (packageChanged) setters.SetProperty(e => e.PackageId, newPackageId);
                if (typeChanged) setters.SetProperty(e => e.ElementType, newElementType);
                if (stereotypeSpecified) setters.SetProperty(e => e.Stereotype, newStereotype);
                if (attributes is not null) setters.SetProperty(e => e.AttributesJson, newAttributesJson);
                if (operations is not null) setters.SetProperty(e => e.OperationsJson, newOperationsJson);
                if (bpmnEventDefinition is not null || typeChanged) setters.SetProperty(e => e.BpmnEventDefinition, newBpmnEventDef);
                if (bpmnIsInterrupting.HasValue || typeChanged) setters.SetProperty(e => e.BpmnIsInterrupting, newBpmnIsInterrupting);
                if (bpmnLoopCharacteristic is not null || typeChanged) setters.SetProperty(e => e.BpmnLoopCharacteristic, newBpmnLoop);
                if (bpmnIsForCompensation.HasValue || typeChanged) setters.SetProperty(e => e.BpmnIsForCompensation, newBpmnIsForCompensation);
                if (bpmnIsAdHoc.HasValue || typeChanged) setters.SetProperty(e => e.BpmnIsAdHoc, newBpmnIsAdHoc);
                if (bpmnIsExpanded.HasValue || typeChanged) setters.SetProperty(e => e.BpmnIsExpanded, newBpmnIsExpanded);
                if (bpmnIsCollection.HasValue || typeChanged) setters.SetProperty(e => e.BpmnIsCollection, newBpmnIsCollection);
                if (bpmnDataState is not null || typeChanged) setters.SetProperty(e => e.BpmnDataState, newBpmnDataState);
                if (ownerSpecified || clearOwnerDueToType) setters.SetProperty(e => e.OwnerUserId, newOwnerUserId);
                if (typeChanged && !TechnologyElementTypes.IsSupported(newElementType))
                {
                    setters.SetProperty(e => e.VendorSupportEndDate, (DateOnly?)null);
                    setters.SetProperty(e => e.TechnologyStandardStatus, (string?)null);
                    setters.SetProperty(e => e.TechnologyAnnualCost, (decimal?)null);
                }
                if (typeChanged && !DataGovernanceElementTypes.IsSupported(newElementType))
                {
                    setters.SetProperty(e => e.DataGranularity, (string?)null);
                    setters.SetProperty(e => e.DataClassification, (string?)null);
                    setters.SetProperty(e => e.DataContainsPersonalData, (bool?)null);
                    setters.SetProperty(e => e.DataIsSensitive, (bool?)null);
                    setters.SetProperty(e => e.DataSensitiveCategory, (string?)null);
                    setters.SetProperty(e => e.DataLegalBasis, (string?)null);
                    setters.SetProperty(e => e.DataRetentionMonths, (int?)null);
                    setters.SetProperty(e => e.DataRetentionTrigger, (string?)null);
                    setters.SetProperty(e => e.DataDeletionMechanism, (string?)null);
                    setters.SetProperty(e => e.DataResidency, (string?)null);
                    setters.SetProperty(e => e.DataConfidentiality, (string?)null);
                    setters.SetProperty(e => e.DataIntegrity, (string?)null);
                    setters.SetProperty(e => e.DataAvailability, (string?)null);
                    setters.SetProperty(e => e.DataStewardUserId, (Guid?)null);
                    setters.SetProperty(e => e.DataSystemOfRecordElementId, (Guid?)null);
                }
            }, ct);
        }

        var clearsExchangedObjects = typeChanged &&
            DataGovernanceElementTypes.IsSupported(existing.ElementType) &&
            !DataGovernanceElementTypes.IsSupported(newElementType);
        var affectedFlowRelIds = new List<Guid>();

        if ((tagsModified && resolvedTags is not null) || clearsExchangedObjects)
        {
            await using var tx = graphTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
            await ExecuteUpdateAsync();
            if (tagsModified && resolvedTags is not null)
            {
                await _db.ElementTags.Where(t => t.ElementId == parsedId).ExecuteDeleteAsync(ct);
                if (resolvedTags.Count > 0)
                {
                    var tagEntities = resolvedTags.Select((t, i) => new ElementTag
                    {
                        Id = Guid.NewGuid(),
                        ElementId = parsedId,
                        Key = t.Key,
                        Value = t.Value,
                        SortOrder = i
                    }).ToList();
                    _db.ElementTags.AddRange(tagEntities);
                    await _db.SaveChangesAsync(ct);
                }
            }
            if (clearsExchangedObjects)
            {
                affectedFlowRelIds = await _db.RelationshipExchangedObjects
                    .AsNoTracking()
                    .Where(eo => eo.ElementId == parsedId && eo.Relationship!.ProjectId == _projectId)
                    .Select(eo => eo.RelationshipId)
                    .Distinct()
                    .ToListAsync(ct);
                if (affectedFlowRelIds.Count > 0)
                {
                    await _db.RelationshipExchangedObjects
                        .Where(eo => eo.ElementId == parsedId && affectedFlowRelIds.Contains(eo.RelationshipId))
                        .ExecuteDeleteAsync(ct);
                }
            }
            if (tx is not null) await tx.CommitAsync(ct);
        }
        else
        {
            await ExecuteUpdateAsync();
        }

        if (graphTransaction is not null) await graphTransaction.CommitAsync(ct);

        var updated = await _db.ModelElements
            .AsNoTracking()
            .Include(e => e.Tags)
            .Include(e => e.LastReviewedByUser)
            .Include(e => e.OwnerUser)
            .SingleAsync(e => e.Id == parsedId && e.ProjectId == _projectId, ct);

        var dto = updated.ToDto();
        await _notifier.ElementUpdatedAsync(_projectId, dto, ct);

        if (affectedFlowRelIds.Count > 0)
        {
            var affectedRels = await _db.ModelRelationships
                .AsNoTracking()
                .Include(r => r.ExchangedObjects)
                .Where(r => r.ProjectId == _projectId && affectedFlowRelIds.Contains(r.Id))
                .ToListAsync(ct);
            foreach (var affectedRel in affectedRels)
            {
                await _notifier.RelationshipUpdatedAsync(_projectId, affectedRel.ToDto(), ct);
            }
        }

        if (typeChanged && existing.ElementType == ElementTypes.ArchiMateDeliverable)
        {
            var affected = await SynchronizationPointCleanupHelper.ClearDeliverableReferencesAsync(_db, _projectId, parsedId, ct);
            await ResolveSynchronizationPointService().BroadcastForElementsAsync(_projectId, affected, ct);
        }

        RecordCall(
            "update_element_fields",
            "edit",
            $"Element „{dto.Title}“ aktualisiert ({string.Join(", ", changedFields)})",
            true,
            targetType: "Element",
            targetId: dto.Id,
            targetLabel: dto.Title);

        return new
        {
            updated = true,
            changedFields,
            element = new
            {
                dto.Id,
                dto.Title,
                dto.Alias,
                dto.ElementType,
                dto.Description,
                dto.Notes,
                dto.ExternalUrl,
                dto.Stereotype,
                dto.Tags,
                dto.Attributes,
                dto.Operations
            }
        };
    }

    private async Task<object> UpdateRelationshipFieldsAsync(
        [Description("UUID der zu bearbeitenden Beziehung.")] string relationshipId,
        [Description("Neuer Beziehungsname / Beschriftung (optional).")] string? name = null,
        [Description("Neue Beschreibung (optional).")] string? description = null,
        [Description("Optionaler neuer Beziehungstyp (wird gegen Metamodell validiert).")] string? relationshipType = null,
        [Description("Optionaler ArchiMate AccessType (Access, Read, Write, ReadWrite).")] string? accessType = null,
        [Description("Optionaler ArchiMate InfluenceModifier (+, ++, -, --, +/-).")] string? influenceModifier = null,
        [Description("Optionales ArchiMate IsDirected-Flag (Association).")] bool? isDirected = null,
        [Description("Optionale UML Quell-Multiplizität (z. B. 1, 0..*).")] string? sourceMultiplicity = null,
        [Description("Optionale UML Ziel-Multiplizität.")] string? targetMultiplicity = null,
        [Description("Optionale UML Quell-Rolle.")] string? sourceRole = null,
        [Description("Optionale UML Ziel-Rolle.")] string? targetRole = null,
        [Description("Optionaler Stereotyp.")] string? stereotype = null,
        [Description("Optionales BPMN DefaultFlow-Flag (SequenceFlow).")] bool? isDefaultFlow = null,
        [Description("Optionale BPMN ConditionExpression (SequenceFlow).")] string? conditionExpression = null,
        [Description("Optionale explizite CRUD-Flags einer Access-Beziehung (Teilmenge von C, R, U, D, z. B. 'CRU'). Leerer String löscht die Flags (Fallback auf AccessType).")] string? crudFlags = null,
        [Description("Optional: markiert eine Access-Beziehung als führende Quelle (System of Record) des Datenobjekts.")] bool? isSystemOfRecord = null,
        [Description("Optionale Liste von Business-Object-/Data-Object-UUIDs für Flow-Beziehungen (leere Liste [] leert die Zuordnung; null = unverändert).")] List<string>? exchangedObjectIds = null,
        CancellationToken ct = default)
    {
        if (!_allowModelMutations)
        {
            return ToolError("update_relationship_fields", "edit", "Bearbeiten von Beziehungen ist im aktuellen Modus oder für diese Rolle nicht erlaubt.");
        }

        if (!Guid.TryParse(relationshipId?.Trim(), out var parsedId))
        {
            return ToolError("update_relationship_fields", "edit", $"Ungültige relationshipId '{relationshipId}'.");
        }

        await using var graphTransaction = relationshipType is not null
            ? await _db.Database.BeginTransactionAsync(ct) : null;
        if (graphTransaction is not null)
            await RelationshipRuleService.LockWorkspaceAsync(_db, _projectId, ct);

        var rel = await _db.ModelRelationships
            .Include(r => r.ExchangedObjects)
            .SingleOrDefaultAsync(r => r.Id == parsedId && r.ProjectId == _projectId, ct);

        if (rel is null)
        {
            return ToolError("update_relationship_fields", "edit", $"Beziehung '{parsedId}' wurde nicht gefunden.");
        }

        var source = await RelationshipEndpointResolver.ResolveAsync(_db, _projectId, rel.SourceElementId, rel.SourceRelationshipId, ct);
        var target = await RelationshipEndpointResolver.ResolveAsync(_db, _projectId, rel.TargetElementId, rel.TargetRelationshipId, ct);
        var (access, owners) = await ResolveAccessAndOwnersAsync(ct);
        if (source is null || target is null || (!source.CanAuthor(access, owners) && !target.CanAuthor(access, owners)))
        {
            return ToolError("update_relationship_fields", "edit", "Keine Schreibberechtigung zum Bearbeiten dieser Beziehung.");
        }

        var newType = !string.IsNullOrWhiteSpace(relationshipType) ? relationshipType.Trim() : rel.RelationshipType;
        var typeChanged = !string.Equals(newType, rel.RelationshipType, StringComparison.Ordinal);

        var newAccessType = accessType is not null
            ? (string.IsNullOrWhiteSpace(accessType) ? null : accessType.Trim())
            : (typeChanged && newType != RelationshipTypes.Access ? null : rel.AccessType);

        var newInfluenceModifier = influenceModifier is not null
            ? (string.IsNullOrWhiteSpace(influenceModifier) ? null : influenceModifier.Trim())
            : (typeChanged && newType != RelationshipTypes.Influence ? null : rel.InfluenceModifier);

        var newIsDirected = isDirected.HasValue
            ? isDirected
            : (typeChanged && newType != RelationshipTypes.Association ? null : rel.IsDirected);

        var supportsMultiplicity = UmlRelationshipMatrix.MultiplicityRelationships.Contains(newType);

        var newSourceMult = sourceMultiplicity is not null
            ? (string.IsNullOrWhiteSpace(sourceMultiplicity) ? null : sourceMultiplicity.Trim())
            : (typeChanged && !supportsMultiplicity ? null : rel.SourceMultiplicity);

        var newTargetMult = targetMultiplicity is not null
            ? (string.IsNullOrWhiteSpace(targetMultiplicity) ? null : targetMultiplicity.Trim())
            : (typeChanged && !supportsMultiplicity ? null : rel.TargetMultiplicity);

        var newSourceRole = sourceRole is not null
            ? (string.IsNullOrWhiteSpace(sourceRole) ? null : sourceRole.Trim())
            : (typeChanged && !supportsMultiplicity ? null : rel.SourceRole);

        var newTargetRole = targetRole is not null
            ? (string.IsNullOrWhiteSpace(targetRole) ? null : targetRole.Trim())
            : (typeChanged && !supportsMultiplicity ? null : rel.TargetRole);

        var newStereotype = stereotype is not null
            ? (string.IsNullOrWhiteSpace(stereotype) ? null : stereotype.Trim())
            : rel.Stereotype;

        var newIsDefaultFlow = isDefaultFlow.HasValue
            ? isDefaultFlow
            : (typeChanged && newType != RelationshipTypes.SequenceFlow ? null : rel.IsDefaultFlow);

        var newCondition = conditionExpression is not null
            ? (string.IsNullOrWhiteSpace(conditionExpression) ? null : conditionExpression.Trim())
            : (typeChanged && newType != RelationshipTypes.SequenceFlow ? null : rel.ConditionExpression);

        string? newCrudFlags;
        if (crudFlags is not null)
        {
            if (string.IsNullOrWhiteSpace(crudFlags))
            {
                newCrudFlags = null;
            }
            else
            {
                newCrudFlags = CrudFlags.Normalize(crudFlags);
                if (newCrudFlags is null)
                {
                    return ToolError("update_relationship_fields", "edit", $"Ungültige crudFlags '{crudFlags}'. Erlaubt: Teilmenge der Buchstaben C, R, U, D.");
                }
            }
        }
        else
        {
            newCrudFlags = typeChanged && newType != RelationshipTypes.Access ? null : rel.CrudFlags;
        }

        var newIsSystemOfRecord = isSystemOfRecord.HasValue
            ? isSystemOfRecord.Value
            : (typeChanged && newType != RelationshipTypes.Access ? false : rel.IsSystemOfRecord);

        List<Guid>? desiredExchangedObjectIds = null;
        if (exchangedObjectIds is not null)
        {
            var parsedList = new List<Guid>(exchangedObjectIds.Count);
            var seen = new HashSet<Guid>();
            foreach (var rawId in exchangedObjectIds)
            {
                if (!Guid.TryParse(rawId?.Trim(), out var gid))
                {
                    return ToolError("update_relationship_fields", "edit", $"Ungültige UUID '{rawId}' in exchangedObjectIds.");
                }
                if (seen.Add(gid))
                {
                    parsedList.Add(gid);
                }
            }

            if (!string.Equals(newType, RelationshipTypes.Flow, StringComparison.Ordinal))
            {
                if (parsedList.Count > 0)
                {
                    return ToolError("update_relationship_fields", "edit", "exchangedObjectIds sind nur für Flow-Beziehungen zulässig.");
                }
                desiredExchangedObjectIds = new List<Guid>();
            }
            else
            {
                if (parsedList.Count > 0)
                {
                    var foundObjs = await _db.ModelElements
                        .AsNoTracking()
                        .Where(e => e.ProjectId == _projectId && parsedList.Contains(e.Id))
                        .Select(e => new { e.Id, e.ElementType })
                        .ToDictionaryAsync(e => e.Id, ct);

                    foreach (var oid in parsedList)
                    {
                        if (!foundObjs.TryGetValue(oid, out var objEl))
                        {
                            return ToolError("update_relationship_fields", "edit", $"Das Element „{oid:D}“ wurde in diesem Workspace nicht gefunden.");
                        }
                        if (!DataGovernanceElementTypes.IsSupported(objEl.ElementType))
                        {
                            return ToolError("update_relationship_fields", "edit", $"Element „{oid:D}“ hat den Typ „{objEl.ElementType}“ und ist als ausgetauschtes Objekt nicht zulässig (erwartet: ArchiMate_BusinessObject oder ArchiMate_DataObject).");
                        }
                    }
                }
                desiredExchangedObjectIds = parsedList;
            }
        }
        else if (typeChanged && newType != RelationshipTypes.Flow && rel.ExchangedObjects.Count > 0)
        {
            desiredExchangedObjectIds = new List<Guid>();
        }

        if (!ArchiMateRelationshipEndpointRules.ValidateRelationship(
                source.Type,
                target.Type,
                newType,
                newAccessType,
                newInfluenceModifier,
                newIsDirected,
                out var validationError,
                out _,
                newSourceMult,
                newTargetMult,
                newSourceRole,
                newTargetRole,
                newStereotype,
                newIsDefaultFlow,
                newCondition,
                newCrudFlags,
                newIsSystemOfRecord))
        {
            return ToolError("update_relationship_fields", "edit", validationError ?? "Ungültige Beziehungseigenschaften.");
        }

        if (typeChanged && (ElementTypes.IsJunction(source.Type.ElementType) || ElementTypes.IsJunction(target.Type.ElementType)))
        {
            var candidate = JunctionGraphRelationship.From(rel) with { RelationshipType = newType };
            var rules = await RelationshipRuleService.ValidateJunctionChangesAsync(_db, _projectId, [candidate], null, ct);
            if (rules.Errors.FirstOrDefault() is { } violation)
                return ToolError("update_relationship_fields", "edit", violation.Message);
        }

        rel.RelationshipType = newType;
        if (name is not null) rel.Name = name.Trim();
        if (description is not null) rel.Description = description;
        rel.AccessType = newAccessType;
        rel.InfluenceModifier = newInfluenceModifier;
        rel.IsDirected = newIsDirected;
        rel.SourceMultiplicity = newSourceMult;
        rel.TargetMultiplicity = newTargetMult;
        rel.SourceRole = newSourceRole;
        rel.TargetRole = newTargetRole;
        rel.Stereotype = newStereotype;
        rel.IsDefaultFlow = newIsDefaultFlow;
        rel.ConditionExpression = newCondition;
        rel.CrudFlags = newCrudFlags;
        rel.IsSystemOfRecord = newIsSystemOfRecord;

        if (desiredExchangedObjectIds is not null)
        {
            var desiredSet = desiredExchangedObjectIds.ToHashSet();
            var toRemove = rel.ExchangedObjects.Where(eo => !desiredSet.Contains(eo.ElementId)).ToList();
            foreach (var item in toRemove)
            {
                rel.ExchangedObjects.Remove(item);
                _db.RelationshipExchangedObjects.Remove(item);
            }

            var existingByElementId = rel.ExchangedObjects.ToDictionary(eo => eo.ElementId);
            for (var i = 0; i < desiredExchangedObjectIds.Count; i++)
            {
                var oid = desiredExchangedObjectIds[i];
                if (existingByElementId.TryGetValue(oid, out var existingEntry))
                {
                    existingEntry.SortOrder = i;
                }
                else
                {
                    rel.ExchangedObjects.Add(new RelationshipExchangedObject
                    {
                        RelationshipId = rel.Id,
                        ElementId = oid,
                        SortOrder = i
                    });
                }
            }
        }

        await _db.SaveChangesAsync(ct);
        if (graphTransaction is not null) await graphTransaction.CommitAsync(ct);

        var dto = rel.ToDto();
        await _notifier.RelationshipUpdatedAsync(_projectId, dto, ct);

        var label = $"{source.Label} → {target.Label}";
        RecordCall(
            "update_relationship_fields",
            "edit",
            $"Beziehung „{label}“ ({dto.RelationshipType}) aktualisiert",
            true,
            targetType: "Relationship",
            targetId: dto.Id,
            targetLabel: label);

        return new { updated = true, relationship = dto };
    }

    private async Task<object> UpdateViewFieldsAsync(
        [Description("UUID der zu bearbeitenden View.")] string viewId,
        [Description("Neuer View-Name (optional).")] string? name = null,
        [Description("Neue View-Beschreibung (optional).")] string? description = null,
        [Description("Optionaler neuer View-Status: Draft, InReview, Approved oder Deprecated.")] string? status = null,
        [Description("Optionaler neuer View-Owner (UUID, E-Mail oder Anzeigename eines aktiven Workspace-Mitglieds) oder 'CLEAR' zum Entfernen.")] string? ownerUserId = null,
        [Description("Optionaler Viewpoint als UUID oder Name (siehe list_viewpoints) oder CLEAR zum Entfernen.")] string? viewpointId = null,
        CancellationToken ct = default)
    {
        if (!_allowModelMutations)
        {
            return ToolError("update_view_fields", "edit", "Bearbeiten von Views ist im aktuellen Modus oder für diese Rolle nicht erlaubt.");
        }

        if (!Guid.TryParse(viewId?.Trim(), out var parsedId))
        {
            return ToolError("update_view_fields", "edit", $"Ungültige viewId '{viewId}'.");
        }

        await using var viewpointTx = string.IsNullOrWhiteSpace(viewpointId)
            ? null : await _db.Database.BeginTransactionAsync(ct);
        if (viewpointTx is not null) await new ViewpointService(_db).LockWorkspaceTenantAsync(_projectId, ct);

        var view = await _db.DiagramViews
            .AsSplitQuery()
            .Include(v => v.Nodes)
            .Include(v => v.Edges)
            .Include(v => v.OwnerUser)
            .SingleOrDefaultAsync(v => v.Id == parsedId && v.ProjectId == _projectId, ct);

        if (view is null)
        {
            return ToolError("update_view_fields", "edit", $"View '{parsedId}' wurde nicht gefunden.");
        }

        var (access, owners) = await ResolveAccessAndOwnersAsync(ct);
        var hasPackageAuthority = access.CanEditPackageOwner(owners.GetValueOrDefault(view.PackageId));
        if (!hasPackageAuthority && !access.IsEntityOwner(view.OwnerUserId))
        {
            return ToolError("update_view_fields", "edit", "Keine Schreibberechtigung: Diese View gehört einer anderen Abteilung.");
        }

        if (view.IsLocked)
            return ToolError("update_view_fields", "edit", "Die View ist schreibgeschützt. Bitte hebe zuerst den Schreibschutz auf.");

        var viewpoint = await FindViewpointAsync(view.ViewpointId, ct);
        if (!string.IsNullOrWhiteSpace(viewpointId))
        {
            var resolved = await ResolveViewpointInputAsync(viewpointId, view.ViewType, ct);
            if (resolved.Error is not null) return ToolError("update_view_fields", "edit", resolved.Error);
            viewpoint = resolved.Viewpoint;
            view.ViewpointId = viewpoint?.Id;
        }

        if (!string.IsNullOrWhiteSpace(ownerUserId))
        {
            var (resolvedOwner, clearOwner, ownerError) = await ResolveOwnerInputAsync(ownerUserId, ct);
            if (ownerError is not null)
            {
                return ToolError("update_view_fields", "edit", ownerError);
            }

            var target = clearOwner ? null : resolvedOwner;
            if (target != view.OwnerUserId)
            {
                if (!hasPackageAuthority)
                {
                    return ToolError("update_view_fields", "edit", "Den View-Owner darf nur die zuständige Abteilung neu vergeben.");
                }
                view.OwnerUserId = target;
            }
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            var trimmedStatus = status.Trim();
            if (!ViewStatuses.IsValid(trimmedStatus))
            {
                return ToolError("update_view_fields", "edit", $"Ungültiger Status '{trimmedStatus}'. Erlaubt: {string.Join(", ", ViewStatuses.Allowed)}.");
            }
            view.Status = trimmedStatus;
        }

        if (name is not null)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return ToolError("update_view_fields", "edit", "View-Name darf nicht leer sein.");
            }
            view.Name = name.Trim();
        }

        if (description is not null)
        {
            view.Description = description;
        }

        await _db.SaveChangesAsync(ct);
        if (viewpointTx is not null) await viewpointTx.CommitAsync(ct);
        if (view.OwnerUserId.HasValue)
        {
            await _db.Entry(view).Reference(v => v.OwnerUser).LoadAsync(ct);
        }
        var dto = view.ToDto();
        await _notifier.ViewUpdatedAsync(_projectId, dto, ct);

        RecordCall(
            "update_view_fields",
            "edit",
            $"View „{dto.Name}“ aktualisiert",
            true,
            targetType: "View",
            targetId: dto.Id,
            targetLabel: dto.Name);

        return new { updated = true, view = new { dto.Id, dto.Name, dto.Description, dto.ViewType, dto.ViewpointId, viewpointName = viewpoint?.Name } };
    }

    private async Task<object> UpdatePackageFieldsAsync(
        [Description("UUID des zu bearbeitenden Packages.")] string packageId,
        [Description("Neuer Package-Name (optional).")] string? name = null,
        [Description("Neue Package-Beschreibung (optional).")] string? description = null,
        CancellationToken ct = default)
    {
        if (!_allowModelMutations)
        {
            return ToolError("update_package_fields", "edit", "Bearbeiten von Packages ist im aktuellen Modus oder für diese Rolle nicht erlaubt.");
        }

        if (!Guid.TryParse(packageId?.Trim(), out var parsedId))
        {
            return ToolError("update_package_fields", "edit", $"Ungültige packageId '{packageId}'.");
        }

        var pkg = await _db.Packages
            .SingleOrDefaultAsync(p => p.Id == parsedId && p.ProjectId == _projectId, ct);

        if (pkg is null)
        {
            return ToolError("update_package_fields", "edit", $"Package '{parsedId}' wurde nicht gefunden.");
        }

        var (access, owners) = await ResolveAccessAndOwnersAsync(ct);
        if (!access.CanEditPackageOwner(owners.GetValueOrDefault(pkg.Id)))
        {
            return ToolError("update_package_fields", "edit", "Keine Schreibberechtigung: Dieses Package gehört einer anderen Abteilung.");
        }

        if (name is not null)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return ToolError("update_package_fields", "edit", "Package-Name darf nicht leer sein.");
            }
            pkg.Name = name.Trim();
        }

        if (description is not null)
        {
            pkg.Description = description;
        }

        await _db.SaveChangesAsync(ct);
        var dto = pkg.ToDto();
        await _notifier.PackageUpdatedAsync(_projectId, dto, ct);

        RecordCall(
            "update_package_fields",
            "edit",
            $"Package „{dto.Name}“ aktualisiert",
            true,
            targetType: "Package",
            targetId: dto.Id,
            targetLabel: dto.Name);

        return new { updated = true, package = dto };
    }

    // =========================================================================
    // HELPERS
    // =========================================================================

    private object ToolError(string toolName, string kind, string message)
    {
        RecordCall(toolName, kind, message, success: false, error: message);
        return new { error = message };
    }

    /// <summary>
    /// Resolves an owner input (UUID, e-mail or display name; 'CLEAR' clears) against active project members.
    /// </summary>
    private async Task<(Guid? OwnerUserId, bool Clear, string? Error)> ResolveOwnerInputAsync(string input, CancellationToken ct)
    {
        var trimmed = input.Trim();
        if (string.Equals(trimmed, "CLEAR", StringComparison.OrdinalIgnoreCase))
        {
            return (null, true, null);
        }

        var members = await new Governance.OwnershipService(_db).GetAssignableOwnersAsync(_projectId, ct);
        if (Guid.TryParse(trimmed, out var gid))
        {
            return members.Any(m => m.UserId == gid)
                ? (gid, false, null)
                : (null, false, "Als Owner können nur aktive Benutzer mit Zugriff auf diesen Workspace eingetragen werden.");
        }

        var matches = members
            .Where(m => string.Equals(m.Email, trimmed, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(m.DisplayName, trimmed, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return matches.Count == 1
            ? (matches[0].UserId, false, null)
            : (null, false, $"Owner '{trimmed}' konnte keinem eindeutigen aktiven Workspace-Mitglied zugeordnet werden.");
    }

    private async Task<(ProjectAccessResult Access, Dictionary<Guid, Guid?> Owners)> ResolveAccessAndOwnersAsync(CancellationToken ct)
    {
        var svc = new ProjectAccessService(_db);
        var access = await svc.GetProjectAccessAsync(_userId, _projectId, ct);
        var owners = await svc.ResolveEffectivePackageOwnersAsync(_projectId, ct);
        return (access, owners);
    }

    private void RecordCall(
        string toolName,
        string kind,
        string summary,
        bool success,
        string? targetType = null,
        Guid? targetId = null,
        string? targetLabel = null,
        string? error = null)
    {
        var entry = new AiChatToolCallDto(
            ToolName: toolName,
            Kind: kind,
            Summary: summary,
            Success: success,
            TargetType: targetType,
            TargetId: targetId,
            TargetLabel: targetLabel,
            Error: error,
            ProjectId: _projectId == Guid.Empty ? null : _projectId);

        _executedCalls.Add(entry);
        _onToolExecuted?.Invoke(entry);
    }

    private async Task<Dictionary<Guid, string>> LoadRelationshipEndpointLabelsAsync(
        IEnumerable<ModelRelationship> relationships, CancellationToken ct)
    {
        var ids = relationships.SelectMany(relationship =>
            new[] { relationship.SourceRelationshipId, relationship.TargetRelationshipId }).OfType<Guid>().Distinct();
        var labels = new Dictionary<Guid, string>();
        foreach (var id in ids)
        {
            var endpoint = await RelationshipEndpointResolver.ResolveAsync(_db, _projectId, null, id, ct);
            if (endpoint is not null)
                labels[id] = endpoint.Label;
        }
        return labels;
    }

    private async Task<string?> ResolveCommentTargetLabelAsync(string targetType, Guid targetId, CancellationToken ct)
    {
        switch (targetType)
        {
            case CommentTargetTypes.View:
                return await _db.DiagramViews.AsNoTracking()
                    .Where(v => v.Id == targetId && v.ProjectId == _projectId)
                    .Select(v => v.Name)
                    .SingleOrDefaultAsync(ct);

            case CommentTargetTypes.Element:
                return await _db.ModelElements.AsNoTracking()
                    .Where(e => e.Id == targetId && e.ProjectId == _projectId)
                    .Select(e => e.Title)
                    .SingleOrDefaultAsync(ct);

            case CommentTargetTypes.Relationship:
                var endpoint = await RelationshipEndpointResolver.ResolveAsync(_db, _projectId, null, targetId, ct);
                return endpoint?.Label;

            default:
                return null;
        }
    }

    private static int ScoreElementMatch(ModelElement e, string query)
    {
        var score = 0;
        if (string.Equals(e.Title, query, StringComparison.OrdinalIgnoreCase)) score += 100;
        else if (e.Title.Contains(query, StringComparison.OrdinalIgnoreCase)) score += 60;

        if (!string.IsNullOrWhiteSpace(e.Alias))
        {
            if (string.Equals(e.Alias, query, StringComparison.OrdinalIgnoreCase)) score += 90;
            else if (e.Alias.Contains(query, StringComparison.OrdinalIgnoreCase)) score += 50;
        }

        if (!string.IsNullOrWhiteSpace(e.Stereotype) && e.Stereotype.Contains(query, StringComparison.OrdinalIgnoreCase)) score += 25;
        if (!string.IsNullOrWhiteSpace(e.Description) && e.Description.Contains(query, StringComparison.OrdinalIgnoreCase)) score += 20;
        if (!string.IsNullOrWhiteSpace(e.Notes) && e.Notes.Contains(query, StringComparison.OrdinalIgnoreCase)) score += 15;
        if (e.Tags.Any(t => t.Key.Contains(query, StringComparison.OrdinalIgnoreCase) || t.Value.Contains(query, StringComparison.OrdinalIgnoreCase))) score += 25;

        // Token-based fallback for multi-word queries
        if (score == 0 && query.Contains(' '))
        {
            var tokens = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var matchedTokens = 0;
            foreach (var tok in tokens)
            {
                if (tok.Length < 2) continue;
                if (e.Title.Contains(tok, StringComparison.OrdinalIgnoreCase) ||
                    e.Alias.Contains(tok, StringComparison.OrdinalIgnoreCase) ||
                    e.Description.Contains(tok, StringComparison.OrdinalIgnoreCase) ||
                    e.Notes.Contains(tok, StringComparison.OrdinalIgnoreCase) ||
                    e.Tags.Any(t => t.Key.Contains(tok, StringComparison.OrdinalIgnoreCase) || t.Value.Contains(tok, StringComparison.OrdinalIgnoreCase)))
                {
                    matchedTokens++;
                }
            }
            if (matchedTokens > 0) score += matchedTokens * 10;
        }

        return score;
    }

    public static Dictionary<Guid, string> BuildPackagePaths(
        IReadOnlyList<ModelRoot> roots,
        IReadOnlyList<Package> packages)
    {
        var rootById = roots.ToDictionary(r => r.Id, r => r.Name);
        var pkgById = packages.ToDictionary(p => p.Id);
        var result = new Dictionary<Guid, string>(packages.Count);

        foreach (var pkg in packages)
        {
            var segments = new List<string>();
            var visited = new HashSet<Guid>();
            Package? cursor = pkg;
            while (cursor is not null && visited.Add(cursor.Id))
            {
                segments.Add(cursor.Name);
                cursor = cursor.ParentPackageId.HasValue && pkgById.TryGetValue(cursor.ParentPackageId.Value, out var parent)
                    ? parent
                    : null;
            }
            if (rootById.TryGetValue(pkg.ModelRootId, out var rootName))
            {
                segments.Add(rootName);
            }
            segments.Reverse();
            result[pkg.Id] = string.Join(" / ", segments);
        }

        return result;
    }

    // =========================================================================
    // DIAGRAM PROPOSAL TOOLS (Editor + AllowMutations only)
    // =========================================================================

    private async Task<object> ProposeNewDiagramViewAsync(
        [Description("Ausführliche Beschreibung, welche Elemente, Abläufe, Rollen oder Beziehungen in der neuen View dargestellt werden sollen.")] string prompt,
        [Description("Notation der neuen View: 'ArchiMate', 'UML' oder 'BPMN' (Standard: ArchiMate).")] string? notation = "ArchiMate",
        [Description("Optionaler konkreter Diagrammtyp, z. B. ArchiMateLayered, ArchiMateApplication, UmlClass, UmlComponent, UmlSequence, BpmnCollaboration, BpmnProcess.")] string? viewType = null,
        [Description("Optionaler gewünschter Name für die neue View.")] string? viewName = null,
        [Description("Optionale Ziel-Package-UUID für die neue View.")] string? targetPackageId = null,
        [Description("Optional: true, falls ausschliesslich bestehende Modellelemente wiederverwendet und keine neuen Elemente angelegt werden sollen.")] bool reuseOnly = false,
        CancellationToken ct = default)
    {
        if (!_allowModelMutations)
        {
            return ToolError("propose_new_diagram_view", "diagram", "View-Erstellung ist nur mit der Rolle Bearbeiten erlaubt.");
        }

        if (string.IsNullOrWhiteSpace(prompt))
        {
            return ToolError("propose_new_diagram_view", "diagram", "Bitte eine Beschreibung für die gewünschte View angeben.");
        }

        Guid? parsedPkgId = null;
        if (!string.IsNullOrWhiteSpace(targetPackageId) && Guid.TryParse(targetPackageId.Trim(), out var pid))
        {
            parsedPkgId = pid;
        }

        var request = new GenerateAiDiagramRequest(
            Prompt: prompt.Trim(),
            Mode: "createView",
            Notation: string.IsNullOrWhiteSpace(notation) ? ModelNotations.ArchiMate : notation.Trim(),
            TargetViewId: null,
            ViewType: string.IsNullOrWhiteSpace(viewType) ? null : viewType.Trim(),
            ViewName: string.IsNullOrWhiteSpace(viewName) ? null : viewName.Trim(),
            TargetPackageId: parsedPkgId,
            ReuseOnly: reuseOnly,
            ReasoningEffort: _reasoningEffort,
            Provider: _provider,
            ModelId: _modelId);

        _onDiagramProgress?.Invoke("Erstelle neuen View-Entwurf mit Metamodell-Prüfung …");

        var access = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
        var draft = await _diagramService.GenerateDraftAsync(
            _projectId,
            request,
            ct,
            onProgress: update => _onDiagramProgress?.Invoke($"View-Entwurf: {update.StatusMessage}"),
            access: access);

        GeneratedDiagramDraft = draft;
        GeneratedDiagramPrompt = request.Prompt;

        var summary = $"Vorschau „{draft.ProposedViewName}“ ({draft.Stats.ReusedElements} best., {draft.Stats.NewElements} neu)";
        RecordCall(
            "propose_new_diagram_view",
            "diagram",
            summary,
            true,
            targetType: "View",
            targetLabel: draft.ProposedViewName);

        return new
        {
            stagedOnCanvas = true,
            mode = draft.Mode,
            notation = draft.Notation,
            proposedViewName = draft.ProposedViewName,
            proposedViewType = draft.ProposedViewType,
            reusedElements = draft.Stats.ReusedElements,
            newElements = draft.Stats.NewElements,
            reusedRelationships = draft.Stats.ReusedRelationships,
            newRelationships = draft.Stats.NewRelationships,
            warnings = draft.Warnings,
            elementTitles = draft.Elements.Select(e => $"{(e.IsExisting ? "[Bestehend]" : "[Neu]")} {e.Title} ({e.ElementType})").ToList()
        };
    }

    private async Task<object> ProposeExtendDiagramViewAsync(
        [Description("Ausführliche Beschreibung, welche Elemente und Beziehungen in der bestehenden View ergänzt werden sollen.")] string prompt,
        [Description("Optionale UUID der zu erweiternden Ziel-View (leer lassen für die aktuell geöffnete View im Studio).")] string? targetViewId = null,
        [Description("Optional: true, falls nur bestehende Modellelemente ergänzt und keine neuen Elemente angelegt werden sollen.")] bool reuseOnly = false,
        CancellationToken ct = default)
    {
        if (!_allowModelMutations)
        {
            return ToolError("propose_extend_diagram_view", "diagram", "View-Erweiterung ist nur mit der Rolle Bearbeiten erlaubt.");
        }

        if (string.IsNullOrWhiteSpace(prompt))
        {
            return ToolError("propose_extend_diagram_view", "diagram", "Bitte beschreiben, womit die View erweitert werden soll.");
        }

        Guid? resolvedViewId = null;
        if (!string.IsNullOrWhiteSpace(targetViewId) && Guid.TryParse(targetViewId.Trim(), out var vid))
        {
            resolvedViewId = vid;
        }
        else if (_activeViewId.HasValue)
        {
            resolvedViewId = _activeViewId.Value;
        }

        if (!resolvedViewId.HasValue)
        {
            return ToolError("propose_extend_diagram_view", "diagram", "Keine aktive Ziel-View vorhanden. Bitte entweder eine View öffnen oder targetViewId angeben (oder propose_new_diagram_view verwenden).");
        }

        var request = new GenerateAiDiagramRequest(
            Prompt: prompt.Trim(),
            Mode: "extendView",
            Notation: null,
            TargetViewId: resolvedViewId.Value,
            ViewType: null,
            ViewName: null,
            TargetPackageId: null,
            ReuseOnly: reuseOnly,
            ReasoningEffort: _reasoningEffort,
            Provider: _provider,
            ModelId: _modelId);

        _onDiagramProgress?.Invoke("Erzeuge Erweiterungs-Entwurf für die View …");

        var access = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
        var draft = await _diagramService.GenerateDraftAsync(
            _projectId,
            request,
            ct,
            onProgress: update => _onDiagramProgress?.Invoke($"View-Erweiterung: {update.StatusMessage}"),
            access: access);

        GeneratedDiagramDraft = draft;
        GeneratedDiagramPrompt = request.Prompt;

        var summary = $"Erweiterung „{draft.ProposedViewName}“ (+{draft.Stats.NewElements} neu, {draft.Stats.ReusedElements} best.)";
        RecordCall(
            "propose_extend_diagram_view",
            "diagram",
            summary,
            true,
            targetType: "View",
            targetId: resolvedViewId.Value,
            targetLabel: draft.ProposedViewName);

        var viewpointId = await _db.DiagramViews.AsNoTracking()
            .Where(v => v.ProjectId == _projectId && v.Id == resolvedViewId)
            .Select(v => v.ViewpointId).SingleOrDefaultAsync(ct);
        var viewpoint = await FindViewpointAsync(viewpointId, ct);

        return new
        {
            stagedOnCanvas = true,
            mode = draft.Mode,
            targetViewId = resolvedViewId.Value,
            proposedViewName = draft.ProposedViewName,
            reusedElements = draft.Stats.ReusedElements,
            newElements = draft.Stats.NewElements,
            reusedRelationships = draft.Stats.ReusedRelationships,
            newRelationships = draft.Stats.NewRelationships,
            warnings = draft.Warnings,
            viewpointHints = DescribeViewpointDeviations(viewpoint,
                draft.Elements.Select(e => (e.Title, e.ElementType)),
                draft.Relationships.Select(r => r.RelationshipType)),
            elementTitles = draft.Elements.Select(e => $"{(e.IsExisting ? "[Bestehend]" : "[Neu]")} {e.Title} ({e.ElementType})").ToList()
        };
    }

    private static string Truncate(string value, int maxLen)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        var clean = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return clean.Length <= maxLen ? clean : clean[..maxLen] + "…";
    }
}
