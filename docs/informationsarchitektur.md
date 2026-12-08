# Informationsarchitektur – Entwurf

Stand: 30.11.2026 · Status: Vorschlag zur Diskussion

Dieser Entwurf ordnet die bestehenden Funktionen von Urbanist neu. Er führt keine neuen Fachfunktionen ein. Ziel ist, dass jede Funktion genau einen erwartbaren Ort hat und dass dieser Ort zum Geltungsbereich der Funktion passt.

---

## 1. Ausgangslage: Was heute stört

Die Bestandsaufnahme beruht auf `router/index.ts`, `WorkspaceView.vue`, `ProjectsView.vue`, `AdminView.vue`, `DiagramCanvas.vue`, `ProjectTree.vue`, `ElementInspector.vue`, `PortfolioWorkspace.vue` und `OwnershipWorkspace.vue`.

### 1.1 Geltungsbereiche sind vermischt

Urbanist hat fünf Geltungsbereiche: **Plattform → Mandant → Workspace → View/Bereich → Objekt (Element, Beziehung)**. Heute liegen Funktionen oft eine Ebene zu hoch oder zu tief:

| Funktion | Geltungsbereich | Heutiger Ort | Problem |
| --- | --- | --- | --- |
| Konsistenz-Check | Workspace | Inspector-Tab „Analyse“ (rechte Spalte, objektbezogen) | Workspace-Prüfung versteckt sich im Objekt-Panel |
| Workspace als JSON exportieren | Workspace | Export-Menü der Canvas-Toolbar | Steht neben PNG/PDF der View, falscher Bereich |
| Freigaben, JSON-Import | Workspace-Einstellungen | Studio-Header, Workspace-Karte | Verwaltung mitten in der Arbeitsfläche |
| Portfolio-Konfiguration inkl. aktivem Plateau | Workspace-Einstellung | Portfolio-Bereich | Workspaceweite Einstellung wirkt wie eine Portfolio-Ansicht |
| Mandantenkatalog | Mandant | Nur im Workspace erreichbar (Explorer, Canvas, Inspector) | Man muss einen Workspace öffnen, um den Katalog zu durchsuchen |
| Meine Entitäten | Person, workspaceübergreifend | Umschalter auf der Startseite | Kein „Mein Bereich“; Erwähnungen erscheinen nur per E-Mail-Digest |
| MCP-Tokens | Person | Startseite, Inspector, KI-Chat | Drei Einstiege, kein Benutzermenü |

### 1.2 Mehrfache Einstiege ohne klare Hauptroute

- **Kommentare:** Header-Drawer (Workspace/View) *und* Inspector-Tab (Objekt). Beides ist sinnvoll, aber die Beziehung ist nicht sichtbar.
- **Impact-Analyse:** Inspector-Tab, Button im Element-Inspector, Canvas-Overlay, Portfolio-Tabelle und Konsistenz-Check.
- **Katalog:** Explorer „Katalog“, Canvas „Aus Katalog platzieren“ und Inspector „Katalogfreigabe verwalten“.
- **Modellreviews:** im Portfolio („Datenpflege → Modellreviews“) *und* im Modus „Verantwortung“ („Überfällige Reviews“).

### 1.3 Uneinheitliche Bereichsnavigation

- Die drei Modi *Diagramme | Portfolio | Verantwortung* sitzen im Header zwischen Suche, Freigaben, Kommentaren, Präsenz, Verbindungsstatus und Abmelden. Navigation, Verwaltung, Kollaboration und Systemstatus teilen sich eine Zeile.
- Im Portfolio ist der Modell-Explorer ausgeblendet, im Modus „Verantwortung“ sichtbar.
- Synchronisationspunkte, Plateaus und Ausnahmen (Transformation) haben keine Übersicht. Man erreicht sie nur einzeln über den Inspector.

### 1.4 Überladene Flächen

- **Canvas-Toolbar:** Einfügen (4 Buttons), Darstellung entfernen, Status, Schreibschutz, Diagrammtyp, Link kopieren, Export, KI-Layout und Einpassen stehen gleichrangig nebeneinander.
- **Eigenschaften-Tab:** ein langes Formular mit Identität, Notation, Owner, Portfolio, Technologie, Synchronisationspunkt, Katalog, Tags, Verwendung und Layout, ohne feste Reihenfolge und ohne Sprungmarken.
- **Administration:** Mandanten- und Plattformaufgaben liegen in einer Tab-Leiste (*Teams | Mandant | Benutzer | KI | MCP-Tokens*). Welche Tabs eine Person sieht, hängt still von ihrer Rolle ab.

### 1.5 Begriffe

Für dieselbe Sache gibt es mehrere Wörter: *View / Diagramm / Diagramm-View*, *Workspace / Arbeitsbereich*, *Verantwortung / Governance / Owner*, *Analyse / Impact / Blast Radius*, *Portfolio / Datenpflege*.

---

## 2. Leitprinzipien

1. **Ort folgt Geltungsbereich.** Eine Funktion liegt auf der Ebene, deren Daten sie liest oder ändert.
2. **Links navigieren, Mitte arbeiten, rechts Kontext.** Links liegen Bereiche und Strukturbaum, in der Mitte die Arbeitsfläche, rechts stehen nur Informationen zur aktuellen Auswahl.
3. **Ein Hauptort, beliebige Abkürzungen.** Jede Funktion hat einen Hauptort mit eigener URL. Kontextaktionen (z. B. „Impact“ am Element) springen dorthin, statt eine zweite Variante aufzubauen.
4. **Verwalten getrennt von Arbeiten.** Einstellungen eines Workspaces bilden einen eigenen Bereich.
5. **Rollen blenden aus, nicht um.** Die Struktur ist für alle Rollen gleich. Fehlende Rechte blenden einzelne Aktionen aus oder sperren sie, aber Bereiche wandern nicht.
6. **Jeder Zustand hat eine URL.** Bereich, Unterbereich, geöffnete View und ausgewähltes Objekt sind teilbar und überstehen ein Neuladen.

---

## 3. Zielstruktur (Sitemap)

```
Urbanist
├── Globale Leiste (immer sichtbar)
│   ├── Mandant-Umschalter  ─ Teil des Pfads: Mandant › Workspace › Bereich
│   ├── Suche (⌘K)          ─ im Workspace: Modell; ausserhalb: Workspaces + Katalog
│   ├── Eingang (Glocke)    ─ Erwähnungen, Antworten, fällige Abnahmen/Reviews
│   └── Benutzermenü        ─ Meine Arbeit · Zugänge für KI-Clients (MCP) · Abmelden
│
├── Start (Mandant)
│   ├── Workspaces                       /projects
│   ├── Meine Arbeit                     /me
│   │   ├── Meine Entitäten
│   │   ├── Erwähnungen & Antworten
│   │   └── Meine Abnahmen (Synchronisationspunkte)
│   ├── Katalog                          /catalog
│   └── Mandanten-Einstellungen          /tenants/:tenantId/admin/:tab?  (REQ-IA-09)
│       ├── Teams & Einladungen          …/teams
│       ├── Mitglieder & Zugriff         …/members
│       └── Allgemein & Daten            …/settings
│
├── System-Einstellungen (Super Admin)   /admin/:section?                 (REQ-IA-09)
│   ├── Mandanten                        /admin/tenants  (+ Detail /admin/tenants/:tenantId/:tab?)
│   ├── Benutzer                         /admin/users
│   ├── KI-Anbieter & Modelle            /admin/ai
│   └── MCP-Tokens                       /admin/mcp
│   (`/admin` leitet rollenabhängig auf `/admin/tenants`, `/tenants/:tenantId/admin/teams` oder `/projects` weiter)
│
└── Workspace                            /projects/:projectId
    ├── Modell                           …/model[/views/:viewId]
    │   (Explorer · Canvas · Kontextpanel)
    ├── Portfolio                        …/portfolio
    │   ├── Übersicht (Matrix)           …/portfolio/overview
    │   ├── Applikationen                …/portfolio/applications[/:elementId]
    │   └── Technologien                 …/portfolio/technologies[/:elementId]
    ├── Transformation                   …/transformation
    │   └── Plateaus · Synchronisationspunkte · Ausnahmen
    ├── Qualität                         …/quality
    │   ├── Verantwortung (Owner & Score)
    │   ├── Konsistenz-Check
    │   └── Reviews
    ├── Kommentare                       …/comments
    └── Einstellungen                    …/settings
        ├── Allgemein (Name, Beschreibung)
        ├── Zugriff & Abteilungen (Freigaben)
        ├── Portfolio & Zielbild (Kriterien, Währung, aktives Plateau)
        ├── Import & Export (JSON)
        └── Workspace löschen
```

`/v/:shortCode` bleibt als Kurzlink erhalten und leitet auf `…/model/views/:viewId` weiter.

---

## 4. Die Ebenen im Detail

### 4.1 Globale Leiste

Ersetzt den heutigen Studio-Header und den Kopf der Startseite durch eine einheitliche Leiste.

| Links | Mitte | Rechts |
| --- | --- | --- |
| Logo · Pfad `Mandant ▾ › Workspace ▾ › Bereich` | Suche (⌘K) | Präsenz-Avatare · Verbindungsstatus (nur bei Störung prominent) · Eingang · Benutzermenü |

- Der **Pfad** ersetzt „Zurück zur Workspace-Übersicht“. Der Workspace-Teil ist ein Umschalter für zuletzt geöffnete Workspaces.
- Der **Verbindungsstatus** wird zum kleinen Punkt an den Präsenz-Avataren. Text erscheint nur bei „Wird verbunden“ oder „Getrennt“.
- **Rolle** („Commenter (Kommentieren)“) steht als Badge neben dem Workspace-Namen im Pfad.
- **Mandanten- & System-Kontext (REQ-IA-09):** `Mandanten-Einstellungen` liegt unter `Mandant ▾ › Mandanten-Einstellungen` (erreichbar über das Mandant-Menü und das Benutzermenü). `System-Einstellungen` zeigt den Pfad `System-Einstellungen › <Bereich>` ohne Arbeits-Mandant; im Drill-down auf einen Mandanten ist `Mandanten` im Pfad direkt klickbar.
- **Eingang** sammelt, was heute nur per E-Mail-Digest kommt: Erwähnungen, Antworten in eigenen Threads, mir zugeordnete Abnahmekriterien, überfällige Reviews eigener Entitäten. Ein Eintrag öffnet den Deep-Link, den die Digest-EMail heute schon erzeugt.

### 4.2 Start (Mandantenebene)

- **Workspaces:** Liste wie heute. Das Karten-Menü behält „Bearbeiten“, „Team-Freigaben“, „JSON exportieren“ und „Löschen“ als Abkürzungen auf die Workspace-Einstellungen.
- **Meine Arbeit:** heutiger Umschalter „Meine Entitäten“ plus Erwähnungen und Abnahmen. Damit hat jede Person einen persönlichen Arbeitsvorrat, unabhängig von einzelnen Workspaces.
- **Katalog:** der Mandantenkatalog als eigene Seite (suchen, filtern, Verwendungsnachweis). „Übernehmen“ fragt nach dem Ziel-Workspace. Im Workspace bleibt „Aus Katalog platzieren“ als Kontextaktion.
- **Mandanten-Einstellungen & System-Einstellungen:** Strikt getrennt nach Geltungsbereich ([REQ-IA-09 Mandanten-Einstellungen & System-Einstellungen](requirements/umgesetzt/REQ-IA-09-mandanten-und-systemeinstellungen.md)). Mandanten-Admins verwalten unter `/tenants/:tenantId/admin` Teams, Einladungen, Mitglieder und den JSON-Export ihres Mandanten; Super Admins verwalten unter `/admin/*` Mandanten, Benutzerkonten, KI-Anbieter und systemweite MCP-Tokens sowie beliebige Mandanten im Drill-down.

### 4.3 Workspace-Bereichsnavigation

Eine schmale **Icon-Leiste links** (mit Text beim Überfahren, ohne Zähler) ersetzt den Modus-Umschalter im Header:

| Icon | Bereich | Sichtbar für |
| --- | --- | --- |
| Diagramm | Modell | alle |
| Kreisdiagramm | Portfolio | alle |
| Flagge | Transformation | alle |
| Schild | Qualität | alle |
| Sprechblase | Kommentare | ab Commenter |
| Zahnrad | Einstellungen | Editoren des Owner-Teams |

Die Leiste zeigt bewusst keine Zähler. Persönlich Relevantes meldet der Eingang, Kennzahlen stehen im jeweiligen Bereich.

Der **Modell-Explorer** gehört ausschliesslich zum Bereich *Modell*. Die anderen Bereiche haben eigene Listen mit Suche und Filtern. Ein Element ausserhalb dieser Listen findet man über die Schnellsuche (⌘K), die es im Kontextpanel zeigt, ohne den Bereich zu wechseln.

### 4.4 Bereich „Modell“

**Explorer (links):** wie heute, ergänzt um einen festen Kopf: Suche · Filter (Abteilung, Status, Nur meine) · Buttons „Eine Ebene aufklappen“ / „Eine Ebene zuklappen“ · „+ Neu ▾“ (Modell, Package, View, Element, Aus Katalog übernehmen; der JSON-Import bleibt im Leerzustand). „Katalog“ wird zum Eintrag in „+ Neu ▾ → Aus Katalog übernehmen“.

**Canvas-Toolbar** in vier Gruppen statt einer Reihe:

```
[ Einfügen ▾ ] [ KI-Layout ]  │  Status: Entwurf ▾  🔒  │  [ Teilen ▾ ]  ⤢
   Neues Element                                          Link kopieren
   Vorhandenes Element                                    PNG
   Aus Katalog                                            PDF
   ───────────
   Beziehung …
```

- Beziehungen entstehen in erster Linie durch Verbinden der Shapes im Canvas. „Einfügen → Beziehung …“ ist der Ersatzweg. Kanten zu bestehenden Beziehungen entstehen beim Platzieren automatisch.
- „Darstellung entfernen“ wandert in den Inspector (Abschnitt Layout) und reagiert wie heute auf `Entf`.
- „Workspace als JSON exportieren“ entfällt hier und liegt unter *Einstellungen → Daten*.
- Der Diagrammtyp wird zur Beschriftung im Pfad (`… › View-Name · ArchiMate Application`), kein Button.

**Kontextpanel (rechts)** zeigt die aktuelle Auswahl (Element, Beziehung oder View) und den KI-Chat, mit vier Tabs:

1. **Eigenschaften**
2. **Kommentare** (Thread zum Objekt, ab Commenter)
3. **Auswirkung** (Impact-Analyse ab diesem Element; Canvas-Overlay wie heute)
4. **KI-Chat** (wie heute)

Der **Konsistenz-Check** verlässt das Panel und wird Teil von *Qualität*. Der **KI-Chat** bleibt bewusst im Kontextpanel: Er beantwortet Fragen zu den Diagrammen und erstellt oder erweitert Diagramme. Seine Ergebnisse erscheinen auf dem Canvas daneben (Entwurfsvorschau mit `AiDraftBanner`), also dort, wo man sie prüft.

**Eigenschaften** in fester Reihenfolge, als einklappbare Abschnitte mit Sprungleiste oben:

1. **Identität:** Titel, Typ, Alias, Package, Pflegehoheit
2. **Beschreibung & Notizen**
3. **Verantwortung:** Owner, Qualitätsscore, „Als geprüft markieren“
4. **Notation:** UML-, BPMN- bzw. ArchiMate-Beziehungsattribute (nur wenn vorhanden)
5. **Fachdaten:** Portfolio-Kurzzeile, Technologie-Standard, Synchronisationspunkt (nur passende Typen)
6. **Katalog:** Veröffentlichung oder Referenz mit Verwendungsnachweis
7. **Tags**
8. **Verwendung:** Views und Beziehungen mit Sprunglinks
9. **Layout:** Grösse, Position, Container, „Darstellung entfernen“ (nur bei Auswahl im Canvas, standardmässig eingeklappt; die ID lässt sich in der Identität kopieren)

Aufgeklappte Abschnitte werden pro Person und Elementtyp gemerkt.

Details: [REQ-IA-02 Bereich „Modell“](requirements/umgesetzt/REQ-IA-02-bereich-modell.md).

### 4.5 Bereich „Portfolio“

Drei Unterseiten statt *Bewertung (TIME)* und *Datenpflege*:

- **Übersicht:** KPI-Kacheln (zugleich Legende und Filter), Matrix und eine Kurzliste daneben
- **Capabilities:** interaktive Capability-Landkarte, Bebauungsplan-Matrix und Capability-Liste
- **Applikationen:** eine Liste mit Spaltenansichten (Bewertung, Lebenszyklus, Verknüpfungen, Pflegebedarf) statt zwei Tabellen derselben Applikationen
- **Technologien:** Liste wie heute
- **Daten:** Landkarte, CRUD-Matrix, Liste und die automatische **Informationsflussgrafik** (`dview=flow`, inkl. Hub- und Punkt-zu-Punkt-Diagnose sowie Übernahme als View ins Modell)

Weitere Änderungen:

- Das Detail einer Applikation bekommt eine eigene Detailseite mit URL (Bewertung, Daten & Lebenszyklus, Zielbild & Ausnahmen, Historie), mit Kurzliste links. Es erscheint weder als dritte Spalte noch im Kontextpanel, weil es dafür zu viele Daten hat. Das Kontextpanel ist dort eingeklappt. Jedes Feld hat genau einen Ort zum Bearbeiten.
- Tabellen blenden bei wenig Platz Spalten nach Priorität aus und sagen das, statt sie abzuschneiden. Die erste Spalte ist fixiert.
- Übersicht und Applikationen teilen einen Filterzustand. „Fehlende Angaben“ wird zum Filter „Pflegebedarf“ mit einem Zähler je Liste.
- „Modellreviews“ wandert nach *Qualität → Reviews*.
- „Konfiguration“ wandert nach *Einstellungen → Portfolio & Zielbild*, ebenso die Wahl des aktiven Zielbilds (wirkt auf Konsistenz-Check und KI). Im Portfolio bleibt ein Link „Kriterien anpassen“ für Berechtigte.
- Statt der Plateau-Leiste gibt es einen persönlichen Zielbild-Filter (Plateau + Status), vorbelegt mit dem aktiven Zielbild. Er ändert nichts für andere.
- Exporte (PNG, PDF, CSV) bündeln sich in einem „Exportieren ▾“, wie in der Canvas-Toolbar.

Details: [REQ-IA-08 Bereich „Portfolio“](requirements/umgesetzt/REQ-IA-08-bereich-portfolio.md).

### 4.6 Bereich „Transformation“

Das Portfolio zeigt, wie jede Applikation heute dasteht. Transformation zeigt, was sich wann, in welcher Reihenfolge und mit welchen Abhängigkeiten ändert, über alle Applikationen hinweg. Alle Daten existieren bereits (Plantermine, Nachfolge, Zielbildstatus, Ausnahmen, Supportende, Synchronisationspunkte). Gepflegt wird weiter an der bestehenden Stelle.

- **Roadmap:** Zeitleiste mit Lebenszyklus-Balken je Applikation, Bahnen nach Abteilung oder Capability, EoL und Supportende als Marker, Synchronisationspunkte als Meilensteine; Filter Horizont (12 Monate / 3 Jahre) und Fokus (Alle / Ablösungen / Neueinführungen); Export als PNG/PDF
- **Zielbild:** Matrix Applikationen × Plateaus und Vergleich zweier Plateaus (kommt ins Zielbild, im Übergang, fällt weg)
- **Ablösungen:** Vorgänger → Nachfolger, offene Nachfolgen, zeitliche Lücken
- **Übergänge:** Synchronisationspunkte mit Fortschritt; Abnahmekriterien lassen sich hier bestätigen
- **Ausnahmen:** offene und abgelaufene Architektur-Ausnahmen über alle Applikationen

Später: Stichtag-Regler; Migrationsmuster, temporäre Brücken und Work Packages mit Abhängigkeiten (brauchen ein erweitertes Datenmodell).

Details: [REQ-IA-06 Bereich „Transformation“](requirements/umgesetzt/REQ-IA-06-transformation.md).

### 4.7 Bereich „Qualität“

Bündelt alles, was Pflegebedarf zeigt:

- **Verantwortung:** heutiger Modus „Verantwortung“ unverändert (KPI-Kacheln, Filter, Schnellpflege)
- **Konsistenz-Check:** die 7 Regeln aus dem heutigen Analyse-Tab als ganzseitige Liste mit Sprung ins Modell
- **Reviews:** heutige „Modellreviews“ aus der Portfolio-Datenpflege

Die Mängel-Chips im Score und die Befunde des Konsistenz-Checks verweisen aufeinander, statt zwei getrennte Listen zu sein.

### 4.8 Bereich „Kommentare“

Der heutige Drawer wird zur Seite (Filter: View/Workspace, Zieltyp, Status, Suche). Der Objekt-Thread bleibt im Kontextpanel. Ein Link „Alle Kommentare im Workspace“ verbindet beide.

### 4.9 Bereich „Einstellungen“

Sammelt verstreute Verwaltung an einem Ort (*Allgemein*, *Zugriff & Abteilungen*, *Portfolio & Zielbild*, *Daten*). Ausschliesslich für Bearbeitende des Owner-Teams (`canManageProject`) sichtbar; für andere Rollen ist der Bereich ausgeblendet (Details: [REQ-IA-03 Workspace-Bereichsnavigation](requirements/umgesetzt/REQ-IA-03-workspace-bereichsnavigation.md) und [REQ-IA-10 Layout Workspace-Einstellungen](requirements/REQ-IA-10-workspace-einstellungen-layout.md)).

---

## 5. Einstiege: vorher → nachher

| Funktion | Heute | Hauptort neu | Abkürzungen |
| --- | --- | --- | --- |
| Modus wechseln | Header-Umschalter | Icon-Leiste links | – |
| Freigaben | Header, Workspace-Karte | Einstellungen → Zugriff | Workspace-Karte |
| JSON-Import | Header (leer), Explorer | Einstellungen → Import & Export | Explorer „+ Neu“ bei leerem Workspace |
| JSON-Export | Canvas-Export, Header, Karte | Einstellungen → Import & Export | Workspace-Karte |
| PNG/PDF der View | Canvas-Export | Canvas „Teilen ▾“ | – |
| Kommentar-Übersicht | Header-Drawer | Bereich Kommentare | Eingang, Kontextpanel-Link |
| Impact-Analyse | Inspector-Tab „Analyse“ | Kontextpanel „Auswirkung“ | Portfolio-Zeile, Konsistenz-Befund |
| Konsistenz-Check | Inspector-Tab „Analyse“ | Qualität → Konsistenz-Check | – |
| Modellreviews | Portfolio → Datenpflege | Qualität → Reviews | – |
| KI-Chat | Inspector-Tab | Kontextpanel, Tab „KI-Chat“ (unverändert) | – |
| Katalog durchsuchen | Explorer „Katalog“ | Start → Katalog | Explorer „+ Neu ▾“, Canvas „Einfügen ▾“ |
| Meine Entitäten | Startseiten-Umschalter | Meine Arbeit | – |
| MCP-Tokens | Startseite, Inspector, KI-Chat | Benutzermenü | Link im KI-Chat |
| Portfolio-Konfiguration | Portfolio → Konfiguration | Einstellungen → Portfolio & Zielbild | Link im Portfolio |
| Synchronisationspunkte | nur Inspector | Transformation | Inspector-Abschnitt Fachdaten |

---

## 6. Rollen und Sichtbarkeit

| Bereich | Viewer | Commenter | Editor | Editor Owner-Team | Mandantenadmin | Plattformadmin |
| --- | --- | --- | --- | --- | --- | --- |
| Modell, Portfolio, Transformation, Qualität | lesen | lesen | bearbeiten | bearbeiten | – | – |
| Kommentare (Bereich, Tab, Eingang) | **ausgeblendet** | ✓ | ✓ | ✓ | – | – |
| Einstellungen | **ausgeblendet** | **ausgeblendet** | **ausgeblendet** | ✓ | – | – |
| Mandanten-Einstellungen | – | – | – | – | ✓ | ✓ |
| System-Einstellungen | – | – | – | – | – | ✓ |

Die Viewer-Regel aus `AGENTS.md` (kein Zugriff auf Kommentare, keine Erwähnungsvorschläge) gilt auch für den neuen Eingang: Er zeigt Viewern nur Reviews und Abnahmen.

---

## 7. Begriffe (verbindlich in der UI)

| Verwenden | Nicht mehr verwenden | Bemerkung |
| --- | --- | --- |
| **Workspace** | Arbeitsbereich, Projekt | gemäss `AGENTS.md` |
| **View** | Diagramm-View, Ansicht | „Diagramm“ nur für den Bereich *Modell* und in Fliesstext |
| **Modell** (Bereich) | Diagramme (Modus) | Der Bereich enthält mehr als Diagramme |
| **Owner** / **Verantwortung** | Governance, Verantwortlichkeit | „Qualität“ ist der Bereich, „Verantwortung“ dessen Unterseite |
| **Auswirkung** | Analyse, Impact, Blast Radius | „Blast Radius“ nur als Fachbegriff in der Erklärung |
| **Pflegehoheit** | Zuständigkeit, Abteilungs-Owner | – |
| **Freigabe** (Team-Zugriff) vs. **Veröffentlichung** (Katalog) | beides „Freigabe“ | Heute kollidieren „Team-Freigaben“ und „Katalogfreigabe“ |

---

## 8. Umsetzung in Schritten

Jeder Schritt ist für sich nutzbar und lässt sich einzeln ausliefern.

1. **Aufräumen ohne neue Seiten** (klein, geringes Risiko)
   - Canvas-Toolbar gruppieren, JSON-Export aus dem Canvas-Menü entfernen
   - Eigenschaften-Tab in feste, einklappbare Abschnitte gliedern
   - Begriffe gemäss Abschnitt 7 vereinheitlichen
2. **Globale Leiste & Benutzermenü**
   - Pfad mit Mandant und Workspace, Benutzermenü mit MCP-Zugängen, Verbindungsstatus verkleinern
3. **Workspace-Bereichsnavigation**
   - Icon-Leiste links, Routen `…/model`, `…/portfolio`, `…/quality`, `…/comments`, `…/settings`
   - Konsistenz-Check und Reviews nach *Qualität*; Konfiguration, Freigaben, Import/Export nach *Einstellungen*
4. ~~KI-Assistent als eigenes Panel~~ – entfällt, der KI-Chat bleibt im Kontextpanel. Die Nummerierung der übrigen Schritte bleibt, damit die Requirement-IDs stabil sind.
5. **Start: Meine Arbeit, Katalog, Eingang**
   - Der Eingang benötigt einen Endpunkt für Benachrichtigungen. Die Daten entstehen bereits für die Digest-E-Mails (`PendingCommentNotifications`).
6. **Transformation** als Übersichtsseite

Schritte 1–3 sind reine Frontend-Arbeit. Schritt 5 braucht eine kleine Backend-Erweiterung, Schritt 6 nutzt vorhandene Endpunkte.

---

## 9. Offene Fragen

- Soll der Mandant Teil der URL werden (`/t/:tenantSlug/...`)? Das wäre teilbarer, kollidiert aber mit dem bewussten Speichern pro Tab in `sessionStorage`.
- Reicht die Icon-Leiste auf kleinen Bildschirmen, oder braucht es dort eine Leiste unten?
- Soll *Transformation* nur für ArchiMate-Workspaces erscheinen oder immer (leer mit Erklärung)?
