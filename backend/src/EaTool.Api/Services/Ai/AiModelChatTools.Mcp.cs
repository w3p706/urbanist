using System.ComponentModel;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using EaTool.Api.Services.Layout;
using EaTool.Api.Services.Mcp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace EaTool.Api.Services.Ai;

public sealed record McpToolAnnotations(
    string Title,
    bool ReadOnlyHint,
    bool DestructiveHint,
    bool IdempotentHint,
    bool OpenWorldHint);

public sealed record McpBoundTool(
    AIFunction Function,
    string RequiredScope,
    bool RequiresCommentRole,
    bool RequiresEditRole,
    McpToolAnnotations Annotations);

public sealed partial class AiModelChatTools
{
    public IReadOnlyList<McpBoundTool> BuildMcpProjectTools(bool includeAllForSchema = false)
    {
        var list = new List<McpBoundTool>
        {
            new(
                CreateTool(
                    GetModelOverviewAsync,
                    "get_model_overview",
                    "Liefert eine vollständige Strukturübersicht des Workspaces: Modelle, Package-Pfadbaum, alle Views sowie Element- und Beziehungsstatistiken nach Notation/Typ."),
                RequiredScope: McpScopes.Read,
                RequiresCommentRole: false,
                RequiresEditRole: false,
                Annotations: new McpToolAnnotations("Modell-Übersicht abrufen", ReadOnlyHint: true, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)),
            new(
                CreateTool(ListViewpointsAsync, "list_viewpoints", ListViewpointsDescription),
                RequiredScope: McpScopes.Read,
                RequiresCommentRole: false,
                RequiresEditRole: false,
                Annotations: new McpToolAnnotations("Viewpoints auflisten", ReadOnlyHint: true, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)),
            new(
                CreateTool(
                    SearchElementsAsync,
                    "search_elements",
                    "Sucht und filtert Modellelemente im Workspace nach Suchbegriff (Titel, Alias, Beschreibung, Notizen, Stereotyp, Tags), Elementtyp, Notation (ArchiMate/UML/BPMN), Package-ID oder Tag-Schlüssel/-Wert."),
                RequiredScope: McpScopes.Read,
                RequiresCommentRole: false,
                RequiresEditRole: false,
                Annotations: new McpToolAnnotations("Modellelemente suchen", ReadOnlyHint: true, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)),
            new(
                CreateTool(
                    GetElementDetailsAsync,
                    "get_element_details",
                    "Lädt sämtliche Details eines einzelnen Elements (inkl. voller Beschreibung, Markdown-Notizen, externem Link, Tags, UML-Attribute/-Operationen, BPMN-Eigenschaften, aller ein-/ausgehenden Beziehungen und zugehöriger Views)."),
                RequiredScope: McpScopes.Read,
                RequiresCommentRole: false,
                RequiresEditRole: false,
                Annotations: new McpToolAnnotations("Element-Details laden", ReadOnlyHint: true, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)),
            new(
                CreateTool(
                    SearchRelationshipsAsync,
                    "search_relationships",
                    "Sucht und filtert Beziehungen im Workspace nach Element-ID (ein-/ausgehend), Beziehungstyp oder Suchbegriff (Name, Beschreibung, Rollen, Bedingung)."),
                RequiredScope: McpScopes.Read,
                RequiresCommentRole: false,
                RequiresEditRole: false,
                Annotations: new McpToolAnnotations("Beziehungen suchen", ReadOnlyHint: true, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)),
            new(
                CreateTool(
                    GetViewDetailsAsync,
                    "get_view_details",
                    "Lädt die Details einer View inkl. aller platzierten Elemente (inkl. Container-Hierarchie) und sichtbaren Beziehungen."),
                RequiredScope: McpScopes.Read,
                RequiresCommentRole: false,
                RequiresEditRole: false,
                Annotations: new McpToolAnnotations("View-Details laden", ReadOnlyHint: true, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)),
            new(
                CreateTool(
                    GetApplicationPortfolioAsync,
                    "get_application_portfolio",
                    "Lädt die Applikationsportfolio-Bewertung und Datenpflege des Workspaces inkl. Konfiguration, aktivem Zielbild-Plateau, allen Applikationen (TIME-Scores, EoL-/Einführungs-/Stilllegungsdaten, Zielbildstatus, Ausnahmen, Capabilities, Technologien, Flows, Application Interfaces, Review, fehlende Angaben), Technologien und Capability-Abdeckung."),
                RequiredScope: McpScopes.Read,
                RequiresCommentRole: false,
                RequiresEditRole: false,
                Annotations: new McpToolAnnotations("Applikationsportfolio abrufen", ReadOnlyHint: true, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)),
            new(
                CreateTool(
                    GetTechnologyPortfolioAsync,
                    "get_technology_portfolio",
                    "Lädt alle relevanten Technologieelemente (ArchiMate System Software, Node, Technology Service) inkl. Hersteller-Supportende, Standardstatus, Review, verknüpften Applikationen und fehlenden Angaben."),
                RequiredScope: McpScopes.Read,
                RequiresCommentRole: false,
                RequiresEditRole: false,
                Annotations: new McpToolAnnotations("Technologie-Portfolio abrufen", ReadOnlyHint: true, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)),
            new(
                CreateTool(
                    GetDataPortfolioAsync,
                    "get_data_portfolio",
                    "Lädt das Datenportfolio des Workspaces (Business Objects und Data Objects) inkl. Klassifikation, Personendaten (DSG/DSGVO), Rechtsgrundlage, Aufbewahrung, Schutzbedarf, Datenstandort, Owner/Steward, führendem System, Schreiber-/Leser-Anzahl, Qualitätsscore, Konflikten und Pflegebedarf."),
                RequiredScope: McpScopes.Read,
                RequiresCommentRole: false,
                RequiresEditRole: false,
                Annotations: new McpToolAnnotations("Datenportfolio abrufen", ReadOnlyHint: true, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)),
            new(
                CreateTool(
                    GetCrudMatrixAsync,
                    "get_crud_matrix",
                    "Lädt die CRUD-Matrix (Datenobjekte × Applikationen oder Prozesse) mit effektiven C/R/U/D-Rechten, führenden Systemen und Konflikten."),
                RequiredScope: McpScopes.Read,
                RequiresCommentRole: false,
                RequiresEditRole: false,
                Annotations: new McpToolAnnotations("CRUD-Matrix abrufen", ReadOnlyHint: true, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)),
            new(
                CreateTool(
                    GetCapabilityPortfolioAsync,
                    "get_capability_portfolio",
                    "Lädt das Capability Portfolio des Workspaces inkl. L1–L3-Hierarchie, Domänengruppe, Klassifikation, 6-dimensionalen Reifegraden (Ist/Soll inkl. abgeleiteter Technologie-Gesundheit), deduplizierten Applikations-/Kosten-Rollups, Wirkungskette, Plateau-Steuerungsentscheiden und Pflegebedarf."),
                RequiredScope: McpScopes.Read,
                RequiresCommentRole: false,
                RequiresEditRole: false,
                Annotations: new McpToolAnnotations("Capability-Portfolio abrufen", ReadOnlyHint: true, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)),
            new(
                CreateTool(
                    CheckCapabilityDemandAsync,
                    "check_capability_demand",
                    "Prüft für einen fachlichen Bedarf passende Capabilities im Workspace und im Mandantenkatalog, zeigt bestehende Applikationen (TIME-Empfehlung, Lebenszyklus, Kosten), Ablösungen sowie offene Work Packages und gibt Hinweise zur Wiederverwendung."),
                RequiredScope: McpScopes.Read,
                RequiresCommentRole: false,
                RequiresEditRole: false,
                Annotations: new McpToolAnnotations("Bedarf gegen Capabilities prüfen", ReadOnlyHint: true, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)),
            new(
                CreateTool(
                    GetModelReviewStatusAsync,
                    "get_model_review_status",
                    "Lädt den Review-Status aller Modellelemente (Datum des letzten Reviews, prüfende Person, letztes Bearbeitungsdatum), filterbar nach ungeprüften oder veralteten Elementen."),
                RequiredScope: McpScopes.Read,
                RequiresCommentRole: false,
                RequiresEditRole: false,
                Annotations: new McpToolAnnotations("Review-Status abrufen", ReadOnlyHint: true, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)),
            new(
                CreateTool(
                    GetApplicationPortfolioHistoryAsync,
                    "get_application_portfolio_history",
                    "Lädt die Änderungshistorie des Applikationsportfolios inkl. Bewertungen, Metadaten, Zielbild-Plateaus, Ausnahmen, Technologiedaten und Reviews."),
                RequiredScope: McpScopes.Read,
                RequiresCommentRole: false,
                RequiresEditRole: false,
                Annotations: new McpToolAnnotations("Portfolio-Historie abrufen", ReadOnlyHint: true, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)),
            new(
                CreateTool(
                    AnalyzeElementImpactAsync,
                    "analyze_element_impact",
                    "Führt eine mehrstufige Auswirkungs- oder Abhängigkeitsanalyse (Wirkungsbereich / Abhängigkeiten / Pfad-Fokus) ab einem beliebigen Element (UUID, Titel oder Alias) inkl. ArchiMate-3.2-Weakest-Link-Ableitung, Schicht-Quoten, gefährdeter Betriebskosten, Kritikalität und optionalem SLA-Ausfallbudget aus."),
                RequiredScope: McpScopes.Read,
                RequiresCommentRole: false,
                RequiresEditRole: false,
                Annotations: new McpToolAnnotations("Auswirkung & Abhängigkeiten", ReadOnlyHint: true, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)),
            new(
                CreateTool(
                    AnalyzeInformationFlowAsync,
                    "analyze_information_flow",
                    "Analysiert den konsolidierten Applikation-zu-Applikation-Informationsfluss über explizite Flow-Beziehungen, Application Interfaces/Services und CRUD-Zugriffe inkl. ausgetauschter Business/Data Objects, Erkennung versteckter Integrations-Hubs (Betweenness-Zentralität) und fragiler Punkt-zu-Punkt-Kopplungen."),
                RequiredScope: McpScopes.Read,
                RequiresCommentRole: false,
                RequiresEditRole: false,
                Annotations: new McpToolAnnotations("Informationsfluss analysieren", ReadOnlyHint: true, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)),
            new(
                CreateTool(
                    GetOwnershipQualityOverviewAsync,
                    "get_ownership_quality_overview",
                    "Liefert die Owner und den einheitlichen Qualitätsscore (0–100 %, Ampel, konkrete Mängel) aller Owner-relevanten Elemente und Views, filterbar nach eigenen, unzugewiesenen oder kritischen Entitäten."),
                RequiredScope: McpScopes.Read,
                RequiresCommentRole: false,
                RequiresEditRole: false,
                Annotations: new McpToolAnnotations("Owner & Qualität abrufen", ReadOnlyHint: true, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)),
            new(
                CreateTool(
                    GetSynchronizationPointsAsync,
                    "get_synchronization_points",
                    "Listet alle Synchronisationspunkte (an ArchiMate Implementation Events dokumentierte Plateauwechsel Ausgangsplateau → Zielplateau) inkl. Solltermin, abnahmeverantwortlicher Person, Abnahmekriterien und Erfüllungsstatus (filterbar nach Event, Plateau oder offenen Kriterien) sowie verfügbare Plateaus, Deliverables und noch nicht gekennzeichnete Implementation Events."),
                RequiredScope: McpScopes.Read,
                RequiresCommentRole: false,
                RequiresEditRole: false,
                Annotations: new McpToolAnnotations("Synchronisationspunkte abrufen", ReadOnlyHint: true, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)),
            new(
                CreateTool(
                    CheckModelConsistencyAsync,
                    "check_model_consistency",
                    "Führt einen strukturellen, semantischen und Konsistenz-Check über den Workspace (oder ein Package/eine View) aus: Waisen-Elemente, View-Wiederverwendungsquote, Schichtenkopplung, Principles/Goals/Gaps, Single Points of Failure, Service-/Daten-Redundanzen, White-Spot-Capabilities, Portfolio-/Ausnahme-Widersprüche sowie versteckte Integrations-Hubs und fragile Punkt-zu-Punkt-Kopplungen."),
                RequiredScope: McpScopes.Read,
                RequiresCommentRole: false,
                RequiresEditRole: false,
                Annotations: new McpToolAnnotations("Modell-Konsistenz prüfen", ReadOnlyHint: true, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false))
        };

        list.Add(new(CreateTool(SearchCatalogAsync, "search_catalog",
                "Durchsucht Titel und Alias im Mandantenkatalog des Workspaces."),
                McpScopes.Read, false, false, new("Katalog durchsuchen", true, false, true, false)));

        if (includeAllForSchema || _allowModelMutations)
        {
            list.Add(new(CreateTool(PublishCatalogAsync, "publish_catalog_entry",
                "Veröffentlicht öffentliche Metadaten. Bei Applikationen (Application Component): owner, standardStatus (Approved, Evaluating, PhasingOut) und ausdrücklich bestätigte strategicRecommendation (Recommended, ExistingUse, ReplacementPlanned). Bei Capabilities: owner, capabilityDomainRole (Strategic, Core, Supporting), capabilityDifferentiation (Differentiating, Competitive, Commodity) und capabilityStrategicImportance (1–5). Bei Business Objects und Data Objects: dataClassification (Public, Internal, Confidential, Secret), dataContainsPersonalData (true/false) und dataGranularity (CoreBusinessObject, BusinessObject, InformationObject). Fehlende Bewertungen bleiben leer. expectedVersion ist bei Erstveröffentlichung 0, sonst die aktuelle Versionsnummer. Kategorien: " + string.Join(", ", WorkspaceCatalogService.Categories)),
                McpScopes.Write, false, true, new("Element veröffentlichen", false, false, false, false)));

            list.Add(new(CreateTool(AdoptCatalogAsync, "adopt_catalog_reference",
                "Übernimmt einen veröffentlichten Eintrag ins Ziel-Package, optional mit Darstellungen."),
                McpScopes.Write, false, true, new("Katalogreferenz übernehmen", false, false, true, false)));

            list.Add(new(CreateTool(ReleaseCatalogAsync, "release_catalog_reference",
                "Entfernt eine ungenutzte lokale Referenz anhand ihrer Modellelement-ID."),
                McpScopes.Write, false, true, new("Katalogreferenz lösen", false, true, true, false)));
        }

        if (includeAllForSchema || _canComment)
        {
            list.Add(new(
                CreateTool(
                    ListCommentsAsync,
                    "list_comments",
                    "Listet Kommentar-Threads und Antworten im Workspace (filterbar nach Zieltyp View/Element/Relationship, Ziel-ID, Status oder Suchtext) sowie die erwähnbaren Workspace-Mitglieder."),
                RequiredScope: McpScopes.Read,
                RequiresCommentRole: true,
                RequiresEditRole: false,
                Annotations: new McpToolAnnotations("Kommentare auflisten", ReadOnlyHint: true, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)));
        }

        if (includeAllForSchema || _allowCommentMutations)
        {
            list.Add(new(
                CreateTool(
                    CreateCommentAsync,
                    "create_comment",
                    "Erstellt im Namen des authentifizierten Benutzers einen neuen Kommentar oder eine Antwort auf einen Wurzel-Kommentar an einer View, einem Element oder einer Beziehung. Unterstützt Erwähnungen (@Name) im Text und synchronisiert live via SignalR."),
                RequiredScope: McpScopes.Comment,
                RequiresCommentRole: true,
                RequiresEditRole: false,
                Annotations: new McpToolAnnotations("Kommentar erstellen", ReadOnlyHint: false, DestructiveHint: false, IdempotentHint: false, OpenWorldHint: false)));

            list.Add(new(
                CreateTool(
                    ResolveCommentThreadAsync,
                    "resolve_comment_thread",
                    "Markiert einen bestehenden Wurzel-Kommentar-Thread als erledigt (isResolved=true) oder öffnet ihn wieder (isResolved=false) inkl. SignalR-Live-Sync."),
                RequiredScope: McpScopes.Comment,
                RequiresCommentRole: true,
                RequiresEditRole: false,
                Annotations: new McpToolAnnotations("Kommentar-Thread erledigen/öffnen", ReadOnlyHint: false, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)));
        }

        if (includeAllForSchema || _allowModelMutations)
        {
            list.Add(new(
                CreateTool(
                    UpdateElementFieldsAsync,
                    "update_element_fields",
                    "Bearbeitet gezielt Felder eines bestehenden Modellelements (Titel, Alias, Beschreibung, Markdown-Notizen komplett setzen oder anhängen, externen Link setzen/entfernen, Tags zusammenführen/ersetzen/entfernen, Stereotyp, Package, Elementtyp, UML-Attribute/-Operationen, BPMN-Felder) inkl. Metamodell-Prüfung & SignalR-Live-Sync."),
                RequiredScope: McpScopes.Write,
                RequiresCommentRole: false,
                RequiresEditRole: true,
                Annotations: new McpToolAnnotations("Element bearbeiten", ReadOnlyHint: false, DestructiveHint: false, IdempotentHint: false, OpenWorldHint: false)));

            list.Add(new(
                CreateTool(
                    UpdateRelationshipFieldsAsync,
                    "update_relationship_fields",
                    "Bearbeitet gezielt Felder einer bestehenden Beziehung (Name, Beschreibung, Beziehungstyp, AccessType, InfluenceModifier, IsDirected, CRUD-Flags/führende Quelle bei Access, exchangedObjectIds bei Flow, UML-Multiplizitäten/-Rollen/Stereotyp, BPMN DefaultFlow/ConditionExpression) inkl. Metamodell-Prüfung & SignalR-Live-Sync."),
                RequiredScope: McpScopes.Write,
                RequiresCommentRole: false,
                RequiresEditRole: true,
                Annotations: new McpToolAnnotations("Beziehung bearbeiten", ReadOnlyHint: false, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)));

            list.Add(new(
                CreateTool(
                    UpdateViewFieldsAsync,
                    "update_view_fields",
                    "Aktualisiert Name, Beschreibung, Status, Owner oder Viewpoint einer bestehenden View."),
                RequiredScope: McpScopes.Write,
                RequiresCommentRole: false,
                RequiresEditRole: true,
                Annotations: new McpToolAnnotations("View bearbeiten", ReadOnlyHint: false, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)));

            list.Add(new(
                CreateTool(
                    UpdatePackageFieldsAsync,
                    "update_package_fields",
                    "Aktualisiert Name und/oder Beschreibung eines bestehenden Packages inkl. SignalR-Live-Sync."),
                RequiredScope: McpScopes.Write,
                RequiresCommentRole: false,
                RequiresEditRole: true,
                Annotations: new McpToolAnnotations("Package bearbeiten", ReadOnlyHint: false, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)));

            list.Add(new(
                CreateTool(
                    CreateModelRootAsync,
                    "create_model_root",
                    "Erstellt ein neues Modell (ArchiMate, UML, BPMN oder Mixed) sowie optional ein erstes Start-Package inkl. SignalR-Live-Sync."),
                RequiredScope: McpScopes.Write,
                RequiresCommentRole: false,
                RequiresEditRole: true,
                Annotations: new McpToolAnnotations("Modell erstellen", ReadOnlyHint: false, DestructiveHint: false, IdempotentHint: false, OpenWorldHint: false)));

            list.Add(new(
                CreateTool(
                    CreatePackageAsync,
                    "create_package",
                    "Erstellt ein neues Package innerhalb eines Modells (optional unterhalb eines bestehenden Parent-Packages) inkl. SignalR-Live-Sync."),
                RequiredScope: McpScopes.Write,
                RequiresCommentRole: false,
                RequiresEditRole: true,
                Annotations: new McpToolAnnotations("Package erstellen", ReadOnlyHint: false, DestructiveHint: false, IdempotentHint: false, OpenWorldHint: false)));

            list.Add(new(
                CreateTool(
                    CreateElementAsync,
                    "create_element",
                    "Erstellt ein neues semantisches Modellelement (ArchiMate 3.2, OMG UML 2.5.1 oder OMG BPMN 2.0.2) in einem Package inkl. Metamodell-Validierung, externem Link, Tags, Notizen und SignalR-Live-Sync."),
                RequiredScope: McpScopes.Write,
                RequiresCommentRole: false,
                RequiresEditRole: true,
                Annotations: new McpToolAnnotations("Modellelement erstellen", ReadOnlyHint: false, DestructiveHint: false, IdempotentHint: false, OpenWorldHint: false)));

            list.Add(new(
                CreateTool(
                    CreateRelationshipAsync,
                    "create_relationship",
                    "Erstellt eine neue semantische Beziehung zwischen zwei Modellelementen im Workspace inkl. strikter ArchiMate-/UML-/BPMN-Metamodell-Prüfung, optionalen exchangedObjectIds (bei Flow) und SignalR-Live-Sync."),
                RequiredScope: McpScopes.Write,
                RequiresCommentRole: false,
                RequiresEditRole: true,
                Annotations: new McpToolAnnotations("Beziehung erstellen", ReadOnlyHint: false, DestructiveHint: false, IdempotentHint: false, OpenWorldHint: false)));

            list.Add(new(
                CreateTool(
                    CreateOrExtendDiagramViewAsync,
                    "create_or_extend_diagram_view",
                    "Erstellt eine neue View oder erweitert eine bestehende View mit bestehenden und/oder neuen Elementen und Beziehungen inkl. Metamodell-Validierung, automatischem kollisionsfreiem Layout und SignalR-Live-Sync. Verschachtelung über parentRefId: echt nur für BPMN-Container und UML-Lifelines, visuell für ArchiMate_Grouping/Location/Node/Plateau und UML-Packages/-Frames; sonst Warnung in 'warnings'."),
                RequiredScope: McpScopes.Write,
                RequiresCommentRole: false,
                RequiresEditRole: true,
                Annotations: new McpToolAnnotations("View erstellen/erweitern", ReadOnlyHint: false, DestructiveHint: false, IdempotentHint: false, OpenWorldHint: false)));

            list.Add(new(
                CreateTool(
                    AlignViewRowsAsync,
                    "align_view_rows",
                    "Richtet eine bestehende View aus wie die Studio-Funktion „Zeilen ausrichten“: gruppiert die Darstellungen der obersten Ebene nach ihrer Y-Position in Zeilen, sortiert jede Zeile von links nach rechts, setzt einheitliche Abstände, zentriert schmalere Zeilen, legt alle Mittelpunkte auf das 10-px-Raster und wählt gerade Anschlüsse (rechts/links innerhalb einer Zeile, unten/oben zwischen Zeilen). Verschachtelte Darstellungen bewegen sich mit ihrem Container. Manuelle Knickpunkte der Verbindungen werden entfernt. Inkl. SignalR-Live-Sync."),
                RequiredScope: McpScopes.Write,
                RequiresCommentRole: false,
                RequiresEditRole: true,
                Annotations: new McpToolAnnotations("View-Zeilen ausrichten", ReadOnlyHint: false, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)));

            list.Add(new(
                CreateTool(
                    AssessApplicationPortfolioAsync,
                    "assess_application_portfolio",
                    "Bewertet und pflegt eine Applikation (ArchiMate Application Component) im Applikationsportfolio: Kriterienwerte (1–5 oder null), Zusatzfelder (inkl. EoL-/Einführungs-/Stilllegungsdatum, Plantermine und Ersatzlose Stilllegung), Zielbildstatus und/oder manuelle Handlungsempfehlung mit Pflichtbegründung inkl. Historisierung & SignalR-Sync."),
                RequiredScope: McpScopes.Write,
                RequiresCommentRole: false,
                RequiresEditRole: true,
                Annotations: new McpToolAnnotations("Applikation bewerten & pflegen", ReadOnlyHint: false, DestructiveHint: false, IdempotentHint: false, OpenWorldHint: false)));

            list.Add(new(
                CreateTool(
                    UpdateApplicationPortfolioConfigAsync,
                    "update_application_portfolio_config",
                    "Aktualisiert die Applikationsportfolio-Konfiguration inkl. aktivem Zielbild-Plateau, Schwellenwerten, Kriterien & Gewichtungen, Kategorienamen, Währung und Bewertungsintervall (nur Mitglieder des Workspace-Owner-Teams mit der Rolle Bearbeiten)."),
                RequiredScope: McpScopes.Write,
                RequiresCommentRole: false,
                RequiresEditRole: true,
                Annotations: new McpToolAnnotations("Portfolio-Konfiguration aktualisieren", ReadOnlyHint: false, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)));

            list.Add(new(
                CreateTool(
                    SetApplicationTargetStatusAsync,
                    "set_application_target_status",
                    "Speichert oder leert den Zielbildstatus einer Applikation für das aktive oder ein angegebenes ArchiMate_Plateau (InTarget, Transition, OutOfTarget oder CLEAR) inkl. Historisierung & SignalR-Sync."),
                RequiredScope: McpScopes.Write,
                RequiresCommentRole: false,
                RequiresEditRole: true,
                Annotations: new McpToolAnnotations("Zielbildstatus pflegen", ReadOnlyHint: false, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)));

            list.Add(new(
                CreateTool(
                    ManageApplicationExceptionAsync,
                    "manage_application_exception",
                    "Erfasst, aktualisiert, schliesst (mit Abschlussdatum) oder löscht eine Architektur-Ausnahme an einer Applikation inkl. optionaler Verknüpfung zu ArchiMate_Constraint oder ArchiMate_Assessment, Historisierung & SignalR-Sync."),
                RequiredScope: McpScopes.Write,
                RequiresCommentRole: false,
                RequiresEditRole: true,
                Annotations: new McpToolAnnotations("Ausnahme verwalten", ReadOnlyHint: false, DestructiveHint: false, IdempotentHint: false, OpenWorldHint: false)));

            list.Add(new(
                CreateTool(
                    ManageApplicationSuccessionAsync,
                    "manage_application_succession",
                    "Ordnet einer Applikation Nachfolger-Applikationen zu («Wird abgelöst durch»), ändert Nachfolger bzw. übernommenen Aufgabenbereich oder entfernt Zuordnungen (create/update/delete) – mit Prüfung gegen Selbstverweise, Duplikate, Zyklen und «Ersatzlose Stilllegung» inkl. Historisierung & SignalR-Sync."),
                RequiredScope: McpScopes.Write,
                RequiresCommentRole: false,
                RequiresEditRole: true,
                Annotations: new McpToolAnnotations("Nachfolge verwalten", ReadOnlyHint: false, DestructiveHint: false, IdempotentHint: false, OpenWorldHint: false)));

            list.Add(new(
                CreateTool(
                    UpdateTechnologyGovernanceAsync,
                    "update_technology_governance",
                    "Pflegt Hersteller-Supportende (YYYY-MM-DD), Standardstatus (Approved, Trial, Restricted, Retired) und jährliche Betriebskosten direkt am semantischen Technologieelement (System Software, Node, Technology Service) inkl. Historisierung & SignalR-Sync. Die Kosten werden gleichmässig auf die nutzenden Applikationen umgelegt (ausgemusterte ausgenommen)."),
                RequiredScope: McpScopes.Write,
                RequiresCommentRole: false,
                RequiresEditRole: true,
                Annotations: new McpToolAnnotations("Technologiedaten pflegen", ReadOnlyHint: false, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)));

            list.Add(new(
                CreateTool(
                    UpdateDataGovernanceAsync,
                    "update_data_governance",
                    "Pflegt die Datenangaben (Compliance und Schutzbedarf) eines Business Objects oder Data Objects: Granularität, Klassifikation, Personendaten, Rechtsgrundlage, Aufbewahrung, Löschmechanismus, Datenstandort, Schutzbedarf und führendes System inkl. Historisierung & SignalR-Sync. Mit 'CLEAR' wird ein Feld geleert."),
                RequiredScope: McpScopes.Write,
                RequiresCommentRole: false,
                RequiresEditRole: true,
                Annotations: new McpToolAnnotations("Datenangaben pflegen", ReadOnlyHint: false, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)));

            list.Add(new(
                CreateTool(
                    AssessCapabilityPortfolioAsync,
                    "assess_capability_portfolio",
                    "Bewertet und pflegt eine Capability (ArchiMate Capability): Domänengruppe (Strategic/Core/Supporting), Differenzierung, Pace Layer, Sourcing, Strategische Wichtigkeit (1–5), 5 fachliche Reifegrade (Ist & Soll, 1–5), optionales Technologie-Override und Owner inkl. Historisierung & SignalR-Sync."),
                RequiredScope: McpScopes.Write,
                RequiresCommentRole: false,
                RequiresEditRole: true,
                Annotations: new McpToolAnnotations("Capability bewerten & pflegen", ReadOnlyHint: false, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)));

            list.Add(new(
                CreateTool(
                    SetCapabilityPlateauDecisionAsync,
                    "set_capability_plateau_decision",
                    "Legt für eine Capability und ein Zielbild-Plateau den Steuerungsentscheid fest (Start, Improve, Keep, Stop oder CLEAR) inkl. Begründung, Historisierung & SignalR-Sync."),
                RequiredScope: McpScopes.Write,
                RequiresCommentRole: false,
                RequiresEditRole: true,
                Annotations: new McpToolAnnotations("Capability-Steuerungsentscheid pflegen", ReadOnlyHint: false, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)));

            list.Add(new(
                CreateTool(
                    UpsertSynchronizationPointAsync,
                    "upsert_synchronization_point",
                    "Kennzeichnet ein ArchiMate Implementation Event als Synchronisationspunkt oder aktualisiert Ausgangs-/Zielplateau, Event-Titel, Solltermin (YYYY-MM-DD oder CLEAR) und abnahmeverantwortliche Person (Workspace-Mitglied, Freitext oder CLEAR) inkl. SignalR-Sync. Nicht angegebene Felder bleiben unverändert. Erfordert Pflegehoheit über das Package des Events."),
                RequiredScope: McpScopes.Write,
                RequiresCommentRole: false,
                RequiresEditRole: true,
                Annotations: new McpToolAnnotations("Synchronisationspunkt pflegen", ReadOnlyHint: false, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)));

            list.Add(new(
                CreateTool(
                    RemoveSynchronizationPointAsync,
                    "remove_synchronization_point",
                    "Hebt die Kennzeichnung eines Implementation Event als Synchronisationspunkt inkl. aller Abnahmekriterien auf, ohne das Element zu löschen (inkl. SignalR-Sync). Erfordert Pflegehoheit über das Package des Events."),
                RequiredScope: McpScopes.Write,
                RequiresCommentRole: false,
                RequiresEditRole: true,
                Annotations: new McpToolAnnotations("Synchronisationspunkt aufheben", ReadOnlyHint: false, DestructiveHint: true, IdempotentHint: true, OpenWorldHint: false)));

            list.Add(new(
                CreateTool(
                    ManageSynchronizationCriterionAsync,
                    "manage_synchronization_criterion",
                    "Verwaltet Abnahmekriterien eines Synchronisationspunkts: create, update, confirm (als erfüllt markieren – Person und Zeitpunkt werden automatisch gespeichert), reopen oder delete; mit prüfbarer Bedingung, Abnahmeverantwortliche (Team, Workspace-Mitglied oder Freitext), Deliverable-Verweis und Abnahmenotiz. Für alle mit der Rolle Bearbeiten erlaubt."),
                RequiredScope: McpScopes.Write,
                RequiresCommentRole: false,
                RequiresEditRole: true,
                Annotations: new McpToolAnnotations("Abnahmekriterium verwalten", ReadOnlyHint: false, DestructiveHint: false, IdempotentHint: false, OpenWorldHint: false)));

            list.Add(new(
                CreateTool(
                    MarkElementReviewedAsync,
                    "mark_element_reviewed",
                    "Setzt oder entfernt das Review-Datum (lastReviewedAt) eines beliebigen Modellelements (unabhängig von normalen Änderungen und TIME-Bewertungen) inkl. Historisierung & SignalR-Sync."),
                RequiredScope: McpScopes.Write,
                RequiresCommentRole: false,
                RequiresEditRole: true,
                Annotations: new McpToolAnnotations("Review bestätigen", ReadOnlyHint: false, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false)));
        }

        return list;
    }

    // =========================================================================
    // DIRECT MODEL & VIEW CREATION TOOLS FOR MCP (Editor + write scope)
    // =========================================================================

    private async Task<object> CreateModelRootAsync(
        [Description("Name des neuen Modells (z. B. 'Enterprise Architecture' oder 'Geschäftsprozesse').")] string name,
        [Description("Notation des Modells: 'ArchiMate', 'UML', 'BPMN' oder 'Mixed'.")] string notation,
        [Description("Optionaler Name für ein direkt mitangelegtes Start-Package.")] string? initialPackageName = null,
        CancellationToken ct = default)
    {
        if (!_allowModelMutations)
        {
            return ToolError("create_model_root", "edit", "Erstellen von Modellen ist im aktuellen Scope oder für diese Rolle nicht erlaubt.");
        }

        var (access, _) = await ResolveAccessAndOwnersAsync(ct);
        if (!access.IsProjectOwnerEditor)
        {
            return ToolError("create_model_root", "edit", "Nur Mitglieder des Workspace-Owner-Teams mit der Rolle Bearbeiten können neue Modelle anlegen.");
        }

        var trimmedName = name?.Trim() ?? string.Empty;
        if (trimmedName.Length == 0)
        {
            return ToolError("create_model_root", "edit", "Der Name des Modells darf nicht leer sein.");
        }

        if (trimmedName.Length > 200)
        {
            return ToolError("create_model_root", "edit", "Der Name des Modells darf maximal 200 Zeichen lang sein.");
        }

        var normalizedNotation = notation?.Trim() ?? string.Empty;
        if (!ModelNotations.IsValid(normalizedNotation))
        {
            return ToolError("create_model_root", "edit", $"Ungültige Notation '{notation}'. Erlaubt: {string.Join(", ", ModelNotations.Allowed)}.");
        }

        var nextSortOrder =
            (await _db.ModelRoots
                .Where(m => m.ProjectId == _projectId)
                .Select(m => (int?)m.SortOrder)
                .MaxAsync(ct) ?? -1) + 1;

        var root = new ModelRoot
        {
            Id = Guid.NewGuid(),
            ProjectId = _projectId,
            Name = trimmedName,
            Notation = normalizedNotation,
            SortOrder = nextSortOrder
        };

        Package? initialPkg = null;
        if (!string.IsNullOrWhiteSpace(initialPackageName))
        {
            var trimmedPkg = initialPackageName.Trim();
            if (trimmedPkg.Length > 200)
            {
                return ToolError("create_model_root", "edit", "Der Package-Name darf maximal 200 Zeichen lang sein.");
            }

            initialPkg = new Package
            {
                Id = Guid.NewGuid(),
                ProjectId = _projectId,
                ModelRootId = root.Id,
                ParentPackageId = null,
                Name = trimmedPkg,
                Description = string.Empty,
                SortOrder = 0
            };
        }

        _db.ModelRoots.Add(root);
        if (initialPkg is not null)
        {
            _db.Packages.Add(initialPkg);
        }

        await _db.SaveChangesAsync(ct);

        var rootDto = root.ToDto();
        await _notifier.ModelRootCreatedAsync(_projectId, rootDto, ct);

        PackageDto? pkgDto = null;
        if (initialPkg is not null)
        {
            pkgDto = initialPkg.ToDto();
            await _notifier.PackageCreatedAsync(_projectId, pkgDto, ct);
        }

        RecordCall("create_model_root", "edit", $"Modell „{rootDto.Name}“ ({rootDto.Notation}) angelegt", true);

        return new
        {
            created = true,
            modelRoot = rootDto,
            initialPackage = pkgDto
        };
    }

    private async Task<object> CreatePackageAsync(
        [Description("Name des neuen Packages.")] string name,
        [Description("UUID des übergeordneten Modells.")] string modelRootId,
        [Description("Optionale UUID eines übergeordneten Packages im selben Modell.")] string? parentPackageId = null,
        [Description("Optionale Beschreibung des Packages.")] string? description = null,
        CancellationToken ct = default)
    {
        if (!_allowModelMutations)
        {
            return ToolError("create_package", "edit", "Erstellen von Packages ist im aktuellen Scope oder für diese Rolle nicht erlaubt.");
        }

        var trimmedName = name?.Trim() ?? string.Empty;
        if (trimmedName.Length == 0 || trimmedName.Length > 200)
        {
            return ToolError("create_package", "edit", "Package-Name muss zwischen 1 und 200 Zeichen lang sein.");
        }

        if (!Guid.TryParse(modelRootId?.Trim(), out var parsedRootId))
        {
            return ToolError("create_package", "edit", $"Ungültige modelRootId '{modelRootId}'.");
        }

        var rootExists = await _db.ModelRoots
            .AsNoTracking()
            .AnyAsync(m => m.Id == parsedRootId && m.ProjectId == _projectId, ct);
        if (!rootExists)
        {
            return ToolError("create_package", "edit", $"Modell '{parsedRootId}' wurde im Workspace nicht gefunden.");
        }

        Guid? parsedParentId = null;
        if (!string.IsNullOrWhiteSpace(parentPackageId))
        {
            if (!Guid.TryParse(parentPackageId.Trim(), out var pid))
            {
                return ToolError("create_package", "edit", $"Ungültige parentPackageId '{parentPackageId}'.");
            }

            var parentPkg = await _db.Packages
                .AsNoTracking()
                .SingleOrDefaultAsync(p => p.Id == pid && p.ProjectId == _projectId, ct);
            if (parentPkg is null)
            {
                return ToolError("create_package", "edit", $"Parent-Package '{pid}' wurde im Workspace nicht gefunden.");
            }

            if (parentPkg.ModelRootId != parsedRootId)
            {
                return ToolError("create_package", "edit", "Das übergeordnete Package gehört zu einem anderen Modell.");
            }

            parsedParentId = pid;
        }

        var (access, owners) = await ResolveAccessAndOwnersAsync(ct);
        if (parsedParentId.HasValue)
        {
            if (!access.CanEditPackageOwner(owners.GetValueOrDefault(parsedParentId.Value)))
            {
                return ToolError("create_package", "edit", "Keine Schreibberechtigung für das übergeordnete Abteilungs-Package.");
            }
        }
        else if (!access.IsProjectOwnerEditor)
        {
            return ToolError("create_package", "edit", "Nur Mitglieder des Workspace-Owner-Teams mit der Rolle Bearbeiten können Top-Level-Packages anlegen.");
        }

        var nextSortOrder =
            (await _db.Packages
                .Where(p => p.ProjectId == _projectId && p.ModelRootId == parsedRootId && p.ParentPackageId == parsedParentId)
                .Select(p => (int?)p.SortOrder)
                .MaxAsync(ct) ?? -1) + 1;

        var pkg = new Package
        {
            Id = Guid.NewGuid(),
            ProjectId = _projectId,
            ModelRootId = parsedRootId,
            ParentPackageId = parsedParentId,
            Name = trimmedName,
            Description = description ?? string.Empty,
            SortOrder = nextSortOrder
        };

        _db.Packages.Add(pkg);
        await _db.SaveChangesAsync(ct);

        var dto = pkg.ToDto();
        await _notifier.PackageCreatedAsync(_projectId, dto, ct);

        RecordCall("create_package", "edit", $"Package „{dto.Name}“ angelegt", true, targetType: "Package", targetId: dto.Id, targetLabel: dto.Name);

        return new
        {
            created = true,
            package = dto
        };
    }

    private async Task<object> CreateElementAsync(
        [Description("UUID des Ziel-Packages für das neue Element.")] string packageId,
        [Description("Normativer Elementtyp, z. B. ArchiMate_ApplicationComponent, UML_Class, BPMN_ServiceTask.")] string elementType,
        [Description("Titel / Name des neuen Elements.")] string title,
        [Description("Optionaler Alias / Kürzel.")] string? alias = null,
        [Description("Optionale Beschreibung.")] string? description = null,
        [Description("Optionale Markdown-Notizen.")] string? notes = null,
        [Description("Optionaler Stereotyp (max. 100 Zeichen).")] string? stereotype = null,
        [Description("Optionale Tags als Liste von {key, value}.")] List<ElementTagDto>? tags = null,
        [Description("Optionale UML-Attributzeilen.")] List<string>? attributes = null,
        [Description("Optionale UML-Operationszeilen.")] List<string>? operations = null,
        [Description("Optionale BPMN Event-Definition (None, Message, Timer, Error, ...).")] string? bpmnEventDefinition = null,
        [Description("Optionales BPMN Interrupting-Flag.")] bool? bpmnIsInterrupting = null,
        [Description("Optionale BPMN Loop-Charakteristik.")] string? bpmnLoopCharacteristic = null,
        [Description("Optionales BPMN Compensation-Flag.")] bool? bpmnIsForCompensation = null,
        [Description("Optionales BPMN Ad-hoc-Flag.")] bool? bpmnIsAdHoc = null,
        [Description("Optionales BPMN Expanded-Flag.")] bool? bpmnIsExpanded = null,
        [Description("Optionales BPMN Collection-Flag.")] bool? bpmnIsCollection = null,
        [Description("Optionaler BPMN DataState-Text.")] string? bpmnDataState = null,
        [Description("Optionaler externer Link (http:// oder https://, max. 2048 Zeichen).")] string? externalUrl = null,
        CancellationToken ct = default)
    {
        if (!_allowModelMutations)
        {
            return ToolError("create_element", "edit", "Erstellen von Modellelementen ist im aktuellen Scope oder für diese Rolle nicht erlaubt.");
        }

        var trimmedTitle = title?.Trim() ?? string.Empty;
        if ((trimmedTitle.Length == 0 && !ElementTypes.IsJunction(elementType?.Trim())) || trimmedTitle.Length > 300)
        {
            return ToolError("create_element", "edit", "Titel muss zwischen 1 und 300 Zeichen lang sein.");
        }

        var trimmedType = elementType?.Trim() ?? string.Empty;
        if (!ElementTypes.IsValid(trimmedType))
        {
            return ToolError("create_element", "edit", $"Ungültiger elementType '{elementType}'. Rufe get_metamodel_reference für gültige Typen auf.");
        }

        if (!Guid.TryParse(packageId?.Trim(), out var parsedPkgId))
        {
            return ToolError("create_element", "edit", $"Ungültige packageId '{packageId}'.");
        }

        var packageExists = await _db.Packages
            .AsNoTracking()
            .AnyAsync(p => p.Id == parsedPkgId && p.ProjectId == _projectId, ct);
        if (!packageExists)
        {
            return ToolError("create_element", "edit", $"Package '{parsedPkgId}' wurde im Workspace nicht gefunden.");
        }

        var (access, owners) = await ResolveAccessAndOwnersAsync(ct);
        if (!access.CanEditPackageOwner(owners.GetValueOrDefault(parsedPkgId)))
        {
            return ToolError("create_element", "edit", "Keine Schreibberechtigung für das ausgewählte Abteilungs-Package.");
        }

        if (tags is not null && tags.Any(t => string.IsNullOrWhiteSpace(t.Key)))
        {
            return ToolError("create_element", "edit", "Alle Tags benötigen einen nicht-leeren Schlüssel (key).");
        }

        var normalizedStereotype = string.IsNullOrWhiteSpace(stereotype) ? null : stereotype.Trim();
        if (normalizedStereotype is { Length: > 100 })
        {
            return ToolError("create_element", "edit", "Stereotyp darf maximal 100 Zeichen lang sein.");
        }

        if (!ExternalUrlValidator.TryNormalize(externalUrl, out var normalizedExternalUrl, out var urlError))
        {
            return ToolError("create_element", "edit", urlError ?? "Ungültiger Link.");
        }

        if (!DtoMapper.AreCompartmentLinesValid(attributes, "attributes", out var attrError))
        {
            return ToolError("create_element", "edit", attrError ?? "Ungültige Attribute.");
        }

        if (!DtoMapper.AreCompartmentLinesValid(operations, "operations", out var opError))
        {
            return ToolError("create_element", "edit", opError ?? "Ungültige Operationen.");
        }

        var normalizedBpmnEventDef = string.IsNullOrWhiteSpace(bpmnEventDefinition) ? null : bpmnEventDefinition.Trim();
        var normalizedBpmnLoop = string.IsNullOrWhiteSpace(bpmnLoopCharacteristic) ? null : bpmnLoopCharacteristic.Trim();
        var normalizedBpmnDataState = string.IsNullOrWhiteSpace(bpmnDataState) ? null : bpmnDataState.Trim();

        if (!BpmnRelationshipMatrix.ValidateElementProperties(
                trimmedType,
                normalizedBpmnEventDef,
                bpmnIsInterrupting,
                normalizedBpmnLoop,
                bpmnIsForCompensation,
                bpmnIsAdHoc,
                bpmnIsExpanded,
                bpmnIsCollection,
                normalizedBpmnDataState,
                out var bpmnError))
        {
            return ToolError("create_element", "edit", bpmnError ?? "Ungültige BPMN-Eigenschaften.");
        }

        var nextSortOrder =
            (await _db.ModelElements
                .Where(e => e.ProjectId == _projectId && e.PackageId == parsedPkgId)
                .Select(e => (int?)e.SortOrder)
                .MaxAsync(ct) ?? -1) + 1;

        var elementId = Guid.NewGuid();
        var element = new ModelElement
        {
            Id = elementId,
            ProjectId = _projectId,
            PackageId = parsedPkgId,
            ElementType = trimmedType,
            Title = trimmedTitle,
            Alias = alias?.Trim() ?? string.Empty,
            Description = description ?? string.Empty,
            Notes = notes ?? string.Empty,
            ExternalUrl = normalizedExternalUrl,
            Stereotype = normalizedStereotype,
            AttributesJson = DtoMapper.SerializeStringList(attributes),
            OperationsJson = DtoMapper.SerializeStringList(operations),
            BpmnEventDefinition = normalizedBpmnEventDef,
            BpmnIsInterrupting = bpmnIsInterrupting,
            BpmnLoopCharacteristic = normalizedBpmnLoop,
            BpmnIsForCompensation = bpmnIsForCompensation,
            BpmnIsAdHoc = bpmnIsAdHoc,
            BpmnIsExpanded = bpmnIsExpanded,
            BpmnIsCollection = bpmnIsCollection,
            BpmnDataState = normalizedBpmnDataState,
            SortOrder = nextSortOrder,
            UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime
        };

        if (tags is not null)
        {
            for (var i = 0; i < tags.Count; i++)
            {
                var tag = tags[i];
                element.Tags.Add(new ElementTag
                {
                    Id = Guid.NewGuid(),
                    ElementId = elementId,
                    Key = tag.Key.Trim(),
                    Value = tag.Value ?? string.Empty,
                    SortOrder = i
                });
            }
        }

        _db.ModelElements.Add(element);
        await _db.SaveChangesAsync(ct);

        var dto = element.ToDto();
        await _notifier.ElementCreatedAsync(_projectId, dto, ct);

        RecordCall("create_element", "edit", $"Element „{dto.Title}“ ({dto.ElementType}) erstellt", true, targetType: "Element", targetId: dto.Id, targetLabel: dto.Title);

        return new
        {
            created = true,
            element = dto
        };
    }

    private async Task<object> CreateRelationshipAsync(
        [Description("Normativer Beziehungstyp, z. B. Serving, Realization, Flow, Triggering, Association, SequenceFlow.")] string relationshipType,
        [Description("UUID des Quellelements, alternativ sourceRelationshipId.")] string? sourceElementId = null,
        [Description("UUID des Zielelements, alternativ targetRelationshipId.")] string? targetElementId = null,
        [Description("Optionaler Name / Beschriftung der Beziehung.")] string? name = null,
        [Description("Optionale Beschreibung.")] string? description = null,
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
        [Description("Optionale explizite CRUD-Flags einer Access-Beziehung (Teilmenge von C, R, U, D, z. B. 'CRU').")] string? crudFlags = null,
        [Description("Optional: markiert eine Access-Beziehung als führende Quelle (System of Record) des Datenobjekts.")] bool? isSystemOfRecord = null,
        [Description("Optionale Liste von Business-Object-/Data-Object-UUIDs, die über eine Flow-Beziehung ausgetauscht werden.")] List<string>? exchangedObjectIds = null,
        [Description("UUID einer bestehenden ArchiMate-Beziehung als Quelle einer Association.")] string? sourceRelationshipId = null,
        [Description("UUID einer bestehenden ArchiMate-Beziehung als Ziel einer Association, Aggregation oder Composition.")] string? targetRelationshipId = null,
        CancellationToken ct = default)
    {
        if (!_allowModelMutations)
        {
            return ToolError("create_relationship", "edit", "Erstellen von Beziehungen ist im aktuellen Scope oder für diese Rolle nicht erlaubt.");
        }

        var parsedSrcId = ParseEndpointId(sourceElementId);
        var parsedTgtId = ParseEndpointId(targetElementId);
        var parsedSrcRelationshipId = ParseEndpointId(sourceRelationshipId);
        var parsedTgtRelationshipId = ParseEndpointId(targetRelationshipId);
        if ((sourceElementId is not null && parsedSrcId is null) ||
            (targetElementId is not null && parsedTgtId is null) ||
            (sourceRelationshipId is not null && parsedSrcRelationshipId is null) ||
            (targetRelationshipId is not null && parsedTgtRelationshipId is null))
        {
            return ToolError("create_relationship", "edit", "Gib gültige UUIDs für die Endpunkte an.");
        }

        var trimmedType = relationshipType?.Trim() ?? string.Empty;
        if (!RelationshipTypes.IsValid(trimmedType))
            return ToolError("create_relationship", "edit", $"Ungültiger relationshipType '{relationshipType}'.");

        await using var graphTransaction = await _db.Database.BeginTransactionAsync(ct);
        if (parsedSrcRelationshipId.HasValue || parsedTgtRelationshipId.HasValue)
            await RelationshipRuleService.LockWorkspaceAsync(_db, _projectId, ct);

        var source = await RelationshipEndpointResolver.ResolveAsync(_db, _projectId, parsedSrcId, parsedSrcRelationshipId, ct);
        var target = await RelationshipEndpointResolver.ResolveAsync(_db, _projectId, parsedTgtId, parsedTgtRelationshipId, ct);
        if (source is null || target is null)
            return ToolError("create_relationship", "edit", "Gib für Quelle und Ziel je ein vorhandenes Element oder eine vorhandene Beziehung aus diesem Workspace an.");

        var (access, owners) = await ResolveAccessAndOwnersAsync(ct);
        if (!source.CanAuthor(access, owners) && !target.CanAuthor(access, owners))
        {
            return ToolError("create_relationship", "edit", "Beziehungen dürfen nur angelegt werden, wenn du mindestens ein beteiligtes Element bzw. dessen Abteilung pflegen darfst.");
        }

        var normalizedAccessType = string.IsNullOrWhiteSpace(accessType) ? null : accessType.Trim();
        var normalizedInfluenceModifier = string.IsNullOrWhiteSpace(influenceModifier) ? null : influenceModifier.Trim();
        var normalizedSourceMult = string.IsNullOrWhiteSpace(sourceMultiplicity) ? null : sourceMultiplicity.Trim();
        var normalizedTargetMult = string.IsNullOrWhiteSpace(targetMultiplicity) ? null : targetMultiplicity.Trim();
        var normalizedSourceRole = string.IsNullOrWhiteSpace(sourceRole) ? null : sourceRole.Trim();
        var normalizedTargetRole = string.IsNullOrWhiteSpace(targetRole) ? null : targetRole.Trim();
        var normalizedStereotype = string.IsNullOrWhiteSpace(stereotype) ? null : stereotype.Trim();
        var normalizedCondition = string.IsNullOrWhiteSpace(conditionExpression) ? null : conditionExpression.Trim();
        var normalizedCrud = string.IsNullOrWhiteSpace(crudFlags) ? null : CrudFlags.Normalize(crudFlags);
        if (!string.IsNullOrWhiteSpace(crudFlags) && normalizedCrud is null)
        {
            return ToolError("create_relationship", "edit", $"Ungültige crudFlags '{crudFlags}'. Erlaubt: Teilmenge der Buchstaben C, R, U, D.");
        }
        if (normalizedCrud is { Length: 0 }) normalizedCrud = null;

        var parsedExchangedIds = new List<Guid>();
        if (exchangedObjectIds is { Count: > 0 })
        {
            var seen = new HashSet<Guid>();
            foreach (var rawId in exchangedObjectIds)
            {
                if (!Guid.TryParse(rawId?.Trim(), out var gid))
                {
                    return ToolError("create_relationship", "edit", $"Ungültige UUID '{rawId}' in exchangedObjectIds.");
                }
                if (seen.Add(gid))
                {
                    parsedExchangedIds.Add(gid);
                }
            }

            if (parsedExchangedIds.Count > 0)
            {
                if (!string.Equals(trimmedType, RelationshipTypes.Flow, StringComparison.Ordinal))
                {
                    return ToolError("create_relationship", "edit", "exchangedObjectIds sind nur für Flow-Beziehungen zulässig.");
                }

                var foundObjs = await _db.ModelElements
                    .AsNoTracking()
                    .Where(e => e.ProjectId == _projectId && parsedExchangedIds.Contains(e.Id))
                    .Select(e => new { e.Id, e.ElementType })
                    .ToDictionaryAsync(e => e.Id, ct);

                foreach (var oid in parsedExchangedIds)
                {
                    if (!foundObjs.TryGetValue(oid, out var objEl))
                    {
                        return ToolError("create_relationship", "edit", $"Das Element „{oid:D}“ wurde in diesem Workspace nicht gefunden.");
                    }
                    if (!DataGovernanceElementTypes.IsSupported(objEl.ElementType))
                    {
                        return ToolError("create_relationship", "edit", $"Element „{oid:D}“ hat den Typ „{objEl.ElementType}“ und ist als ausgetauschtes Objekt nicht zulässig (erwartet: ArchiMate_BusinessObject oder ArchiMate_DataObject).");
                    }
                }
            }
        }

        if (!ArchiMateRelationshipEndpointRules.ValidateRelationship(
                source.Type,
                target.Type,
                trimmedType,
                normalizedAccessType,
                normalizedInfluenceModifier,
                isDirected,
                out var validationError,
                out var allowedTypes,
                normalizedSourceMult,
                normalizedTargetMult,
                normalizedSourceRole,
                normalizedTargetRole,
                normalizedStereotype,
                isDefaultFlow,
                normalizedCondition,
                normalizedCrud,
                isSystemOfRecord))
        {
            RecordCall("create_relationship", "edit", validationError ?? "Metamodell-Verstoss", false, error: validationError);
            return new
            {
                error = validationError ?? "Ungültige Beziehung laut Metamodell.",
                allowedRelationshipTypes = allowedTypes
            };
        }

        var relId = Guid.NewGuid();
        var rel = new ModelRelationship
        {
            Id = relId,
            ProjectId = _projectId,
            SourceElementId = parsedSrcId,
            TargetElementId = parsedTgtId,
            SourceRelationshipId = parsedSrcRelationshipId,
            TargetRelationshipId = parsedTgtRelationshipId,
            RelationshipType = trimmedType,
            Name = name?.Trim() ?? string.Empty,
            Description = description ?? string.Empty,
            AccessType = normalizedAccessType,
            InfluenceModifier = normalizedInfluenceModifier,
            IsDirected = isDirected,
            SourceMultiplicity = normalizedSourceMult,
            TargetMultiplicity = normalizedTargetMult,
            SourceRole = normalizedSourceRole,
            TargetRole = normalizedTargetRole,
            Stereotype = normalizedStereotype,
            IsDefaultFlow = isDefaultFlow,
            ConditionExpression = normalizedCondition,
            CrudFlags = normalizedCrud,
            IsSystemOfRecord = isSystemOfRecord ?? false
        };

        for (var i = 0; i < parsedExchangedIds.Count; i++)
        {
            rel.ExchangedObjects.Add(new RelationshipExchangedObject
            {
                RelationshipId = relId,
                ElementId = parsedExchangedIds[i],
                SortOrder = i
            });
        }

        if (ElementTypes.IsJunction(source.Type.ElementType) || ElementTypes.IsJunction(target.Type.ElementType))
        {
            var rules = await RelationshipRuleService.ValidateJunctionChangesAsync(
                _db, _projectId, [JunctionGraphRelationship.From(rel)], null, ct);
            if (rules.Errors.FirstOrDefault() is { } violation)
                return ToolError("create_relationship", "edit", violation.Message);
        }

        _db.ModelRelationships.Add(rel);
        await _db.SaveChangesAsync(ct);
        await graphTransaction.CommitAsync(ct);

        var dto = rel.ToDto();
        await _notifier.RelationshipCreatedAsync(_projectId, dto, ct);

        var label = $"{source.Label} → {target.Label}";
        RecordCall("create_relationship", "edit", $"Beziehung „{label}“ ({dto.RelationshipType}) erstellt", true, targetType: "Relationship", targetId: dto.Id, targetLabel: label);

        return new
        {
            created = true,
            relationship = dto
        };

        static Guid? ParseEndpointId(string? value) => Guid.TryParse(value, out var id) ? id : null;
    }

    private async Task<object> CreateOrExtendDiagramViewAsync(
        [Description("Modus: 'createView' (neue View anlegen, Standard) oder 'extendView' (bestehende View erweitern).")] string mode = "createView",
        [Description("Name der neuen View (erforderlich bei mode='createView').")] string? viewName = null,
        [Description("Normativer ViewType, z. B. ArchiMateLayered, ArchiMateApplication, UmlClass, UmlComponent, BpmnCollaboration (erforderlich bei mode='createView').")] string? viewType = null,
        [Description("Optionale Beschreibung der View.")] string? viewDescription = null,
        [Description("UUID der Ziel-View (erforderlich bei mode='extendView').")] string? targetViewId = null,
        [Description("Optionale UUID des Ziel-Packages (falls leer, wird das erste Package genutzt oder automatisch angelegt).")] string? targetPackageId = null,
        [Description("Liste der zu platzierenden Darstellungen (Parameter nodes; bestehende Elemente per existingElementId oder neue Elemente mit elementType + title).")] List<McpDiagramNodeInput>? nodes = null,
        [Description("Optionale Liste von Beziehungen (Parameter edges) zwischen den refIds der nodes-Liste.")] List<McpDiagramEdgeInput>? edges = null,
        [Description("Optional: true richtet danach die ganze View aus wie align_view_rows („Zeilen ausrichten“). Empfohlen für neue Views, damit Verbindungen gerade verlaufen. Achtung: Bei mode='extendView' werden auch bestehende Darstellungen neu angeordnet, und explizite x/y-Werte werden überschrieben.")] bool alignRows = false,
        [Description("Optionaler Viewpoint als UUID oder Name beim Anlegen einer ArchiMate-View.")] string? viewpointId = null,
        CancellationToken ct = default)
    {
        if (!_allowModelMutations)
        {
            return ToolError("create_or_extend_diagram_view", "edit", "Erstellen oder Erweitern von Views ist im aktuellen Scope oder für diese Rolle nicht erlaubt.");
        }

        var normalizedMode = string.Equals(mode?.Trim(), "extendView", StringComparison.OrdinalIgnoreCase)
            ? "extendView"
            : "createView";

        if (nodes is null || nodes.Count == 0)
        {
            return ToolError("create_or_extend_diagram_view", "edit", "Es muss mindestens ein Eintrag in 'nodes' angegeben werden.");
        }

        Guid? parsedTargetViewId = null;
        DiagramView? existingTargetView = null;
        var resolvedViewType = viewType?.Trim() ?? string.Empty;
        var resolvedViewName = viewName?.Trim() ?? string.Empty;

        if (normalizedMode == "extendView")
        {
            if (!Guid.TryParse(targetViewId?.Trim(), out var vid))
            {
                return ToolError("create_or_extend_diagram_view", "edit", "Für mode='extendView' ist eine gültige targetViewId erforderlich.");
            }

            existingTargetView = await _db.DiagramViews
                .AsNoTracking()
                .AsSplitQuery()
                .Include(v => v.Nodes)
                .Include(v => v.Edges)
                .SingleOrDefaultAsync(v => v.Id == vid && v.ProjectId == _projectId, ct);

            if (existingTargetView is null)
            {
                return ToolError("create_or_extend_diagram_view", "edit", $"Ziel-View '{vid}' wurde im Workspace nicht gefunden.");
            }

            parsedTargetViewId = vid;
            resolvedViewType = existingTargetView.ViewType;
            resolvedViewName = existingTargetView.Name;
        }
        else
        {
            if (string.IsNullOrWhiteSpace(resolvedViewName))
            {
                return ToolError("create_or_extend_diagram_view", "edit", "Für mode='createView' ist viewName erforderlich.");
            }

            if (!ViewTypes.IsValid(resolvedViewType))
            {
                return ToolError("create_or_extend_diagram_view", "edit", $"Ungültiger viewType '{viewType}'. Rufe get_metamodel_reference für gültige ViewTypes auf.");
            }
        }

        var viewpoint = await FindViewpointAsync(existingTargetView?.ViewpointId, ct);
        if (normalizedMode == "createView" && !string.IsNullOrWhiteSpace(viewpointId))
        {
            var resolved = await ResolveViewpointInputAsync(viewpointId, resolvedViewType, ct);
            if (resolved.Error is not null) return ToolError("create_or_extend_diagram_view", "edit", resolved.Error);
            viewpoint = resolved.Viewpoint;
        }

        Guid? parsedTargetPkgId = null;
        if (!string.IsNullOrWhiteSpace(targetPackageId))
        {
            if (!Guid.TryParse(targetPackageId.Trim(), out var pid))
            {
                return ToolError("create_or_extend_diagram_view", "edit", $"Ungültige targetPackageId '{targetPackageId}'.");
            }
            parsedTargetPkgId = pid;
        }

        var existingElementsById = await _db.ModelElements
            .AsNoTracking()
            .Where(e => e.ProjectId == _projectId)
            .ToDictionaryAsync(e => e.Id, ct);

        var existingNodeByElementId = existingTargetView?.Nodes
            .GroupBy(n => n.ElementId)
            .ToDictionary(g => g.Key, g => g.First())
            ?? new Dictionary<Guid, ViewNode>();

        var baseOffsetY = existingTargetView is not null && existingTargetView.Nodes.Count > 0
            ? existingTargetView.Nodes.Max(n => n.Y + n.Height) + 60
            : 0d;

        var layoutInputs = new List<(McpDiagramNodeInput Input, string ResolvedElementType, bool AlreadyOnView, McpDiagramLayoutHelper.ComputedBox? ExistingBox)>(nodes.Count);
        var resolvedNodesByRef = new Dictionary<string, (McpDiagramNodeInput Input, bool IsExisting, Guid? ExistingElementId, bool AlreadyOnView, Guid? ExistingViewNodeId, string ElementType, string Title, Guid? PackageId)>(StringComparer.Ordinal);

        foreach (var node in nodes)
        {
            var refId = node.RefId?.Trim() ?? string.Empty;
            if (refId.Length == 0)
            {
                return ToolError("create_or_extend_diagram_view", "edit", "Jeder Eintrag in 'nodes' benötigt eine eindeutige refId.");
            }

            if (resolvedNodesByRef.ContainsKey(refId))
            {
                return ToolError("create_or_extend_diagram_view", "edit", $"Doppelte refId '{refId}' in nodes.");
            }

            node.RefId = refId;

            if (!string.IsNullOrWhiteSpace(node.ExistingElementId))
            {
                if (!Guid.TryParse(node.ExistingElementId.Trim(), out var existingId) ||
                    !existingElementsById.TryGetValue(existingId, out var existingEl))
                {
                    return ToolError("create_or_extend_diagram_view", "edit", $"Bestehendes Element '{node.ExistingElementId}' (refId '{refId}') wurde im Workspace nicht gefunden.");
                }

                var alreadyOnView = existingNodeByElementId.TryGetValue(existingId, out var existingViewNode);
                var existingBox = alreadyOnView && existingViewNode is not null
                    ? new McpDiagramLayoutHelper.ComputedBox(existingViewNode.X, existingViewNode.Y, existingViewNode.Width, existingViewNode.Height)
                    : null;

                resolvedNodesByRef[refId] = (node, true, existingId, alreadyOnView, existingViewNode?.Id, existingEl.ElementType, existingEl.Title, existingEl.PackageId);
                layoutInputs.Add((node, existingEl.ElementType, alreadyOnView, existingBox));
            }
            else
            {
                var elType = node.ElementType?.Trim() ?? string.Empty;
                if (!ElementTypes.IsValid(elType))
                {
                    return ToolError("create_or_extend_diagram_view", "edit", $"Ungültiger elementType '{node.ElementType}' bei refId '{refId}'.");
                }

                var elTitle = node.Title?.Trim() ?? string.Empty;
                if (elTitle.Length == 0 && !ElementTypes.IsJunction(elType))
                {
                    return ToolError("create_or_extend_diagram_view", "edit", $"Neues Element '{refId}' benötigt einen nicht-leeren Titel.");
                }

                if (!DtoMapper.AreCompartmentLinesValid(node.Attributes, "attributes", out var attrErr))
                {
                    return ToolError("create_or_extend_diagram_view", "edit", $"Eintrag '{refId}': {attrErr}");
                }

                if (!DtoMapper.AreCompartmentLinesValid(node.Operations, "operations", out var opErr))
                {
                    return ToolError("create_or_extend_diagram_view", "edit", $"Eintrag '{refId}': {opErr}");
                }

                if (BpmnRelationshipMatrix.IsBpmnElement(elType) &&
                    !BpmnRelationshipMatrix.ValidateElementProperties(
                        elType,
                        string.IsNullOrWhiteSpace(node.BpmnEventDefinition) ? null : node.BpmnEventDefinition.Trim(),
                        node.BpmnIsInterrupting,
                        string.IsNullOrWhiteSpace(node.BpmnLoopCharacteristic) ? null : node.BpmnLoopCharacteristic.Trim(),
                        node.BpmnIsForCompensation,
                        node.BpmnIsAdHoc,
                        node.BpmnIsExpanded,
                        node.BpmnIsCollection,
                        string.IsNullOrWhiteSpace(node.BpmnDataState) ? null : node.BpmnDataState.Trim(),
                        out var bpmnErr))
                {
                    return ToolError("create_or_extend_diagram_view", "edit", $"Eintrag '{refId}': {bpmnErr}");
                }

                Guid? nodePkgId = null;
                if (!string.IsNullOrWhiteSpace(node.PackageId))
                {
                    if (!Guid.TryParse(node.PackageId.Trim(), out var npid))
                    {
                        return ToolError("create_or_extend_diagram_view", "edit", $"Ungültige packageId '{node.PackageId}' bei Eintrag '{refId}'.");
                    }
                    nodePkgId = npid;
                }

                resolvedNodesByRef[refId] = (node, false, null, false, null, elType, elTitle, nodePkgId);
                layoutInputs.Add((node, elType, false, null));
            }
        }

        var layout = McpDiagramLayoutHelper.ComputeLayout(layoutInputs, baseOffsetY);
        var boxes = layout.Boxes;

        var applyNodes = new List<ApplyAiNodeRequest>(nodes.Count);
        foreach (var node in nodes)
        {
            var r = resolvedNodesByRef[node.RefId];
            var box = boxes[node.RefId];
            applyNodes.Add(new ApplyAiNodeRequest(
                RefId: node.RefId,
                IsExisting: r.IsExisting,
                ExistingElementId: r.ExistingElementId,
                AlreadyOnTargetView: r.AlreadyOnView,
                ExistingViewNodeId: r.ExistingViewNodeId,
                ParentRefId: layout.StructuralChildRefs.Contains(node.RefId) ? node.ParentRefId!.Trim() : null,
                PackageId: r.PackageId,
                ElementType: r.ElementType,
                Title: r.Title,
                Alias: node.Alias,
                Description: node.Description,
                X: box.X,
                Y: box.Y,
                Width: box.Width,
                Height: box.Height,
                Stereotype: node.Stereotype,
                Attributes: node.Attributes,
                Operations: node.Operations,
                BpmnEventDefinition: node.BpmnEventDefinition,
                BpmnIsInterrupting: node.BpmnIsInterrupting,
                BpmnLoopCharacteristic: node.BpmnLoopCharacteristic,
                BpmnIsForCompensation: node.BpmnIsForCompensation,
                BpmnIsAdHoc: node.BpmnIsAdHoc,
                BpmnIsExpanded: node.BpmnIsExpanded,
                BpmnIsCollection: node.BpmnIsCollection,
                BpmnDataState: node.BpmnDataState));
        }

        var applyEdges = new List<ApplyAiEdgeRequest>();
        if (edges is not null)
        {
            var idx = 0;
            foreach (var edge in edges)
            {
                idx++;
                var srcRef = edge.SourceRefId?.Trim() ?? string.Empty;
                var tgtRef = edge.TargetRefId?.Trim() ?? string.Empty;
                var relType = edge.RelationshipType?.Trim() ?? string.Empty;

                if (!resolvedNodesByRef.TryGetValue(srcRef, out var srcNode))
                {
                    return ToolError("create_or_extend_diagram_view", "edit", $"Beziehung #{idx}: sourceRefId '{srcRef}' nicht in nodes gefunden.");
                }

                if (!resolvedNodesByRef.TryGetValue(tgtRef, out var tgtNode))
                {
                    return ToolError("create_or_extend_diagram_view", "edit", $"Beziehung #{idx}: targetRefId '{tgtRef}' nicht in nodes gefunden.");
                }

                if (!ArchiMateRelationshipMatrix.ValidateRelationship(
                        srcNode.ElementType,
                        tgtNode.ElementType,
                        relType,
                        string.IsNullOrWhiteSpace(edge.AccessType) ? null : edge.AccessType.Trim(),
                        string.IsNullOrWhiteSpace(edge.InfluenceModifier) ? null : edge.InfluenceModifier.Trim(),
                        edge.IsDirected,
                        out var relError,
                        out var allowedTypes,
                        string.IsNullOrWhiteSpace(edge.SourceMultiplicity) ? null : edge.SourceMultiplicity.Trim(),
                        string.IsNullOrWhiteSpace(edge.TargetMultiplicity) ? null : edge.TargetMultiplicity.Trim(),
                        string.IsNullOrWhiteSpace(edge.SourceRole) ? null : edge.SourceRole.Trim(),
                        string.IsNullOrWhiteSpace(edge.TargetRole) ? null : edge.TargetRole.Trim(),
                        string.IsNullOrWhiteSpace(edge.Stereotype) ? null : edge.Stereotype.Trim(),
                        edge.IsDefaultFlow,
                        string.IsNullOrWhiteSpace(edge.ConditionExpression) ? null : edge.ConditionExpression.Trim()))
                {
                    RecordCall("create_or_extend_diagram_view", "edit", $"Beziehung {srcRef}->{tgtRef}: {relError}", false, error: relError);
                    return new
                    {
                        error = $"Beziehung #{idx} ({srcNode.Title} -> {tgtNode.Title}): {relError}",
                        allowedRelationshipTypes = allowedTypes
                    };
                }

                Guid? existingRelId = null;
                if (!string.IsNullOrWhiteSpace(edge.ExistingRelationshipId))
                {
                    if (!Guid.TryParse(edge.ExistingRelationshipId.Trim(), out var rid))
                    {
                        return ToolError("create_or_extend_diagram_view", "edit", $"Beziehung #{idx}: ungültige existingRelationshipId '{edge.ExistingRelationshipId}'.");
                    }
                    existingRelId = rid;
                }

                var (srcHandle, tgtHandle) = McpDiagramLayoutHelper.ResolveEdgeHandles(
                    boxes.GetValueOrDefault(srcRef),
                    boxes.GetValueOrDefault(tgtRef),
                    edge.SourceHandle,
                    edge.TargetHandle);

                applyEdges.Add(new ApplyAiEdgeRequest(
                    RefId: $"e{idx}",
                    IsExisting: existingRelId.HasValue,
                    ExistingRelationshipId: existingRelId,
                    AlreadyOnTargetView: false,
                    SourceRefId: srcRef,
                    TargetRefId: tgtRef,
                    RelationshipType: relType,
                    Name: edge.Name,
                    Description: edge.Description,
                    SourceHandle: srcHandle,
                    TargetHandle: tgtHandle,
                    AccessType: edge.AccessType,
                    InfluenceModifier: edge.InfluenceModifier,
                    IsDirected: edge.IsDirected,
                    SourceMultiplicity: edge.SourceMultiplicity,
                    TargetMultiplicity: edge.TargetMultiplicity,
                    SourceRole: edge.SourceRole,
                    TargetRole: edge.TargetRole,
                    Stereotype: edge.Stereotype,
                    IsDefaultFlow: edge.IsDefaultFlow,
                    ConditionExpression: edge.ConditionExpression));
            }
        }

        var inferredNotation = AiModelContextBuilder.InferNotationFromViewType(resolvedViewType);
        var applyRequest = new ApplyAiDiagramRequest(
            Mode: normalizedMode,
            TargetViewId: parsedTargetViewId,
            ViewName: resolvedViewName,
            ViewType: resolvedViewType,
            ViewDescription: viewDescription,
            TargetPackageId: parsedTargetPkgId,
            SuggestedModelRootName: $"{inferredNotation} Modell",
            SuggestedModelNotation: inferredNotation,
            SuggestedPackageName: resolvedViewName,
            Nodes: applyNodes,
            Edges: applyEdges,
            ViewpointId: viewpoint?.Id);

        try
        {
            var draftAccess = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
            var result = await _diagramService.ApplyDraftAsync(_projectId, applyRequest, ct, draftAccess);

            RecordCall(
                "create_or_extend_diagram_view",
                "edit",
                normalizedMode == "createView"
                    ? $"View „{result.View.Name}“ angelegt ({result.CreatedViewNodes.Count} Darstellungen, {result.CreatedViewEdges.Count} Beziehungen)"
                    : $"View „{result.View.Name}“ erweitert (+{result.CreatedViewNodes.Count} Darstellungen, +{result.CreatedViewEdges.Count} Beziehungen)",
                true,
                targetType: "View",
                targetId: result.View.Id,
                targetLabel: result.View.Name);

            object? rowAlignment = null;
            if (alignRows)
            {
                var aligned = await AlignViewRowsCoreAsync(result.View.Id, ct);
                rowAlignment = aligned.Error is not null
                    ? new { applied = false, error = aligned.Error }
                    : new { applied = true, rowCount = aligned.RowCount, nodeCount = aligned.NodeCount, edgeCount = aligned.EdgeCount };
            }

            return new
            {
                applied = true,
                mode = normalizedMode,
                view = new
                {
                    result.View.Id,
                    result.View.Name,
                    result.View.ViewType,
                    result.View.ViewpointId,
                    result.View.ShortCode,
                    viewUrl = BuildStudioViewUrl(result.View.ShortCode),
                    result.View.PackageId,
                    totalNodes = result.View.Nodes.Count,
                    totalEdges = result.View.Edges.Count
                },
                rowAlignment,
                createdModelRoots = result.CreatedModelRoots.Select(r => new { r.Id, r.Name, r.Notation }),
                createdPackages = result.CreatedPackages.Select(p => new { p.Id, p.Name }),
                createdElements = result.CreatedElements.Select(e => new { e.Id, e.Title, e.ElementType }),
                createdRelationships = result.CreatedRelationships.Select(r => new { r.Id, r.RelationshipType, r.SourceElementId, r.TargetElementId }),
                addedViewNodeCount = result.CreatedViewNodes.Count,
                addedViewEdgeCount = result.CreatedViewEdges.Count,
                viewpointHints = DescribeViewpointDeviations(viewpoint,
                    applyNodes.Select(n => (n.Title, n.ElementType)),
                    applyEdges.Select(e => e.RelationshipType)),
                warnings = layout.Warnings
            };
        }
        catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException or AiDraftForbiddenException or AiDraftConflictException)
        {
            return ToolError("create_or_extend_diagram_view", "edit", ex.Message);
        }
    }

    private async Task<object> AlignViewRowsAsync(
        [Description("UUID der auszurichtenden View. Im Studio-Chat optional: Ohne Angabe wird die aktuell geöffnete View ausgerichtet.")] string? viewId = null,
        CancellationToken ct = default)
    {
        if (!_allowModelMutations)
        {
            return ToolError("align_view_rows", "edit", "Ausrichten von Views ist im aktuellen Scope oder für diese Rolle nicht erlaubt.");
        }

        Guid parsedId;
        if (string.IsNullOrWhiteSpace(viewId))
        {
            if (!_activeViewId.HasValue)
            {
                return ToolError("align_view_rows", "edit", "Gib eine viewId an. Es ist keine View geöffnet.");
            }
            parsedId = _activeViewId.Value;
        }
        else if (!Guid.TryParse(viewId.Trim(), out parsedId))
        {
            return ToolError("align_view_rows", "edit", $"Ungültige viewId '{viewId}'.");
        }

        var aligned = await AlignViewRowsCoreAsync(parsedId, ct);
        if (aligned.Error is not null)
        {
            return ToolError("align_view_rows", "edit", aligned.Error);
        }

        var view = aligned.View!;
        RecordCall(
            "align_view_rows",
            "edit",
            $"View „{view.Name}“ in {aligned.RowCount} Zeilen ausgerichtet",
            true,
            targetType: "View",
            targetId: view.Id,
            targetLabel: view.Name);

        return new
        {
            aligned = true,
            view = new { view.Id, view.Name, view.ShortCode, viewUrl = BuildStudioViewUrl(view.ShortCode) },
            rowCount = aligned.RowCount,
            nodeCount = aligned.NodeCount,
            edgeCount = aligned.EdgeCount
        };
    }

    /// <summary>
    /// Server-side "Zeilen ausrichten" (same algorithm as the studio button, see RowAlignedLayout):
    /// re-positions the view's top-level nodes, sets straight edge handles, clears waypoints,
    /// persists atomically and broadcasts the updated view.
    /// </summary>
    private async Task<(string? Error, DiagramViewDto? View, int RowCount, int NodeCount, int EdgeCount)> AlignViewRowsCoreAsync(
        Guid viewId,
        CancellationToken ct)
    {
        var view = await _db.DiagramViews
            .AsSplitQuery()
            .Include(v => v.Nodes)
            .Include(v => v.Edges)
            .Include(v => v.OwnerUser)
            .Include(v => v.UpdatedByUser)
            .SingleOrDefaultAsync(v => v.Id == viewId && v.ProjectId == _projectId, ct);

        if (view is null)
        {
            return ($"View '{viewId}' wurde im Workspace nicht gefunden.", null, 0, 0, 0);
        }

        var (access, owners) = await ResolveAccessAndOwnersAsync(ct);
        if (!access.CanEditPackageOwner(owners.GetValueOrDefault(view.PackageId)) && !access.IsEntityOwner(view.OwnerUserId))
        {
            return ("Keine Schreibberechtigung: Diese View gehört einer anderen Abteilung.", null, 0, 0, 0);
        }

        if (view.IsLocked)
        {
            return ("Die View ist schreibgeschützt. Bitte hebe zuerst den Schreibschutz auf.", null, 0, 0, 0);
        }

        var nodeIds = view.Nodes.Select(n => n.Id).ToHashSet();
        var topLevel = view.Nodes
            .Where(n => n.ParentNodeId is null || !nodeIds.Contains(n.ParentNodeId.Value))
            .ToList();
        if (topLevel.Count < 2)
        {
            return ("Die View enthält weniger als 2 Darstellungen auf oberster Ebene.", null, 0, 0, 0);
        }

        var topIds = topLevel.Select(n => n.Id).ToHashSet();
        var solved = RowAlignedLayout.Compute(
            topLevel.Select(n => new RowAlignedLayout.NodeInput(n.Id, n.X, n.Y, n.Width, n.Height)).ToList(),
            view.Edges
                .Where(e => e.SourceNodeId != e.TargetNodeId && e.SourceNodeId.HasValue && topIds.Contains(e.SourceNodeId.Value) && e.TargetNodeId.HasValue && topIds.Contains(e.TargetNodeId.Value))
                .Select(e => new RowAlignedLayout.EdgeInput(e.Id, e.SourceNodeId!.Value, e.TargetNodeId!.Value))
                .ToList());

        var nodesById = view.Nodes.ToDictionary(n => n.Id);
        foreach (var sn in solved.Nodes)
        {
            var node = nodesById[sn.NodeId];
            node.X = sn.X;
            node.Y = sn.Y;
        }

        var edgesById = view.Edges.ToDictionary(e => e.Id);
        var emptyWaypoints = DtoMapper.SerializeWaypoints(Array.Empty<EdgeWaypointDto>());
        foreach (var se in solved.Edges)
        {
            var edge = edgesById[se.EdgeId];
            edge.SourceHandle = se.SourceHandle;
            edge.TargetHandle = se.TargetHandle;
            edge.WaypointsJson = emptyWaypoints;
        }

        view.UpdatedAt = DateTime.UtcNow;
        view.UpdatedByUserId = _userId;
        await _db.SaveChangesAsync(ct);
        await _db.Entry(view).Reference(v => v.UpdatedByUser).LoadAsync(ct);

        var dto = view.ToDto();
        await _notifier.ViewUpdatedAsync(_projectId, dto, ct);

        return (null, dto, solved.RowCount, solved.Nodes.Count, solved.Edges.Count);
    }
}
