# Glossar und Schreibweisen

Verbindliche Begriffe und Schreibweisen für alle sichtbaren Texte: Frontend, Fehlermeldungen des Backends, E-Mails, Exporte (CSV, PDF), KI-Chat, MCP-Tool-Beschreibungen, `README.md` und `FEATURES.md`. Hergeleitet aus REQ-IA-07.

**Geltungsbereich.** Die Regeln gelten nur für Texte, die Nutzende sehen. Bezeichner, Kommentare, Logs, Routen, API-Felder sowie MCP-Toolnamen und -Parameter bleiben unverändert (z. B. `Project`, `projectId`, `analyze_element_impact`, `Editor`).

**Prüfung.** `npm --prefix frontend run lint:terms` führt `scripts/check-terms.mjs` aus und meldet verbotene Begriffe und Schreibweisen in sichtbaren Texten. Begründete Ausnahmen stehen in `scripts/terms-allowlist.json`; jeder Eintrag braucht ein Feld `reason`.

## 1. Begriffe (verbindlich)

### 1.1 Struktur und Orte

| Begriff | Bedeutung | Nicht verwenden | Bemerkung |
| --- | --- | --- | --- |
| **Mandant** | Organisation, die Teams und Workspaces bündelt | Tenant, Organisation | `Tenant` nur im Code |
| **Workspace** (Pl. **Workspaces**) | Sammlung von Modellen, Views und Daten eines Teams | Arbeitsbereich, Projekt | gemäss `AGENTS.md`; Code bleibt `Project` |
| **Viewpoint** | Wiederverwendbare Vorgabe für eine ArchiMate-View mit Zielgruppe, Anliegen und vorgesehenen Typen | Viewpoint | Die View speichert eine optionale Zuordnung |
| **Diagrammtyp** | Art eines Diagramms | ViewType | Beispiele sind ArchiMate Layered oder UML-Klassendiagramm |
| **Modell** | Model Root einer Notation (ArchiMate, UML, BPMN, Mixed) | Model Root, Modellwurzel | Bereichsname „Modell“ meint den Bereich mit Explorer und Canvas |
| **Package** | Ordner im Modell | Ordner, Paket | „Ordner (Package)“ als Label wird zu „Package“ |
| **Element** | Semantisches Modellobjekt | Komponente, Objekt, Entität (ausser 1.3) | „Komponente“ nur für den Typ *Application Component* bzw. UML *Component* |
| **Beziehung** | Semantische Verbindung zwischen Elementen | Relation, Kante, Verbindung | „Kante“ nur in Hilfetexten zur Darstellung |
| **Konnektor** (Beziehungskonnektor) | Verbindet Beziehungen desselben Typs | Junction, Knotenpunkt, Gateway | Typnamen bleiben And Junction und Or Junction |
| **View** (Pl. **Views**) | Diagramm eines Workspaces mit Knoten und Kanten | Diagramm-View, Diagramm, Ansicht | siehe Regel 1.6 |
| **Darstellung** | Vorkommen eines Elements in einer View (`ViewNode`) | Knoten, Instanz | „Darstellung entfernen“ bleibt |
| **Bereich** | Teil des Workspaces in der Bereichsleiste: Modell, Portfolio, Transformation, Qualität, Kommentare, Einstellungen | Modus, Studio-Modus | „Diagramme“ als Bereichsname entfällt (REQ-IA-03) |

### 1.2 Zugriff und Zusammenarbeit

| Begriff | Bedeutung | Nicht verwenden | Bemerkung |
| --- | --- | --- | --- |
| **Freigabe** | Zugriff eines weiteren Teams auf einen Workspace | Team-Freigabe, Abteilungs-Zugriff, Share | **Nur** in dieser Bedeutung als Substantiv. „Freigaben verwalten“ |
| **Veröffentlichung**, **veröffentlichen** | Bereitstellung eines Elements im Mandantenkatalog | Katalogfreigabe, freigeben | „Katalogfreigabe verwalten“ → „Veröffentlichung verwalten“, „Freigabe 3“ → „Version 3“ |
| **Referenz** | Übernommener Katalogeintrag in einem anderen Workspace | Kopie, Verweis | – |
| **Rolle**: Bearbeiten / Kommentieren / Lesen | Anzeige der Teamrollen `Editor` / `Commenter` / `Viewer` überall in der UI: Badges, Fliesstext, Auswahllisten in Administration, Freigaben und Einladungen | Editor, Commenter, Viewer | Entschieden: deutsch. API, MCP-Parameter und `FEATURES.md`-Bezeichner in Backticks bleiben englisch. Badge in REQ-IA-01 GL-14 bleibt „Kommentieren“ / „Nur lesen“ |
| **Pflegehoheit** | Zuständigkeit einer Abteilung (Team) für ein Package und alles darin | Zuständigkeit, Abteilungs-Owner, Ownership | – |
| **Abteilung** | Team in seiner Rolle als Inhaber einer Pflegehoheit | Bereich (kollidiert mit 1.1) | Filter „Alle Bereiche“ im Explorer → „Alle Abteilungen“ |
| **Kommentar**, **Thread**, **Antwort** | – | Diskussion, Notiz | „Notiz“ ist das Markdown-Feld am Element |
| **Erwähnung** | `@Name` in einem Kommentar | Mention | `@Mention` nur im Code |

### 1.3 Verantwortung und Qualität

| Begriff | Bedeutung | Nicht verwenden | Bemerkung |
| --- | --- | --- | --- |
| **Owner** | Verantwortliche Person für ein Element oder eine View | Verantwortlichkeit, Zuständige Person, Eigentümer | Label: „Owner“; Tooltip: „Verantwortliche Person“. CSV-Spalte „Verantwortlichkeit“ → „Owner“ |
| **Entität** | Element oder View, das einen Owner haben kann | Governance-Element, Objekt | nur im Bereich Qualität und in „Meine Entitäten“ |
| **Qualität**, **Qualitätsscore** | Bereich und Bewertung 0–100 % | Governance, Datenqualität | „Governance“ entfällt in der UI ganz |
| **Mangel** (Pl. **Mängel**) | Einzelner Befund am Qualitätsscore | Issue, Problem, Fehler | – |
| **Review**, **als geprüft markieren** | Bestätigung, dass ein Element inhaltlich aktuell ist | Prüfung, Modellreview | Reiter heisst „Reviews“ (REQ-IA-03) |
| **Konsistenz-Check**, **Befund** | Prüfung des Gesamtmodells und ihre Ergebnisse | Konsistenzprüfung, Regelverletzung | – |

### 1.4 Analyse

| Begriff | Bedeutung | Nicht verwenden | Bemerkung |
| --- | --- | --- | --- |
| **Auswirkung** | Analyse, was von einem Element abhängt bzw. wovon es abhängt | Impact, Impact-Analyse, Analyse | Tab und Button heissen „Auswirkung“ |
| **Wirkungsbereich** | Alle Elemente, die von einem Ausfall betroffen wären (Downstream) | Blast Radius | „Blast Radius“ höchstens einmal als Erklärung in Klammern, z. B. im Hilfetext |
| **Abhängigkeiten** | Alle Elemente, von denen das Start-Element abhängt (Upstream) | Unterbau, Upstream | – |
| **Auswirkung im Diagramm** | Hervorhebung auf dem Canvas | Live-Impact-Overlay, Overlay | „Overlay beenden“ → „Hervorhebung beenden“ |

### 1.5 Portfolio und Transformation

| Begriff | Bedeutung | Nicht verwenden | Bemerkung |
| --- | --- | --- | --- |
| **Portfolio** | Bereich mit Übersicht, Applikationen und Technologien | Applikationsportfolio-Bewertung (als Bereichsname), Datenpflege (als Unterseitenname) | Langform nur als Seitenüberschrift |
| **Pflegebedarf** | Applikationen oder Technologien mit mindestens einer offenen Angabe; zugleich der Filter dazu | Fehlende Angaben (als Filter oder Zähler) | Ein Zähler je Liste, keine Summe über beide Listen (REQ-IA-08 PF-21) |
| **Zielbild-Filter** | Persönliche Sicht auf den Status der Applikationen in einem Plateau | Aktives Plateau umschalten | Das aktive Zielbild bleibt eine Einstellung des Workspaces (*Einstellungen → Portfolio & Zielbild*) |
| **Applikation** | `Application Component` im Portfolio-Kontext | Anwendung, System, App | Entschieden. Im Modell bleibt der Typname „Application Component“ |
| **Handlungsempfehlung** (TIME) | Tolerate / Invest / Migrate / Eliminate | Strategie, Empfehlung allein | – |
| **Zielbild**, **Plateau** | Aktives Ziel-Plateau und seine Zuordnung | Target, Soll-Architektur | – |
| **Synchronisationspunkt** | Plateauwechsel an einem Implementation Event | Sync-Punkt, Meilenstein | – |
| **Abnahmekriterium**, **Abnahme**, **abnahmeverantwortliche Person** | Bedingung eines Synchronisationspunkts und ihre Bestätigung | Freigabe, Freigabeverantwortliche Person | löst die Kollision mit 1.2 |

### 1.6 Regeln

1. **View vs. Diagramm.** Das Objekt heisst immer „View“ („Neue View“, „View löschen“, „In View zeigen“). „Diagramm“ steht nur im Wort **Diagrammtyp** und in erklärendem Fliesstext („Die View zeigt das Diagramm …“).
2. **Ansicht** bezeichnet ausschliesslich eine Darstellungsvariante der Oberfläche („Matrix-Ansicht“, „Ansicht einpassen“, „Export-Ansicht“), nie eine View.
3. **Status-Adjektive bleiben.** View-Status *Freigegeben* und Technologie-Standardstatus *Freigegeben* sind Zustände, keine Freigabe im Sinne von 1.2, und bleiben unverändert.
4. **Notationen ohne Version** in der UI (ArchiMate, UML, BPMN), wie in `AGENTS.md` festgelegt.
5. **Typnamen der Notationen** (z. B. „Application Component“, „Business Process“, „Sequence Flow“) bleiben englisch, wie in den Spezifikationen.

---

## 2. Schreibweisen

**SW-01 Anrede.** Die Oberfläche duzt durchgehend („Wähle eine View“, „Deine Entitäten“). Das betrifft auch Backend-Fehlermeldungen, E-Mails und Hilfetexte. Die bisherigen Stellen mit „Sie“, „Ihre“, „Ihnen“ werden umgestellt.

**SW-02 Schweizer Rechtschreibung.** Das Produkt verwendet durchgehend „ss“ statt „ß“ („Grösse“, „schliessen“, „ausschliesslich“, „gemäss“, „standardmässig“). Umlaute ä, ö, ü bleiben. Die automatische Prüfung (`npm --prefix frontend run lint:terms`) meldet jedes „ß“ in sichtbaren Texten.

**SW-03 Zeichen.** Typografische Anführungszeichen „…“, Auslassungspunkte „…“ statt „...“ (heute z. B. „Arbeitsbereich wird geladen...“), Gedankenstrich „–“ mit Leerzeichen. Datumsformat in der UI `TT.MM.JJJJ`, in Feldern und Exporten `YYYY-MM-DD` wie heute.

**SW-04 Gross- und Kleinschreibung in Buttons.** Buttons beginnen mit einem Verb im Infinitiv oder einem Substantiv ohne Artikel: „View anlegen“, „Freigaben verwalten“, „Als geprüft markieren“. Keine Satzzeichen am Ende.

---
