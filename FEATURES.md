# Urbanist – Feature-Liste

**Urbanist** ist ein webbasierter, kollaborativer Enterprise-Architecture- und Modellierungs-Editor für **ArchiMate**, **UML** und **BPMN** mit Echtzeit-Zusammenarbeit, KI-gestützter Diagrammerstellung, Kommentar-Workflows und Team-/Rechteverwaltung.

---

## Überblick auf einen Blick

| Bereich | Umfang |
| --- | --- |
| **Modellierungs-Notationen** | ArchiMate, UML, BPMN sowie notationsübergreifende (`Mixed`) Modelle |
| **Elementtypen** | **142** Elementtypen (60 ArchiMate · 52 UML · 30 BPMN) |
| **Beziehungstypen** | **40** Beziehungstypen inkl. standardkonformer Beziehungsmatrizen |
| **Diagrammtypen (Views)** | **23** Diagrammtypen (7 ArchiMate Viewpoints · 14 UML-Diagramme · 2 BPMN-Diagramme) |
| **Kollaboration** | Echtzeit-Sync via SignalR, Live-Präsenz, Kommentare mit Erwähnungen & E-Mail-Digests |
| **KI-Assistenz** | Vereinheitlichter KI-Chat im Inspector-Tab (Fragen, Feldpflege, Kommentare, Views erstellen/erweitern mit Staged Preview & KI-Layout), Multi-Provider-Admin (**OpenAI**, **Anthropic**, **Google Gemini**) inkl. Modell- & Thinking-Auswahl |
| **MCP-Server (Streamable HTTP)** | Integrierter MCP-Endpunkt (`/api/mcp` & `/api/projects/{id}/mcp`) für externe KI-Clients mit individuellen Personal Access Tokens (PAT), aktivierbaren Scopes (`read` / `comment` / `write`), zweistufiger RBAC-Deckelung, MCP-Tool-Annotations (`readOnlyHint`) & SignalR-Live-Sync |
| **Import / Export / Teilen** | Atomarer JSON-Import & Round-Trip-JSON-Export (`ea-model-v1`, Draft 2020-12), PNG- & PDF-Export, View-Kurzlinks (`/v/:shortCode`) |
| **Applikationsportfolio-Bewertung** | Systematische fachliche & technische Bewertung aller `ArchiMate Application Components` (5er-Skala, gewichtete Kriterien, unabhängige Schwellenwerte), interaktive 2D-Portfoliomatrix, manuelle Handlungsempfehlungen mit Pflichtbegründung, revisionssichere Historie, PNG-/PDF-/CSV-Export sowie JSON-Round-Trip, KI-Chat- & MCP-Tools |
| **Auswirkung & Konsistenz-Check** | Interaktive Analyse von Wirkungsbereich und Abhängigkeiten über alle Architektur-Layer nach **ArchiMate 3.2 Appendix B (Weakest-Link-Ableitung)** inkl. SLA-Ausfallzeit-Budget, Hervorhebung auf dem Canvas, 1-Klick-Sprung aus dem Portfolio, 7-Regel-Modellkonsistenz- & Architektur-Check sowie KI-Chat- & MCP-Tools (`analyze_element_impact`, `check_model_consistency`) |
| **Verantwortung & Qualität** | Persönliche Owner (`OwnerUserId`) für Kernelemente und View-Views, Owner-Schreibprivileg auch in fremden Abteilungs-Packages, einheitlicher Qualitätsscore (0–100 %, Ampel, Mängel-Chips), Reiter **„Verantwortung“** im Bereich **Qualität**, workspaceübergreifende Startseiten-Ansichten **„Übersicht“** (Mandanten-Cockpit) und **„Meine Entitäten“** sowie KI-Chat- & MCP-Tool `get_ownership_quality_overview` |
| **Synchronisationspunkte** | Plateauwechsel (`Ausgangsplateau → Zielplateau`) an ArchiMate-`Implementation Event`s mit Solltermin, abnahmeverantwortlicher Person und Abnahmekriterien inkl. 1-Klick-Bestätigung (Person & Zeitpunkt automatisch), Inspector-Pflege, REST-API, SignalR-Sync, `ea-model-v1`-Round-Trip sowie KI-Chat- & MCP-Tools |
| **Zugriffssteuerung** | Freigaben für mehrere Abteilungen, Abteilungs-Pflegehoheit auf Package-Ebene (inkl. Vererbung), View-Status & Schreibschutz, RBAC (`Editor`, `Commenter`, `Viewer`), Super-Admin-Konsole & Einladungs-Workflow |

---

## 1. Modellierungs-Standards & Notationen

### ArchiMate
- **Alle 60 Elementtypen** über sämtliche Layer:
  - Strategy (4), Business (13), Application (9), Technology (13), Physical (4), Motivation (10), Implementation & Migration (5), Composite/Other (2)
- **Alle 11 Beziehungstypen** (`Composition`, `Aggregation`, `Assignment`, `Realization`, `Serving`, `Access`, `Influence`, `Association`, `Triggering`, `Flow`, `Specialization`)
- **Erweiterte Beziehungsattribute**: `AccessType` (`Access`, `Read`, `Write`, `ReadWrite`), `InfluenceModifier` (`+`, `++`, `-`, `--`, `+/-`) sowie gerichtete Assoziationen (`IsDirected`)
- **7 ArchiMate-Viewpoints**: Layered, Application, Business, Technology, Strategy, Motivation, Implementation & Migration
- **Regelprüfung & Darstellung**: Validierung gegen die offizielle ArchiMate-Beziehungsmatrix sowie schichtspezifische Farbpaletten, Formen und Icons

### UML
- **52 Elementtypen** aus den Bereichen Class & Structure (10), Component & Composite Structure (5), Deployment (5), Package & Profile (5), Use Case (3), Activity (9), State Machine (6), Interaction/Sequence/Communication/Timing (7) sowie Common/Annotation (2)
- **30 Beziehungstypen** inkl. strikter UML-Regelprüfung (u. a. `Generalization`, `InterfaceRealization`, `Dependency`, `Usage`, `Abstraction`, `Substitution`, `Include`, `Extend`, `ControlFlow`, `ObjectFlow`, `Transition`, `SyncMessage`, `AsyncMessage`, `ReplyMessage`, `CreateMessage`, `DestroyMessage`, `Deployment`, `Manifestation`, `PackageImport`/`PackageMerge`, `Anchor`)
- **Alle 14 UML-Diagrammtypen**:
  - *7 Strukturdiagramme*: Class, Object, Component, Composite Structure, Deployment, Package, Profile
  - *7 Verhaltensdiagramme*: Use Case, Activity, State Machine, Sequence, Communication, Interaction Overview, Timing
- **UML-Details**: Compartments für Attribute und Operationen, benutzerdefinierte Stereotypen (`«...»`), Multiplizitäten (`1`, `0..1`, `0..*`, `1..*`, `*`), Quell-/Zielrollen sowie spezielle UML-Symbole (Aktoren, Initial-/Final-Nodes, Rauten, Fork/Join, Frames, Packages)

### BPMN
- **30 Elementtypen**:
  - *Events (5)*: Start, Intermediate Catch, Intermediate Throw, Boundary und End Event mit **13 Event-Definitionen** (`None`, `Message`, `Timer`, `Error`, `Escalation`, `Cancel`, `Compensation`, `Conditional`, `Link`, `Signal`, `Terminate`, `Multiple`, `ParallelMultiple`) sowie `Interrupting` / `Non-Interrupting`
  - *Activities – Tasks (8)*: Task, User, Service, Script, Send, Receive, Manual, Business Rule Task
  - *Activities – Sub-Prozesse & Call Activity (4)*: Sub-Process, Event Sub-Process, Transaction, Call Activity mit Loop-Charakteristiken (`StandardLoop`, `MultiInstanceParallel`, `MultiInstanceSequential`), `Compensation`-, `Ad-hoc`- und `Expanded`/`Collapsed`-Markern
  - *Gateways (5)*: Exclusive, Parallel, Inclusive, Event-Based, Complex
  - *Swimlanes (2)*: Pool (White-Box & Black-Box) und Lane
  - *Data (4)*: Data Object, Data Input, Data Output, Data Store (inkl. `Collection`-Marker und `DataState`)
  - *Artifacts (2)*: Text Annotation und Group
- **4 Beziehungstypen** (`SequenceFlow`, `MessageFlow`, `DataAssociation`, `Association`) inkl. `DefaultFlow`-Markierung (Slash), `ConditionExpression` (Raute) und BPMN-Regelmatrix
- **2 Diagrammtypen**: `BpmnProcess` und `BpmnCollaboration`
- **Container-Verschachtelung & Resizing**: Hierarchisches Nesting (`Pool` → `Lane` → `FlowNode` → `BoundaryEvent`), visuelles Drop-Targeting beim Hineinziehen, Lösen aus Containern sowie interaktives Resizing von Pools, Lanes, Sub-Prozessen, Groups und Annotationen

### Notationsübergreifende Modellierung (Cross-Notation)
- Kombination von **ArchiMate**, **UML** und **BPMN** innerhalb eines Workspaces (`Mixed`-Modelle oder mehrere Modelle)
- Notationsübergreifende Beziehungen (z. B. `Realization` oder `Trace` zwischen einer UML-Komponente, einem BPMN-Service-Task und einer ArchiMate Application Component)
- Visuelle Cross-Notation-Badges direkt an der Darstellung und im Eigenschaften-Inspector inkl. Direkt-Sprunglinks zu verknüpften Views
- Gemeinsame Darstellung von Elementen aus unterschiedlichen Modellen und Packages in derselben View

---

## 2. Semantisches Repository & Modell-Explorer

- **Strikte Trennung von Semantik und Darstellung**:
  - Semantisches Modell: Workspaces → Modelle → beliebig tief verschachtelte Packages → Elemente (mit stabiler UUID, Tags, Notizen) und Beziehungen
  - Visuelle Darstellung: Views mit eigenständigen Darstellungen von Elementen (`ViewNode` inkl. Position, Grösse, Container-Eltern) und von Beziehungen (`ViewEdge` inkl. Handles & Waypoints)
- **Mehrfachverwendung ohne Duplikation**:
  - Ein semantisches Element kann per **„Vorhandenes Element platzieren“** (Such-/Filterdialog) oder per **Drag & Drop aus dem Modell-Explorer** in beliebig vielen Views platziert werden
  - Bestehende Beziehungen zu bereits sichtbaren Elementen in der Ziel-View werden automatisch in der View ergänzt
  - Semantische Änderungen (z. B. Umbenennung, Alias, Tags) aktualisieren sofort alle Views; Layout-Änderungen betreffen ausschliesslich die jeweilige View
  - Bewusste Trennung zwischen **„Darstellung entfernen“** (entfernt nur die Darstellung aus der aktuellen View) und endgültigem Löschen des semantischen Elements
- **Modell-Explorer (linke Spalte)**:
  - Aufklappbare Baumstruktur für Modelle, Packages, Views und Elemente
  - Live-Filter/Suche über Elemente und Views
  - Workspace-Kennzahlen (Anzahl Elemente, Views, Beziehungen)
  - Direktes Anlegen und Löschen von Modellen, Packages, Views und Elementen über das Menü **„+ Neu ▾“** im Explorer-Kopf (Modell, Package, View, Element, „Aus Katalog übernehmen“; der JSON-Import bleibt im Leerzustand des Explorers und unter *Einstellungen → Daten*); Package, View und Element werden mit dem im Baum markierten Modell oder Package vorbelegt, nicht erfüllbare Einträge sind mit Begründung deaktiviert
  - **Ebenenweise auf- und zuklappen**: Zwei Icon-Buttons öffnen bzw. schliessen bei jedem Klick eine Ebene des Baums (Modelle → Packages → Unter-Packages). Die Buttons beachten die aktiven Filter und sind während der Suche deaktiviert

---

## 3. Interaktiver View-Editor (Canvas & Inspector)

### View-Canvas (Vue Flow)
- **3-Spalten-Studio**: Modell-Explorer (links), View-Canvas (Mitte), Eigenschaften-Inspector (rechts)
- **Zeichenflächen-Komfort**: `10×10`-Raster-Einrasten (`snap-to-grid`), Zoom (`0.25×` bis `2×`), Pan, „Ansicht einpassen“, Controls und interaktive, zoombare MiniMap mit typabhängiger Einfärbung
- **Interaktives Resizing für alle Notationen**: Direkte Grössen-Anfasser (rechts, unten, unten-rechts) mit Raster-Snapping, Live-Massanzeige und SignalR-Sync für ArchiMate-Karten & `Grouping`-Container, UML-Boxen, Packages, Frames & Lifelines (inkl. variabler Lebenslinien-Länge) sowie BPMN-Pools, Lanes, Sub-Prozesse, Tasks, Groups und Annotationen
  - Frei skalierbare Blockformen (ArchiMate-Elemente, UML-Boxen, BPMN-Tasks, Sub-Prozesse, Call Activities, Groups und Annotationen) ändern ihre Grösse in `20px`-Schritten, damit ihr Mittelpunkt und alle Anschlusspunkte auf dem `10px`-Raster liegen und Verbindungen zwischen unterschiedlich grossen Formen gerade verlaufen. Beim ersten Resize rastet auch eine ältere, ungerade Grösse auf der anderen Achse ein. Lifelines, Activations und Fragmente im Sequenzdiagramm, kompakte Symbole sowie BPMN-Pools und -Lanes bleiben im `10px`-Raster
- **Vollbild für Diagramme**: Der Toolbar-Button *Vollbild* (oder `F`) blendet globale Leiste, Bereichsleiste und Modell-Explorer aus und schaltet den Browser in den Vollbildmodus; die Zeichenfläche passt sich an. Bearbeiten, Dialoge und Menüs funktionieren unverändert, das Kontextpanel bleibt als Icon-Leiste am rechten Rand und öffnet sich über der Zeichenfläche (Eigenschaften, Kommentare, Auswirkung, KI-Chat). `Esc` schliesst zuerst das Panel, dann das Vollbild. Der Link-Parameter `?fullscreen=1` öffnet eine View direkt im Fokusmodus (ohne Browser-Vollbild, das einen Klick braucht)
- **Radialmenü an Elementen**: Fährst du mit der Maus über ein Element, erscheint oben rechts ein Zahnrad (nur wenn das Element bei der aktuellen Zoomstufe gross genug ist); alternativ öffnet ein Rechtsklick, die Kontextmenü-Taste oder `Shift+F10` das Menü. Der Ring bietet je nach Rolle: *Bearbeiten …* (bzw. *Details ansehen …*), *Kommentare* (öffnet den Kommentar-Tab), *Zu anderer View* (die Views mit dem Element erscheinen als Pills daneben, mehr als sieben über *+N weitere …* in der Verwendung), *Auswirkung anzeigen* (Richtung als Pills: Wirkungsbereich, Abhängigkeiten oder Beide; erneuter Klick blendet sie aus), *Mit KI besprechen* und *Aus dieser View entfernen* (löscht nur den Knoten, nie das Modellelement). Bedienbar mit Pfeiltasten, `Enter` und `Esc`; im PNG-/PDF-Export erscheint kein Zahnrad
- **Element-Editor als Popup**: *Bearbeiten …* öffnet einen kontextsensitiven Editor, in dem du fast alles zum Element an einem Ort pflegst: die Eigenschaften aus dem Inspector und bei Applikationen im Portfolio zusätzlich die Reiter der Applikations-Detailseite (Bewertung, Daten & Lebenszyklus, Zielbild & Ausnahmen, Historie). Ungespeicherte Eingaben bleiben beim Reiterwechsel erhalten und sind mit einem Punkt markiert; beim Schliessen fragt der Editor, ob du speichern oder verwerfen möchtest. Weitere Portfolios (z. B. Capabilities) lassen sich als zusätzliche Reiter ergänzen
- **Canvas-Toolbar** in vier Gruppen: **Einfügen ▾** (Neues Element, Vorhandenes Element, Aus Katalog, Beziehung), **Anordnen ▾** (Zeilen ausrichten, KI-Layout), Status mit Schreibschutz sowie **Teilen ▾** (Link kopieren, PNG, PDF) mit „Ansicht einpassen“. Der View-Typ steht im Pfad der globalen Leiste, die Rolle im Rollen-Badge des Workspace-Segments; „Darstellung entfernen“ liegt im Inspector-Abschnitt *Layout* und auf `Entf`. Bei schmaler Zeichenfläche zeigen die Menüs nur ihr Icon
- **Direktes Verbinden**: Kanten per Drag & Drop zwischen Knoten-Handles anlegen oder nachträglich umhängen (`edges-updatable`)
- **Intelligentes Kanten-Routing**:
  - Automatische und manuell wählbare Anschlussseiten (`top`, `right`, `bottom`, `left`) mit gleichmässiger **Port-Verteilung** pro Knoten-Seite (kreuzungsarmes Fan-Out / Fan-In)
  - **Hindernis-Vermeidung (Obstacle Avoidance)** per orthogonalem Visibility-Grid-A\* (umgeht fremde Karten sauber, mit automatischer Ausnahme für BPMN-Pools/Lanes sowie ArchiMate-/UML-Container) und automatischer **Kanal-Aufspreizung** paralleler Korridore
  - Automatisches paralleles Auffächern mehrerer oder bidirektionaler Kanten zwischen denselben Knoten ohne Überlappung sowie dezenter weisser Kreuzungs-Halo für klare Linienführung
  - Authentisches **UML-Sequenzdiagramm-Routing & Aktivierungsbalken**: `UML_ExecutionSpecification`-Balken rasten magnetisch mittig auf `UML_Lifeline`-Achsen ein (inkl. Mitwandern beim Verschieben, vertikalem Resizing und optionalem Versatz für verschachtelte/rekursive Aufrufe); Nachrichten docken bündig an der gestrichelten Lifeline-Mittelachse oder am linken/rechten Balkenrand an, staffeln sich chronologisch waagrecht mit Labels oberhalb der Pfeile und verlängern die Lebenslinien automatisch
  - Unterstützung für Self-Loops
  - Interaktive Wegpunkte (**Waypoints**): Ziehen bestehender Knickpunkte mit orthogonalem Achsen-Snapping (`Alt` für freie Winkel) sowie Einfügen neuer Punkte über Ghost-Handles
  - Standardgetreue Start- und Endmarker (gefüllte/offene Rauten, Kreise, Pfeile, Slash, Destroy-Marker)
  - **Globale Label-Kollisionsvermeidung**: Kanten-Labels weichen Karten und Nachbar-Labels automatisch aus und werden stets lesbar **vor** den Pfeilen gerendert

### Eigenschaften-Inspector (rechte Spalte)
- Bearbeitung aller Element-Eigenschaften: Titel, Alias, Beschreibung, Elementtyp, Ziel-Package, beliebige **Schlüssel/Wert-Tags** sowie UML-/BPMN-spezifische Felder
- Exakte Bearbeitung von **Knotengrösse (Breite × Höhe in px)** inkl. Ein-Klick-Button **„Standard“** zum Zurücksetzen auf die Standardgrösse in der aktiven View
- **Feste, einklappbare Abschnitte** in der Reihenfolge Identität · Beschreibung & Notizen · Verantwortung · Notation · Fachdaten · Katalog · Tags · Verwendung · Layout (Beziehungen und Views sinngemäss), mit Sprungleiste am Kopf des Tabs. Der Auf-/Zu-Zustand wird pro Person und Elementtyp in `localStorage` gemerkt, Layout ist standardmässig eingeklappt und erscheint nur bei Auswahl im Canvas. Kommentare tragen am Tab nur einen Punkt, Auswirkung keine Zahl
- Bearbeitung von Beziehungs- und View-Eigenschaften (inkl. Anschlussseiten, Waypoint-Reset, Multiplizitäten, Rollen, Stereotypen, Bedingungen)
- **Markdown-Notizfeld**: Eigenes Notizfeld je Element mit Vorschau und XSS-sicherem Markdown-Renderer (Überschriften, Listen, Aufgabenlisten, GFM-Tabellen, Codeblöcke, Blockquotes, Links, Textformatierungen) sowie Notiz-Indikator am Diagramm-Knoten
- **Verwendungsnachweis & Navigation**: Anzeige aller Views, in denen ein Element vorkommt, sowie aller eingehenden/ausgehenden Beziehungen mit Direkt-Sprunglinks. Ein Klick auf eine View öffnet sie und zentriert den Ausschnitt auf das Element mit Platz für die Umgebung
- **Dirty-Tracking**: Ungespeicherte Formulareingaben werden bei eingehenden Echtzeit-Updates anderer Nutzer geschützt
- Ein-Klick-Kopieren der Element-UUID

### Workspace-weites Rückgängig & Wiederherstellen (Undo / Redo)
- **Zugang überall im Workspace**: Undo/Redo-Schaltflächen in der globalen Leiste (sowie in der Canvas-Toolbar im Vollbildmodus), Tastenkürzel (`⌘Z` / `⌘⇧Z` auf macOS, `Strg+Z` / `Strg+Y` / `Strg+Umschalt+Z` unter Windows/Linux — aktive Texteingaben behalten ihr natives Browser-Undo), Command-Palette-Aktionen (`> Rückgängig` / `> Wiederherstellen`) sowie direkte „Rückgängig“-Schaltfläche in Speicher- und Layout-Meldungen
- **Layout, Geometrie & View-Komposition**: Rückgängig/Wiederherstellen für Auto-Layout (*Zeilen ausrichten* und *KI-Layout* inkl. Staged-Entwurf sowie vorheriger Kanten-Handles und Waypoints), Einzel- und Mehrfach-Verschieben, Grössenänderungen, Container-Zuordnung, manuelles Kanten-Routing sowie das Platzieren und Entfernen von Darstellungen/Beziehungen in einer View (inkl. exakter Wiederherstellung von IDs, Container-Verschachtelung und Kanten)
- **Feldgranulare Fach- & Portfolio-Änderungen**: Rückgängig/Wiederherstellen für Element-, Beziehungs-, View- und Package-Eigenschaften, Baum-Reihenfolge, Applikationsportfolio (Metadaten, Kriterienbewertung, manuelle Empfehlung, Zielbildstatus, Ausnahmen, Nachfolgen), Technologiedaten, Synchronisationspunkte & Abnahmekriterien sowie Qualitäts-Reviews und Owner-Zuweisungen — dabei werden nur tatsächlich geänderte Felder zurückgesetzt, damit parallele Änderungen anderer Personen nicht überschrieben werden
- **Mehrbenutzersichere Session-Historie**: Persönlicher in-memory Command-Stack (bis zu 50 Schritte pro Workspace-Session); alle Undo/Redo-Schritte laufen über die regulären API-Endpunkte und werden via SignalR an das Team synchronisiert. Bei Workspace-Wechsel, JSON-Import oder Zugriffsentzug wird der Stack automatisch geleert

---

## 4. Echtzeit-Kollaboration (SignalR)

- **Live-Synchronisation via WebSockets (ASP.NET Core SignalR)**: Alle Änderungen an Modellen, Packages, Elementen, Beziehungen, Views, Knotenpositionen, Kanten, JSON-Imports und Kommentaren werden sofort an alle verbundenen Clients im Workspace übertragen
- **Konfliktfreies paralleles Arbeiten**: Getrennte Patch-Endpunkte für Element-Semantik vs. Koordinaten/Geometrie der Darstellung ermöglichen gleichzeitiges Bearbeiten (z. B. Umbenennen + Verschieben) ohne gegenseitiges Überschreiben
- **Live-Präsenzanzeige**: Bis zu vier Initialen-Avatare in der globalen Leiste, weitere Personen als „+n“ mit Liste; Personen in derselben View sind hervorgehoben. Der Tooltip nennt Name und Ort („in dieser View“ / „im Workspace“), aber keine E-Mail-Adresse
- **Verbindungs-Resilienz**: Bei stabiler Verbindung zeigt nur ein kleiner grüner Punkt den Status. Störungen erscheinen erst nach 2 Sekunden („Wird verbunden …“ bzw. „Getrennt – Änderungen werden nicht synchronisiert“ mit Schaltfläche „Neu verbinden“, per `aria-live` vorgelesen). Dazu automatischer Reconnect und erneute Workspace-/View-Anmeldung
- **Sofortiger Zugriffsentzug**: Bei Entfernen aus einem Team wird ein aktives `AccessRevoked`-Event gesendet und der Client umgehend abgemeldet
- **Rollenwechsel ohne Neuladen**: Ändert ein Administrator die Teamrolle (oder eine Freigabe), erhalten alle offenen Tabs des Benutzers ein `ProjectAccessChanged`-Event und laden über `GET /api/projects/{projectId}/access` nur ihre effektiven Rechte nach. Der Benutzer bleibt angemeldet, die aktuelle Ansicht bleibt geöffnet. Bei `Editor` → `Commenter` werden Modellierungs- und Speicheraktionen sofort gesperrt, bei einer Herabstufung zu `Viewer` verschwinden Kommentare aus Ansicht und lokalem Store und die Verbindung verlässt serverseitig die SignalR-Kommentargruppe. Höherstufungen schalten neue Aktionen sofort frei. Nach einem Verbindungsabbruch liest der Client seine Rechte erneut ein und übernimmt auch zwischenzeitliche Änderungen. Entfällt der Zugriff ganz, greift der Ablauf mit `AccessRevoked`
- **Parallele Browser-Sessions**: Authentifizierungs-Tokens liegen bewusst in `sessionStorage`, sodass mehrere Benutzer gleichzeitig in verschiedenen Tabs desselben Browsers testen/arbeiten können

---

## 5. Kommentare, Erwähnungen & Benachrichtigungen

- **Kontextbezogene Kommentar-Threads**: Kommentare mit Antworten, Inline-Bearbeitung, Löschen sowie Auflösen/Wiederöffnen (`Resolved`) direkt an:
  - **Views**
  - **Elementen** (inkl. Badge mit offener Kommentaranzahl an der Darstellung)
  - **Beziehungen** (inkl. Badge an der Darstellung der Beziehung)
- **Markdown in Kommentaren**: Formatierte Darstellung von Kommentartexten
- **Bereich „Kommentare“ (`/projects/:projectId/comments`, ab `Commenter`)**:
  - Umschalten zwischen **Aktueller View** und **Gesamtem Workspace**
  - Filter nach Zieltyp (`View`, `Element`, `Beziehung`), Status (`Offen`, `Erledigt`, `Alle`) und Volltextsuche
  - Direkt-Sprung vom Kommentar zum betroffenen Ziel: wechselt in den Bereich **Modell** und öffnet dort den Thread. Filter und Suchtext bleiben beim Bereichswechsel erhalten
- **Autocomplete für Erwähnungen**: Interaktive Vorschlagsliste beim Tippen von `@` für berechtigte Workspace-Mitglieder (`Editor` und `Commenter`; `Viewer` sind strikt ausgeschlossen). Rollenänderungen anderer Mitglieder aktualisieren die Vorschläge live (`MentionableUsersChanged`), auch in einer bereits geöffneten Liste
- **E-Mail-Digest-Benachrichtigungen**:
  - Automatische Erkennung von Erwähnungen (auch bei nachträglichem Bearbeiten) und Antworten in bestehenden Threads
  - 5-Minuten-Verzögerung und Bündelung mehrerer Ereignisse pro Empfänger und Workspace zu einer übersichtlichen Digest-E-Mail (konfigurierbar)
  - Direkte Deep-Links aus der E-Mail öffnen den Workspace und fokussieren sofort den zugehörigen Kommentar-Thread

- **Workspace-Bereichsnavigation** (jede Studio-Seite, `WorkspaceAreaRail.vue`, ersetzt den Modus-Umschalter im Kopf):
  - Feste Icon-Leiste (52 px) am linken Rand mit den Bereichen **Modell** (`/projects/:projectId`, Alias `…/model`, `/v/:shortCode`), **Portfolio** (`…/portfolio`), **Transformation** (`…/transformation/:tab?` mit den Reitern *Roadmap*, *Zielbild*, *Ablösungen*, *Übergänge*, *Ausnahmen*), **Qualität** (`…/quality/:tab?` mit den Reitern *Verantwortung*, *Konsistenz-Check*, *Reviews*), **Kommentare** (`…/comments`) und abgesetzt **Einstellungen** (`…/settings/:tab?` mit *Allgemein*, *Zugriff & Abteilungen*, *Portfolio & Zielbild*, *Daten*).
  - Jeder Eintrag ist ein Link (Mittelklick / neuer Tab möglich), trägt `aria-label` und `aria-current="page"` und zeigt nach 300 ms bei Hover und Tastaturfokus „Bereich · ⌥n“. Pfeiltasten wechseln den Eintrag (Roving Tabindex). **Keine Zähler** an der Leiste; Persönliches meldet der Eingang
  - **Tastenkürzel** `⌥1` … `⌥6` (`Alt+1` … unter Windows/Linux, ausgewertet über `KeyboardEvent.code`), nicht in Eingabefeldern, Textareas und `contenteditable`; nicht sichtbare Bereiche ignorieren ihr Kürzel. Nach dem Wechsel liegt der Fokus auf der (visuell verborgenen) Bereichsüberschrift
  - **Rechte**: *Kommentare* ab `Commenter`, *Einstellungen* nur mit `canManageProject`. Ein direkter Aufruf ohne Recht – oder der Verlust des Rechts per `ProjectAccessChanged` im laufenden Betrieb – führt ins Modell zurück („Für diesen Bereich fehlen dir die Rechte.“); die Leiste aktualisiert sich ohne Neuladen. Die API-Regeln (`404` / `403`) bleiben unverändert. Die frühere Route `…/governance` entfällt ersatzlos
  - **Zustand pro Bereich** (Store, wird beim Workspace-Wechsel verworfen, Query-Parameter haben Vorrang): Portfolio-Unterseite, Filter und Scrollposition, Qualität-Reiter und -Filter, Kommentar-Filter und -Suche. Rückkehr ins Modell (Leiste, `⌥1`) öffnet die zuletzt aktive View
  - **Modell-Explorer nur im Modell**; in den anderen Bereichen wählt die Schnellsuche (`⌘K`) ein Element im Kontextpanel, ohne den Bereich zu wechseln. View- und Package-Treffer wechseln ins Modell. Im Modell lassen sich Element-Treffer direkt über «Platzieren» (oder `⇧↵`) in der aktuellen View platzieren, sofern sie bearbeitbar ist. Einstellungen haben kein Kontextpanel. Bereiche werden per `defineAsyncComponent` erst beim ersten Öffnen geladen
  - **Schnellsuche als Befehlszentrale** (`⌘K`, `QuickSearchModal.vue`): Ein Präfix am Anfang der Eingabe schränkt die Suche ein und wird zum Chip links im Feld; Platzhalter, Fusszeile und Typ-Badges der Treffer zeigen den Modus. Wer die Kürzel nicht kennt, sucht wie bisher, denn sie sind ein Beschleuniger und keine Pflicht. Die Kürzel stehen in `utils/quickSearchPrefixes.ts`
    - **Typ-Filter**: ein Kleinbuchstabe plus Leerzeichen, z. B. `a crm`. 17 Kürzel nach dem englischen ArchiMate-Namen (`a` Applikation, `c` Capability, `v` Value Stream, `p` Prozess, `f` Funktion, `s` Service, `i` Schnittstelle, `d` Daten, `r` Rolle und Akteur, `t` Technologie, `e` Event, `g` Goal, `q` Requirement, `w` Work Package, `l` Lane, `k` Klasse, `u` Use Case; `z` ist Alias für `g`). Ein Kürzel deckt passende Typen aller Notationen ab (`p` findet den ArchiMate-Geschäftsprozess, den BPMN-Task und die UML-Aktivität); `a` findet nur Application Components. Gateways, Annotationen, Groupings und Pseudostates haben bewusst kein Kürzel
    - **Modi**: `#` nur Views, `/` nur Packages (auch im Pfad), `>` Aktionen, `?` Hilfe mit allen Kürzeln und der Anzahl Elemente je Kürzel (`↵` übernimmt das Kürzel). Nur ein Präfix zugleich, nur am Anfang der Eingabe und nur in Kleinbuchstaben (`A Team` und `A > B` bleiben Suchtext, unbekannte Buchstaben ebenso). Eingefügter Text wird wie getippter behandelt. `⌫` bei leerem Suchtext löst den Chip auf und lässt den Buchstaben als Text stehen, sodass auch «a team» wörtlich gesucht werden kann. Die Filter-Pills bleiben mit dem Präfix verbunden. Ohne Treffer bietet ein Link «In allen Elementen suchen» an, den Chip zu entfernen. Bei leerer Eingabe stehen die häufigsten Kürzel als klickbare Hinweiszeile unter dem Feld (auch für Touch-Geräte)
    - **Aktionen** (`>`): die Liste stammt aus einem Register (`composables/useCommandRegistry.ts`), in dem jede Komponente ihre Aktionen anmeldet und beim Entfernen wieder abmeldet (Canvas: Ansicht einpassen, PNG-/PDF-Export, Kurzlink kopieren, Layout ausrichten, KI-Layout, View sperren; Workspace-Ansicht: Vollbild, Vorhandenes Element platzieren, Neues Element / View / Package / Modell, Auswirkung analysieren, Auswahl in View platzieren, JSON-Export und -Import, KI-Chat, Katalog, «Gehe zu» je Bereich mit `⌥n`). Die Liste filtert über Titel, Stichwörter und Gruppe (`> pdf`, `> export` und `> drucken` finden «Als PDF exportieren»). Nicht verfügbare Aktionen werden ausgeblendet; es gelten dieselben Regeln wie bei den Buttons (Rolle, Sperre, aktive View, Entwurf der KI). Zerstörende Aktionen gibt es bewusst nicht. Aktionen mit «…» öffnen einen Dialog, alle anderen laufen sofort; danach schliesst sich die Suche und ein Hinweis bestätigt das Ergebnis. Die fünf zuletzt ausgeführten Aktionen stehen bei `>` ohne Text oben (pro Browser in `localStorage`). Im Vollbild ist die Suche das einzige Menü: `⌘K` → `>` erreicht Export und Layout, ohne das Vollbild zu verlassen
  - Der Konsistenz-Check (ehemals Reiter im Analyse-Tab, der Tab „Auswirkung“ enthält ihn nicht mehr) und die Liste der **Reviews** (ehemals Portfolio → Datenpflege) liegen als Reiter unter *Qualität*; Freigaben, Portfolio-Kriterien, JSON-Import/-Export und Workspace-Löschen unter *Einstellungen*. Die Menüeinträge der Workspace-Karte führen in den passenden Reiter
- **Globale Leiste & Eingang** (alle angemeldeten Seiten, `GlobalBar.vue`):
  - Einheitliche Kopfleiste mit Logo, Pfad **Mandant ▾ › Workspace ▾ [Rollen-Badge] › Bereich › View** (der Bereichsname entspricht dem aktiven Eintrag der Bereichsleiste), Suche, Präsenz, Eingang und Benutzermenü. Elemente ohne Sinn auf der jeweiligen Seite entfallen, die übrigen behalten ihren Platz. Unter 800 px schrumpft die Suche auf ein Symbol und der Pfad zeigt nur das letzte Segment (Rest im Menü)
  - **Mandanten-Menü** mit Wechsel (Rückfrage bei ungespeicherten Inspector-Eingaben) und Punkt/Zähler für ungelesene Mitteilungen anderer Mandanten. **Workspace-Menü** mit „Zuletzt geöffnet“ (bis zu 8, pro Person und Mandant in `localStorage`, nicht mehr erreichbare Workspaces werden still entfernt), „Alle Workspaces“, Workspace-Einstellungen, Freigaben und JSON-Import (leerer Workspace) – je nach Rolle; Freigaben, Import und Umbenennen führen in die Einstellungen des Workspace. **Rollen-Badge** („Kommentieren“ / „Nur lesen“) aktualisiert sich bei Rollenwechsel ohne Neuladen
  - **Suche**: im Studio öffnet sie die Modellsuche (`⌘K` / `Strg+K`), auf der Workspace-Übersicht filtert sie Workspaces nach Name und Beschreibung
  - **Eingang** (Glocke, Zähler bis „99+“): Reiter **Mitteilungen** (Erwähnungen, auch nachträglich beim Bearbeiten, und Antworten in Threads mit eigener Beteiligung – sofort, unabhängig vom E-Mail-Digest; eigene Kommentare erzeugen nichts) und **Aufgaben** (offene Abnahmekriterien mit persönlicher Abnahmeverantwortung nach Solltermin, überfällige zuerst; je Workspace ein Eintrag „n Reviews überfällig“ für eigene Entitäten, `REVIEW_MISSING` zählt nicht). Auszüge sind reiner Text (Markdown entfernt). Klick öffnet das Ziel per Deep-Link (Kommentar-Thread, Element mit Synchronisationspunkt, gefilterte Liste unter *Qualität → Verantwortung* `?filter=overdue-reviews`) und markiert Mitteilungen als gelesen; „Alle als gelesen markieren“ gilt je Mandant. Der Lesestatus gilt pro Person über alle Tabs und Geräte (`InboxItemsRead`)
  - **Rechte**: `Viewer` erhalten keine Mitteilungen (Herabstufung blendet vorhandene aus, Hochstufung zeigt sie wieder); Aufgaben erhalten alle Rollen. Abnahmekriterien mit Team-Abnahmeverantwortung erzeugen keine persönliche Aufgabe. Fremde oder nicht mehr zugängliche Einträge antworten mit `404`
  - **API & Echtzeit**: `GET /api/me/inbox/summary` (Zähler je Mandant), `GET /api/me/inbox?tenantId=&kind=notifications|tasks&cursor=` (Seiten zu 30), `GET /api/me/inbox/{id}`, `POST /api/me/inbox/{id}/read`, `POST /api/me/inbox/read-all?tenantId=`. Persönliche SignalR-Gruppe `user:{userId}` mit `InboxItemCreated`, `InboxItemsRead` und `InboxInvalidated` – auf jeder Seite, auch ohne geöffneten Workspace. Gelesene Mitteilungen bleiben 90 Tage sichtbar (stündlicher Aufräumjob), ungelesene unbegrenzt; gelöschte Kommentare entfernen ihre Mitteilungen

---

## 6. KI-Assistenz (Integrierter KI-Chat, View-Generierung & Multi-Provider-Admin)

### Multi-Provider-Verwaltung im Admin-Interface (`/admin`)
- Parallele Konfiguration von **OpenAI**, **Anthropic (Claude)** und **Google (Gemini)** gleichzeitig direkt in der Web-Administration (keine `AI_*`-Keys mehr in `.env`)
- Verschlüsselte Speicherung der API-Keys in PostgreSQL (AES-256-GCM) mit maskierter Anzeige
- Automatischer Live-Abruf verfügbarer Modelle nach Eingabe des API-Keys, individuelle Freischaltung gewünschter Modelle per Checkbox sowie Festlegung eines systemweiten Standardmodells
- **Parallele KI-Aufträge gedeckelt**: Konfigurierbare Höchstgrenzen je Person und je Mandant (`Ai:MaxConcurrentJobsPerUser`, `Ai:MaxConcurrentJobsPerTenant`, Standard `2` / `6`) verhindern parallele Kosten- und Lastspitzen über KI-Chat, View-Generierung, KI-Layout und Lagebericht hinweg (`429 Too Many Requests`)

### Vereinheitlichter KI-Chat im rechten Inspector-Tab
- **Nahtlose 3-Spalten-Integration (`Eigenschaften` | `Kommentare` | `KI-Chat`)**: Kein zusätzlicher 4. Sidebar mehr; schneller Wechsel zwischen Eigenschaften, Kommentaren und KI-Chat
- **Modell- & Thinking-Auswahl pro Chat**: Auswahl aus allen vom Admin freigeschalteten Modellen (gruppiert nach OpenAI, Anthropic, Google) sowie konfigurierbarem Thinking-Level (`Standard`, `Aus`, `Niedrig`, `Mittel`, `Hoch`, `Maximal`)
- **Visualisierung des Gedankengangs**: Live-Thinking-Box mit Timer während der Antwortgenerierung (inkl. nativem Anthropic-SSE-Streaming & Extended Thinking mit Tools) sowie einklappbarer Gedankengang an gespeicherten Nachrichten
- **Views erstellen & erweitern direkt im Chat**: Über die integrierten Tools `propose_new_diagram_view` und `propose_extend_diagram_view` erzeugt die KI ArchiMate-, UML- oder BPMN-Views inkl. Bestandsmodell-Wiederverwendung, Metamodell-Self-Repair und interaktiver **Canvas-Vorschau (`AiDraftBanner`: Übernehmen & Speichern / KI-Layout / Anpassen / Verwerfen)**
- **Persistente Konversationen & RBAC**: Private Chat-Threads pro Benutzer & Workspace, strikte Rollenabstufung (`Viewer`, `Commenter`, `Editor`), Umschalter „Nur Lesen“ ↔ „Bearbeiten & Views“ sowie anklickbare Tool-Call-Chips mit Direkt-Sprung ins Modell

### KI-Zielgruppe (Standard in den Einstellungen, pro Gespräch überschreibbar)
- **Standard pro Person**: Im Benutzermenü unter **„KI-Zielgruppe“** legst du fest, für wen die KI standardmässig schreibt (`PUT /api/auth/preferences`).
- **Fünf feste Zielgruppen**: Geschäftsleitung (kurz, Nutzen, Risiken, Entscheidungen), Fachbereich (Abläufe, wenig Fachjargon), Enterprise-Architektur (Standard, volle Fachsprache), Lösungsarchitektur und Technik (Schnittstellen, Technologie, Abhängigkeiten) sowie Projektleitung (nächste Schritte, offene Punkte).
- **Kompaktes Menü mit Präsentations-Icon** im Eingabebereich beider KI-Chats und im KI-Lagebericht: Die Auswahl gilt nur für das aktuelle Gespräch (am Chat-Thread gespeichert) bzw. für den nächsten Lagebericht. Mit **„Standard“** kehrst du zu deiner Einstellung zurück. Ein Punkt am Icon zeigt, dass hier von deinem Standard abgewichen wird.
- Es ändern sich nur Ton, Detailtiefe und Schwerpunkt, nicht die Fakten, Tools oder Berechtigungen.

### KI-Chat auf der Startseite (Mandanten-Ebene)
- **Vierter Reiter „KI-Chat“** (`/projects?tab=chat`) neben *Übersicht*, *Workspaces* und *Meine Entitäten*: Ein Chat über **alle lesbaren Workspaces** des aktiven Mandanten. Die KI wählt die passenden Tools selbst – zuerst die aggregierten (`get_tenant_dashboard`, `get_my_owned_entities`, `list_workspaces`, `get_metamodel_reference`), danach gezielt pro Workspace
- **Workspace-Tools mit `projectId`**: Jedes Tool des Studio-Chats (Suche, Details, Auswirkung, Konsistenz-Check, Portfolio, Kommentare, Feldpflege …) steht auch hier zur Verfügung, ergänzt um den Pflichtparameter `projectId`. Die Ausführung läuft über denselben gemeinsamen Dispatcher wie der MCP-Endpunkt (`ProjectToolDispatcher`): **Live-Rollenprüfung pro Aufruf**, ein fremder Workspace antwortet neutral mit «Workspace nicht gefunden.»
- **Schreiben nur mit Schalter und Rolle**: Der Schalter **„Änderungen erlauben“** schaltet die schreibenden Tools frei; pro Workspace gilt trotzdem die eigene Rolle (*Lesen*: nichts, *Kommentieren*: nur Kommentare, *Bearbeiten*: Felder, Kommentare, Review, Portfolio). Änderungen werden wie im Studio per SignalR an geöffnete Clients gesendet. View-Entwürfe (`propose_*`) gibt es hier nicht, da kein Canvas vorhanden ist
- **KI-Icon auf Karten und Zeilen**: Ein kleines **✦** auf den Übersichtskarten (Portfolio, Transformation, Risiken, Qualität), den Befunden, den Zeilen der Workspace-Tabelle, den Workspace-Kacheln und den Karten in *Meine Entitäten* wechselt in den Reiter, legt einen **neuen Chat mit Bezugs-Chip** an und füllt eine Frage vor. Gesendet wird erst mit **Enter**
- **Private Threads pro Person und Mandant** (`/api/me/ai/chat/threads`, Jobs unter `/api/me/ai/chat/jobs`); fremde Threads liefern `404`

### Entitäts-Karten im KI-Chat (Studio und Startseite)
- **Tool `show_entity_cards`**: Die KI zeigt konkrete Elemente oder Views (höchstens 12 pro Antwort, mit Begründung) als Karten unter der Antwort an – im Studio-Chat und im Chat der Startseite (dort mit `projectId` je Eintrag). Das Tool ist nur für die Oberfläche gedacht und wird **nicht** über MCP angeboten
- **Live-Daten statt Zahlen im Text**: Gespeichert werden nur Referenzen (`workspace`, `Element|View`, `id`, Begründung). Beim Laden werden Qualitätsscore, Ampel, Mängel, Review und Rechte frisch aufgelöst (`AiChatCardResolver`, gleiche Logik wie *Meine Entitäten*). Nach einem Rollen- oder Zugriffsentzug zeigt die Karte „nicht mehr verfügbar“ ohne Daten; Elemente ohne Owner-Relevanz erscheinen als Minimalkarte (Titel, Typ, Package-Pfad)
- **Aktionen auf der Karte** (abhängig von deinen Rechten im jeweiligen Workspace): *Review bestätigen*, *Owner zuweisen*, *Beschreibung ergänzen* bzw. *Schnellpflege* und *Öffnen* (Startseite: Bereich *Qualität* des Workspaces, Studio: Element bzw. View auf dem Canvas). Danach aktualisiert sich die Karte sofort
- Die Karte ist dieselbe Komponente (`EntityQualityCard`) wie in **Meine Entitäten**

### Automatisches Layout & KI-Layout-Optimierung
- **Deterministische Layout-Engines**:
  - Schichtbasiertes Sugiyama-Layout via **ELK.js** (mit Layer-Partitionierung für ArchiMate und Richtungsoptimierung für UML)
  - Dediziertes horizontales Lifeline-Layout für UML-Sequenzdiagramme
  - Dediziertes Links-nach-Rechts-Swimlane-Layout für BPMN-Pools, -Lanes und -Boundary-Events
  - **Zeilen ausrichten** im Menü **Anordnen ▾** der Canvas-Toolbar (und im `AiDraftBanner`): Behält die bestehende Zeilenstruktur nach Y-Nähe bei, richtet Abstände und Zentrierung jeder Zeile anhand der aktuellen Darstellungsgrössen sauber aus und setzt orthogonale Kanten-Anschlussseiten passend zur relativen Lage (persistiert atomar via `PUT /views/{viewId}/layout`). Alle Darstellungen einer Zeile teilen eine Mittellinie, und jeder Mittelpunkt liegt auf dem `10px`-Raster, damit Verbindungen gerade verlaufen. Dieselbe Funktion steht dem KI-Chat im Studio und MCP-Clients als `align_view_rows` zur Verfügung (im Studio-Chat ohne Angabe für die geöffnete View)
- **KI-Layout-Optimierer (`KI-Layout`)**:
  - Verfügbar sowohl für KI-Entwürfe (`AiDraftBanner`) als auch jederzeit für bestehende Views über **Anordnen ▾ → KI-Layout** in der Canvas-Toolbar (verwendet das aktuell gewählte Modell)
  - Zweistufiger Ansatz: LLM plant ein semantisches Zeilen-/Spalten-Raster (`row`, `col`, `colSpan`) sowie optimale Kanten-Anschlussseiten; ein deterministischer Geometrie-Solver im Frontend berechnet kollisionsfreie Pixel-Koordinaten auf Basis realer Kartengrössen und zentriert jede Darstellung mit ihrer echten Grösse in ihrer Zelle, sodass unterschiedlich grosse Darstellungen einer Spalte auf derselben Mittellinie liegen
  - KI-Entwürfe schätzen die Grösse frei skalierbarer Blockformen in `20px`-Schritten (aufgerundet), passend zum Resize-Raster
  - Atomares Speichern des optimierten Layouts via Batch-Update (`PUT /views/{viewId}/layout`)

### Integrierter MCP-Server (Streamable HTTP)
- **Standardkonformer Streamable-HTTP-Endpunkt** (`MCP 2025-06-18` / `2025-03-26` / `2024-11-05`) unter `/api/mcp` (alle für dich zugänglichen Workspaces im Mandanten des Tokens) sowie workspacegebunden unter `/api/projects/{projectId}/mcp` (inkl. `Mcp-Session-Id`, `POST` JSON-RPC 2.0, `GET` SSE-Stream & `DELETE` Session-Beendigung)
- **Individuelle Personal Access Tokens (PAT)**: Self-Service-Dialog **„MCP“** in der Workspace-Übersicht und im Studio zum Erstellen (SHA-256-Hash-Speicherung, optionale Workspace-Bindung, konfigurierbare Gültigkeit, einmalige Klartext-Anzeige & fertige Client-Snippets für Claude Desktop / Cursor, Claude Code CLI und VS Code) sowie systemweite Übersicht und Widerrufsmöglichkeit für Super-Admins im `/admin`-Reiter **„MCP-Tokens“**
- **Aktivierbare Scopes & zweistufige RBAC-Deckelung**: Feingranulare Token-Scopes (`read`, `comment`, `write`), die sowohl beim Anlegen als auch live bei jedem `tools/list`- und `tools/call`-Aufruf mit der aktuellen Team-/Workspace-Rolle des Benutzers geschnitten werden (`PAT-Scopes ∩ Live-RBAC`, inkl. strikter `Viewer`-Kommentarsperre und `404`-Anti-Probing)
- Mit `invite_team_member` laden Mandanten- und Plattformadministratoren über `/api/mcp` Personen per E-Mail in ein Team des Token-Mandanten ein. Erforderlich sind ein Token ohne Workspace-Bindung mit Scope `write`, die `teamId`, die E-Mail-Adresse (`email`) und die Teamrolle (`Viewer`, `Commenter` oder `Editor`). Die Einladung gilt standardmässig sieben Tage (`expiresInDays`: 1–30). Erneutes Einladen ersetzt die offene Einladung für dieselbe Adresse im Team.
- Mit `create_project` legen Mitglieder mit der Rolle Bearbeiten über `/api/mcp` mit einem workspaceübergreifenden PAT und Scope `write` einen leeren Workspace an. Erforderlich ist `name`, optional ist `description`. Bei mehreren Editor-Teams wählt `teamId` das Zielteam. Die Antwort enthält die neue Workspace-ID in `id`.
- **Wiederverwendung von `AiModelChatTools` & direkte Modell-Tools**: Stellt sämtliche Lese-, Kommentar-, Update- und direkte Erstell-Tools (`create_model_root`, `create_package`, `create_element`, `create_relationship`, `create_or_extend_diagram_view` inkl. deterministischem Auto-Layout (echte Verschachtelung via `parentRefId` für BPMN und UML-Lifelines, visuelle Einbettung in ArchiMate-Grouping/Location/Node/Plateau und UML-Packages/-Frames, Warnungen bei ungültiger Verschachtelung) sowie `get_metamodel_reference`). Das Auto-Layout setzt Positionen ins `10px`-Raster und Grössen frei skalierbarer Blockformen in `20px`-Schritten; mit `alignRows: true` richtet `create_or_extend_diagram_view` die View danach wie **Zeilen ausrichten** aus mit normativer Metamodell-Validierung, Echtzeit-**SignalR-Live-Sync** und standardisierten **MCP-Tool-Annotations (`readOnlyHint`, `destructiveHint`, `idempotentHint`, `openWorldHint`)** bereit
- **Zeilen ausrichten per MCP (`align_view_rows`)**: Richtet eine bestehende View serverseitig mit demselben Algorithmus wie der Studio-Button **Anordnen ▾ → Zeilen ausrichten** aus (Zeilen nach Y-Nähe, einheitliche Abstände, zentrierte Zeilen, Mittelpunkte im `10px`-Raster, gerade Anschlüsse, Knickpunkte entfernt). Beachtet Schreibschutz und Abteilungsrechte der View und synchronisiert live via SignalR
- **Browser-Agent-Export-Brücke (`get_view_export_link`)**: Erzeugt kurzlebige (1–10 Min.), passwortlose und strikt schreibgeschützte Export-Links (`/export/view#token=…`, optional mit `?autoExport=png` oder `?autoExport=pdf`, ohne Kommentare und mit Live-Prüfung auf PAT/Benutzer/RBAC) sowie direkte Studio-`viewUrl`-Links, damit KI-Agenten mit Browser pixelgenaue 1:1-PNG- und PDF-Exporte abrufen können

---

## 7. Applikationsportfolio-Bewertung & Pflege

- **Nahtlose Studio-Integration (`/projects/:projectId/portfolio`)**: Eigener Bereich in der Bereichsleiste (siehe *Workspace-Bereichsnavigation*) unter Beibehaltung von Inspector, Kommentaren, KI-Chat und SignalR-Live-Sync; der Modell-Explorer gehört nur zum Bereich Modell. Rückkehr zum Modell stellt die zuvor geöffnete View wieder her; im `ElementInspector` genügt für Applikationen und relevante Technologien eine kompakte Zeile **«Im Portfolio öffnen»** (bei Applikationen inkl. aktueller TIME-Empfehlung)
- **Unterseiten «Übersicht», «Applikationen» & «Technologien»** (`…/portfolio/overview`, `…/applications`, `…/technologies`; alte Links mit `?section=…` werden einmalig umgeschrieben): Die **Übersicht** zeigt KPI-Kacheln (zugleich Legende und Filter), eine zweite Kachelreihe für Technologien, die quadratische TIME-Matrix und daneben eine nach Handlungsempfehlung gruppierte **Kurzliste** (Hover verbindet Liste und Matrixpunkt). **Applikationen** ist eine Liste mit den Spaltenansichten *Bewertung*, *Lebenszyklus*, *Verknüpfungen* und *Pflegebedarf* sowie «Spalten anpassen …»; **Technologien** folgt demselben Muster. Tabellen fixieren die erste und letzte Spalte, blenden bei wenig Platz Spalten nach Priorität mit Hinweis aus («+n Spalten ausgeblendet») und klappen Spalten ohne Angaben auf ein Icon ein
- **Gemeinsame Filterleiste**: Suche, «Filter ▾» (Handlungsempfehlung, Kritikalität, Lebenszyklus, Zielbild, Besonderheiten), Chips, Schalter **«Pflegebedarf (n)»** (ein Zähler je Liste) und der Chip für redundante Capabilities. Der Filterzustand steht in der URL; der **Zielbild-Filter** (Plateau + Status) ist eine persönliche Sicht und ändert das aktive Zielbild des Workspaces nicht
- **Detailseiten** (`…/applications/:elementId/:tab?` mit *Bewertung*, *Daten & Lebenszyklus*, *Zielbild & Ausnahmen*, *Historie*; `…/technologies/:elementId`): nutzen die ganze Arbeitsfläche, mit Kurzliste links, ‹ › (`Alt` + `←` / `→`), Kennzahlenzeile und **einem** «Speichern» pro Reiter; bei ungespeicherten Änderungen fragt ein Dialog. Das Kontextpanel ist dort auf eine Icon-Leiste eingeklappt (Überlagerung, anheftbar); der Owner wird nur im Kontextpanel gepflegt. Ohne Auswahl zeigt das Kontextpanel im Portfolio nie eine View des Modells
- **Bewertungsdimensionen, Zusatzfelder & Lebenszyklusdaten**: Konfigurierbare Kriterien für *Fachliche Eignung* und *Technische Eignung* (5er-Skala, Gewichtungen, unabhängige Schwellenwerte), automatische & manuelle Handlungsempfehlungen mit Pflichtbegründung, Betriebskosten in Workspace-Währung, Geschäftskritikalität, Lebenszyklus, Verantwortung sowie EoL-, tatsächliches Einführungs- und Stilllegungsdatum (`YYYY-MM-DD`)
- **Lebenszyklus und Nachfolge**: Eigener Abschnitt im Reiter «Eigenschaften & Zielbild» mit aktueller Phase (Geplant, In Einführung, Aktiv (Produktion), Auslaufend, Abgelöst), vier chronologisch validierten Planterminen (Beginn der Einführung, Produktivstart, Beginn des Phase-outs, Stilllegung; gleicher Tag erlaubt) getrennt von Ist- und EoL-Terminen – das tatsächliche Stilllegungsdatum lässt den Plantermin für den Soll-Ist-Vergleich bestehen. Nachfolge wird am Vorgänger gepflegt: «Nachfolge offen», «Ersatzlose Stilllegung» oder «Wird abgelöst durch» (1..n Applikationen mit optionalem «Übernommenem Aufgabenbereich»); beim Nachfolger erscheint automatisch «Löst ab» mit Direktwechsel. Selbstverweise, Duplikate, Zyklen und Widersprüche zur ersatzlosen Stilllegung werden abgelehnt; Historie, SignalR-Live-Sync für beide Seiten, CSV-Export, Volltextsuche und JSON-Round-Trip inklusive
- **Technologiedaten (gemeinsam genutzt)**: Pflege von Hersteller-Supportende (`YYYY-MM-DD`) und Standardstatus (*Freigegeben*, *Erprobung*, *Eingeschränkt*, *Ausgemustert*) direkt am semantischen Element für `System Software`, `Node` und `Technology Service` inkl. automatischer Ableitung verknüpfter Applikationen über direkte `Serving`-Beziehungen, `Technology Service`-Realisierungen sowie strukturell übergeordnete Hosting-Knoten (`Node` → `System Software` → `Technology Service` → `Application`). Gemeinsam genutzte Technologien mit mehreren strukturellen Eltern (z. B. ein «Ubuntu 20.04», das von mehreren `Node`s aggregiert wird) verteilen sich nicht auf alle Hosts: Abgeleitet werden nur Hosts, die die Applikation auch über eine andere Technologie erreicht, sowie Vorfahren, die alle Eltern gemeinsam haben (z. B. der gemeinsame Hoster). Technologien, die ein erreichtes `Node`- oder `System Software`-Element per `Serving` bedienen (z. B. «Debian 12» → `Node` «docker-1»), werden ebenfalls abgeleitet. So erscheint das Betriebssystem bei allen Applikationen des Hosts, ohne direkte Kante zur Applikation. Ketten zwischen `Technology Service`s (z. B. Domain-Registrierung → DNS) werden nicht verfolgt
- **Technologiekosten & Umlage**: Jährliche Kosten (`technologyAnnualCost`, ≥ 0, in der Workspace-Währung der Portfolio-Konfiguration, Standard CHF) lassen sich direkt an `Node`, `System Software` und `Technology Service` erfassen (z. B. Cloud-Server, Webhosting-Angebote). Die Kosten werden **gleichmässig auf die Applikationen verteilt, die das Element nutzen**; Grundlage ist dieselbe Ableitung wie bei den Technologiedaten (direktes `Serving`, über `Technology Service`, abgeleitet). Jede Kostenquelle zählt pro Applikation nur einmal, auch wenn mehrere Wege zu ihr führen; Applikationen im Lebenszyklus *Abgelöst* erhalten keinen Anteil (ihr Anteil geht an die übrigen), und ohne nutzende Applikation wird nichts umgelegt. Im Applikationsportfolio zeigt der Reiter «Daten & Lebenszyklus» «Eigene Kosten», «Anteilige Technologiekosten» und «Total» mit Aufschlüsselung je Technologieelement (Jahreskosten, geteilt durch n, Anteil); die Liste hat die Spalten «Anteilige Technologiekosten / J» und «Total Kosten / J», die Technologieliste «Jährliche Kosten». Das Dashboard summiert das Total (inkl. «Im Risiko»). Die Umlage wird live neu berechnet, wenn sich Kosten, Beziehungen oder der Lebenszyklus ändern. Pflege über die Technologie-Detailseite, JSON-Import/-Export und das KI-/MCP-Tool `update_technology_governance` (`technologyAnnualCost`, `CLEAR` zum Leeren)
- **Zielbild (Plateaus) & Architektur-Ausnahmen**: Workspaceweite Auswahl eines aktiven `Plateau` (durch Editorinnen/Editoren des Workspace-Owner-Teams), Status pro Applikation und Plateau (*Im Zielbild*, *Übergang*, *Ausserhalb*) sowie mehrere Ausnahmen pro Applikation mit Titel, Begründung, Ablaufdatum, optional verknüpftem `Constraint` oder `Assessment` und Abschlussdatum
- **Reviews & Beziehungskontext**: Getrennt geführtes Prüfdatum (`lastReviewedAt`) je Modellelement per **«Als geprüft markieren»** (unabhängig von normalen Bearbeitungen und TIME-Bewertungen); Ausweis von Capability-Abdeckung & Redundanz (direkte `Realization` sowie mehrstufige Ableitung über `Application Service` und `Business Process`), `Flow`-Beziehungen und `Application Interfaces` getrennt auswertbar
- **Nachvollziehbarkeit, Exporte & KI/MCP**: Revisionssichere Historie, SignalR-Live-Sync unter Erhalt lokaler Entwürfe, PNG-/PDF-/CSV-Export, verlustfreier JSON-Round-Trip in `ea-model-v1` sowie KI-Chat- & MCP-Tools (`get_application_portfolio`, `get_technology_portfolio`, `get_model_review_status`, `get_application_portfolio_history`, `assess_application_portfolio`, `update_application_portfolio_config`, `set_application_target_status`, `manage_application_exception`, `manage_application_succession`, `update_technology_governance`, `mark_element_reviewed`)

### Verantwortung (Owner) & Entitäts-Qualität
- **Persönliche Owner als Single Source of Truth**: Kernelemente (Applikationen & Services, Technologien & Infrastruktur, Capabilities & Strategie, Prozesse & Fachservices, Daten- & Fachobjekte, Zielbild & Transformation) sowie alle Views führen eine echte Benutzer-Referenz (`OwnerUserId`). Feingranulare Hilfsknoten (Gateways, Events, Lifelines …) bleiben bewusst ohne Owner; beim Typwechsel auf einen nicht Owner-fähigen Typ wird der Owner automatisch entfernt
- **Applikationsportfolio konsolidiert**: Das bisherige Freitextfeld *„Owner“* ist durch die Workspacebenutzer-Auswahl *„Verantwortliche Person (Owner)“* ersetzt (auch im Technologie-Dialog). Bestehende Freitexte werden bei der Migration automatisch einem eindeutig passenden Workspace-Mitglied (E-Mail oder Anzeigename) zugeordnet; nicht zuordenbare Einträge bleiben als Hinweis sichtbar
- **Validierung & Datensparsamkeit**: Als Owner sind nur aktive Benutzer mit Workspace-Zugriff wählbar (`400` sonst). Die Auswahlliste der Workspace-Mitglieder (`assignableOwners`) erhalten ausschliesslich `Editor`-Benutzer; DTOs enthalten nur `ownerUserId` und `ownerDisplayName` (keine E-Mail-Adressen)
- **Owner-Schreibprivileg**: Wer als Owner eingetragen ist und im Workspace die Rolle `Editor` hat, darf seine Elemente und Views auch in Packages anderer Abteilungen inhaltlich pflegen (Titel, Beschreibung, Notizen, Tags, Attribute, Review, Technologie- und Portfoliodaten bzw. View-Name, -Status, Schreibschutz, Knoten & Kanten). Verschieben, Löschen und das Übertragen der Owner-Rolle bleiben der zuständigen Abteilung vorbehalten (`403`)
- **Einheitlicher Qualitätsscore**: Jede Owner-relevante Entität erhält einen transparenten Score (`0–100 %`) mit Ampel (*Gut* ≥ 85, *Handlungsbedarf* 50–84, *Kritisch* < 50 oder bei schwerem Mangel) und konkreten Mängel-Chips – u. a. fehlender/inaktiver Owner, fehlende Beschreibung, nie geprüft bzw. überfälliges Review, semantische/visuelle Waise, fehlende Portfolio-Angaben, abgelaufenes EoL/Supportende/Ausnahme, Zielbild-Konflikte sowie leere oder nicht freigegebene Views
- **Reiter „Verantwortung“ im Bereich Qualität (`/projects/:projectId/quality/ownership`)**: KPI-Kacheln (*Meine Entitäten*, *Ø Qualität*, *Überfällige Reviews*, *Ohne Owner*), Schnell-Tabs, Filtern nach Person, Kategorie, Qualitätsampel, Abteilung und Volltext, direkter Owner-Zuweisung, klickbaren Mängel-Chips (öffnen die passende Detailseite im Portfolio oder die Schnellpflege), aufklappbarer Inline-Schnellpflege, *„Als geprüft markieren“* und *„Im Diagramm zeigen“*. Inspector, Kommentare und KI-Chat bleiben verfügbar
- **Startseite „Meine Entitäten“**: Workspaceübergreifende Liste aller eigenen Entitäten (unabhängig vom gewählten Team) mit Workspace-Badge, Qualitätsampel, Mängeln, Schnellpflege (Beschreibung, View-Status, Review) und Direktsprung *„Im Workspace öffnen“*
- **Inspector & Explorer**: Owner-Auswahl bzw. Owner-Badge samt kompakter Qualitätsanzeige und *„Als geprüft markieren“* im Element- und View-Inspector; Filter *„Nur meine Entitäten“* im Modell-Explorer
- **REST-API, KI-Chat & MCP**: `GET /api/projects/{projectId}/governance/ownership` (ab `Viewer`, `404`-Mandantenisolation) und `GET /api/me/owned-entities` sowie `GET /api/projects/{projectId}/governance/assignable-owners` (ab `Editor`, inkl. Mitgliedern mit der Rolle Lesen; speist „Owner zuweisen“ auf den Karten der Startseite); `search_elements`, `get_element_details`, `update_element_fields`, `get_view_details` und `update_view_fields` unterstützen Owner-Felder und -Filter, neues Lese-Tool `get_ownership_quality_overview` (Scope `read`, `readOnlyHint: true`)

### Mandanten-Übersicht (Startseite „Übersicht“)

- **Cockpit über alle lesbaren Workspaces des aktiven Mandanten** (Startseite `/projects`, Reiter **„Übersicht“**, vor „Workspaces“ und „Meine Entitäten“). Es erscheinen nur Workspaces, die du lesen darfst (eigene Teams und Freigaben); die Sichtbarkeit wird bei jeder Anfrage neu geprüft. Alle Rollen inklusive *Lesen* sehen die Übersicht, weil sie keine Kommentare enthält. Ein fremdes Team oder ein nicht lesbarer Workspace antwortet mit `404`
- **Umschalter Mandant / Abteilung / Meine Verantwortung**: *Abteilung* wertet die Workspaces des Teams vollständig aus und in fremden Workspaces alle Elemente in Packages unter der Pflegehoheit der Abteilung; *Meine Verantwortung* zählt nur Elemente und Views, für die du Owner bist. Zusätzlich ein Filter auf einen einzelnen Workspace und – bei genau einem Workspace – auf ein Zielbild (Plateau). Der Filter steht in der URL (`?scope=…&team=…&ws=…&plateau=…`)
- **Vier Kacheln und Aktionszentrum**:
  - *Portfolio*: klickbare TIME-Matrix (Klick filtert die Liste darunter auf das Quadrat), Betriebskosten **je Währung** (nie umgerechnet) mit „Im Risiko“ (Migrieren, ausser Betrieb nehmen oder Technologie ohne Herstellersupport), Capability-Lücken, Redundanzen, Pflegebedarf, Zielbild-Status
  - *Transformation*: Synchronisationspunkte mit Fortschritt der Abnahmekriterien und überfälligen Punkten, Ablösungen (wird abgelöst, Terminlücken, Nachfolge offen, ersatzlos), Ausnahmen (abgelaufen, in 90 Tagen ablaufend)
  - *Risiken*: Single Points of Failure mit jährlichem Ausfallbudget aus dem SLA-Tag, Support-Ende von Technologien, Fehler und Warnungen des Konsistenz-Checks sowie die häufigsten Befunde je Regel
  - *Qualität*: Ø Qualitätsscore mit Ampel (≥ 85 grün, 50–84 gelb, < 50 rot), Verteilung, Elemente ohne oder mit inaktivem Owner, überfällige Reviews, leere und nicht freigegebene Views
  - *Aktionszentrum*: deine offenen Abnahmekriterien und überfälligen Reviews, mit denselben Links wie im Eingang
- **Keine Sackgassen**: Jede Zahl führt in den passenden Bereich eines Workspaces über bestehende Parameter (`rec`, `flags`, `missing`, `support`, `show=overdue`, `syncPointId`, `filter=overdue-reviews`) sowie neu `quality/ownership?issue=<Mangel>`, `quality/consistency?rule=<Regel>` und `?elementId=…&open=impact`. Betrifft eine Zahl mehrere Workspaces, wählst du in einer kurzen Liste den Workspace; betrifft sie nur einen, springst du direkt hinein
- **Workspace-Tabelle** mit Ampel je Dimension (Portfolio, Transformation, Risiken, Qualität) und Hinweis „Basierend auf N Workspaces“; die Gesamtzahl des Mandanten wird nie genannt
- **KI-Lagebericht** (`POST /api/me/dashboard/briefing`): fasst den gewählten Bereich in drei Stichpunkten zusammen. Das Modell sieht nur die bereits berechneten, für dich sichtbaren Kennzahlen und Befunde; ohne konfigurierten Anbieter antwortet der Server mit `503` und einer verständlichen Meldung
- **Export**: **CSV** (Workspaces, Kosten je Währung, Handlungsempfehlungen, alle Befunde) und **„Als PDF speichern“** über die Druckansicht (A4 quer, ohne Bedienelemente, mit Stand und Bereich im Kopf)
- **API & MCP**: `GET /api/me/dashboard?scope=&teamId=&projectId=&plateauId=&refresh=1`; MCP-Tool `get_tenant_dashboard` (Scope `read`, bei einem auf einen Workspace beschränkten Token automatisch nur dieser Workspace). Die Rohdaten je Workspace werden bis zu zwei Minuten zwischengespeichert; *„Aktualisieren“* umgeht den Zwischenspeicher, und „Stand“ zeigt das Alter der ältesten verwendeten Daten

### Synchronisationspunkte & Abnahmekriterien (Implementation & Migration)
- **Kennzeichnung im Inspector**: Ein bestehendes ArchiMate-`Implementation Event` lässt sich im Tab *Eigenschaften* über **„Als Synchronisationspunkt kennzeichnen“** einem Plateauwechsel zuordnen: **Ausgangsplateau \***, **Zielplateau \*** (müssen unterschiedliche `Plateau`-Elemente des Workspaces sein), optionaler **Solltermin** und **abnahmeverantwortliche Person** (aktives Workspace-Mitglied oder Freitext). Speichern ist ohne Kriterien möglich; ein im Elementformular geänderter Event-Titel wird automatisch mitgespeichert
- **Übergangs-Banner**: Kompakte Anzeige `Ausgangsplateau → Zielplateau` mit Klick-Sprung zu den Plateaus, Solltermin, abnahmeverantwortliche Person und Fortschritt *„X / Y erfüllt“*. Die Angaben hängen am semantischen Element und erscheinen daher identisch in jeder View und bei Auswahl im Modell-Explorer
- **Abnahmekriterien**: Beliebig viele Kriterien mit **prüfbarer Bedingung \***, Abnahmeverantwortliche (beteiligtes Workspace-Team, Workspace-Mitglied oder Freitext), optionalem Verweis auf ein `Deliverable` (mit Klick-Sprung) und Abnahmenotiz; Inline-Bearbeiten und Entfernen. **„Als erfüllt markieren“** speichert bestätigende Person und Zeitpunkt automatisch (*„Erfüllt · Bestätigt von Alice am 29.11.2026, 14:15“*), **„Wieder öffnen“** setzt die Bestätigung zurück
- **Berechtigungen**: Stammdaten des Synchronisationspunkts (inkl. **„Kennzeichnung aufheben“**) folgen der Package-Pflegehoheit des Events; Abnahmekriterien dürfen **alle Workspace-Editoren** pflegen und bestätigen (teamübergreifende Cutover-Abnahme). `Commenter` und `Viewer` sehen alles schreibgeschützt; workspacefremde Benutzer erhalten `404`
- **Referenzschutz**: Als Ausgangs- oder Zielplateau verwendete Plateaus können weder gelöscht (`409`, auch beim Löschen des umgebenden Packages/Modells) noch in einen anderen Typ geändert werden (`400`); ebenso der Typ eines gekennzeichneten Events. Gelöschte oder umtypisierte Deliverables werden aus den Kriterien entfernt, gelöschte Events entfernen ihren Synchronisationspunkt
- **REST-API, Echtzeit & Austausch**: `GET /api/projects/{projectId}/synchronization-points`, `GET|PUT|DELETE …/elements/{elementId}/synchronization-point`, `POST|PATCH|DELETE …/criteria[/{criterionId}]` und `PUT …/criteria/{criterionId}/confirmation` mit SignalR-Events `SynchronizationPointUpdated` / `SynchronizationPointDeleted`; verlustfreier Round-Trip über den optionalen `synchronizationPoints`-Block in `ea-model-v1`
- **KI-Chat & MCP**: `get_synchronization_points` (ab `Viewer`, `readOnlyHint`), `upsert_synchronization_point`, `remove_synchronization_point` (`destructiveHint`) und `manage_synchronization_criterion` (`create`, `update`, `confirm`, `reopen`, `delete`); `get_element_details` liefert bei Implementation Events den Synchronisationspunkt mit

### Bereich Transformation (Roadmap, Zielbild, Ablösungen, Übergänge, Ausnahmen)
- **Gesamtsicht statt Pflege**: Der Bereich zeigt und verknüpft, was sich wann und in welcher Reihenfolge ändert. Er nutzt nur die bereits geladenen Portfolio- und Synchronisationspunkt-Daten (keine eigenen Endpunkte) und aktualisiert sich live über die bestehenden `Portfolio*`- und `SynchronizationPoint*`-Ereignisse. Gepflegt wird weiterhin an der bestehenden Stelle (Portfolio-Detailseite, Inspector); jede Zeile hat einen Link dorthin. Ein Klick auf eine Zeile wählt das Element im Kontextpanel aus. Alle Rollen sehen alle Reiter
- **Roadmap** (`…/transformation/roadmap`): SVG-Zeitleiste ohne Diagramm-Bibliothek, Horizont *12 Monate* (Monatsraster) oder *3 Jahre* (Quartalsraster, „Q1 2027“), Verschieben um einen halben Horizont, *Heute*-Linie. Jede Applikation hat einen Balken aus *Geplant* / *Einführung* / *Aktiv* / *Auslaufend* (Farbe **und** Muster); tatsächliche Termine gehen vor den geplanten (abweichender Plantermin als Strich, Tooltip nennt beide), fehlende Termine blenden den Balken aus. Marker für **EoL** (◆) und **Hersteller-Supportende** verknüpfter Technologien (◇, hervorgehoben vor dem geplanten Ende der Applikation), Zeile **Übergänge** mit den Synchronisationspunkten (erfüllt / offen / überfällig, Klick öffnet den Reiter *Übergänge*), Linien für **Ablösungen**. Bahnen nach *Abteilung* oder *Capability* (mehrfach zugeordnete Applikationen mit „auch in …“), Fokus *Alle* / *Ablösungen* / *Neueinführungen*, Suche nach Name und Alias; Applikationen ohne Termine stehen im eingeklappten Block *Ohne Termine*. Zeilen ausserhalb des sichtbaren Bereichs werden nicht gezeichnet; Balken tragen `aria-label`, zusätzlich gibt es die Daten als verborgene Tabelle für Screenreader
- **Export**: *Als PNG exportieren* und *Als PDF exportieren* (A4, bei grossen Roadmaps A3 quer) mit sichtbarem Zeitraum, allen Bahnen (auch eingeklappten), Legende, Workspace-Name, Filtern und Exportdatum
- **Zielbild** (`…/transformation/target`): *Matrix* Applikationen × Plateaus (Reihenfolge nach der Kette der Synchronisationspunkte, sonst alphabetisch; aktives Plateau hervorgehoben, Zähler im Spaltenkopf) und *Vergleich* zweier Plateaus in den Gruppen *Kommt ins Zielbild*, *Im Übergang*, *Fällt weg*, *Unverändert* plus die mit beiden Plateaus verbundenen **ArchiMate-Gaps**. Der Zielbildstatus wird auf der Portfolio-Detailseite geändert, nicht hier
- **Ablösungen** (`…/transformation/successions`): *Wird abgelöst* (Vorgänger → Nachfolger mit Aufgabenbereich, Stilllegung und Produktivstart; Hinweis „Lücke: Nachfolger erst ab … produktiv“ bzw. „Termine unvollständig“), *Nachfolge offen* und *Ersatzlose Stilllegung*, nach geplanter Stilllegung sortiert
- **Übergänge** (`…/transformation/transitions?syncPointId=…`): Alle Synchronisationspunkte mit Fortschrittsbalken, Markierung *Überfällig* und den Filtern *Alle* / *Offen* / *Überfällig* / *Mir zugeordnet* (auch über das eigene Team). Aufklappen zeigt die Abnahmekriterien; **„Als erfüllt markieren“** und **„Wieder öffnen“** funktionieren hier wie im Inspector (gleicher Endpunkt, nur Editoren, live per SignalR). Aufgaben aus dem Eingang (offenes Abnahmekriterium) verlinken auf diesen Reiter
- **Ausnahmen** (`…/transformation/exceptions`): Alle Architektur-Ausnahmen gruppiert in *Abgelaufen*, *Läuft in 90 Tagen ab*, *Offen* und *Abgeschlossen*, wahlweise nach Abteilung gruppiert
- **Teilbare Sicht**: Reiter, Horizont, Zeitraum, Fokus, Perspektive, Suche und Filter stehen in der URL; beim Bereichswechsel bleibt der Zustand erhalten

### Capability Portfolio (L1–L3 Landkarte, Reifegrad-Radar & Bebauungsplan)
- **Strukturierte L1–L3-Hierarchie & Domänenvererbung**: Leitet L1-Domänen, L2-Planungs-Capabilities und L3-Detail-Capabilities zyklenfrei aus `Composition`-/`Aggregation`-Beziehungen ab, vererbt die Domänengruppe (*Strategisch*, *Kernleistung*, *Unterstützend*) nach unten und berechnet ein dedupliziertes Roll-up aktiver Applikationen sowie jährlicher Betriebskosten je Teilbaum
- **Vier verzahnte Ansichten (`/projects/:projectId/portfolio/capabilities`)**:
  - **Interaktive Capability-Landkarte**: Kachel-Landkarte mit L1-Containern, L2-Kacheln und optionaler L3-Ebene sowie vier umschaltbaren Einfärbungen (*Reifegrad-Lücke*, *IT-Abdeckung & Redundanz* 0/1/2/3+, *Kosten & Risiko*, *Klassifikation & Sourcing*) inklusive Zielbild-Projektion und Kontextleiste
  - **Steckbrief (`…/capabilities/:elementId/:tab?`)**: 6-dimensionales Spinnendiagramm (*Reifegrad Ist vs. Soll* inkl. automatisch aus dem Applikationsportfolio hergeleiteter *Technologie-Gesundheit* samt Risiko-Faktoren), vollständige Wirkungskette (*Warum?* Goals/Outcomes/Value Streams/Courses of Action ↔ *Hierarchie* ↔ *Womit?* Prozesse, Services, Applikationen, Daten, Ressourcen, Work Packages), **4-Fragen-Zielbildentscheid je Plateau** (*Start*, *Improve*, *Keep*, *Stop*) und Änderungshistorie; direkt auch eingebettet im Element-Editor-Popup verfügbar
  - **Bebauungsplan-Matrix**: L1/L2-Capabilities gegen *Organisationseinheiten*, *Wertströme* oder *Plateaus* mit TIME-farbigen Applikations-Chips sowie Umschaltung zwischen *Ist-Bestand*, *Zielbild* und *Delta*
  - **Capability-Liste & Pflegebedarf**: Durchsuch- und sortierbare Tabelle mit Spaltensets, eigenem Zähler **«Pflegebedarf (n)»** und Qualitätsprüfungen (z. B. fehlender L1-Owner, fehlende Beschreibung, White Spots, Redundanzen und «What, never how»-Namenshinweise)
- **Verzahnung über alle Module**: Kompakte Capability-KPI-Kacheln auf der Portfolio-Übersicht, *Capability-Kontext* inklusive nicht-blockierendem Hinweis (*Invest* auf *Commodity*/*Stop*) im Applikations-Steckbrief, Entscheid- und Lücken-Badges in Capability-Bahnen der Transformations-Roadmap, **Mandantenkatalog (Shared Core)** mit zentraler Veröffentlichung samt Domänengruppe/Differenzierung/Wichtigkeit und lokaler Zuordnung in Abteilungs-Workspaces, PNG-/PDF-/CSV-Export, verlustfreiem JSON-Round-Trip (`capabilityPortfolio` in `ea-model-v1`) sowie KI-Chat- & MCP-Tools (`get_capability_portfolio`, `check_capability_demand`, `assess_capability_portfolio`, `set_capability_plateau_decision`)

### Auswirkung & Konsistenz-Check
- **Analyse von Wirkungsbereich und Abhängigkeiten (`Analyse`-Drawer im Studio)**: Beliebiges Element (z. B. Server-Node, Datenbank, Applikation, Service, Prozess oder Ziel) auswählen und in Echtzeit die gesamte Auswirkungskette (**Wirkungsbereich**) oder alle technischen und fachlichen Zulieferer (**Abhängigkeiten**) bis zu 12 Hops tief berechnen; mit **Beide** werden beide Richtungen gemeinsam gezeigt (jedes Element mit seinem kürzesten Abstand)
- **ArchiMate-3.2-Ableitung (Appendix B, Weakest-Link)**: Normkonforme Herleitung der abgeleiteten Beziehung entlang jedes Pfads (`Composition` > `Aggregation` > `Assignment` > `Realization` > `Serving`/`Flow`/`Triggering` > `Access` > `Influence` > `Association`) sowie automatische Zielauswirkungs-Erkennung (`GoalImpact`) auf Motivation-Elementen (`Goal`, `Outcome`); optional zuschaltbare `Influence`- und `Association`-Kanten sowie Lebenszyklus-Filter (`Nur aktive Elemente`)
- **Notationsübergreifend (ArchiMate, UML, BPMN)**: Berücksichtigt UML-Richtungssemantik (z. B. invertierte `Dependency`/`Usage`-Auswirkung vom Supplier zum Client) und BPMN-Flüsse (`SequenceFlow`, `MessageFlow`, `DataAssociation`)
- **KPI-Scorecards & SLA-Ausfallzeit-Budget**: Aggregiert betroffene Applikationen (inkl. kritischer Systeme und jährlicher Betriebskosten im Risiko), betroffene Geschäftsprozesse, Capabilities, Schicht-Anteile pro Layer sowie das jährliche SLA-Ausfallzeit-Budget aus optionalen Element-Tags (`slaPercent`, `sla`, `availability`, z. B. `99.95%` → `4,38 Std./Jahr`)
- **Hervorhebung im Diagramm & Portfolio-Direktsprung**: Hebt in der aktiven View das Ausgangselement, alle betroffenen Knoten (inkl. Hop- und Weakest-Link-Badge) sowie Kanten im Wirkungsbereich hervor, dimmt unbeteiligte Elemente ab und erlaubt das Umschalten zwischen **Gesamtem Wirkungsbereich** und **Pfad-Fokus** auf ein konkretes Ziel; direkter 1-Klick-Start über den Button `Auswirkung` im `ElementInspector` sowie direkt aus jeder Zeile der Applikations- und Technologieliste des Portfolios
- **7-Regel-Modellkonsistenz- & Architektur-Check**: Automatische Prüfung des Gesamtmodells auf:
  1. Single Source of Truth, semantische/visuelle Waisen & Multi-View-Wiederverwendungsquote
  2. Schicht-Entkopplung (`Technology` → `Business` ohne Application-Layer) & saubere Richtungen
  3. Motivation- & Migrations-Abschluss (unkonkretisierte `Principles`, unadressierte `Gaps`, offene Work Packages)
  4. Benennung, Beschreibungen, Reviews & Vollständigkeit (inkl. fehlender bzw. inaktiver Owner: `MISSING_OWNER`, `INACTIVE_OWNER`, L1-Capability-Pflichtfelder, „What, never how“-Namenshinweis `CAPABILITY_NAMING_HOW` sowie `CAPABILITY_DEPTH_EXCEEDED` bei L4+)
  5. Single Points of Failure (SPoF) & Technologie-Risiken (z. B. abgelaufenes `VendorSupportEndDate`, Status `Retired`) inkl. 1-Klick-Start der Auswirkung
  6. Redundanzen & Datensilos (mehrfach realisierte `Application Services`, gemeinsam zugegriffene `Data Objects`, unversorgte Capabilities / White Spots)
  7. Portfolio- & Plateau-Qualität (`Retire`-Empfehlung im aktiven Zielbild `InTarget`, abgelaufene offene Architektur-Ausnahmen sowie `Invest` auf reine *Commodity*- oder auslaufende `Stop`-Capabilities `INVEST_ON_COMMODITY_OR_STOP_CAPABILITY`)
- **REST-API, KI-Chat & MCP-Server**: Schreibgeschützte Endpunkte (`GET /api/projects/{projectId}/analysis/impact` und `GET /api/projects/{projectId}/analysis/consistency`, ab Rolle `Viewer`, mit `404`-Mandantenisolation) sowie vollwertige KI-Chat- & MCP-Tools (`analyze_element_impact`, `check_model_consistency`, Scope `read`, `readOnlyHint: true`)

---

## 8. Import, Export & Teilen

### Atomarer JSON-Import (`v1`)
- Vollständiger Import bestehender Modellbestände (z. B. aus Sparx-EA-Exporten) in leere Workspaces – per Datei-Upload, Copy & Paste im UI-Dialog oder direkt über die REST-API (`POST /api/projects/{projectId}/import`)
- **JSON-Schema-Validierung (Draft 2020-12)** anhand von [`schemas/ea-model-v1.schema.json`](schemas/ea-model-v1.schema.json)
- **Umfassende semantische Prüfungen**: UUID-Erhalt, Duplikat-Erkennung, Package-Zykluserkennung, Referenzintegrität, Kanten-/Beziehungskonsistenz
- **Strukturierte Fehlerausgabe**: Tabellarische Anzeige aller Fehler mit `jsonPath`, `entityId` und Meldung
- **Atomare Transaktion**: Bei Fehlern erfolgt ein vollständiges Rollback; nicht-leere Ziel-Workspaces werden mit `409 Conflict` geschützt
- **Mitgelieferte Beispielmodelle** im Verzeichnis `samples/` (ArchiMate + UML, UML Showcase, BPMN Order Fulfillment)

### JSON-Export (`ea-model-v1`)
- Vollständiger Export eines Workspaces als schema-konforme `.v1.json`-Datei über die Workspace-Übersicht, *Einstellungen → Daten*, das Canvas-Export-Menü oder direkt per REST-API (`GET /api/projects/{projectId}/export`)
- **Verlustfreier Round-Trip**: Exportiert alle Modelle, Packages (in topologischer Reihenfolge), Elemente inkl. Tags, Markdown-Notizen, UML-Compartments & BPMN-Markern, Beziehungen sowie Views inkl. Container-Hierarchie (`parentNodeId`), Anschlussseiten und Waypoints – direkt wieder importierbar in leere Workspaces
- **RBAC-konform**: Verfügbar ab Rolle `Viewer` (enthält ausschliesslich das Modell ohne Kommentare oder Benutzerdaten)

### View-Export (PNG & PDF)
- **PNG-Export**: Hochauflösende Rastergrafik (bis 2× Skalierung) der gesamten View inkl. sauberem Padding und allen Kantenlabels
- **PDF-Export**: Standards-konformes einseitiges PDF-1.4-Dokument im automatischen A4-Hoch- oder Querformat mit Kopfzeile (View-Name, Workspace-Name, Diagrammtyp und Exportdatum)
- Automatische Bereinigung interaktiver UI-Elemente (Handles, Auswahlrahmen, Resize-Anfasser, Kommentar-Badges) beim Export

### Teilen von Views über Kurzlinks
- Jede View besitzt einen eindeutigen, kurzen Code (`ShortCode`) für kompakte Links im Format `/v/:shortCode`
- **„Link kopieren“** im Menü „Teilen ▾“ der Canvas-Toolbar (mit Clipboard-API & Fallback)
- Automatische Synchronisation der Browser-URL beim Wechseln der View
- **Zugriffsschutz**: Kurzlinks erfordern Anmeldung (automatischer Redirect nach Login) und mindestens `Viewer`-Rechte im zugehörigen Team (bei fehlender Berechtigung wird `404` zurückgegeben, um mandantenübergreifendes Probing zu verhindern)

---

## 9. Teams, Benutzerverwaltung, Rollen & Sicherheit

### Mandanten und Workspaces

- Jeder Workspace gehört mit seinem verantwortlichen Team zu einem Mandanten. Teams desselben Mandanten können weitere Freigaben erhalten.
- Berater wählen den aktiven Mandanten pro Browser-Tab. Die Plattformadministration legt Mandanten an und ernennt Mandantenadministratoren. Diese verwalten Teams und Einladungen innerhalb ihres Mandanten.
- Beim Update ordnet die PostgreSQL-Migration bestehende Teams und Workspaces dem „Standard-Mandanten“ zu. Aktuelle Teammitglieder behalten ihre Rollen. Benutzerkonten, Passwörter, Modellinhalte, Kurzlinks und Einladungen bleiben erhalten. Bestehende MCP-Tokens gelten im Standard-Mandanten.
- Die In-place-Migration lässt sich nach dem Backend-Build mit `bash scripts/test-tenant-migration.sh` in einem temporären PostgreSQL-Container testen.

### Mandantenkatalog und Shared Core

- Im Modell-Explorer öffnet **Katalog** die Veröffentlichungen des aktiven Mandanten. Suchbar sind Name und Alias, gefiltert werden kann nach Kategorie und herausgebendem Workspace.
- Mitglieder mit der Rolle Bearbeiten und Package-Pflegehoheit veröffentlichen im Inspector einen öffentlichen Namen, Alias und eine Beschreibung. **Glossarbegriff**, **Standard**, **Kernsystem**, **Service**, **Datenobjekt**, **Capability**, **Wertstrom**, **Wertstromstufe**, **Ziel** und **Outcome** sind Katalogkategorien. Der Modelltyp bleibt für Diagramme und Beziehungen massgeblich.
- Bei Applikationen bestätigt der Kern-Workspace Zweck, verantwortlichen Owner, Standardstatus und strategische Empfehlung bei der Veröffentlichung. Katalog und Referenz zeigen denselben Steckbrief. Ohne strategische Bewertung erscheint „Noch nicht bewertet“. TIME-Werte, Roadmapdetails und Kosten bleiben im Kern-Workspace.
- Jeder nutzende Workspace erhält eine schreibgeschützte Referenz, die sich in mehreren Views platzieren lässt. Nach erneuter Veröffentlichung aktualisieren sich die öffentlichen Felder. Die lokale Identität, Beziehungen und Viewpositionen bleiben erhalten.
- An jeder übernommenen Referenz öffnet **Verwendungsnachweis** eine nach Workspace gruppierte Liste lesbarer Views mit dem Original oder einer Referenz auf denselben Eintrag. Jeder Treffer führt direkt in die View.
- Der Verwendungsnachweis im Veröffentlichungsdialog zeigt die Zahl nutzender Workspaces. Namen und Viewlinks sind auf lesbare Ziel-Workspaces beschränkt. **Auslaufend** sperrt neue Übernahmen. Vor dem Zurücknehmen einer Veröffentlichung müssen die Referenzen gelöst sein.
- Über MCP durchsucht `search_catalog` den Mandantenkatalog. Mitglieder mit der Rolle Bearbeiten und Write-Scope können mit `publish_catalog_entry` veröffentlichen, mit `adopt_catalog_reference` einen Eintrag übernehmen und mit `release_catalog_reference` eine ungenutzte Referenz lösen.
- Der Shared Core ist ein regulärer Workspace. Seine Inhalte werden erst durch die ausdrückliche Veröffentlichung im Katalog sichtbar. JSON-Exporte enthalten die öffentlichen Daten als eigenständigen Modellstand.

### Multi-Team, Freigaben & Abteilungs-Pflegehoheit (föderierte Pflege)
- **Flexible Freigaben für mehrere Abteilungen**: Workspaces besitzen ein primäres Owner-Team (`Project.TeamId`) und können zusätzlich für beliebig viele weitere Abteilungs-Teams mit abgestufter Rolle (`Editor`, `Commenter`, `Viewer`) freigegeben werden (Reiter **„Zugriff & Abteilungen“** in den Workspace-Einstellungen, erreichbar auch über die Workspace-Übersicht, inkl. SignalR-Live-Sync & sofortigem Zugriffsentzug)
- **Abteilungs-Pflegehoheit auf Package-Ebene (inkl. Vererbung)**: Packages können einer verantwortlichen Abteilung (`OwnerTeamId`) zugewiesen werden; Unter-Packages, Elemente und Views erben diese Pflegehoheit automatisch. Nur Mitglieder der zuständigen Abteilung mit der Rolle Bearbeiten (oder des Workspace-Owner-Teams) dürfen in diesem Bereich bearbeiten; offene Packages ohne Owner bleiben für alle Workspace-Editoren pflegbar
- **Geschützte abteilungsübergreifende Wiederverwendung**: Abteilungen können Stammelemente fremder Abteilungen frei auf eigenen Views platzieren (`ViewNode`) und verknüpfen, während die Stammdaten durch die Besitzer-Abteilung geschützt bleiben. Das Löschen von Stammelementen wird blockiert (`409 Conflict`), solange sie in `Freigegeben`- oder schreibgeschützten Diagrammen anderer Abteilungen genutzt werden
- **View-Status & Schreibschutz**: Jede View führt einen Lebenszyklus-Status (`Entwurf`, `In Prüfung`, `Freigegeben`, `Veraltet`), einen umschaltbaren Schreibschutz (`IsLocked`) sowie den letzten Bearbeiter – direkt steuerbar in Canvas-Toolbar und Inspector sowie verlustfrei im JSON-Import/Export (`ea-model-v1`)
- **Abteilungs- & Status-Filter im Modell-Explorer**: Schnellfilter nach zuständiger Abteilung (`Alle Bereiche`, `Meine Abteilung(en)`, konkrete Abteilung) und View-Status
- **3 Team-Rollen**:
  - **`Editor`**: Vollzugriff (Workspaces/Modelle/Elemente/Views bearbeiten, JSON-Import, KI-Generierung & -Layout, Kommentare, Export)
  - **`Commenter`**: Lesezugriff, View-Export sowie Kommentieren inkl. Erwähnungen und E-Mail-Benachrichtigungen
  - **`Viewer`**: Reiner Lesezugriff auf Workspaces/Views und PNG-/PDF-Export (keine Schreib- oder Kommentarrechte)
- **`SuperAdmin`**: Globale Administrationsrechte über Teams, Benutzer und Einladungen

### Super-Admin-Konsole (`/admin`)
- **Team-Verwaltung**: Teams erstellen, bearbeiten und löschen
- **Mitglieder-Verwaltung**: Bestehende Benutzer Teams zuweisen, Rollen live ändern, Mitglieder entfernen
- **Einladungs-System**: E-Mail-Einladungen mit Zielrolle und Ablaufdatum versenden, offene Einladungen einsehen und widerrufen
- **Benutzer-Verwaltung**: Benutzer direkt anlegen (optional inkl. Initial-Team & Rolle), Super-Admin-Status verwalten, Konten aktivieren/deaktivieren, Passwort direkt neu setzen oder Passwort-Reset-E-Mail auslösen

### Authentifizierung & Kontoverwaltung
- **JWT-Bearer-Authentifizierung** mit serverseitig widerrufbaren Sitzungen, Einmal-Refresh-Token-Rotation, sofortigem Widerruf bei Abmeldung sowie Passwortwechsel und Passwort-Hashing über ASP.NET Core Identity `IPasswordHasher`
- **Mengenbegrenzung für Anmeldung und Passwort-Reset**: Konfigurierbare Sliding-Window-Limits pro Konto und Client-IP (inkl. Proxy-Auflösung via `X-Forwarded-For` für vertrauenswürdige Proxies) schützen vor Brute-Force, E-Mail-Fluten und unnötigem Entwerten gültiger Reset-Links (`429 Too Many Requests` mit `Retry-After`)
- **Einladungs-Annahme (`/accept-invite`)**: Token-Prüfung mit Vorschau; unterstützt sowohl die Neuanlage eines Kontos als auch den Beitritt bestehender Benutzer zu einem weiteren Team
- **Passwort-Reset (`/reset-password`)**: „Passwort vergessen“-Flow mit E-Mail-Enumeration-Schutz, kryptografisch gehashten Einmal-Tokens (1 Std. Gültigkeit) und automatischer Invalidierung alter Tokens

---

## 10. E-Mail-Infrastruktur, Architektur & Betrieb

### Zuverlässige E-Mail-Outbox
- Datenbankgestützte **Transactional Outbox** (`EmailOutboxMessage`) mit Hintergrund-Worker (`EmailOutboxWorker`)
- Lease-basiertes Locking für parallele Instanzen, exponentielles Backoff bei Fehlern, konfigurierbare maximale Versuche und `DeadLetter`-Status
- **3 konfigurierbare Transport-Adapter**:
  - `Scaleway` (Scaleway Transactional Email REST API)
  - `Smtp` (MailKit mit `StartTls`, `SslOnConnect`, `Auto`, `None`)
  - `File` (lokales Mail-Drop-Verzeichnis für Entwicklung & automatisierte Tests)

### Technologie-Stack & Betrieb
- **Frontend**: Vue 3, TypeScript, Vite, Pinia, Vue Router, Vue Flow, ELK.js, Lucide Icons
- **Backend**: ASP.NET Core (.NET 10), Entity Framework Core, SignalR, `JsonSchema.Net`, `Microsoft.Extensions.AI`, MailKit
- **Datenbank**: PostgreSQL 19 mit persistentem Docker-Volume
- **Reverse Proxy & Deployment**: Nginx 1.27 (SPA + `/api/*` + `/hubs/*` WebSocket-Proxy), `docker-compose.yml` (Entwicklung) & `docker-compose.prod.yml` (Produktion) inkl. Healthchecks (`/api/health` prüft den Lesezugriff auf die Datenbank und meldet bei einem Fehler HTTP 503)
- **Seeding & Qualitätssicherung**: Automatische Initialisierung von System-Admin und optionalen Demo-Konten (`DbSeeder`) sowie automatisierte Backend-Integrationstests (`backend/tests/EaTool.Api.Tests`)

Die Auswirkungsanalyse kann über „Verknüpfte Workspaces einbeziehen“ Katalogverweise innerhalb des aktiven Mandanten verfolgen. Für jeden Treffer in einem lesbaren anderen Workspace zeigt sie einen möglichen Wirkungspfad. Jeder Katalogübergang zählt als Schritt. Kennzahlen und View-Hervorhebung beziehen sich auf den Start-Workspace. Das MCP-Tool `analyze_element_impact` unterstützt dafür `includeLinkedWorkspaces` mit einem workspaceübergreifenden Zugang.

Super-Admins können Mandanten umbenennen, deaktivieren, reaktivieren und nach Bestätigung mit ihren Teams und Workspaces endgültig löschen. Der JSON-Export enthält Mandantendaten, Mitgliedschaften, Teamrollen, Freigaben und die Modelle aller Workspaces im Format `ea-model-v1`.

Über **JSON als neuen Mandanten importieren** können Super-Admins eine Datei im Format `urbanist-tenant-v1` einlesen. Der Import erstellt einen eigenen Mandanten mit dem exportierten Aktivstatus, Teams, Mitgliedschaften, Rollen, Freigaben und Modellen. Benutzerkonten werden anhand der E-Mail-Adresse zugeordnet und müssen bereits existieren. Bei einem Fehler wird der gesamte Import zurückgesetzt.
