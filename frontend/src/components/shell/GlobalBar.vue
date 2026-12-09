<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { Check, LayoutGrid, RefreshCw, Redo2, Search, Settings, Undo2, Upload, Users } from 'lucide-vue-next'
import { api } from '@/services/api'
import { useAppUpdateCheck } from '@/composables/useAppUpdateCheck'
import { useAppUpdateStore } from '@/stores/appUpdate'
import { useAuthStore } from '@/stores/auth'
import { useInboxStore } from '@/stores/inbox'
import { useWorkspaceStore } from '@/stores/workspace'
import { areaLabel, isMacPlatform, resolveArea, type WorkspaceArea } from '@/utils/workspaceAreas'
import { undoShortcutLabel } from '@/utils/undoHelpers'
import { VIEW_TYPE_LABELS } from '@/types/models'
import AppUpdateNotice from '@/components/shell/AppUpdateNotice.vue'
import BreadcrumbPath, { type PathSegment } from '@/components/shell/BreadcrumbPath.vue'
import InboxPopover from '@/components/shell/InboxPopover.vue'
import PresenceIndicator from '@/components/shell/PresenceIndicator.vue'
import UserMenu from '@/components/shell/UserMenu.vue'
import McpTokensModal from '@/components/modals/McpTokensModal.vue'
import {
  loadRecentWorkspaces,
  recordWorkspaceOpened,
  removeRecentWorkspaces,
  workspacesForMenu,
  type MenuWorkspace,
} from '@/utils/recentWorkspaces'

type CloseMenu = (returnFocus?: boolean) => void

/**
 * The one global bar of all signed-in pages (REQ-IA-01): where am I (tenant › workspace › area), who else is here,
 * what is waiting for me. Elements that make no sense on a page are omitted, the remaining ones keep their place.
 */
const props = withDefaults(defineProps<{ search?: string; adminTenantName?: string }>(), {
  search: '',
  adminTenantName: '',
})

const emit = defineEmits<{
  'update:search': [value: string]
  'open-quick-search': []
}>()

const route = useRoute()
const router = useRouter()
const auth = useAuthStore()

/** The presence chips show the other people; the own avatar is the user menu on the far right. */
const otherPresenceUsers = computed(() => workspace.presenceUsers.filter((user) => user.userId !== auth.user?.id))
const inbox = useInboxStore()
const workspace = useWorkspaceStore()
const appUpdate = useAppUpdateStore()
useAppUpdateCheck()

/** Saves pending inspector input like on blur, then reloads (REQ-SYS-01 §3.4). */
function reloadForUpdate() {
  void appUpdate.reload(() => workspace.flushInspector())
}

type Context = 'projects' | 'studio' | 'tenant-admin' | 'platform-admin'
const context = computed<Context>(() => {
  const name = typeof route.name === 'string' ? route.name : ''
  if (name === 'tenant-admin') return 'tenant-admin'
  if (name.startsWith('platform-admin')) return 'platform-admin'
  // Every route of the workspace studio carries the area it shows (REQ-IA-03).
  return route.meta.area ? 'studio' : 'projects'
})
const isStudio = computed(() => context.value === 'studio')
const undoShortcut = computed(() => undoShortcutLabel('undo', isMacPlatform()))
const redoShortcut = computed(() => undoShortcutLabel('redo', isMacPlatform()))
const undoTooltip = computed(() =>
  workspace.nextUndoLabel
    ? `Rückgängig: ${workspace.nextUndoLabel} (${undoShortcut.value})`
    : `Rückgängig (${undoShortcut.value})`,
)
const redoTooltip = computed(() =>
  workspace.nextRedoLabel
    ? `Wiederherstellen: ${workspace.nextRedoLabel} (${redoShortcut.value})`
    : `Wiederherstellen (${redoShortcut.value})`,
)

// ---------------------------------------------------------------- tenants
type TenantInfo = Awaited<ReturnType<typeof api.getTenants>>[number]
const tenants = ref<TenantInfo[]>([])

const activeTenantId = computed<string>(() => {
  const stored = auth.activeTenantId ?? ''
  if (stored && tenants.value.some((t) => t.id === stored)) return stored
  return tenants.value.length === 1 ? tenants.value[0].id : ''
})
const activeTenant = computed(() => tenants.value.find((t) => t.id === activeTenantId.value) ?? null)
const isActiveTenantAdmin = computed(() => Boolean(activeTenant.value?.isTenantAdmin))

const displayedTenantId = computed<string>(() => {
  if (context.value === 'tenant-admin' && typeof route.params.tenantId === 'string' && route.params.tenantId) {
    return route.params.tenantId
  }
  return activeTenantId.value
})
const displayedTenant = computed(() => tenants.value.find((t) => t.id === displayedTenantId.value) ?? null)
const canAdministerDisplayedTenant = computed(() =>
  Boolean(displayedTenantId.value && (auth.isSuperAdmin || displayedTenant.value?.isTenantAdmin)),
)

/**
 * Unsaved input in the element editor popup would be lost: ask. Inspector input needs no question – it is saved when
 * the workspace is left (route guard in WorkspaceView, `unloadProject`).
 */
function confirmDiscardInspector(): boolean {
  if (!isStudio.value || !workspace.elementEditorDirty) return true
  return window.confirm('Im Element-Dialog gibt es ungespeicherte Eingaben, die verloren gehen. Trotzdem fortfahren?')
}

/** For ways out of the studio without a route change (tenant switch, logout): save the inspector input first. */
async function prepareLeavingStudio(): Promise<boolean> {
  if (!confirmDiscardInspector()) return false
  return !isStudio.value || (await workspace.flushInspector())
}

async function switchTenant(id: string, close: CloseMenu) {
  close()
  const tenant = tenants.value.find((t) => t.id === id)
  if (!tenant) return
  if (id !== displayedTenantId.value && !(await prepareLeavingStudio())) return

  if (context.value === 'tenant-admin') {
    auth.setActiveTenantId(id)
    auth.setActiveTeamId(tenant.teamIds[0] ?? null)
    if (auth.isSuperAdmin || tenant.isTenantAdmin) {
      if (id !== route.params.tenantId) {
        await router.push({ name: 'tenant-admin', params: { tenantId: id, tab: 'teams' } })
      }
    } else {
      await router.push({ name: 'projects' })
    }
    return
  }

  if (id === activeTenantId.value) {
    if (route.name !== 'projects') await router.push({ name: 'projects' })
    return
  }
  // Same behaviour as before: a tenant change resets all tenant-bound state with a full page load of the overview.
  auth.setActiveTenantId(id)
  auth.setActiveTeamId(tenant.teamIds[0] ?? null)
  if (isStudio.value) await workspace.unloadProject()
  window.location.assign(router.resolve({ name: 'projects' }).href)
}

async function openDisplayedTenantAdmin(close: CloseMenu) {
  close()
  if (!displayedTenantId.value || !confirmDiscardInspector()) return
  await router.push({ name: 'tenant-admin', params: { tenantId: displayedTenantId.value, tab: 'teams' } })
}

// ---------------------------------------------------------------- recent workspaces (GL-12/GL-13)
const tenantProjects = ref<MenuWorkspace[] | null>(null)
const recentVersion = ref(0)

const workspaceMenu = computed(() => {
  void recentVersion.value
  return workspacesForMenu(
    auth.user?.id ?? '',
    activeTenantId.value,
    workspace.project?.id ?? null,
    tenantProjects.value,
  )
})

watch(
  () => [workspace.project?.id ?? null, workspace.project?.name ?? null, activeTenantId.value, auth.user?.id ?? null] as const,
  ([id, name, tenantId, userId]) => {
    if (id && name && tenantId && userId) {
      recordWorkspaceOpened(userId, tenantId, { id, name })
      recentVersion.value++
    }
  },
  { immediate: true },
)

async function loadTenantProjects() {
  const userId = auth.user?.id ?? ''
  const tenantId = activeTenantId.value
  if (!userId || !tenantId) return
  let projects: Awaited<ReturnType<typeof api.getProjects>>
  try {
    projects = await api.getProjects()
  } catch {
    return
  }
  if (activeTenantId.value !== tenantId) return
  tenantProjects.value = projects.map((p) => ({ id: p.id, name: p.name }))
  const accessibleIds = new Set(projects.map((p) => p.id))
  const gone = loadRecentWorkspaces(userId, tenantId)
    .filter((w) => !accessibleIds.has(w.id))
    .map((w) => w.id)
  if (gone.length > 0) {
    removeRecentWorkspaces(userId, tenantId, gone)
    recentVersion.value++
  }
}

/** Opening the menu silently drops workspaces that are gone or no longer accessible. */
async function onWorkspaceMenuOpen() {
  recentVersion.value++
  await loadTenantProjects()
}

function onMenuOpen(key: string) {
  if (key === 'workspace') void onWorkspaceMenuOpen()
}

async function openWorkspace(id: string, close: CloseMenu) {
  close()
  if (!confirmDiscardInspector()) return
  await router.push({ name: 'workspace', params: { projectId: id } })
}

async function openOverview(close: CloseMenu) {
  close()
  if (!confirmDiscardInspector()) return
  // "Alle Workspaces" lists the workspaces; the dashboard ("Übersicht") is the default tab of the plain route.
  await router.push({ name: 'projects', query: { tab: 'projects' } })
}

function onLogoClick(event: MouseEvent) {
  if (!confirmDiscardInspector()) event.preventDefault()
}

// ---------------------------------------------------------------- path
// The area segment shows the same name as the rail's active entry; the rail replaces the former area menu (BN-04).
const currentArea = computed<WorkspaceArea>(() => resolveArea(route.meta))

/** Only the view name is shown in the path; the package path goes into the tooltip. */
const viewCrumb = computed(() => {
  if (currentArea.value !== 'model' || !workspace.activeView) return null
  const path = workspace.getPackagePathLabel(workspace.activeView.packageId)
  const name = workspace.activeView.name
  const typeLabel = VIEW_TYPE_LABELS[workspace.activeView.viewType]
  const base = path ? `${path} / ${name}` : name
  return { label: name, title: typeLabel ? `${base} · ${typeLabel}` : base, typeLabel }
})

const roleBadge = computed(() => {
  const role = workspace.project?.currentUserRole
  if (role === 'Commenter') {
    return { text: 'Kommentieren', title: 'Rolle „Kommentieren“: Du darfst kommentieren, das Modell ist schreibgeschützt.' }
  }
  if (role === 'Viewer') {
    return { text: 'Nur lesen', title: 'Rolle „Lesen“: Du darfst das Modell ansehen und exportieren.' }
  }
  return undefined
})

const platformSectionLabel = computed(() => {
  switch (route.name) {
    case 'platform-admin-users':
      return 'Benutzer'
    case 'platform-admin-ai':
      return 'KI-Anbieter & Modelle'
    case 'platform-admin-mcp':
      return 'MCP-Tokens'
    default:
      return 'Mandanten'
  }
})

const segments = computed<PathSegment[]>(() => {
  const list: PathSegment[] = []

  if (context.value === 'platform-admin') {
    list.push({
      key: 'system-admin',
      label: 'System-Einstellungen',
      to: { name: 'platform-admin-tenants' },
    })
    if (route.name === 'platform-admin-tenant-detail') {
      list.push({
        key: 'platform-tenants',
        label: 'Mandanten',
        to: { name: 'platform-admin-tenants' },
      })
      list.push({
        key: 'platform-tenant-detail',
        label: props.adminTenantName || 'Mandant wird geladen …',
        maxLength: 50,
      })
    } else {
      list.push({
        key: 'platform-section',
        label: platformSectionLabel.value,
      })
    }
    return list
  }

  const tenantName =
    (context.value === 'tenant-admin'
      ? displayedTenant.value?.name || props.adminTenantName
      : activeTenant.value?.name) ?? (tenants.value.length > 1 ? 'Mandant wählen' : '')

  if (tenantName) {
    list.push({
      key: 'tenant',
      label: tenantName,
      menu: tenants.value.length > 1 || canAdministerDisplayedTenant.value,
      menuLabel: tenants.value.length > 1 ? 'Mandant wechseln' : 'Mandanten-Menü',
      dot: inbox.otherTenantsUnread > 0,
      to: { name: 'projects' },
      maxLength: 40,
    })
  }
  if (isStudio.value) {
    list.push({
      key: 'workspace',
      label: workspace.project?.name ?? 'Workspace wird geladen …',
      menu: true,
      menuLabel: 'Workspace-Menü',
      badge: workspace.project ? roleBadge.value : undefined,
      to: workspace.project ? { name: 'workspace', params: { projectId: workspace.project.id } } : undefined,
      maxLength: 50,
    })
    list.push({ key: 'area', label: areaLabel(currentArea.value) })
    if (viewCrumb.value) {
      list.push({
        key: 'view',
        label: viewCrumb.value.label,
        title: viewCrumb.value.title,
        suffix: viewCrumb.value.typeLabel,
        maxLength: 120,
      })
    }
  } else if (context.value === 'tenant-admin') {
    list.push({ key: 'tenant-admin', label: 'Mandanten-Einstellungen' })
  }
  return list
})

// ---------------------------------------------------------------- search
const searchDisabled = computed(() => !workspace.project || workspace.isEmpty)
const searchTitle = computed(() =>
  searchDisabled.value
    ? 'Die Suche ist verfügbar, sobald der Workspace Elemente enthält.'
    : 'Im Modell suchen (⌘K / Strg+K)',
)
const searchInput = ref<HTMLInputElement | null>(null)

function onGlobalKeydown(event: KeyboardEvent) {
  // In the studio the view owns ⌘K (it toggles the modal); on the overview the key focuses the filter field.
  if (context.value !== 'projects') return
  if ((event.metaKey || event.ctrlKey) && !event.altKey && event.key.toLowerCase() === 'k') {
    event.preventDefault()
    searchInput.value?.focus()
    searchInput.value?.select()
  }
}

// ---------------------------------------------------------------- misc
const showMcp = ref(false)

/** Entries of the workspace menu lead into the tabs of the settings area (REQ-IA-03 BN-42). */
async function openSettings(tab: 'general' | 'access' | 'data', close: CloseMenu) {
  close()
  if (!workspace.project) return
  await router.push({ name: 'project-settings', params: { projectId: workspace.project.id, tab } })
}

async function handleLogout() {
  if (!(await prepareLeavingStudio())) return
  await inbox.stop()
  await workspace.unloadProject()
  await auth.logout()
  await router.push({ name: 'login' })
}

onMounted(async () => {
  document.addEventListener('keydown', onGlobalKeydown)
  if (auth.isAuthenticated) void inbox.start()
  try {
    tenants.value = await api.getTenants()
  } catch {
    // The bar still works without tenant names; the page itself reports load errors.
  }
  inbox.setPreferredTenant(activeTenantId.value || null)
})

onBeforeUnmount(() => document.removeEventListener('keydown', onGlobalKeydown))

watch(activeTenantId, (id) => {
  inbox.setPreferredTenant(id || null)
  tenantProjects.value = null
})

watch(
  [isStudio, activeTenantId, () => auth.user?.id ?? ''],
  ([studio, tenantId, userId]) => {
    if (studio && tenantId && userId && tenantProjects.value === null) {
      void loadTenantProjects()
    }
  },
  { immediate: true },
)
</script>

<template>
  <header class="global-bar" role="banner">
    <router-link :to="{ name: 'projects' }" class="gb-logo" aria-label="Urbanist – zur Workspace-Übersicht" @click="onLogoClick">
      <img src="/logo.svg" alt="" class="gb-logo-img" />
      <span class="gb-logo-text">Urbanist</span>
    </router-link>

    <span class="gb-sep" aria-hidden="true" />

    <BreadcrumbPath :segments="segments" @menu-open="onMenuOpen">
      <!-- Tenant ▾ -->
      <template #menu-tenant="{ close }">
        <template v-if="tenants.length > 1">
          <div class="shell-menu-heading">Mandant wechseln</div>
          <button
            v-for="tenant in tenants"
            :key="tenant.id"
            type="button"
            role="menuitem"
            class="shell-menu-item"
            :aria-current="tenant.id === displayedTenantId ? 'true' : undefined"
            @click="switchTenant(tenant.id, close)"
          >
            {{ tenant.name }}
            <span v-if="inbox.unreadForTenant(tenant.id) > 0" class="shell-menu-item-end gb-tenant-unread">
              {{ inbox.unreadForTenant(tenant.id) }} neu
            </span>
            <Check
              v-if="tenant.id === displayedTenantId"
              :size="15"
              class="shell-menu-check"
              aria-label="Aktiver Mandant"
            />
          </button>
        </template>
        <div v-if="tenants.length > 1 && canAdministerDisplayedTenant" class="shell-menu-sep" role="separator" />
        <button
          v-if="canAdministerDisplayedTenant"
          type="button"
          role="menuitem"
          class="shell-menu-item"
          @click="openDisplayedTenantAdmin(close)"
        >
          <Settings :size="14" /> Mandanten-Einstellungen
        </button>
      </template>

      <!-- Workspace ▾ -->
      <template #menu-workspace="{ close }">
        <template v-if="workspaceMenu.items.length > 0">
          <div class="shell-menu-heading">
            {{ workspaceMenu.isRecentSubset ? 'Zuletzt geöffnet' : 'Workspaces' }}
          </div>
          <button
            v-for="item in workspaceMenu.items"
            :key="item.id"
            type="button"
            role="menuitem"
            class="shell-menu-item"
            @click="openWorkspace(item.id, close)"
          >
            {{ item.name }}
          </button>
        </template>
        <button type="button" role="menuitem" class="shell-menu-item" @click="openOverview(close)">
          <LayoutGrid :size="14" /> Alle Workspaces
        </button>
        <template v-if="workspace.project && workspace.canManageProject">
          <div class="shell-menu-sep" role="separator" />
          <button type="button" role="menuitem" class="shell-menu-item" @click="openSettings('general', close)">
            <Settings :size="14" /> Workspace-Einstellungen
          </button>
          <button type="button" role="menuitem" class="shell-menu-item" @click="openSettings('access', close)">
            <Users :size="14" /> Freigaben verwalten
          </button>
          <button
            type="button"
            role="menuitem"
            class="shell-menu-item"
            @click="openSettings('data', close)"
          >
            <Upload :size="14" /> Daten importieren
          </button>
        </template>
      </template>
    </BreadcrumbPath>

    <div class="gb-search-slot">
      <template v-if="isStudio">
        <button
          type="button"
          class="gb-search-btn"
          :disabled="searchDisabled"
          :title="searchTitle"
          aria-label="Im Modell suchen"
          @click="emit('open-quick-search')"
        >
          <Search :size="14" />
          <span class="gb-search-text">Suche</span>
          <kbd class="gb-kbd">⌘K</kbd>
        </button>
      </template>
      <template v-else-if="context === 'projects'">
        <label class="gb-search-field" title="Workspaces nach Name und Beschreibung filtern (⌘K)">
          <Search :size="14" />
          <input
            ref="searchInput"
            type="search"
            class="gb-search-input"
            placeholder="Workspaces suchen"
            aria-label="Workspaces suchen"
            :value="props.search"
            @input="emit('update:search', ($event.target as HTMLInputElement).value)"
          />
          <kbd class="gb-kbd">⌘K</kbd>
        </label>
      </template>
    </div>

    <div class="gb-right">
      <div
        v-if="isStudio && workspace.project && workspace.canEdit"
        class="gb-undo-group"
        role="group"
        aria-label="Rückgängig und Wiederherstellen"
      >
        <button
          type="button"
          class="gb-undo-btn"
          :disabled="!workspace.canUndo || workspace.undoBusy"
          :title="undoTooltip"
          aria-label="Rückgängig"
          @click="workspace.undoLastAction({ currentArea })"
        >
          <Undo2 :size="15" />
        </button>
        <button
          type="button"
          class="gb-undo-btn"
          :disabled="!workspace.canRedo || workspace.undoBusy"
          :title="redoTooltip"
          aria-label="Wiederherstellen"
          @click="workspace.redoLastAction({ currentArea })"
        >
          <Redo2 :size="15" />
        </button>
      </div>
      <PresenceIndicator
        v-if="isStudio && workspace.project"
        :users="otherPresenceUsers"
        :active-view-id="workspace.activeViewId"
        :status="workspace.connectionStatus"
        :update-available="appUpdate.buttonVisible"
        @reconnect="workspace.reconnectCollaboration()"
        @update="reloadForUpdate"
      />
      <button
        v-if="appUpdate.buttonVisible && !(isStudio && workspace.project)"
        type="button"
        class="btn btn-xs gb-update-btn"
        title="Neue Version verfügbar – Seite neu laden"
        aria-label="Neue Version verfügbar – Seite neu laden"
        @click="reloadForUpdate"
      >
        <RefreshCw :size="12" />
        Aktualisieren
      </button>
      <InboxPopover />
      <UserMenu
        :active-tenant-id="activeTenantId || null"
        :active-tenant-name="activeTenant?.name ?? null"
        :is-active-tenant-admin="isActiveTenantAdmin"
        @open-mcp="showMcp = true"
        @logout="handleLogout"
      />
    </div>

    <AppUpdateNotice />

    <McpTokensModal
      v-if="showMcp"
      :current-project="
        isStudio && workspace.project
          ? { id: workspace.project.id, name: workspace.project.name, role: workspace.project.currentUserRole }
          : null
      "
      @close="showMcp = false"
    />

  </header>
</template>

<style scoped>
.gb-update-btn {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  white-space: nowrap;
}

.global-bar {
  display: flex;
  align-items: center;
  gap: 10px;
  height: 52px;
  padding: 0 14px;
  flex-shrink: 0;
  background: var(--bg-surface);
  border-bottom: 1px solid var(--border);
}

.gb-logo {
  display: inline-flex;
  align-items: center;
  gap: 8px;
  flex-shrink: 0;
  color: var(--text-primary);
  text-decoration: none;
}

.gb-logo-img {
  width: 26px;
  height: 26px;
}

.gb-logo-text {
  font-size: 15px;
  font-weight: 800;
  letter-spacing: -0.01em;
}

.gb-sep {
  width: 1px;
  height: 20px;
  background: var(--border);
  flex-shrink: 0;
}

.gb-search-slot {
  display: flex;
  flex: 1 1 0;
  justify-content: center;
  /* the search keeps a usable width; the long path (view name) gives way first */
  min-width: 150px;
}

.gb-search-btn,
.gb-search-field {
  display: inline-flex;
  align-items: center;
  gap: 7px;
  width: 100%;
  max-width: 320px;
  padding: 6px 10px;
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  background: var(--bg-subtle);
  color: var(--text-muted);
  font: inherit;
  font-size: 13px;
}

.gb-search-btn {
  cursor: pointer;
}

.gb-search-btn:hover:not(:disabled) {
  border-color: var(--border-strong);
  background: var(--bg-hover);
}

.gb-search-btn:disabled {
  cursor: not-allowed;
  opacity: 0.6;
}

.gb-search-text {
  flex: 1;
  text-align: left;
}

.gb-search-field:focus-within {
  border-color: var(--accent);
  box-shadow: 0 0 0 2px var(--accent-ring);
}

.gb-search-input {
  flex: 1;
  min-width: 0;
  border: none;
  outline: none;
  background: transparent;
  color: var(--text-primary);
  font: inherit;
}

.gb-kbd {
  padding: 1px 5px;
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--bg-surface);
  color: var(--text-muted);
  font-family: var(--font-sans);
  font-size: 10.5px;
}

.gb-right {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  gap: 10px;
  margin-left: auto;
  flex-shrink: 0;
}

.gb-undo-group {
  display: inline-flex;
  align-items: center;
  gap: 2px;
  padding-right: 6px;
  border-right: 1px solid var(--border);
}

.gb-undo-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 30px;
  height: 30px;
  padding: 0;
  border: 1px solid transparent;
  border-radius: var(--radius-sm);
  background: transparent;
  color: var(--text-secondary);
  cursor: pointer;
}

.gb-undo-btn:hover:not(:disabled) {
  background: var(--bg-hover);
  color: var(--text-primary);
  border-color: var(--border);
}

.gb-undo-btn:disabled {
  opacity: 0.35;
  cursor: not-allowed;
}

.gb-tenant-unread {
  color: var(--primary);
  font-weight: 700;
}

.gb-tenant-unread + .shell-menu-check {
  margin-left: 0;
}


/* NF-03: below 800 px the search shrinks to an icon, the path to its last segment */
@media (max-width: 800px) {
  .gb-logo-text,
  .gb-sep,
  .gb-search-text,
  .gb-kbd {
    display: none;
  }

  .gb-search-btn {
    width: auto;
    padding: 6px 8px;
  }

  .gb-search-field {
    width: 34px;
    padding: 6px 8px;
  }

  .gb-search-field:focus-within {
    position: absolute;
    z-index: 950;
    left: 8px;
    right: 8px;
    width: auto;
    max-width: none;
    background: var(--bg-surface);
  }

  .gb-search-slot {
    flex: 0 0 auto;
    min-width: 0;
    margin-left: auto;
  }

  .gb-right {
    margin-left: 0;
    gap: 4px;
  }

  .global-bar {
    padding: 0 8px;
    gap: 6px;
  }
}
</style>
