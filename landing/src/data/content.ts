// Alle sichtbaren Texte der Landing Page (Du-Anrede, Schweizer Rechtschreibung, Glossarbegriffe).

export const links = {
  github: 'https://github.com/w3p706/urbanist',
  cloneUrl: 'https://github.com/w3p706/urbanist.git',
  features: 'https://github.com/w3p706/urbanist/blob/main/FEATURES.md',
  license: 'https://github.com/w3p706/urbanist/blob/main/LICENSE',
  showcase: '#rundgang',
  start: '#starten',
};

export const meta = {
  title: 'Urbanist – Enterprise Architecture Studio',
  description:
    'Kollaboratives Enterprise-Architecture-Studio für ArchiMate, BPMN und UML mit Applikationsportfolio, Transformations-Roadmap und integriertem MCP-Server.',
};

export const nav = [
  { label: 'Rundgang', href: '#rundgang' },
  { label: 'Ausprobieren', href: '#starten' },
];

export type Hypothesis = {
  no: string;
  prefix: string;
  accent: string;
};

export const hero = {
  kicker: 'Enterprise Architecture Studio',
  hypotheses: [
    {
      no: '01',
      prefix: 'Was wäre, wenn KI',
      accent: 'dein Business versteht?',
    },
    {
      no: '02',
      prefix: 'Was wäre, wenn deine Teams',
      accent: 'die Architektur selbst pflegen?',
    },
    {
      no: '03',
      prefix: 'Was wäre, wenn Architektur',
      accent: 'nie mehr auf Folien veraltet?',
    },
    {
      no: '04',
      prefix: 'Was wäre, wenn du vor dem Release siehst,',
      accent: 'welcher Prozess ausfällt?',
    },
    {
      no: '05',
      prefix: 'Was wäre, wenn Portfolio und Roadmap',
      accent: 'aus demselben Modell leben?',
    },
  ] satisfies Hypothesis[],
  lead: 'Urbanist verbindet Modellierung in ArchiMate, BPMN und UML mit Applikationsportfolio, Transformations-Roadmap und einem integrierten MCP-Server – gemeinsam im Browser nutzbar und offen auf GitHub verfügbar.',
  note: 'Source available unter Elastic License 2.0 – mit Docker in fünf Minuten lokal startklar.',
  primary: 'Rundgang ansehen',
  primaryHref: '#rundgang',
  secondary: 'Lokal ausprobieren',
  secondaryHref: '#starten',
};

export type Fact = {
  title: string;
  detail: string;
};

export const facts: Fact[] = [
  { title: 'ArchiMate · BPMN · UML', detail: 'Notationsübergreifend modellieren' },
  { title: 'Applikationsportfolio', detail: 'TIME-Matrix, Kosten & Lebenszyklen' },
  { title: 'Echtzeit-Teamarbeit', detail: 'Live-Sync, Kommentare & Pflegehoheit' },
  { title: 'Transformation & Zielbild', detail: 'Roadmap, Plateaus & Übergänge' },
  { title: 'Auswirkung & Qualität', detail: 'Wirkungsbereich & Konsistenz-Check' },
  { title: 'KI-Chat & MCP-Server', detail: 'Eigene API-Keys (BYOK) & externe Agenten' },
];

export type ShowcaseItem = {
  id: string;
  no: string;
  tabLabel: string;
  title: string;
  lead: string;
  points: string[];
  scene: string;
  image: string;
  alt: string;
};

export const showcase = {
  kicker: 'Produkt-Rundgang · Beispielmodell WERO Finanzmanufaktur',
  title: 'Sieh dir Urbanist im Einsatz an.',
  lead: 'Sechs Ansichten aus einem durchgängigen Beispielmandanten mit drei verknüpften Workspaces, föderierten Teams und realen Abhängigkeiten.',
  items: [
    {
      id: 'cockpit',
      no: '01',
      tabLabel: 'Übersicht',
      title: 'Mandanten-Übersicht & Cockpit',
      lead: 'Auf der Startseite fliessen die Kennzahlen aller lesbaren Workspaces zusammen – umschaltbar zwischen Mandant, Abteilung und eigener Verantwortung.',
      points: [
        'Klickbare TIME-Matrix, Betriebskosten je Währung und Kosten im Risiko auf einen Blick.',
        'Aktionszentrum bündelt offene Abnahmekriterien und überfällige Reviews mit Direktsprung.',
        'KI-Lagebericht fasst den gewählten Bereich auf Knopfdruck in drei Stichpunkten zusammen.',
      ],
      scene: 'Ansicht „Übersicht“ über die drei WERO-Workspaces Kern-Repository, Crypto-4-All und All-2-Cloud.',
      image: '/screenshots/01-cockpit.png',
      alt: 'Screenshot der Mandanten-Übersicht in Urbanist mit TIME-Matrix, Betriebskosten, Transformationskennzahlen, Risiken, Qualität und Workspace-Tabelle.',
    },
    {
      id: 'studio',
      no: '02',
      tabLabel: 'Studio',
      title: 'Modellierung im 3-Spalten-Studio',
      lead: 'Semantisches Modell und visuelle Views sind strikt getrennt. Ein Element lässt sich beliebig oft platzieren, während mehrere Personen gleichzeitig live arbeiten.',
      points: [
        'Explorer links, interaktive Zeichenfläche in der Mitte und strukturierter Inspector rechts.',
        'Live-Präsenz oben rechts zeigt, wer gerade im Workspace oder in derselben View arbeitet.',
        'Pflegehoheit pro Package und persönlicher Owner schützen Kernstrukturen abteilungsübergreifend.',
      ],
      scene: 'View „V04 Application Cooperation & Integration“ im WERO Kern-Repository mit ausgewähltem Kernsystem und Live-Präsenz.',
      image: '/screenshots/02-studio.png',
      alt: 'Screenshot des 3-Spalten-Studios mit Modell-Explorer, ArchiMate-View, Live-Präsenz und Eigenschaften-Inspector.',
    },
    {
      id: 'portfolio',
      no: '03',
      tabLabel: 'Portfolio',
      title: 'Applikationsportfolio & TIME-Matrix',
      lead: 'Bewerte Applikationen direkt auf dem Architekturmodell fachlich und technisch – inklusive Handlungsempfehlung, Kritikalität und verknüpften Technologien.',
      points: [
        'Konfigurierbare Kriterien für fachliche und technische Eignung mit 2D-Portfoliomatrix.',
        'Soll- und Ist-Termine, EoL-Warnungen, Ablöse-Nachfolgen und Architektur-Ausnahmen pro Applikation.',
        'Abgeleitete Technologie-Risiken (z. B. auslaufender Herstellersupport) direkt in der Übersicht.',
      ],
      scene: 'Bereich Portfolio im WERO Kern-Repository mit bewerteten Applikationen, Kosten und Pflegebedarf.',
      image: '/screenshots/03-portfolio.png',
      alt: 'Screenshot des Bereichs Portfolio mit KPI-Karten, TIME-Matrix und nach Handlungsempfehlung gruppierter Applikationsliste.',
    },
    {
      id: 'transformation',
      no: '04',
      tabLabel: 'Transformation',
      title: 'Roadmap, Zielbild & Übergänge',
      lead: 'Der Bereich Transformation verbindet Lebenszyklen, Ablösungen und Synchronisationspunkte auf einer gemeinsamen Zeitachse – ohne doppelte Datenpflege.',
      points: [
        'SVG-Roadmap über 12 Monate oder 3 Jahre mit Phasenbalken, EoL-Markern und Nachfolge-Linien.',
        'Zielbild-Matrix und Plateau-Vergleich zeigen, welche Applikationen ins Zielbild wandern oder wegfallen.',
        'Synchronisationspunkte an Implementation Events verwalten prüfbare Abnahmekriterien per 1-Klick-Bestätigung.',
      ],
      scene: 'Transformations-Roadmap im WERO Kern-Repository mit geplanter Stilllegung von Legacy-Systemen und Nachfolgern.',
      image: '/screenshots/04-transformation.png',
      alt: 'Screenshot der Transformations-Roadmap mit Zeitachse, Applikations-Phasenbalken, EoL-Markern und Synchronisationspunkten.',
    },
    {
      id: 'impact',
      no: '05',
      tabLabel: 'Auswirkung',
      title: 'Auswirkung & Konsistenz-Check',
      lead: 'Mache vor einer Änderung sichtbar, welche Applikationen, Prozesse und Capabilities bis zu 12 Hops tief betroffen sind – inklusive Katalogreferenzen über Workspaces hinweg.',
      points: [
        'Wirkungsbereich und Abhängigkeiten nach ArchiMate-Ableitung (Weakest-Link-Prinzip) direkt auf der View hervorgehoben.',
        'Automatische Aggregation des jährlichen SLA-Ausfallbudgets und betroffener Betriebskosten.',
        '7-Regel-Konsistenz-Check erkennt Single Points of Failure, fehlende Owner und abgelaufene Technologien.',
      ],
      scene: 'View „V06 End-to-End Traceability“ im WERO Kern-Repository mit hervorgehobener Auswirkungskette ab Oracle Database 19c.',
      image: '/screenshots/05-impact.png',
      alt: 'Screenshot der Auswirkungsanalyse auf V06 mit hervorgehobener Kette von Technologie bis Motivation und SLA-Ausfallbudget.',
    },
    {
      id: 'ai-chat',
      no: '06',
      tabLabel: 'KI & MCP',
      title: 'Mandanten-KI-Chat & MCP-Server',
      lead: 'Frage über alle Workspaces hinweg direkt im Browser oder binde Claude Desktop, Cursor und VS Code per MCP-Server ans Live-Modell an.',
      points: [
        'Bring Your Own Key (BYOK): Hinterlege eigene API-Keys für OpenAI, Anthropic oder Google Gemini verschlüsselt im Admin-Bereich – ohne Lock-in und ohne KI-Aufschlag.',
        'Mandantenweiter KI-Chat ruft Live-Werkzeuge auf und liefert faktenbasierte Antworten über deine gesamte Architektur.',
        'Integrierter MCP-Server (/api/mcp) mit persönlichen Zugriffstokens (PAT), Scopes und Live-RBAC-Deckelung.',
      ],
      scene: 'Mandantenweiter KI-Chat über alle drei WERO-Workspaces mit Live-Tool-Aufrufen zur Transformationslage.',
      image: '/screenshots/06-ai-chat.png',
      alt: 'Screenshot des mandantenweiten KI-Chats in Urbanist mit Frage zur WERO-Transformation, Live-Tool-Aufrufen und strukturierter Auswertung.',
    },
  ] satisfies ShowcaseItem[],
};

export const getStarted = {
  kicker: 'Starten',
  title: 'Lokal testen oder selbst betreiben.',
  lead: 'Urbanist läuft komplett in Docker. Probiere das Studio in fünf Minuten lokal aus oder installiere es dauerhaft auf deinem eigenen Server.',
  tabs: {
    local: 'Lokal ausprobieren',
    install: 'Auf eigenem Server installieren',
  },
  trial: {
    intro: 'Mit Docker Compose startest du Frontend, Backend und PostgreSQL samt Testdaten lokal auf deinem Rechner – ohne Konto und ohne Cloud.',
    steps: [
      {
        title: 'Repository klonen',
        text: 'Hol dir den Quellcode von GitHub.',
        code: `git clone ${links.cloneUrl}\ncd urbanist`,
      },
      {
        title: 'Stack starten',
        text: 'Voraussetzung ist Docker Desktop oder Docker Engine mit Compose.',
        code: 'docker compose up --build -d',
      },
      {
        title: 'Studio öffnen',
        text: 'Rufe die Adresse im Browser auf und melde dich mit einem der Testkonten an.',
        code: 'http://localhost:8080',
      },
    ],
    accounts: {
      title: 'Testkonten im Entwicklungsmodus',
      note: 'Gelten nur lokal im Entwicklungsmodus. Tokens liegen pro Tab in sessionStorage – so kannst du mehrere Personen gleichzeitig in verschiedenen Tabs testen.',
      rows: [
        ['Super-Admin', 'admin@example.com', 'Admin1234!'],
        ['Bearbeiten', 'alice@example.com', 'Demo1234!'],
        ['Bearbeiten', 'bob@example.com', 'Demo1234!'],
      ],
    },
    hint: 'Zurücksetzen der lokalen Datenbank mit docker compose down -v.',
  },
  deploy: {
    intro: 'Für den produktiven Betrieb werden docker-compose.yml und docker-compose.prod.yml kombiniert. Deine Daten bleiben vollständig in deinem PostgreSQL-Volume.',
    requirements: [
      { title: 'Server', text: 'Linux-Host mit Docker Engine und Compose-Plugin.' },
      { title: 'Domain & TLS', text: 'Domain und Reverse Proxy für HTTPS inkl. WebSockets (/hubs).' },
      { title: 'E-Mail-Versand', text: 'SMTP-Zugang oder Scaleway Transactional Email für Einladungen.' },
    ],
    steps: [
      {
        title: 'Repository klonen und .env anlegen',
        text: 'Die Vorlage .env.example enthält alle benötigten Variablen. Schütze die .env-Datei direkt mit restriktiven Rechten.',
        code: `git clone ${links.cloneUrl}\ncd urbanist\ncp .env.example .env\nchmod 600 .env`,
      },
      {
        title: 'Starke Zufallswerte erzeugen',
        text: 'Erzeuge jeweils eigene Zufallswerte für Datenbank-Passwort, JWT-Signierschlüssel und Admin-Passwort.',
        code: 'openssl rand -base64 48',
      },
      {
        title: '.env ausfüllen',
        text: 'Trage die Werte in .env ein. Im Produktionsmodus startet das Backend bewusst nicht, solange JWT_SECRET oder ADMIN_PASSWORD leer, zu kurz oder Platzhalter sind. Testkonten werden nicht angelegt.',
        table: [
          ['POSTGRES_PASSWORD', 'Passwort der PostgreSQL-Datenbank'],
          ['JWT_SECRET', 'Signierschlüssel für Anmeldungen, mindestens 32 Zeichen'],
          ['PUBLIC_ORIGIN', 'Öffentliche URL, z. B. https://ea.example.com'],
          ['ADMIN_EMAIL, ADMIN_PASSWORD', 'Erster Super-Admin, wird beim ersten Start angelegt'],
          ['EMAIL_TRANSPORT & Zugangsdaten', 'Smtp, Scaleway oder File für Einladungen und Passwort-Reset'],
        ],
      },
      {
        title: 'Produktions-Stack starten',
        text: 'Der Produktiv-Stack nutzt ein gemeinsames Proxy-Netzwerk. Lege es einmalig an, falls es noch nicht existiert.',
        code: 'docker network create shared_network\ndocker compose -f docker-compose.yml -f docker-compose.prod.yml up --build -d',
      },
      {
        title: 'Reverse Proxy anbinden und prüfen',
        text: 'Leite deine Domain per HTTPS an ea-tool-frontend:80 weiter und reiche WebSockets für /hubs durch. Danach meldest du dich als Admin an und konfigurierst unter /admin Teams sowie bei Bedarf eigene KI-API-Keys.',
        code: 'curl https://ea.example.com/api/health',
      },
    ],
    extras: [
      {
        title: 'Mehrere Instanzen',
        text: 'Setze pro Instanz eigene Werte für COMPOSE_PROJECT_NAME und FRONTEND_CONTAINER_NAME, damit Volumes und Netzwerke getrennt bleiben.',
      },
      {
        title: 'Updates',
        text: 'Sichere zuerst die Datenbank, hole den neuen Stand und baue den Stack neu. Migrationen laufen beim Start automatisch.',
      },
      {
        title: 'Backup',
        text: 'Alle Modelldaten liegen im benannten Docker-Volume der PostgreSQL-Datenbank.',
      },
    ],
  },
};

export const footer = {
  note: 'Source available unter Elastic License 2.0 (ELv2)',
  links: [
    { label: 'GitHub', href: links.github },
    { label: 'Funktionsübersicht', href: links.features },
    { label: 'Lizenz (ELv2)', href: links.license },
  ],
  trademark:
    'ArchiMate® ist eine eingetragene Marke von The Open Group. OMG®, UML® und BPMN® sind eingetragene Marken der Object Management Group, Inc. Urbanist ist ein unabhängiges Projekt ohne Verbindung zu The Open Group oder OMG.',
};
