# AGENTS.md — Urbanist (`collaborative-ea-tool`)

**Urbanist** is a multi-tenant, real-time collaborative Enterprise Architecture and modeling web editor supporting **ArchiMate 3.2**, **OMG UML 2.5.1**, **OMG BPMN 2.0.2**, and cross-notation (`Mixed`) models, with AI diagram generation/chat, contextual comments, JSON import/export, and team RBAC.

License: **Elastic License 2.0 (`ELv2`)** — see `LICENSE`.

---

## 1. Quick Commands (Build, Test & Run)

Run verification commands directly without needing Docker or a running PostgreSQL instance for tests:

```bash
# Backend: run full integration test suite (uses isolated temp SQLite + File mail-drop)
dotnet test backend/EaTool.sln

# Backend: run a single test class or method for fast iteration
dotnet test backend/EaTool.sln --filter "FullyQualifiedName~CommentsTests"

# Frontend: fast TypeScript & Vue template check (strict mode, noUnusedLocals/Parameters)
npm --prefix frontend run typecheck

# Frontend: unit tests (Vitest — Pinia store merge & RBAC logic)
npm --prefix frontend run test

# Frontend: full typecheck + production bundle
npm --prefix frontend run build

# Combined pre-completion verification (run once after finishing cross-stack edits)
dotnet test backend/EaTool.sln && npm --prefix frontend run test && npm --prefix frontend run build
```

### Local Development Stack
- **Full Docker stack:** `docker compose up --build -d` → Web/Nginx at `http://localhost:8080`, Backend health at `http://localhost:5080/api/health`. Reset DB volume with `docker compose down -v`.
- **Hybrid local dev (without Dockerized app containers):**
  1. `docker compose up -d postgres`
  2. `ASPNETCORE_ENVIRONMENT=Development ConnectionStrings__DefaultConnection="Host=localhost;Port=5432;Database=eatool;Username=eatool;Password=eatool_dev_password" dotnet run --project backend/src/EaTool.Api/EaTool.Api.csproj --urls http://localhost:5080`
  3. `npm --prefix frontend run dev` → `http://localhost:5173` (Vite proxies `/api` and `/hubs` to `:5080`).
- **Seeded Dev Credentials** (`Development` only):
  - SuperAdmin: `admin@example.com` / `Admin1234!`
  - Editors: `alice@example.com` / `Demo1234!`, `bob@example.com` / `Demo1234!`
  - Auth tokens are intentionally stored per tab in `sessionStorage` (`ea_auth_token`) so multiple users can collaborate across tabs in one browser.

---

## 2. Core Domain Architecture & Invariants

### Strict Separation of Semantics vs. Presentation
Never conflate model semantics with diagram layout:
1. **Semantic Repository:** `Project` → `ModelRoot` (`ArchiMate` | `UML` | `BPMN` | `Mixed`) → nested `Package`s → `ModelElement` (stable UUID, `ElementTag`s, Markdown `Notes`, UML compartments, BPMN markers) and `ModelRelationship`.
2. **Visual Presentation:** `DiagramView` (has unique `ShortCode` for `/v/:shortCode`) → `ViewNode` (`ElementId`, `X`, `Y`, `Width`, `Height`, optional `ParentNodeId` container nesting) and `ViewEdge` (`RelationshipId`, `SourceNodeId`, `TargetNodeId`, `SourceHandle`, `TargetHandle`, `WaypointsJson`).
3. **Key consequences:**
   - One `ModelElement` can appear as `ViewNode`s in many `DiagramView`s.
   - Removing a node from a view deletes only the `ViewNode`, **never** the underlying `ModelElement`.
   - Semantic updates (`PATCH .../elements/{id}`) and layout/geometry updates (`PATCH .../nodes/{id}`, `PUT .../views/{id}/layout`) use separate endpoints so concurrent renaming and dragging do not overwrite each other.

### Multi-Tenancy, RBAC & Anti-Probing Rules
Projects belong to `Team`s. Users can belong to multiple teams with per-team roles, plus an optional global `IsSuperAdmin` flag (`/admin`):
- **`Editor`**: Full read/write access (models, views, JSON import, AI generation/layout/mutations, comments, exports).
- **`Commenter`**: Read + export + create/reply/resolve comments + `@Mentions` + AI read/comment tools.
- **`Viewer`**: Strictly read + export (JSON/PNG/PDF) + read-only AI chat tools. **`Viewer`s have zero access to comments**, must never be added to the `project:{id}:comments` SignalR group, and are excluded from `@Mention` suggestions.
- **Tenant Isolation Rule (`404` vs `403`):**
  - If a user is **not** a member of a project's team (or resolves an unauthorized `/v/:shortCode`), always return **`404 Not Found`** — never `403 Forbidden` — to prevent cross-tenant UUID/short-code probing.
  - Return **`403 Forbidden`** only when the user *is* a member of the project's team, but their role lacks permission for the operation.
  - Use `[RequireProjectAccess(ProjectAccessLevel.Read | Comment | Edit)]` on `/api/projects/{projectId}/...` controller actions; it enforces this contract automatically and populates `HttpContext.Items[nameof(ProjectAccessResult)]`.

---

## 3. Repository Map (Jump Directly Here)

### Backend (`backend/src/EaTool.Api/` — ASP.NET Core / .NET 10)
| Path | Responsibility |
| --- | --- |
| `Program.cs` | DI setup, JWT auth (incl. SignalR `?access_token=` & live `IsActive`/`isSuperAdmin` DB check), `Patch*RequestConverter` registration, and startup delegation to `DatabaseInitializer.InitializeAsync`. |
| `Domain/Enums.cs` | Canonical string constants & sets for all 142 `ElementTypes`, 40 `RelationshipTypes`, 23 `ViewTypes`, `ModelNotations`, BPMN/UML/ArchiMate attributes, and RBAC roles. |
| `Domain/Entities.cs` | EF Core entity classes. |
| `Domain/*RelationshipMatrix.cs` | Normative connection validation rules (`ArchiMateRelationshipMatrix`, `UmlRelationshipMatrix`, `BpmnRelationshipMatrix`) + cross-notation rules. |
| `Data/EaToolDbContext.cs`, `Data/EaToolDbContextFactory.cs`, `Data/DatabaseInitializer.cs`, `Migrations/` | EF Core `DbContext` & fluent model configuration, offline design-time factory, PostgreSQL EF Core migrations + advisory-locked startup runner (`LegacySchemaBaselineAdopter` for pre-migration DB cutover, `EnsureCreatedAsync` for SQLite tests). |
| `Data/CommentCleanupHelper.cs` | Safe deletion of `PendingCommentNotifications` and self-referencing `ModelComments` replies (`DeleteBehavior.Restrict`) before removing targets/projects. |
| `Contracts/` | Immutable C# `record` DTOs (`WorkspaceContracts.cs`, `AiContracts.cs`, `AuthContracts.cs`, `AdminContracts.cs`, `ImportContracts.cs`), custom partial-PATCH JSON converters, and `DtoMapper.cs`. |
| `Controllers/` | REST API controllers under `/api/*`. |
| `Filters/RequireProjectAccessAttribute.cs` | Action filter enforcing `Read` / `Comment` / `Edit` access levels and `404` vs `403` tenant isolation. |
| `Hubs/CollaborationHub.cs` & `Services/CollaborationNotifier.cs` | SignalR hub (`/hubs/collaboration`), `PresenceTracker`, broadcast helpers for `project:{id}` and `project:{id}:comments`, and live `AccessRevoked` eviction. |
| `Services/ModelImportService.cs` & `ModelExportService.cs` | Atomic `ea-model-v1` JSON import (Draft 2020-12 `JsonSchema.Net` + semantic graph validation) and lossless round-trip export. |
| `Services/Ai/` | `Microsoft.Extensions.AI` multi-provider client factory (`OpenAI`, `AzureOpenAI`, `Gemini`, `Anthropic`, `Ollama`, `OpenAICompatible`), async Text-to-Diagram + metamodel self-repair (`AiDiagramService`), semantic grid layout (`AiLayoutService`), and persistent tool-calling Model Chat (`AiModelChatService`, `AiModelChatTools`). |
| `Services/Email/` | DB-backed transactional outbox (`EmailOutboxService`, `EmailOutboxWorker`), 5-minute batched comment/mention digests (`CommentNotificationService`), and transports (`File`, `Smtp`, `Scaleway`). |

### Backend Tests (`backend/tests/EaTool.Api.Tests/` — xUnit)
- `TestWebApplicationFactory.cs`: Spins up the full API in `Testing` environment against an isolated temp SQLite WAL database (`PRAGMA foreign_keys = ON`) and temp `File` mail-drop directory. Accepts optional `IChatClient` and `TimeProvider` overrides for deterministic AI, expiry, and digest testing.

### Frontend (`frontend/src/` — Vue 3 + TypeScript + Vite + Pinia + Vue Flow)
| Path | Responsibility |
| --- | --- |
| `types/models.ts` | Single source of truth for TypeScript DTOs, union types, and `ELEMENT_TYPE_META`. |
| `data/` | Client-side notation definitions, palettes, and relationship matrices (`archimate32.ts`, `archimate32Matrix.ts`, `uml251.ts`, `bpmn20.ts`). |
| `services/api.ts` | Typed `fetch` client (`/api/*`) reading JWT from `sessionStorage` and throwing `ApiError`. |
| `services/signalr.ts` | `CollaborationClient` wrapper around `@microsoft/signalr` with auto-reconnect and project/view room re-joining. |
| `stores/workspace.ts` | Central studio Pinia store: model graph, active view/selection, SignalR event handlers, drag-lock guards (`draggingNodeId`/`draggingEdgeId`), and staged AI draft state. |
| `stores/auth.ts` & `stores/toast.ts` | Session-scoped auth/team switcher state and toast notifications. |
| `views/` | Route views: `WorkspaceView.vue` (3-column studio), `ProjectsView.vue`, `AdminView.vue`, `LoginView.vue`, `AcceptInviteView.vue`, `ResetPasswordView.vue`. |
| `components/` | `DiagramCanvas.vue` (Vue Flow), `EaElementNode.vue`, `BpmnNodeShape.vue`, `ArchiMateIcon.vue`, `BpmnIcon.vue`, `EaEdge.vue`, `ElementInspector.vue`, `ProjectTree.vue`, `ModelChatPanel.vue`, `CommentsOverviewDrawer.vue`, `CommentThreadPanel.vue`, `MarkdownNotesField.vue`, `modals/*`. |
| `utils/` | `diagramAutoLayout.ts` (ELK.js Sugiyama, UML sequence lifeline layout, BPMN swimlane layout, AI grid solver), `edgeRouting.ts`, `diagramExport.ts` (PNG & PDF-1.4), `projectJsonExport.ts`, `markdown.ts` (XSS-safe renderer), `viewShare.ts`. |
| `styles/main.css` | Design tokens (`--bg-*`, `--text-*`, `--accent`, `--archi-*`, `--uml-*`), self-hosted `InterVariable` font, and shared CSS (no Tailwind or component library). |

### Schemas, Samples & Local Normative Specs
- `schemas/ea-model-v1.schema.json` & `docs/json-import-schema.md`: Canonical JSON import/export contract (copied into backend build output).
- `samples/*.v1.json`: Reference models for ArchiMate, UML 2.5.1, and BPMN 2.0.2.
- `docs/specs/` *(gitignored local reference directory)*: Official specifications — **always check these instead of guessing metamodel rules from memory**:
  - **ArchiMate 3.2:** `docs/specs/archimate-3.2-specs.txt` (`.pdf`), `docs/specs/relationships.xml` (codes: `a`=Access, `c`=Composition, `f`=Flow, `g`=Aggregation, `i`=Assignment, `n`=Influence, `o`=Association, `r`=Realization, `s`=Specialization, `t`=Triggering, `v`=Serving), `docs/specs/xsd/`.
  - **OMG UML 2.5.1:** `docs/specs/uml/uml-2.5.1-specs.txt` (`.pdf`), `docs/specs/uml/xmi/` (`UML.xmi`, `UMLDI.xmi`, `StandardProfile.xmi`, `PrimitiveTypes.xmi`).
  - **OMG BPMN 2.0.2:** `docs/specs/bpmn/bpmn-2.0.2-specs.txt` (`.pdf`), `docs/specs/bpmn/xsd/`, `docs/specs/bpmn/cmof/`.

---

## 4. Coding Standards & Critical Gotchas

### Database Schema Changes (EF Core Migrations)
- **PostgreSQL uses EF Core Migrations** (`backend/src/EaTool.Api/Migrations/`). Local CLI tooling is pinned in `.config/dotnet-tools.json` (`dotnet-ef` 10.0.0) and uses `EaToolDbContextFactory` offline (no running PostgreSQL needed).
- Whenever you add or modify an entity, column, constraint, or index:
  1. Update the entity in `Domain/Entities.cs` and fluent configuration in `Data/EaToolDbContext.cs`.
  2. Generate a migration:
     ```bash
     dotnet tool restore
     dotnet ef migrations add <MigrationName> --project backend/src/EaTool.Api
     ```
  3. Review the generated `Up`/`Down` methods (add any required data backfills directly in the migration) and run `dotnet test backend/EaTool.sln`.
- **Automatic Drift Protection:** `MigrationsConsistencyTests` verifies `!db.Database.HasPendingModelChanges()` against Npgsql during `dotnet test` (without Docker), so forgotten migrations fail tests immediately.
- **Startup & Dual-Provider Behavior:** `DatabaseInitializer` runs `MigrateAsync()` under a PostgreSQL `pg_advisory_lock` (controlled by `Database:AutoMigrate`, default `true`) and automatically adopts legacy pre-migrations PostgreSQL databases via `LegacySchemaBaselineAdopter`. xUnit integration tests continue using fast isolated SQLite databases via `EnsureCreatedAsync()`.
- **SQLite + PostgreSQL compatibility:** Keep EF Core LINQ queries compatible with both providers. Respect `DeleteBehavior.Restrict` FKs (use `CommentCleanupHelper` when deleting entities that can have comments).

### Real-Time Collaboration (SignalR) Discipline
- Every backend mutation (REST endpoints, batch imports, AI draft apply, and AI Model Chat write/comment tools) **must** broadcast the corresponding event via `CollaborationNotifier` *after* `SaveChangesAsync`.
- Comment broadcasts must use `CommentCreatedAsync` / `CommentUpdatedAsync` / `CommentDeletedAsync` (which target `project:{id}:comments`), never the main project group.
- When removing a user from a team, deactivating a user, or changing their role to `Viewer`, invoke `CollaborationNotifier.RevokeUserAccessAsync` or `RevokeUserCommentAccessAsync`.
- In `frontend/src/stores/workspace.ts`, ensure SignalR handlers remain idempotent (upserting by ID) and do not clobber active local drags (`draggingNodeId`, `draggingEdgeId`) or dirty inspector fields.
- **Spread-First Store Merges (No Field Whitelists):** In store `upsert*` / merge helpers, always spread `{ ...existing, ...incoming, /* targeted overrides only */ }` rather than manually whitelisting scalar fields, so newly added DTO properties are never silently dropped during REST/SignalR updates. Cover new DTO fields and permission rules in `frontend/src/stores/__tests__/workspace.spec.ts`.

### Partial `PATCH` Converters & API Contracts
- JSON serialization uses `camelCase` across REST and SignalR.
- Backend `PATCH` request records use custom `JsonConverter`s (`Patch*RequestConverter` in `WorkspaceContracts.cs`, registered in `Program.cs`) to distinguish *property omitted* (keep current value) vs. *explicit `null`* (clear nullable field). Follow this pattern whenever adding nullable fields to `PATCH` endpoints.

### Cross-Stack Checklist for Metamodel / Schema Additions
When adding or changing element/relationship/view properties:
1. Verify rules in `docs/specs/` first.
2. Backend domain: `Enums.cs`, `Entities.cs`, and `*RelationshipMatrix.cs`.
3. Backend persistence: `EaToolDbContext.cs` + `dotnet ef migrations add <MigrationName> --project backend/src/EaTool.Api`.
4. Backend contracts & API: `WorkspaceContracts.cs` (+ `Patch*RequestConverter`), `DtoMapper.cs`, relevant Controllers.
5. Import/Export & AI: `schemas/ea-model-v1.schema.json`, `ModelImportService.cs`, `ModelExportService.cs`, and `Services/Ai/*` (prompts/self-repair/chat tools if applicable).
6. Frontend: `types/models.ts`, `data/*.ts`, `services/api.ts`, `stores/workspace.ts`, and canvas/inspector Vue components.

### Frontend & Language Conventions
- **Workspace terminology:** The domain entity `Project` is called **Workspace** (plural **Workspaces**) in the product. Use these terms in UI copy, user-facing messages, documentation, and explanations. Preserve exact technical identifiers such as `Project`, `projectId`, `/api/projects`, and the MCP tool `create_project` when referring to code or API contracts. A mandant (tenant) can contain multiple workspaces.
- **Terminology & spelling:** Follow the glossary in [`docs/glossar.md`](docs/glossar.md) for all visible texts (UI, backend messages, e-mails, exports, AI chat and MCP tool descriptions, docs): informal "du", Swiss spelling (`ss` instead of `ß`), " …" instead of "...". Run `npm --prefix frontend run lint:terms` before committing; exceptions need a `reason` in `scripts/terms-allowlist.json`.
- **Notation names:** Use ArchiMate, UML, and BPMN without version numbers in user-facing UI text. Keep the supported versions together in the README introduction. Include versions in technical references when identifying a specific specification or rule.
- **Language split:**
  - **Code, types, API routes, DB columns, commit/code comments:** English.
  - **UI copy, labels, modals, error/toast messages, and `README.md` / `FEATURES.md`:** German (`de`, matching existing phrasing and proper umlauts `ä`, `ö`, `ü`).
- **Vue & TypeScript:** Use `<script setup lang="ts">`, `@/` imports, and Pinia Setup Stores. `tsconfig.json` enforces `strict: true`, `noUnusedLocals: true`, and `noUnusedParameters: true` — remove unused imports/variables or `npm run build` will fail.
- **Styling:** Use semantic CSS custom properties from `frontend/src/styles/main.css` and scoped component styles; use `lucide-vue-next` for UI icons and `ArchiMateIcon.vue` / `BpmnIcon.vue` / `BpmnNodeShape.vue` for notation symbols.
- **XSS Safety:** Always render Markdown (element notes, comments, AI chat responses) through `frontend/src/utils/markdown.ts` — never bind unsanitized HTML to `v-html`.
- **Production & Staging Secrets Guard:** `Program.cs` (via `StartupSecretsValidator`) intentionally refuses to start in all non-`Development`/`Testing` environments (including `Production` and `Staging`) if `Jwt:Secret` (< 32 bytes or dev fallback) or `Admin:Password` uses default/placeholder values. Never weaken these startup checks.

---

## 5. Agent Efficiency Guidelines

- **Skip broad discovery scans:** Use the Repository Map in Section 3 to read target backend/frontend files directly in parallel batches.
- **Test smartly without external services:** Write or update xUnit integration tests in `backend/tests/EaTool.Api.Tests/` using `TestWebApplicationFactory`. Inject a stub `IChatClient` for AI features and a fake `TimeProvider` for scheduled digests/expirations rather than sleeping or hitting live LLM/SMTP endpoints.
- **Iterate fast, verify once at the end:** Use `--filter` on `dotnet test` and `npm --prefix frontend run typecheck` while iterating; run the full `dotnet test backend/EaTool.sln && npm --prefix frontend run build` once after your final edit.
- **Keep docs synchronized:** When adding user-visible features or changing the `ea-model-v1` schema, update `FEATURES.md`, `docs/json-import-schema.md`, and `schemas/ea-model-v1.schema.json` in the same change.
