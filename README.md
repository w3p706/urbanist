# Urbanist – Kollaborative Enterprise-Architecture- & Modellierungs-Plattform

**Urbanist** ist eine webbasierte, mandantenfähige Enterprise-Architecture- und Modellierungs-Plattform für **ArchiMate 3.2**, **OMG UML 2.5.1** und **OMG BPMN 2.0.2** – von notationsübergreifender Echtzeit-Modellierung über Applikations- und Technologie-Portfoliomanagement, Transformations-Roadmaps sowie Auswirkungs- und Qualitätsanalysen bis hin zu einem mandantenweiten Katalog und integrierter KI- und MCP-Unterstützung.

Im Kern trennt Urbanist strikt zwischen dem **semantischen Architekturmodell** (Modelle, Packages, Elemente mit stabilen UUIDs, Tags, Markdown-Notizen, Fachdaten und Beziehungen) und dessen **visueller Darstellung in Views** (Darstellungen mit individuellen Positionen, Grössen, Container-Verschachtelung und Kanten-Waypoints). Mehrere Personen und Abteilungen arbeiten gleichzeitig im Browser an denselben Workspaces – alle Änderungen werden über **SignalR** in Echtzeit synchronisiert und atomar in **PostgreSQL** gespeichert.

---

## Funktionsumfang im Überblick

### 1. Multi-Notation-Modellierung & Interaktiver View-Editor
- **ArchiMate:** Elementtypen über sämtliche Layer und die Beziehungskonnektoren And Junction und Or Junction, alle 11 Beziehungstypen inkl. normativer Beziehungsmatrix & Attributen (`AccessType`, `InfluenceModifier`, `IsDirected`) sowie 7 Diagrammtypen, 25 Beispiel-Viewpoints und wiederverwendbare eigene Viewpoints
- **UML:** 52 Elementtypen, 30 Beziehungstypen inkl. Regelprüfung, alle 14 Struktur- und Verhaltensdiagrammtypen, Klassen-Compartments, Stereotypen, Multiplizitäten, Rollen sowie authentische Sequenzdiagramm-Lifelines mit einrastenden Aktivierungsbalken
- **BPMN:** 30 Elementtypen (Events mit 13 Event-Definitionen, Tasks, Sub-Prozesse, Call Activities, Gateways, Pools/Lanes, Data Objects/Stores, Artifacts), 4 Beziehungstypen sowie hierarchisches Container-Nesting
- **Cross-Notation (`Mixed`):** notationsübergreifende Modelle und Beziehungen (z. B. BPMN-Service-Task oder UML-Komponente → ArchiMate `Application Component`) gemeinsam in derselben View
- **Komfortabler View-Canvas:** Hindernis-Vermeidung per Visibility-Grid-A\*, automatische Port-Verteilung, ziehbare Waypoints, interaktives Resizing, deterministische Auto-Layouts (ELK.js-Sugiyama, Lifeline-, Swimlane-Layout, Zeilen ausrichten) sowie View-Status (*Entwurf*, *In Prüfung*, *Freigegeben*, *Veraltet*) und Schreibschutz

### 2. Applikations- & Technologie-Portfolio
- **Systematische TIME-Bewertung:** konfigurierbare Kriterien und Gewichtungen für *Fachliche* und *Technische Eignung* (5er-Skala), quadratische 2D-Portfoliomatrix, automatische sowie begründete manuelle **Handlungsempfehlungen** (*Tolerate*, *Invest*, *Migrate*, *Eliminate*) und revisionssichere Änderungshistorie
- **Lebenszyklus, Kosten & Nachfolge:** Lebenszyklus-Phasen mit getrennten Soll-, Ist- und EoL-Terminen, Betriebskosten in Workspace-Währung sowie validierte Ablöseketten (*Wird abgelöst durch* / *Ersatzlose Stilllegung*)
- **Technologiestandards:** Hersteller-Supportende und Standardstatus (*Freigegeben*, *Erprobung*, *Eingeschränkt*, *Ausgemustert*) an Infrastruktur- und Technologie-Elementen mit automatischer Ableitung betroffener Applikationen über Hosting- und Service-Ketten

### 3. Transformation, Zielbild & Synchronisationspunkte
- **Interaktive Roadmap:** SVG-Zeitleiste (12 Monate oder 3 Jahre) nach Abteilung oder Capability mit Lebenszyklus-Balken, Soll-/Ist-Abweichungen, EoL- und Supportende-Markern, Ablöselinien sowie PNG-/PDF-Export (A4/A3)
- **Zielbild & Architektur-Ausnahmen:** Plateau-Matrix und direkter Vergleich zweier Plateaus inkl. ArchiMate-Gaps sowie strukturierte Verwaltung befristeter Architektur-Ausnahmen
- **Synchronisationspunkte:** Plateauwechsel (`Ausgangsplateau → Zielplateau`) an ArchiMate-`Implementation Event`s mit Solltermin, abnahmeverantwortlicher Person und prüfbaren **Abnahmekriterien** inkl. teamübergreifender 1-Klick-Bestätigung

### 4. Auswirkung, Verantwortung & Qualität
- **Auswirkung:** Echtzeit-Berechnung von **Wirkungsbereich** und **Abhängigkeiten** bis zu 12 Hops nach ArchiMate-Weakest-Link-Ableitung (auch notations- und über Katalogreferenzen workspaceübergreifend) inkl. SLA-Ausfallzeit-Budget, Risiko-Kennzahlen und direkter **Hervorhebung** auf dem Canvas
- **Owner & Qualitätsscore:** persönliche **Owner** für Kernelemente und Views (mit inhaltlichem Schreibprivileg auch in fremden Abteilungs-Packages), transparenter **Qualitätsscore** (`0–100 %`, Ampel & klickbare Mängel-Chips), **Reviews** (*Als geprüft markieren*) und automatischer **7-Regel-Konsistenz-Check**

### 5. Mandanten, Föderierte Zusammenarbeit & Katalog
- **Mandanten-Cockpit & Eingang:** Startseite mit aggregierter Mandanten-**Übersicht** (Portfolio, Transformation, Risiken, Qualität + KI-Lagebericht), workspaceübergreifender Liste **Meine Entitäten** und persönlichem **Eingang** (Glocke für Erwähnungen, Thread-Antworten, offene Abnahmekriterien & überfällige Reviews)
- **Mandantenkatalog (Shared Core):** kontrollierte **Veröffentlichung** freigegebener Stammelemente (z. B. Kernsysteme, Services, Capabilities, Datenobjekte, Standards, Glossarbegriffe) und schreibgeschützte Übernahme als **Referenz** in andere Workspaces inkl. mandantenweitem Verwendungsnachweis
- **Föderierte Pflege & Echtzeit-Kollaboration:** Workspace-**Freigaben** für weitere Abteilungen, vererbte **Pflegehoheit** auf Package-Ebene, Rollen (*Bearbeiten*, *Kommentieren*, *Lesen*) mit Live-Rechteaktualisierung ohne Neuladen, Live-Präsenz sowie kontextbezogene **Kommentar-Threads** mit `@`-Erwähnungen und gebündelten E-Mail-Digests

### 6. KI-Assistenz & Integrierter MCP-Server
- **KI-Chat im Studio & auf Mandanten-Ebene:** integrierter KI-Assistent im rechten Inspector-Tab sowie mandantenweiter Chat auf der Startseite über alle lesbaren Workspaces – für Architekturfragen, Feld- und Portfoliopflege, Kommentare, interaktive **Entitäts-Karten** mit Direktaktionen sowie das **Erstellen und Erweitern von Views** inkl. Metamodell-Self-Repair, Canvas-Vorschau und **KI-Layout**
- **KI-Zielgruppen & Multi-Provider-Admin:** einstellbare Zielgruppe (*Geschäftsleitung*, *Fachbereich*, *Enterprise-Architektur*, *Lösungsarchitektur und Technik*, *Projektleitung*), wählbare Thinking-Stufen und verschlüsselte Verwaltung von **OpenAI**, **Anthropic** und **Google Gemini** direkt unter `/admin`
- **Streamable-HTTP-MCP-Server:** direkte Anbindung externer KI-Clients (Claude Desktop, Claude Code, Cursor, VS Code u. a.) über `/api/mcp` oder workspacegebunden über `/api/projects/{projectId}/mcp` per **Personal Access Token (PAT)** mit feingranularen Scopes (`read` / `comment` / `write`), zweistufiger Live-RBAC-Deckelung, Tool-Annotations (`readOnlyHint`) und kurzlebiger Browser-Export-Brücke (`get_view_export_link`)

### 7. Import, Export & Teilen
- **Offene Formate & Exporte:** atomarer JSON-Import und verlustfreier Round-Trip-Export (`ea-model-v1`, Draft 2020-12), vollständiger Mandanten-JSON-Import/-Export (`urbanist-tenant-v1`), hochauflösender PNG-, PDF- und CSV-Export sowie geschützte View-Kurzlinks (`/v/:shortCode`)

---

## Dokumentation im Repository

| Dokument | Inhalt |
| --- | --- |
| [`FEATURES.md`](FEATURES.md) | Vollständige Funktionsbeschreibung aller Bereiche, Workflows, Rollen und API-/MCP-Fähigkeiten |
| [`docs/informationsarchitektur.md`](docs/informationsarchitektur.md) | Aufbau der Oberfläche, globale Leiste, 6 Workspace-Bereiche (`⌥1`–`⌥6`) und Seitenstruktur |
| [`docs/json-import-schema.md`](docs/json-import-schema.md) | Dokumentation des JSON-Austauschformats `ea-model-v1` inkl. Validierungsregeln |
| [`schemas/ea-model-v1.schema.json`](schemas/ea-model-v1.schema.json) | Offizielles JSON Schema (Draft 2020-12) für Import und Round-Trip-Export |
| [`docs/glossar.md`](docs/glossar.md) | Verbindliches Glossar und Schreibweisen für Oberfläche, API-Meldungen und Dokumentation |

---

## Architektur & Technologie-Stack

| Schicht | Technologie | Aufgabe |
| --- | --- | --- |
| **Frontend** | Vue 3, TypeScript, Vite, Pinia, Vue Router, **Vue Flow**, **ELK.js** | Mandanten-Cockpit, Studio mit 6 Bereichen (*Modell*, *Portfolio*, *Transformation*, *Qualität*, *Kommentare*, *Einstellungen*), KI-Chat, Admin-Konsole |
| **Reverse Proxy** | Nginx 1.27 (Alpine) | Auslieferung der SPA (`/`), Proxy für REST-API (`/api/*`), MCP (`/api/mcp`) und SignalR WebSockets (`/hubs/*`) |
| **Backend** | ASP.NET Core (.NET 10), EF Core, **SignalR**, `JsonSchema.Net`, `Microsoft.Extensions.AI`, MailKit | REST-API, Streamable-HTTP-MCP-Server, JWT-/Refresh-Token-Auth & PATs, Mandanten-RBAC, JSON-Import/Export, KI-Pipeline, Transactional-Email-Outbox |
| **Datenbank** | PostgreSQL 19 (Alpine) | Persistente Datenhaltung mit EF-Core-Migrationen und benanntem Docker-Volume (`postgres_data`) |
| **Deployment** | Docker Compose | Entwicklungs-Setup (`docker-compose.yml` + Override) und gehärtetes Produktions-Setup (`docker-compose.prod.yml`) |

---

## Schnellstart (Lokal mit Docker Compose)

### Voraussetzungen
- Docker Desktop (oder Docker Engine + Docker Compose Plugin)

### Starten

```bash
docker compose up --build -d
```

Sobald alle Dienste gesund gestartet sind (über `docker-compose.override.yml` ausschliesslich lokal an `127.0.0.1` gebunden):
- **Web-Oberfläche:** [http://localhost:8080](http://localhost:8080)
- **Backend-API Healthcheck (direkt):** [http://localhost:5080/api/health](http://localhost:5080/api/health)
- **Backend-API Healthcheck (über Nginx):** [http://localhost:8080/api/health](http://localhost:8080/api/health)

Stoppen (Datenbank bleibt im Volume erhalten) bzw. vollständiger Reset:

```bash
docker compose down      # Stoppen
docker compose down -v   # Stoppen inkl. Datenbank-Reset
```

### Lokale Entwicklungs-Zugänge

Im Entwicklungsmodus (`docker-compose.override.yml` setzt `ASPNETCORE_ENVIRONMENT=Development`) legt das Backend beim ersten Start automatisch den **Standard-Mandanten** sowie Testkonten an:

| Rolle | Benutzer | E-Mail | Passwort |
| --- | --- | --- | --- |
| **Super Admin** | System Admin | `admin@example.com` | `Admin1234!` |
| **Bearbeiten** | Alice Weber | `alice@example.com` | `Demo1234!` |
| **Bearbeiten** | Bob Klein | `bob@example.com` | `Demo1234!` |

> **Tipps für lokales Testen:**
> - **Mehrere Sitzungen parallel:** Authentifizierungs-Tokens werden pro Browser-Tab in `sessionStorage` gehalten – so kannst du Echtzeit-Kollaboration und unterschiedliche Rollen bequem in mehreren Tabs desselben Browsers testen.
> - **Lokaler E-Mail-Versand:** Im Entwicklungsmodus schreibt die E-Mail-Outbox ausgehende Einladungen, Passwort-Resets und Kommentar-Digests als Dateien nach `/tmp/mail-drop` im Backend-Container (`EMAIL_TRANSPORT=File`).

---

## Produktions- und Staging-Deployment (Docker Compose)

Für den produktiven Betrieb und Staging-Instanzen werden explizit `docker-compose.yml` und `docker-compose.prod.yml` kombiniert (ohne `docker-compose.override.yml`):

1. `.env.example` kopieren und alle Platzhalter durch starke Zufallswerte ersetzen:

```bash
cp .env.example .env
chmod 600 .env
# Beispiel für starke Secrets:
openssl rand -base64 48
```

2. Pflichtwerte `POSTGRES_PASSWORD`, `JWT_SECRET` (mind. 32 Zeichen), `PUBLIC_ORIGIN`, `ADMIN_EMAIL`, `ADMIN_PASSWORD` sowie die gewünschten E-Mail-Variablen (`Smtp` oder `Scaleway`) in `.env` konfigurieren.
   > **Sicherheitshinweis:** Ausserhalb von `Development` und `Testing` (also insbesondere in `Production` und `Staging`) verweigert das Backend bewusst den Start, falls `JWT_SECRET` oder `ADMIN_PASSWORD` leer, zu kurz oder auf bekannten Entwicklungs-/Platzhalter-Werten belassen wurden. Demo-Konten werden nur im Modus `Development` automatisch angelegt.
   >
   > **Wiederhergestellte Datenbank (z. B. Produktions-Dump):** Das Admin-Konto behält seine bestehende E-Mail. Weicht `ADMIN_EMAIL` davon ab, startet das Backend trotzdem und warnt im Log; trage die E-Mail des vorhandenen Admin-Kontos in `.env` ein, um die Warnung zu beseitigen. Die Passwörter der vorhandenen Konten werden nie überschrieben.
   >
   > **KI-Anbieter einrichten:** API-Schlüssel und freigeschaltete Modelle für **OpenAI**, **Anthropic** und **Google Gemini** werden nicht in `.env`, sondern nach dem Start direkt in der Web-Administration (`/admin` → *KI-Anbieter & Modelle*) hinterlegt und mit AES-256-GCM verschlüsselt in PostgreSQL gespeichert.

3. Externes Reverse-Proxy-Netzwerk (falls noch nicht vorhanden) anlegen und Stack starten – ein vorgeschalteter Reverse Proxy terminiert HTTPS und leitet an `${FRONTEND_CONTAINER_NAME:-ea-tool-frontend}:80` weiter:

```bash
docker network create shared_network   # einmalig, sofern nicht bereits durch den Reverse Proxy angelegt
docker compose -f docker-compose.yml -f docker-compose.prod.yml up --build -d
```

> **Mehrere Instanzen auf demselben Host:** Setze pro Instanz eindeutige Werte für `COMPOSE_PROJECT_NAME` (trennt PostgreSQL-Volumes und interne Netzwerke) und `FRONTEND_CONTAINER_NAME` (eindeutiger Container-Name und DNS-Alias im `PROXY_NETWORK`, z. B. `urbanist-demo-frontend` und `urbanist-cas-frontend`).

---

## JSON-Import, Export & Beispielmodelle

Modellinhalte inkl. Views, Layout, Portfolio-Bewertungen, Lebenszyklusdaten, Architektur-Ausnahmen und Synchronisationspunkten lassen sich verlustfrei im Format `ea-model-v1` importieren und exportieren:

- **Workspace-Import:** über den Leerzustand im Explorer, unter *Einstellungen → Daten* oder per `POST /api/projects/{projectId}/import` (atomar in einen leeren Workspace)
- **Workspace-Export:** unter *Einstellungen → Daten*, über die Workspace-Karte oder per `GET /api/projects/{projectId}/export` (ab Rolle *Lesen*, ohne Kommentare oder Kontodaten)
- **Mandanten-Import & -Export (`urbanist-tenant-v1`):** vollständige Sicherung bzw. Wiederherstellung eines Mandanten inkl. Teams, Mitgliedschaften, Rollen, Freigaben und sämtlicher Workspaces durch Super-Admins unter `/admin`
- **Mitgelieferte Beispielmodelle (`samples/`):**
  - [`samples/novagrid-demo-projekt.v1.json`](samples/novagrid-demo-projekt.v1.json) – umfangreiches Enterprise-Architecture-Beispielmodell
  - [`samples/gasportfolio-example.v1.json`](samples/gasportfolio-example.v1.json) – ArchiMate + UML (Cross-Notation)
  - [`samples/uml251-showcase.v1.json`](samples/uml251-showcase.v1.json) – UML-Showcase über zentrale Struktur- und Verhaltensdiagrammtypen
  - [`samples/order-fulfillment-bpmn.v1.json`](samples/order-fulfillment-bpmn.v1.json) – BPMN-Kollaboration + ArchiMate

---

## Lokale Entwicklung (ohne Docker-App-Container)

### Voraussetzungen
- **.NET 10 SDK**
- **Node.js 20+** (empfohlen: Node 22)
- Laufende **PostgreSQL 19**-Instanz (z. B. `docker compose up -d postgres`)

### Backend & Frontend starten

```bash
# 1. Backend (Port 5080)
ASPNETCORE_ENVIRONMENT=Development \
ConnectionStrings__DefaultConnection="Host=localhost;Port=5432;Database=eatool;Username=eatool;Password=eatool_dev_password" \
dotnet run --project backend/src/EaTool.Api/EaTool.Api.csproj --urls http://localhost:5080

# 2. Frontend (neues Terminal, Port 5173)
npm --prefix frontend install
npm --prefix frontend run dev
```

Die Entwicklungsoberfläche ist anschliessend unter [http://localhost:5173](http://localhost:5173) erreichbar (Vite proxyt `/api` und `/hubs` automatisch an `:5080`).

### Datenbank-Migrationen (EF Core)

Schema-Änderungen für PostgreSQL werden über **EF-Core-Migrationen** (`backend/src/EaTool.Api/Migrations/`) versioniert. Beim Start führt das Backend ausstehende Migrationen automatisch unter einem PostgreSQL-Advisory-Lock aus (`Database__AutoMigrate=true`, Standard). Für manuelle Produktions-Deployments lässt sich die automatische Ausführung per `Database__AutoMigrate=false` deaktivieren und vorab ein idempotentes SQL-Skript erzeugen:

```bash
dotnet tool restore
dotnet ef migrations add <Name> --project backend/src/EaTool.Api
dotnet ef migrations script --idempotent --project backend/src/EaTool.Api -o migration.sql
```

### Tests, Typprüfung & Terminologie-Check

Die Backend-Integrationstests nutzen isolierte temporäre SQLite-Datenbanken sowie einen lokalen File-Mail-Drop und laufen ohne Docker oder laufendes PostgreSQL:

```bash
# Backend: vollständige Integrationstest-Suite (inkl. Migrations-Drift-Prüfung)
dotnet test backend/EaTool.sln

# Frontend: Unit-Tests (Vitest – Store-Merges & RBAC), Typecheck & Produktions-Build
npm --prefix frontend run test
npm --prefix frontend run typecheck
npm --prefix frontend run build

# Verbindliche Begriffe & Schweizer Rechtschreibung prüfen (siehe docs/glossar.md)
npm --prefix frontend run lint:terms
```

### End-to-End-Kollaborationstest (Playwright)

Alice und Bob melden sich in zwei getrennten Chromium-Sitzungen an und öffnen dieselbe View. Alice benennt ein Element im Inspector um; der Test prüft die Live-Übertragung auf Bobs Zeichenfläche sowie die Persistenz nach dem Neuladen.

Bei laufendem Docker aus dem Hauptverzeichnis starten:

```bash
cd frontend
npm ci
npx playwright install chromium --only-shell
npm run test:e2e
```

Für weitere Läufe genügt `npm --prefix frontend run test:e2e`. Das Skript baut den aktuellen Stand, startet einen isolierten Compose-Stack mit eigener PostgreSQL-Instanz auf einem freien lokalen Port und räumt Container sowie Testdatenbank anschliessend automatisch wieder auf. Bei einem Fehlschlag liegt der Playwright-Trace unter `frontend/test-results/`.

---

## Mandantenbetrieb, API-Zugriff & Datenbank-Upgrade

- **Mandanten-Kontext im Browser & per API:** Benutzer mit Mitgliedschaften in mehreren Mandanten wählen ihren aktiven Mandanten pro Browser-Tab in der Kopfleiste. REST-Clients rufen ihre Mandanten über `GET /api/tenants` ab und übergeben bei mehreren Mitgliedschaften den Header `X-Tenant-Id` (bei genau einer Mitgliedschaft wird dieser automatisch aufgelöst). MCP-Clients arbeiten im Mandanten, für den das persönliche Token (PAT) ausgestellt wurde.
- **In-place-Upgrade bestehender Instanzen:** Beim Update einer älteren Einzelmandanten-Datenbank ordnen die EF-Core-Migrationen vorhandene Teams, Workspaces, Teammitglieder und bestehende MCP-Tokens verlustfrei dem **Standard-Mandanten** zu; Konten, Passwörter, Modellinhalte und Kurzlinks bleiben vollständig erhalten. Vor dem Update Datenbank sichern, alte Instanz stoppen und neue Version mit `Database__AutoMigrate=true` starten (optional vorab testbar per `bash scripts/test-tenant-migration.sh`). Anschliessend kann unter `/admin` eine verantwortliche Person für den Standard-Mandanten benannt sowie jeder weitere Mandant mit eigenem Mandantenadministrator angelegt werden.
- **PostgreSQL-Upgrade (16 → 19):** `postgres:19-alpine` bindet das Docker-Volume neu unter `/var/lib/postgresql` ein (`PGDATA=/var/lib/postgresql/19/docker`) statt wie bisher unter `/var/lib/postgresql/data`. Bestehende PostgreSQL-16-Instanzen lassen sich deshalb nicht direkt über einen Image-Tausch auf demselben Volume hochziehen, sondern müssen per `pg_dump -Fc` gesichert, auf ein frisches Volume eingespielt (`pg_restore` ohne `--create` auf die Zieldatenbank plus `ANALYZE;`) und danach gestartet werden.

---

## Lizenz & Markenhinweise

Urbanist steht unter der **Elastic License 2.0 (ELv2)** – siehe [`LICENSE`](LICENSE).
Sie erlaubt die kostenlose Nutzung, Änderung und interne Selbst-Bereitstellung, untersagt jedoch insbesondere das Anbieten der Software als gehosteten oder gemanagten Dienst (SaaS) für Dritte.

Hinweise zu enthaltenen Open-Source-Bestandteilen und Drittlizenzen findest du in [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md).

> **Markenhinweis:** *ArchiMate®* ist eine eingetragene Marke von **The Open Group**. *OMG®*, *UML®* und *BPMN®* sind eingetragene Marken der **Object Management Group, Inc. (OMG)**. Urbanist ist ein unabhängiges Open-Code-Projekt und steht in keiner Verbindung zu The Open Group oder OMG.
