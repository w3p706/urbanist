# JSON-Import- & Export-Schema (`ea-model-v1`)

Diese Dokumentation beschreibt das versionierte JSON-Austauschformat fuer den Import und Export kompletter Enterprise-Architecture-Modelle (ArchiMate, UML & BPMN 2.0.2) in Urbanist.

- **JSON Schema Datei:** `schemas/ea-model-v1.schema.json` (JSON Schema Draft 2020-12)
- **Beispieldateien:** `samples/gasportfolio-example.v1.json` (ArchiMate + UML), `samples/uml251-showcase.v1.json` (OMG UML 2.5.1 Showcase) und `samples/order-fulfillment-bpmn.v1.json` (OMG BPMN 2.0.2 Kollaboration + ArchiMate)
- **Import-Endpunkt:** `POST /api/projects/{projectId}/import` (`Content-Type: application/json`, Rolle `Editor`)
- **Export-Endpunkt:** `GET /api/projects/{projectId}/export` (`Accept: application/json`, ab Rolle `Viewer`, liefert eine schema-konforme `.v1.json`-Datei fuer verlustfreien Round-Trip-Import)

---

## 1. Versionierungsrichtlinie

Das Top-Level-Feld `schemaVersion` ist verpflichtend und muss exakt `"1.0"` sein.

- **Patch-/Minor-Erweiterungen** innerhalb von `1.x` bleiben abwaertskompatibel (nur optionale Felder mit Default-Werten).
- **Breaking Changes** (umbenannte Felder, neue Pflichtfelder, entfernte Enum-Werte) erhoehen die Hauptversion (`"2.0"`) und erhalten eine eigene Schema-Datei (`ea-model-v2.schema.json`).
- Unbekannte Felder sind nicht erlaubt (`additionalProperties: false`), damit Tippfehler in Export-Skripten sofort erkannt werden.

---

## 2. Grundprinzip: Semantik vs. Diagrammdarstellung

Das Format trennt strikt zwischen:

1. **Semantischem Modell** (`modelRoots`, `packages`, `elements`, `relationships`): Jedes Architekturelement und jede Beziehung existiert exakt einmal mit einer eindeutigen UUID.
2. **Diagrammsichten** (`views`, `nodes`, `edges`): Eine Sicht platziert semantische Elemente ueber `ViewNode.elementId` an frei waehlbaren `(x, y, width, height)`-Koordinaten. Dasselbe Element kann in beliebig vielen Sichten vorkommen, und eine Sicht darf Elemente aus verschiedenen Modellen (`modelRoots`) und Paketen (`packages`) kombinieren.

Alle im JSON enthaltenen UUIDs werden beim Import **unveraendert uebernommen**, sofern sie noch nicht in der Datenbank belegt sind. Bei einem erneuten Import derselben Datei in einen weiteren Workspace werden kollidierende UUIDs konsistent neu zugeordnet (Remapping).

---

## 3. Top-Level-Struktur

| Feld | Typ | Pflicht | Beschreibung |
| --- | --- | --- | --- |
| `schemaVersion` | `string` (`"1.0"`) | Ja | Schema-Version |
| `metadata` | `object` | Nein | Optionale Herkunftsdaten (`sourceSystem`, `exportedAt` ISO-8601, `description`) |
| `modelRoots` | `ModelRoot[]` | Ja | Top-Level-Modelle (z. B. ArchiMate- und UML-Modelle) |
| `packages` | `Package[]` | Ja | Paket-Hierarchie innerhalb der `modelRoots` |
| `elements` | `Element[]` | Ja | Semantische ArchiMate- und UML-Elemente |
| `relationships` | `Relationship[]` | Ja | Semantische Beziehungen zwischen Elementen (auch modell- und notationsuebergreifend) |
| `views` | `View[]` | Ja | Diagrammsichten inklusive platzierter Knoten (`nodes`) und Kanten (`edges`) |
| `applicationPortfolio` | `object \| null` | Nein | Applikationsportfolio-Bewertung (siehe Abschnitt 8) |
| `synchronizationPoints` | `SynchronizationPoint[] \| null` | Nein | Synchronisationspunkte an `ArchiMate_ImplementationEvent`-Elementen (siehe Abschnitt 9) |
| `capabilityPortfolio` | `object \| null` | Nein | Capability-Portfolio-Bewertung und Zielbild-Entscheide (siehe Abschnitt 10) |

---

## 4. Entitaeten & Felder

### 4.1 `modelRoots[]`

| Feld | Typ | Pflicht | Beschreibung |
| --- | --- | --- | --- |
| `id` | UUID (`string`) | Ja | Eindeutige Modell-ID |
| `name` | `string` (min. 1 Zeichen) | Ja | Anzeigename des Modells |
| `notation` | `ModelNotation` | Ja | `"ArchiMate"`, `"UML"`, `"BPMN"` oder `"Mixed"` |
| `sortOrder` | `integer` | Nein | Sortierreihenfolge (Standard: `0`) |

### 4.2 `packages[]`

| Feld | Typ | Pflicht | Beschreibung |
| --- | --- | --- | --- |
| `id` | UUID (`string`) | Ja | Eindeutige Paket-ID |
| `modelRootId` | UUID (`string`) | Ja | Referenz auf `modelRoots[].id` |
| `parentPackageId` | UUID oder `null` | Nein | Uebergeordnetes Paket im selben `modelRootId` (Standard: `null`) |
| `name` | `string` (min. 1 Zeichen) | Ja | Paketname |
| `description` | `string` | Nein | Beschreibung (Standard: `""`) |
| `sortOrder` | `integer` | Nein | Sortierreihenfolge (Standard: `0`) |

### 4.3 `elements[]`

| Feld | Typ | Pflicht | Beschreibung |
| --- | --- | --- | --- |
| `id` | UUID (`string`) | Ja | Eindeutige Element-ID |
| `packageId` | UUID (`string`) | Ja | Heimatpaket (`packages[].id`) |
| `elementType` | `ElementType` | Ja | Erlaubter ArchiMate- oder UML-Typ |
| `title` | `string` (min. 1 Zeichen) | Ja | Anzeigename/Titel des Elements |
| `alias` | `string` | Nein | Kurzname/Alias (Standard: `""`) |
| `description` | `string` | Nein | Ausfuehrliche Beschreibung (Standard: `""`) |
| `notes` | `string` | Nein | Optionale Markdown-Notizen zur Komponente / zum Element (Standard: `""`) |
| `tags` | `Array<{ key, value }>` | Nein | Schluessel-Wert-Metadaten (`key` min. 1 Zeichen, Standard: `[]`) |
| `stereotype` | `string` (max. 100) oder `null` | Nein | Optionaler UML-Stereotyp (z. B. `"«entity»"`, `"«service»"`) |
| `attributes` | `string[]` (max. 100 Eintraege, je max. 300 Zeichen) oder `null` | Nein | Optionale UML-Compartment-Zeilen (Attribute, Literale, Slots, Extension Points, Operanden) |
| `operations` | `string[]` (max. 100 Eintraege, je max. 300 Zeichen) oder `null` | Nein | Optionale UML-Compartment-Zeilen (Operationen, interne Zustandsaktivitaeten) |
| `bpmnEventDefinition` | `string \| null` | Nein | BPMN 2.0.2 Event-Trigger (`None`, `Message`, `Timer`, `Error`, `Escalation`, `Cancel`, `Compensation`, `Conditional`, `Link`, `Signal`, `Terminate`, `Multiple`, `ParallelMultiple`) |
| `bpmnIsInterrupting` | `boolean \| null` | Nein | BPMN Interrupting-Flag fuer `BPMN_StartEvent` (Event Sub-Process) und `BPMN_BoundaryEvent` |
| `bpmnLoopCharacteristic` | `string \| null` | Nein | BPMN Activity-Marker (`None`, `StandardLoop`, `MultiInstanceParallel`, `MultiInstanceSequential`) |
| `bpmnIsForCompensation` | `boolean \| null` | Nein | BPMN Compensation-Activity-Marker |
| `bpmnIsAdHoc` | `boolean \| null` | Nein | BPMN Ad-Hoc-SubProcess-Marker (`~`) |
| `bpmnIsExpanded` | `boolean \| null` | Nein | BPMN Expanded/Collapsed-Zustand fuer Sub-Process & Pool (White-Box vs. Black-Box) |
| `bpmnIsCollection` | `boolean \| null` | Nein | BPMN Collection-Marker (`|||`) fuer DataObject/Input/Output |
| `bpmnDataState` | `string` (max. 100) oder `null` | Nein | BPMN Data-State (z. B. `"geprueft"`) |
| `vendorSupportEndDate` | `YYYY-MM-DD` oder `null` | Nein | Hersteller-Supportende (nur fuer `ArchiMate_SystemSoftware`, `ArchiMate_Node` und `ArchiMate_TechnologyService`) |
| `technologyStandardStatus` | `string \| null` | Nein | Technologie-Standardstatus (`"Approved"`, `"Trial"`, `"Restricted"`, `"Retired"`, nur fuer `SystemSoftware`, `Node`, `TechnologyService`) |
| `technologyAnnualCost` | `number (>= 0) \| null` | Nein | Jaehrliche Betriebskosten des Technologieelements in der Workspace-Waehrung (`applicationPortfolio.config.currencyCode`, nur fuer `ArchiMate_SystemSoftware`, `ArchiMate_Node` und `ArchiMate_TechnologyService`). Wird beim Anzeigen gleichmaessig auf die nutzenden, nicht ausgemusterten Applikationen umgelegt (nicht im Export gespeichert, immer neu berechnet) |
| `lastReviewedAt` | `YYYY-MM-DD` oder `null` | Nein | Datum der letzten bestaetigten Modellpruefung (unabhaengig von normalen Aenderungen und TIME-Bewertungen) |
| `dataGovernance` | `object` oder `null` | Nein | Datenangaben, nur fuer `ArchiMate_BusinessObject` und `ArchiMate_DataObject` (siehe Abschnitt 11) |

### 4.4 `relationships[]`

| Feld | Typ | Pflicht | Beschreibung |
| --- | --- | --- | --- |
| `id` | UUID (`string`) | Ja | Eindeutige Beziehungs-ID |
| `sourceElementId` | UUID (`string`) | Ja | Quellelement (`elements[].id`) |
| `targetElementId` | UUID (`string`) | Ja | Zielelement (`elements[].id`) |
| `relationshipType` | `RelationshipType` | Ja | Erlaubter ArchiMate-3.2- oder UML-2.5.1-Beziehungstyp |
| `name` | `string` | Nein | Beschriftung der Beziehung (Standard: `""`) |
| `description` | `string` | Nein | Beschreibung (Standard: `""`) |
| `accessType` | `AccessType` oder `null` | Nein | Nur fuer `Access`: `"Access"`, `"Read"`, `"Write"`, `"ReadWrite"` |
| `influenceModifier` | `string` (max. 20) oder `null` | Nein | Nur fuer `Influence`: z. B. `"+"`, `"++"`, `"-"` |
| `isDirected` | `boolean` oder `null` | Nein | Nur fuer `Association`: gerichtete bzw. navigierbare Assoziation |
| `sourceMultiplicity` | `string` (max. 40) oder `null` | Nein | UML-Quell-Multiplizitaet (fuer `Association`, `Aggregation`, `Composition`, `Connector`, `CommunicationPath`) |
| `targetMultiplicity` | `string` (max. 40) oder `null` | Nein | UML-Ziel-Multiplizitaet (fuer multiplizitaetsfaehige UML-Beziehungen) |
| `sourceRole` | `string` (max. 100) oder `null` | Nein | UML-Rollenname am Quellende |
| `targetRole` | `string` (max. 100) oder `null` | Nein | UML-Rollenname am Zielende |
| `stereotype` | `string` (max. 100) oder `null` | Nein | Optionaler UML-Beziehungs-Stereotyp (z. B. `"«call»"`, `"«instantiate»"`) |
| `isDefaultFlow` | `boolean` oder `null` | Nein | Nur fuer BPMN `SequenceFlow`: Standardfluss (`/`) |
| `conditionExpression` | `string` (max. 500) oder `null` | Nein | Nur fuer BPMN `SequenceFlow`: Bedingungsausdruck (`◇`) |
| `crudFlags` | `string` oder `null` | Nein | Nur fuer `Access`: CRUD-Semantik als Teilmenge von `"CRUD"` in dieser Reihenfolge (z. B. `"CRU"`, `"R"`). Ohne Angabe wird sie aus `accessType` abgeleitet (`Read` → `R`, `Write` → `CU`, `ReadWrite` → `CRU`); `D` wird nie abgeleitet |
| `isSystemOfRecord` | `boolean` | Nein | Nur fuer `Access`: markiert die Applikation als fuehrende Quelle des Datenobjekts (Standard: `false`) |

### 4.5 `views[]`

| Feld | Typ | Pflicht | Beschreibung |
| --- | --- | --- | --- |
| `id` | UUID (`string`) | Ja | Eindeutige Sicht-ID |
| `packageId` | UUID (`string`) | Ja | Paket der Sicht (`packages[].id`) |
| `name` | `string` (min. 1 Zeichen) | Ja | Name der Sicht |
| `viewType` | `ViewType` | Ja | Einer der 7 ArchiMate-3.2-Viewpoints, 14 UML-2.5.1-Diagrammtypen oder 2 BPMN-2.0.2-Diagrammtypen (`BpmnProcess`, `BpmnCollaboration`) |
| `description` | `string` | Nein | Beschreibung (Standard: `""`) |
| `status` | `string` | Nein | Optionaler Reifegrad-Status (`"Draft"`, `"InReview"`, `"Approved"`, `"Deprecated"`, Standard: `"Draft"`) |
| `isLocked` | `boolean` | Nein | Optionaler Schreibschutz der Sicht (Standard: `false`) |
| `nodes` | `ViewNode[]` | Ja | Platzierte Elemente in dieser Sicht |
| `edges` | `ViewEdge[]` | Ja | Dargestellte Beziehungen in dieser Sicht |

#### `views[].nodes[]`

| Feld | Typ | Pflicht | Beschreibung |
| --- | --- | --- | --- |
| `id` | UUID (`string`) | Ja | Eindeutige Knoten-ID |
| `elementId` | UUID (`string`) | Ja | Referenz auf `elements[].id` |
| `parentNodeId` | UUID oder `null` | Nein | Optionaler Eltern-Knoten in derselben Sicht (echtes Parent-Child-Containment fuer BPMN Pools, Lanes, Sub-Prozesse, Boundary Events); `(x, y)` sind dann relativ zum Parent |
| `x` | `number` | Ja | X-Koordinate auf dem Canvas (bzw. relativ zum `parentNodeId`) |
| `y` | `number` | Ja | Y-Koordinate auf dem Canvas |
| `width` | `number` (`> 0`) | Ja | Breite in Pixeln |
| `height` | `number` (`> 0`) | Ja | Hoehe in Pixeln |

#### `views[].edges[]`

| Feld | Typ | Pflicht | Beschreibung |
| --- | --- | --- | --- |
| `id` | UUID (`string`) | Ja | Eindeutige Kanten-ID |
| `relationshipId` | UUID (`string`) | Ja | Referenz auf `relationships[].id` |
| `sourceNodeId` | UUID (`string`) | Ja | Quellknoten in `views[].nodes[]` |
| `targetNodeId` | UUID (`string`) | Ja | Zielknoten in `views[].nodes[]` |

---

## 5. Erlaubte Enum-Werte

Die vollstaendige, normative Enum-Liste ist in `schemas/ea-model-v1.schema.json` definiert:

- **`ModelNotation`**: `"ArchiMate"`, `"UML"`, `"Mixed"`
- **`ElementType` (112 Typen gesamt)**:
  - **ArchiMate 3.2 (60 Typen)**: alle Elemente aus Strategy, Business, Application, Technology/Physical, Motivation, Implementation & Migration sowie Composite (`ArchiMate_*`).
  - **OMG UML 2.5.1 (52 Typen)**:
    - *Class & Structure (10)*: `UML_Class`, `UML_AbstractClass`, `UML_Interface`, `UML_Enumeration`, `UML_DataType`, `UML_PrimitiveType`, `UML_Signal`, `UML_AssociationClass`, `UML_Object`, `UML_Collaboration`
    - *Component & Composite (5)*: `UML_Component`, `UML_Port`, `UML_Part`, `UML_Subsystem`, `UML_InformationItem`
    - *Deployment (5)*: `UML_Node`, `UML_Device`, `UML_ExecutionEnvironment`, `UML_Artifact`, `UML_DeploymentSpecification`
    - *Package & Profile (5)*: `UML_Package`, `UML_Model`, `UML_Profile`, `UML_Stereotype`, `UML_Metaclass`
    - *Use Case (3)*: `UML_Actor`, `UML_UseCase`, `UML_SystemBoundary`
    - *Activity (9)*: `UML_Activity`, `UML_Action`, `UML_InitialNode`, `UML_ActivityFinalNode`, `UML_FlowFinalNode`, `UML_DecisionMergeNode`, `UML_ForkJoinNode`, `UML_ObjectNode`, `UML_ActivityPartition`
    - *State Machine (6)*: `UML_StateMachine`, `UML_State`, `UML_InitialPseudostate`, `UML_FinalState`, `UML_ChoicePseudostate`, `UML_HistoryPseudostate`
    - *Interaction / Sequence / Timing (7)*: `UML_Interaction`, `UML_Lifeline`, `UML_ExecutionSpecification`, `UML_CombinedFragment`, `UML_InteractionUse`, `UML_StateInvariant`, `UML_DurationConstraint`
    - *Common / Annotation (2)*: `UML_Note`, `UML_Constraint`
- **`RelationshipType` (37 Typen gesamt)**:
  - *ArchiMate 3.2 & gemeinsam genutzt (11)*: `Composition`, `Aggregation`, `Assignment`, `Realization`, `Serving`, `Access`, `Influence`, `Association`, `Triggering`, `Flow`, `Specialization`
  - *UML 2.5.1 (26 zusaetzlich)*: `Dependency`, `Trace`, `Generalization`, `InterfaceRealization`, `Usage`, `Abstraction`, `Substitution`, `Connector`, `CommunicationPath`, `Deployment`, `Manifestation`, `PackageImport`, `PackageMerge`, `ProfileApplication`, `Extension`, `Include`, `Extend`, `ControlFlow`, `ObjectFlow`, `Transition`, `SyncMessage`, `AsyncMessage`, `ReplyMessage`, `CreateMessage`, `DestroyMessage`, `Anchor`
- **`ViewType` (21 Typen gesamt)**:
  - *ArchiMate 3.2 (7)*: `ArchiMateLayered`, `ArchiMateApplication`, `ArchiMateBusiness`, `ArchiMateTechnology`, `ArchiMateStrategy`, `ArchiMateMotivation`, `ArchiMateImplementationMigration`
  - *UML 2.5.1 Struktur (7)*: `UmlClass`, `UmlObject`, `UmlComponent`, `UmlCompositeStructure`, `UmlDeployment`, `UmlPackage`, `UmlProfile`
  - *UML 2.5.1 Verhalten (7)*: `UmlUseCase`, `UmlActivity`, `UmlStateMachine`, `UmlSequence`, `UmlCommunication`, `UmlInteractionOverview`, `UmlTiming`

---

## 6. Validierungsregeln & Fehlerformat

Der Import laeuft in drei Stufen ab und speichert die Daten nur dann, wenn alle Pruefungen erfolgreich sind (atomare Datenbanktransaktion – im Fehlerfall erfolgt ein vollstaendiges Rollback):

1. **Workspace-Vorbedingung (`409 Conflict`):** Der Ziel-Workspace muss vollstaendig leer sein (keine `modelRoots`, `packages`, `elements`, `relationships` oder `views`).
2. **JSON-Schema-Validierung (`400 Bad Request`):** Pruefung gegen `schemas/ea-model-v1.schema.json` (Draft 2020-12), inklusive strikter UUID-Pruefung und Enum-Pruefung.
3. **Semantische & referenzielle Integritaet (`400 Bad Request`):** Es werden alle Fehler gesammelt (kein Abbruch beim ersten Fehler):
   - Keine doppelten UUIDs innerhalb oder ueber Entitaets-Collections hinweg.
   - `packages[].modelRootId` existiert in `modelRoots`.
   - `packages[].parentPackageId` (falls gesetzt) existiert in `packages`, gehoert zum selben `modelRootId` und bildet keinen Zyklus.
   - `elements[].packageId` existiert in `packages`.
   - `relationships[].sourceElementId` und `targetElementId` existieren in `elements`.
   - `views[].packageId` existiert in `packages`.
   - `views[].nodes[].elementId` existiert in `elements`.
   - `views[].edges[].relationshipId` existiert in `relationships`.
   - `views[].edges[].sourceNodeId` und `targetNodeId` existieren in den `nodes` derselben Sicht **und** deren `elementId`s stimmen mit `sourceElementId` / `targetElementId` der referenzierten Beziehung ueberein.

### Fehlerantwort-Struktur

```json
{
  "message": "Import validation failed.",
  "errors": [
    {
      "jsonPath": "$.views[0].nodes[1].elementId",
      "entityId": "60000000-0000-4000-8000-000000000002",
      "message": "Referenced elementId '99999999-0000-4000-8000-000000000099' does not exist in elements."
    }
  ]
}
```

---

## 7. Hinweise fuer externe Exporte aus Sparx EA (SQLite / `.qea` / `.qeax`)

Wenn bestehende Modelle aus einer Sparx Enterprise Architect SQLite-Datenbank (`.qea`/`.qeax`) in dieses Format ueberfuehrt werden, empfiehlt sich folgendes Tabellen-Mapping:

| Sparx EA Tabelle | Ziel-Collection | Zuordnung & Hinweise |
| --- | --- | --- |
| `t_package` (`Parent_ID = 0`) | `modelRoots` | `ea_guid` (ohne `{}`) -> `id`, `Name` -> `name`, `TPos` -> `sortOrder`. |
| `t_package` (`Parent_ID > 0`) | `packages` | `ea_guid` -> `id`, rekursive Zuordnung zu `modelRootId` und `parentPackageId`, `Notes` -> `description`. |
| `t_object` | `elements` | `ea_guid` -> `id`, `Package_ID` -> `packageId`, `Name` -> `title`, `Alias` -> `alias`, `Note` -> `description`. Mapping von `Object_Type` + `Stereotype` (z. B. `ArchiMate_ApplicationComponent`, `Component`, `Interface`) auf `ElementType`. |
| `t_objectproperties` | `elements[].tags` | `Property` -> `key`, `Value` -> `value` (gruppiert ueber `Object_ID`). |
| `t_connector` | `relationships` | `ea_guid` -> `id`, `Start_Object_ID` -> `sourceElementId`, `End_Object_ID` -> `targetElementId`, `Connector_Type`/`Stereotype` -> `relationshipType`, `Name` -> `name`. |
| `t_diagram` | `views` | `ea_guid` -> `id`, `Package_ID` -> `packageId`, `Name` -> `name`, `Diagram_Type`/`StyleEx` -> `viewType`. |
| `t_diagramobjects` | `views[].nodes` | Neue deterministische UUID (z. B. UUIDv5 aus `Diagram_ID` + `Instance_ID`) -> `id`, `Object_ID` -> `elementId`, `RectLeft` -> `x`, `-RectTop` -> `y`, `RectRight - RectLeft` -> `width`, `RectTop - RectBottom` -> `height`. |
| `t_diagramlinks` | `views[].edges` | Nur sichtbare Links (`Hidden = 0`); `ConnectorID` -> `relationshipId`, Zuordnung von `sourceNodeId` / `targetNodeId` ueber die Knoten derselben Sicht. |

**Wichtig:** Sparx EA speichert GUIDs in geschweiften Klammern (`{xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx}`). Vor dem Schreiben in JSON muessen die geschweiften Klammern entfernt werden, und in `t_diagramobjects` liegt der Y-Ursprung haeufig im negativen Bereich (`RectTop > RectBottom`), sodass fuer `y` typischerweise `-RectTop` bzw. eine Verschiebung in den positiven Koordinatenraum verwendet werden sollte.

---

## 8. Optionaler Block `applicationPortfolio` (Abwärtskompatibel in `v1.0`)

Seit Einführung der Applikationsportfolio-Bewertung und Datenpflege unterstützt `ea-model-v1.schema.json` ein optionales Top-Level-Objekt `applicationPortfolio` für den verlustfreien Round-Trip von Bewertungskonfiguration, Applikationsbewertungen, Zielbildstatus und Architektur-Ausnahmen:

- `applicationPortfolio.config`: Schwellenwerte (`businessThreshold`, `technicalThreshold` in `[1.0, 5.0]`), Kategorienstile (`invest`, `migrate`, `sustain`, `retire` mit `label`, `bgColor`, `pointColor`), Standard-Kodierungen (`defaultSizeProperty`, `defaultColorProperty`, `visibleProperties`), Währung (`currencyCode`), Bewertungsintervall (`reviewIntervalMonths`), optionales aktives Zielbild-Plateau (`activePlateauElementId`, muss auf ein `ArchiMate_Plateau` in `elements[]` verweisen) sowie Kriterien (`criteria[]` mit `id`, `dimension`, `name`, `description`, `weight >= 0`, `sortOrder`).
- `applicationPortfolio.assessments[]`: Angaben je `ArchiMate_ApplicationComponent`:
  - Bewertungen: `elementId`, `scores[]` (`criterionId`, `score` in `1..5`), optionale `manualRecommendation` + Pflichtfeld `manualJustification`, `lastAssessedAt`.
  - Typisierte Zusatzattribute: `annualOperatingCost`, `businessCriticality`, `lifecycleStatus`, `organizationalUnit`, `applicationCategory`, `owner`, `endOfLifeDate` (`YYYY-MM-DD`), `actualIntroductionDate` (`YYYY-MM-DD`), `actualRetirementDate` (`YYYY-MM-DD`).
  - Plantermine (Soll, optional, `YYYY-MM-DD` oder `null`): `plannedIntroductionStartDate`, `plannedGoLiveDate`, `plannedPhaseOutStartDate`, `plannedRetirementDate`. Gesetzte Plantermine müssen in dieser Reihenfolge chronologisch sein (gleicher Kalendertag erlaubt); `endOfLifeDate` und die Ist-Termine sind davon unabhängig.
  - Nachfolge: `retiredWithoutSuccessor` (`boolean`, Default `false` = «Nachfolge offen»; `true` = «Ersatzlose Stilllegung») und `successors[]` («Wird abgelöst durch») mit optionaler `id` (UUID), Pflichtfeld `successorElementId` (`ArchiMate_ApplicationComponent` in `elements[]`) und optionalem `scope` («Übernommener Aufgabenbereich», max. 500 Zeichen). Abgelehnt werden Selbstverweise, doppelte Nachfolger, `retiredWithoutSuccessor = true` zusammen mit Nachfolgern sowie Zyklen über alle importierten Zuordnungen (der Nachfolgegraph muss zyklenfrei sein). «Löst ab» wird nicht exportiert, sondern aus den Zuordnungen der Vorgänger abgeleitet. Ältere Dateien ohne diese Felder bleiben gültig.
  - `owner` (Freitext, max. 200 Zeichen): Beim Import wird der Wert einem aktiven Mitglied des Ziel-Workspaces zugeordnet, sofern er eindeutig dessen E-Mail-Adresse oder Anzeigename entspricht (setzt dann den persönlichen Owner `OwnerUserId` des Elements). Nicht zuordenbare Werte bleiben als Hinweis erhalten. Der Export schreibt den Anzeigenamen des persönlichen Owners.
  - Zielbildstatus (`plateauStatuses[]`): Einträge mit `plateauElementId` (`ArchiMate_Plateau` in `elements[]`) und `targetStatus` (`"InTarget"`, `"Transition"`, `"OutOfTarget"`).
  - Architektur-Ausnahmen (`exceptions[]`): Mehrere Datensätze pro Applikation mit optionaler `id` (UUID), `title` (1–200 Zeichen), `rationale` (1–2000 Zeichen), optionalem `expiresAt` (`YYYY-MM-DD`), optionalem `linkedElementId` (`ArchiMate_Constraint` oder `ArchiMate_Assessment` in `elements[]`) und optionalem `closedAt` (`YYYY-MM-DD`).
- Technologie- und Modellreview-Daten liegen direkt an `elements[]` (`vendorSupportEndDate`, `technologyStandardStatus`, `technologyAnnualCost`, `lastReviewedAt`). Die Umlage der Technologiekosten auf Applikationen ist abgeleitet und gehört nicht zum Importformat; `technologyAnnualCost` an einem anderen Elementtyp wird mit einem Importfehler abgelehnt.
- Bestehende `v1.0`-Dateien ohne diese optionalen Felder bleiben vollständig kompatibel. Beim Mehrfachimport in derselben Instanz werden `criterionId`, `elementId`, `activePlateauElementId`, `plateauElementId`, `exception.id` und `linkedElementId` konsistent neu gemappt.

---

## 9. Optionaler Block `synchronizationPoints` (Abwärtskompatibel in `v1.0`)

Synchronisationspunkte dokumentieren an einem `ArchiMate_ImplementationEvent` einen Plateauwechsel samt Abnahmekriterien. Der Block wird beim Export weggelassen, wenn der Workspace keine Synchronisationspunkte enthält.

| Feld | Typ | Pflicht | Beschreibung |
| --- | --- | --- | --- |
| `id` | `uuid \| null` | Nein | Optionale stabile ID |
| `elementId` | `uuid` | Ja | `ArchiMate_ImplementationEvent` in `elements[]` (höchstens ein Synchronisationspunkt je Event) |
| `sourcePlateauElementId` | `uuid` | Ja | Ausgangsplateau (`ArchiMate_Plateau` in `elements[]`) |
| `targetPlateauElementId` | `uuid` | Ja | Zielplateau (`ArchiMate_Plateau`, ungleich `sourcePlateauElementId`) |
| `targetDate` | `YYYY-MM-DD \| null` | Nein | Solltermin |
| `approver` | `string \| null` (max. 200) | Nein | Freigabeverantwortliche Person. Export: Anzeigename des Workspace-Mitglieds oder Freitext. Import: eindeutiger Treffer auf Anzeigename/E-Mail eines aktiven Mitglieds des Ziel-Workspaces, sonst Freitext |
| `criteria[]` | `SynchronizationPointCriterion[]` | Nein | Abnahmekriterien in Reihenfolge |

`criteria[]`:

| Feld | Typ | Pflicht | Beschreibung |
| --- | --- | --- | --- |
| `id` | `uuid \| null` | Nein | Optionale stabile ID |
| `condition` | `string` (1–1000) | Ja | Prüfbare Bedingung |
| `responsible` | `string \| null` (max. 200) | Nein | Zuständiges Team oder Person. Import: zuerst Abgleich mit den am Ziel-Workspace beteiligten Teams, dann mit aktiven Mitgliedern, sonst Freitext |
| `deliverableElementId` | `uuid \| null` | Nein | Verweis auf ein `ArchiMate_Deliverable` in `elements[]` |
| `acceptanceNote` | `string` (max. 2000) | Nein | Abnahmenotiz (Standard `""`) |
| `isFulfilled` | `boolean` | Nein | Erfüllungsstatus (Standard `false`) |
| `confirmedAt` | ISO-8601 `date-time \| null` | Nein | Bestätigungszeitpunkt (fehlt er bei `isFulfilled: true`, wird der Importzeitpunkt verwendet) |
| `confirmedByDisplayName` | `string \| null` (max. 200) | Nein | Bestätigende Person (wird bei eindeutigem Treffer einem Mitglied zugeordnet, sonst als Snapshot gespeichert) |

Semantische Prüfungen: Elementtypen von `elementId`, `sourcePlateauElementId`, `targetPlateauElementId` und `deliverableElementId`, ungleiche Plateaus, gültige Datumsangaben sowie keine Dubletten je `elementId`. Beim Mehrfachimport in derselben Instanz werden alle referenzierten IDs sowie `synchronizationPoints[].id` und `criteria[].id` konsistent neu gemappt.

---

## 10. Optionaler Block `capabilityPortfolio` (Abwärtskompatibel in `v1.0`)

Seit Einführung des Capability Portfolios unterstützt `ea-model-v1.schema.json` ein optionales Top-Level-Objekt `capabilityPortfolio` für den verlustfreien Round-Trip von Fähigkeitsklassifikation, 6-dimensionalem Reifegrad (Ist & Soll) und Plateau-Steuerungsentscheiden:

- `capabilityPortfolio.assessments[]`: Angaben je `ArchiMate_Capability` (`elementId` verweist auf ein `ArchiMate_Capability` in `elements[]`):
  - Klassifikation & Bedeutung: `domainRole` (`"Strategic"`, `"Core"`, `"Supporting"`), `differentiation` (`"Differentiating"`, `"Competitive"`, `"Commodity"`), `paceLayer` (`"Innovation"`, `"Differentiation"`, `"SystemOfRecord"`), `sourcingStrategy` (`"Inhouse"`, `"StrategicPartner"`, `"BuySaaS"`, `"Outsource"`), `strategicImportance` (`1..5`).
  - Sechs Reifegrad-Dimensionen (je `1..5` oder `null`): `processMaturity` / `targetProcessMaturity`, `dataQualityMaturity` / `targetDataQualityMaturity`, `skillsPeopleMaturity` / `targetSkillsPeopleMaturity`, `automationMaturity` / `targetAutomationMaturity`, `measurabilityMaturity` / `targetMeasurabilityMaturity`, `technologyMaturityOverride` / `targetTechnologyMaturity` (die abgeleitete Technologie-Gesundheit wird zur Laufzeit aus dem Applikations- und Technologieportfolio berechnet).
  - Zeitstempel & Entscheide: optionales `lastAssessedAt` (`date-time`) sowie `plateauDecisions[]` mit `plateauElementId` (`ArchiMate_Plateau` in `elements[]`), `decision` (`"Start"`, `"Improve"`, `"Keep"`, `"Stop"`) und optionalem `rationale` (max. 1000 Zeichen).
- Alle `elementId`- und `plateauElementId`-Verweise werden beim Import gegen die gemappten Elemente und Typen validiert und beim Mehrfachimport in derselben Instanz konsistent neu zugeordnet. Ältere Dateien ohne `capabilityPortfolio` bleiben gültig.

---

## 11. Optionaler Block `elements[].dataGovernance` (Abwärtskompatibel in `v1.0`)

Für `ArchiMate_BusinessObject` und `ArchiMate_DataObject` führt ein Element optional ein Objekt `dataGovernance` mit den Datenangaben (alle Felder optional, `null` = offen):

- `granularity`: `"CoreBusinessObject"`, `"BusinessObject"`, `"InformationObject"`.
- `classification`: `"Public"`, `"Internal"`, `"Confidential"`, `"Secret"`.
- Personendaten (DSG/DSGVO): `containsPersonalData`, `isSensitive` (besonders schützenswert), `sensitiveCategory` (max. 200 Zeichen), `legalBasis` (`"Contract"`, `"LegalObligation"`, `"Consent"`, `"LegitimateInterest"`, `"VitalInterest"`, `"PublicTask"`).
- Aufbewahrung & Löschung: `retentionMonths` (`0..1200`), `retentionTrigger`, `deletionMechanism`.
- `residency`: `"CH"`, `"EU_EEA"`, `"Global"`, `"Other"`.
- Schutzbedarf: `confidentiality`, `integrity`, `availability` (je `"Normal"`, `"High"`, `"VeryHigh"`).
- `systemOfRecordElementId`: führendes System, ein `ArchiMate_ApplicationComponent` in `elements[]`. Der Verweis wird beim Import nach dem Anlegen aller Elemente aufgelöst und beim Mehrfachimport konsistent neu zugeordnet.

Owner und Steward werden bewusst nicht exportiert (Personenbezug); sie bleiben im Ziel-Workspace offen. Ältere Dateien ohne `dataGovernance` bleiben gültig, Angaben an anderen Elementtypen werden mit `400` abgelehnt.

---

## Mandantenkatalog und portable Referenzen

Eine Katalogreferenz wird in `ea-model-v1` mit ihrer lokalen Element-ID, ihrem Modelltyp und dem zuletzt freigegebenen Namen, Alias und der Beschreibung exportiert. Beziehungen, Diagrammknoten und Geometrie beziehen sich weiterhin auf diese lokale ID. Mandant, Veröffentlichungs-ID, Versionshistorie und interne Angaben des Quell-Workspace werden nicht als Katalogbindung exportiert. Beim Import entsteht ein reguläres, editierbares Modellelement. Spätere Freigaben der ursprünglichen Quelle wirken sich ausschliesslich auf weiterhin gebundene Workspaces aus.

Der portable Export enthält keine Katalog-Metadaten zu Owner, Standardstatus oder strategischer Empfehlung. Interne TIME-Bewertungen, Roadmaps und Finanzdaten des Kern-Workspaces werden durch die Freigabe ebenfalls nicht übertragen.

Über **JSON als neuen Mandanten importieren** können Super-Admins eine Datei im Format `urbanist-tenant-v1` einlesen. Der Import erstellt einen eigenen Mandanten mit dem exportierten Aktivstatus, Teams, Mitgliedschaften, Rollen, Workspace-Freigaben und Modellen. Benutzerkonten werden anhand der E-Mail-Adresse zugeordnet und müssen bereits existieren. Bei einem Fehler wird der gesamte Import zurückgesetzt.
