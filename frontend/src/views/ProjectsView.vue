<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import {
  Plus,
  Trash2,
  FileCode2,
  Download,
  Upload,
  Box,
  LayoutGrid,
  RefreshCw,
  X,
  Settings,
  Building2,
  Pencil,
  MoreHorizontal,
  Users,
  UserCheck,
  Gauge,
  Sparkles,
} from 'lucide-vue-next'
import { api } from '@/services/api'
import { useAuthStore } from '@/stores/auth'
import { useInboxStore } from '@/stores/inbox'
import { useToastStore } from '@/stores/toast'
import GlobalBar from '@/components/shell/GlobalBar.vue'
import MyOwnedEntitiesPanel from '@/components/governance/MyOwnedEntitiesPanel.vue'
import TenantDashboard from '@/components/dashboard/TenantDashboard.vue'
import HomeChatPanel from '@/components/home/HomeChatPanel.vue'
import AskAiButton from '@/components/ui/AskAiButton.vue'
import CreateWorkspaceFromJsonModal from '@/components/modals/CreateWorkspaceFromJsonModal.vue'
import { useHomeChatSeed } from '@/composables/useHomeChatSeed'
import { exportProjectAsArchiMate, formatArchiMateExportToast } from '@/utils/archimateExport'
import { exportProjectAsJson } from '@/utils/projectJsonExport'
import { TEAM_ROLE_LABELS, type MyOwnedEntitiesDto, type ProjectSummaryDto } from '@/types/models'

const router = useRouter()
const route = useRoute()

type HomeTab = 'dashboard' | 'projects' | 'owned' | 'chat'

function homeTabFromQuery(tab: unknown): HomeTab {
  return tab === 'owned' ? 'owned' : tab === 'projects' ? 'projects' : tab === 'chat' ? 'chat' : 'dashboard'
}

// Home view switch: "Übersicht" (default) | "Workspaces" | "Meine Entitäten" (cross-project owner view, independent of the team tab)
const homeTab = ref<HomeTab>(homeTabFromQuery(route.query.tab))
/** The dashboard needs the active tenant; it only loads once the tenant is settled. */
const tenantReady = ref(false)
const ownedData = ref<MyOwnedEntitiesDto | null>(null)
const ownedLoading = ref(false)

async function loadOwnedEntities() {
  ownedLoading.value = true
  try {
    ownedData.value = await api.getMyOwnedEntities()
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Eigene Entitäten konnten nicht geladen werden.')
  } finally {
    ownedLoading.value = false
  }
}

watch(
  () => route.query.tab,
  (tab) => {
    // The user menu links to "Meine Entitäten" while this page may already be open.
    const next = homeTabFromQuery(tab)
    if (next !== homeTab.value) {
      homeTab.value = next
      if (next === 'owned') void loadOwnedEntities()
    }
  },
)

// The AI icon on a card or row asks for the chat tab; the chat panel consumes the seed (new thread + reference chip).
const homeChatSeed = useHomeChatSeed()
watch(
  () => homeChatSeed.requestCounter.value,
  () => {
    if (homeTab.value !== 'chat') setHomeTab('chat')
  },
)

function setHomeTab(tab: HomeTab) {
  homeTab.value = tab
  void router.replace({ query: { tab } })
  if (tab === 'owned') void loadOwnedEntities()
}
const auth = useAuthStore()
const inbox = useInboxStore()
const toast = useToastStore()

const projects = ref<ProjectSummaryDto[]>([])
/** Filter from the global bar (GL-21): name and description, all words must match. */
const searchQuery = ref('')
const filteredProjects = computed(() => {
  const tokens = searchQuery.value.trim().toLowerCase().split(/\s+/).filter(Boolean)
  if (tokens.length === 0) return projects.value
  return projects.value.filter((p) => {
    const haystack = `${p.name} ${p.description ?? ''}`.toLowerCase()
    return tokens.every((t) => haystack.includes(t))
  })
})
const loading = ref(true)
/** Several tenants and none chosen yet: nothing is loaded until the person picks one in the global bar. */
const needsTenantChoice = ref(false)
const errorMsg = ref('')

// Create project modal state
const showCreateModal = ref(false)
const showCreateFromJsonModal = ref(false)
const newName = ref('')
const newDescription = ref('')
const creating = ref(false)
const createError = ref('')

// Edit / Rename project modal state

// Import / Export & Shares state
const exportingProjectId = ref<string | null>(null)
const openMenuProjectId = ref<string | null>(null)

const tenantTeams = computed(() => {
  const ids = tenants.value.find(t => t.id === selectedTenant.value)?.teamIds ?? []
  return auth.memberships.filter(m => ids.includes(m.teamId))
})
const activeMembership = computed(() => tenantTeams.value.find(m => m.teamId === auth.activeTeamId) ?? tenantTeams.value[0])
const editableTenantTeams = computed(() => tenantTeams.value.filter(m => m.role === 'Editor'))
const canCreateInActiveTeam = computed(() => activeMembership.value?.role === 'Editor')

function hasCardMenuActions(proj: ProjectSummaryDto): boolean {
  return !proj.isEmpty || Boolean(proj.canManageProject)
}

function toggleCardMenu(projectId: string) {
  openMenuProjectId.value = openMenuProjectId.value === projectId ? null : projectId
}

function closeCardMenu() {
  openMenuProjectId.value = null
}

function onDocumentClick() {
  if (openMenuProjectId.value) {
    openMenuProjectId.value = null
  }
}

function onDocumentKeyDown(event: KeyboardEvent) {
  if (event.key === 'Escape' && openMenuProjectId.value) {
    openMenuProjectId.value = null
  }
}

async function loadProjects() {
  loading.value = true
  errorMsg.value = ''
  try {
    await auth.refreshMe()
    if (!activeMembership.value) {
      projects.value = []
      return
    }
    projects.value = await api.getProjects(activeMembership.value.teamId)
    // Without any workspace the overview has nothing to show: start on the page where one can be created.
    if (projects.value.length === 0 && !route.query.tab && homeTab.value === 'dashboard') {
      homeTab.value = 'projects'
    }
  } catch (err) {
    errorMsg.value = err instanceof Error ? err.message : 'Workspaces konnten nicht geladen werden.'
  } finally {
    loading.value = false
  }
}

/**
 * The team's own workspaces first, workspaces other teams shared with it in a separate section, so a team does not
 * look as if it "owned" every workspace of the tenant.
 */
const projectGroups = computed(() => {
  const teamId = activeMembership.value?.teamId
  const teamName = activeMembership.value?.teamName ?? 'diesem Team'
  const own = filteredProjects.value.filter((p) => p.teamId === teamId)
  const shared = filteredProjects.value.filter((p) => p.teamId !== teamId)
  if (shared.length === 0) return [{ key: 'own', title: '', items: own }]
  const groups: { key: string; title: string; items: ProjectSummaryDto[] }[] = []
  if (own.length > 0) groups.push({ key: 'own', title: `Workspaces von ${teamName}`, items: own })
  groups.push({ key: 'shared', title: `Mit ${teamName} geteilt`, items: shared })
  return groups
})

const tenants = ref<Awaited<ReturnType<typeof api.getTenants>>>([])
const selectedTenant = ref(sessionStorage.getItem('ea_active_tenant_id') ?? '')
const currentTenant = computed(() => tenants.value.find((t) => t.id === selectedTenant.value) ?? null)
const isCurrentTenantAdmin = computed(() => Boolean(currentTenant.value?.isTenantAdmin))

/** Same behaviour as the tenant menu: a tenant change resets all tenant-bound state with a full page load. */
function selectTenant(id: string) {
  const tenant = tenants.value.find((t) => t.id === id)
  if (!tenant) return
  auth.setActiveTenantId(id)
  auth.setActiveTeamId(tenant.teamIds[0] ?? null)
  window.location.reload()
}

onMounted(async () => {
  try {
    tenants.value = await api.getTenants()
    if (!tenants.value.some(t => t.id === selectedTenant.value)) {
      selectedTenant.value = tenants.value.length === 1 ? tenants.value[0].id : ''
      auth.setActiveTenantId(selectedTenant.value || null)
    }
    if (!selectedTenant.value && tenants.value.length > 1) {
      needsTenantChoice.value = true
      loading.value = false
      return
    }
    tenantReady.value = true
  } catch (err) {
    errorMsg.value = err instanceof Error ? err.message : 'Mandanten konnten nicht geladen werden.'
    return
  }
  void loadProjects()
  void loadOwnedEntities()
  document.addEventListener('click', onDocumentClick)
  document.addEventListener('keydown', onDocumentKeyDown)
})

onBeforeUnmount(() => {
  document.removeEventListener('click', onDocumentClick)
  document.removeEventListener('keydown', onDocumentKeyDown)
})

watch(
  () => auth.activeTeamId,
  (newTeamId, oldTeamId) => {
    if (newTeamId && newTeamId !== oldTeamId) {
      void loadProjects()
    }
  },
)

function selectTeam(teamId: string) {
  auth.setActiveTeamId(teamId)
}

async function createProject() {
  if (!newName.value.trim()) {
    createError.value = 'Bitte einen Workspace-Namen angeben.'
    return
  }
  if (!activeMembership.value) {
    createError.value = 'Kein aktives Team ausgewählt.'
    return
  }
  creating.value = true
  createError.value = ''
  try {
    const created = await api.createProject({
      name: newName.value.trim(),
      description: newDescription.value.trim() || undefined,
      teamId: activeMembership.value.teamId,
    })
    toast.success(`Workspace „${created.name}“ angelegt.`)
    showCreateModal.value = false
    newName.value = ''
    newDescription.value = ''
    await router.push({ name: 'workspace', params: { projectId: created.id } })
  } catch (err) {
    createError.value = err instanceof Error ? err.message : 'Workspace konnte nicht angelegt werden.'
  } finally {
    creating.value = false
  }
}

function openProject(projectId: string) {
  router.push({ name: 'workspace', params: { projectId } })
}

function handleCardClick(projectId: string) {
  if (openMenuProjectId.value) {
    openMenuProjectId.value = null
    return
  }
  openProject(projectId)
}

/** The card's shortcuts lead into the matching tab of the workspace settings (REQ-IA-03 BN-42). */
function openSettings(proj: ProjectSummaryDto, tab: 'general' | 'access' | 'data', format?: 'json' | 'archimate') {
  closeCardMenu()
  void router.push({
    name: 'project-settings',
    params: { projectId: proj.id, tab },
    query: format ? { format } : undefined,
  })
}

function handleMenuExport(proj: ProjectSummaryDto) {
  closeCardMenu()
  void handleExportProject(proj)
}

function handleMenuExportArchiMate(proj: ProjectSummaryDto) {
  closeCardMenu()
  void handleExportProjectArchiMate(proj)
}

async function handleExportProject(proj: ProjectSummaryDto) {
  if (exportingProjectId.value) return
  exportingProjectId.value = proj.id
  try {
    const filename = await exportProjectAsJson(proj.id, proj.name)
    toast.success(`Workspace als „${filename}“ exportiert.`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'JSON-Export fehlgeschlagen.')
  } finally {
    exportingProjectId.value = null
  }
}

async function handleExportProjectArchiMate(proj: ProjectSummaryDto) {
  if (exportingProjectId.value) return
  exportingProjectId.value = proj.id
  try {
    const outcome = await exportProjectAsArchiMate(proj.id, proj.name)
    toast.success(formatArchiMateExportToast('Workspace', outcome))
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'ArchiMate-XML-Export fehlgeschlagen.')
  } finally {
    exportingProjectId.value = null
  }
}

function formatDate(iso: string) {
  try {
    return new Intl.DateTimeFormat('de-DE', {
      dateStyle: 'medium',
      timeStyle: 'short',
    }).format(new Date(iso))
  } catch {
    return iso
  }
}
</script>

<template>
  <div class="projects-shell">
    <GlobalBar v-model:search="searchQuery" />

    <main class="projects-main">
      <div v-if="!needsTenantChoice" class="home-switch" role="tablist" aria-label="Ansicht wählen">
        <button
          type="button"
          role="tab"
          class="home-switch-btn"
          :class="{ active: homeTab === 'dashboard' }"
          :aria-selected="homeTab === 'dashboard'"
          @click="setHomeTab('dashboard')"
        >
          <Gauge :size="14" /> Übersicht
        </button>
        <button
          type="button"
          role="tab"
          class="home-switch-btn"
          :class="{ active: homeTab === 'projects' }"
          :aria-selected="homeTab === 'projects'"
          @click="setHomeTab('projects')"
        >
          <LayoutGrid :size="14" /> Workspaces
        </button>
        <button
          type="button"
          role="tab"
          class="home-switch-btn"
          :class="{ active: homeTab === 'owned' }"
          :aria-selected="homeTab === 'owned'"
          @click="setHomeTab('owned')"
        >
          <UserCheck :size="14" /> Meine Entitäten
          <span v-if="ownedData" class="home-count">{{ ownedData.totalCount }}</span>
          <span
            v-if="ownedData && (ownedData.criticalCount > 0 || ownedData.openIssueCount > 0)"
            class="home-dot"
            :title="`${ownedData.openIssueCount} offene Qualitätsmängel`"
          />
        </button>
        <button
          type="button"
          role="tab"
          class="home-switch-btn"
          :class="{ active: homeTab === 'chat' }"
          :aria-selected="homeTab === 'chat'"
          @click="setHomeTab('chat')"
        >
          <Sparkles :size="14" /> KI-Chat
        </button>
      </div>

      <template v-if="homeTab === 'dashboard' && !needsTenantChoice">
        <div class="page-head">
          <div>
            <h1>Übersicht</h1>
            <p>
              Die Lage deiner Architektur über alle Workspaces, die du lesen darfst: Portfolio, Transformation, Risiken und
              Qualität. Jede Zahl führt in den passenden Bereich eines Workspaces.
            </p>
          </div>
        </div>
        <TenantDashboard v-if="tenantReady" />
        <div v-else class="loading-box">Übersicht wird geladen …</div>
      </template>

      <template v-else-if="homeTab === 'chat' && !needsTenantChoice">
        <div class="page-head">
          <div>
            <h1>KI-Chat</h1>
            <p>
              Frage über alle Workspaces, die du lesen darfst. Die KI wählt die passenden Auswertungen selbst und zeigt
              konkrete Entitäten als Karten mit Aktionen. Änderungen sind nur mit dem Schalter „Änderungen erlauben“
              möglich und durch deine Rolle im jeweiligen Workspace begrenzt.
            </p>
          </div>
        </div>
        <HomeChatPanel :ready="tenantReady" />
      </template>

      <template v-else-if="homeTab === 'owned' && !needsTenantChoice">
        <div class="page-head">
          <div>
            <h1>Meine Entitäten</h1>
            <p>
              Alle Elemente und Views, für die du als Owner eingetragen bist – über alle Workspaces hinweg,
              mit Qualitätsampel, offenen Mängeln und Schnellpflege.
            </p>
          </div>
        </div>
        <MyOwnedEntitiesPanel :data="ownedData" :loading="ownedLoading" @reload="loadOwnedEntities" />
      </template>

      <template v-else>
      <div v-if="needsTenantChoice" class="page-head">
        <div>
          <h1>Mandant wählen</h1>
          <p>Du gehörst mehreren Mandanten an. Wähle den Mandanten, dessen Workspaces du sehen möchtest.</p>
        </div>
      </div>
      <div v-else class="page-head">
        <div>
          <h1>Architektur-Workspaces</h1>
          <p v-if="activeMembership && activeMembership.role === 'Editor'">
            Erstelle einen leeren Workspace (Start bei null), importiere ein Modell per JSON oder ArchiMate-XML oder
            arbeite gemeinsam im Team in Echtzeit an ArchiMate-, UML- und BPMN-Modellen.
          </p>
          <p v-else-if="activeMembership">
            Du hast in diesem Team die Rolle <strong>{{ TEAM_ROLE_LABELS[activeMembership.role] }}</strong>
            (Lesezugriff auf Workspaces, Views sowie PNG-, PDF- und JSON-Export).
          </p>
          <p v-else>
            Deinem Konto ist derzeit noch kein Team zugewiesen.
          </p>
        </div>

        <div class="head-actions">
          <button class="btn btn-secondary" type="button" @click="loadProjects">
            <RefreshCw :size="15" /> Aktualisieren
          </button>
          <button
            v-if="editableTenantTeams.length > 0"
            class="btn btn-secondary"
            type="button"
            @click="showCreateFromJsonModal = true"
          >
            <Upload :size="15" /> Aus Datei importieren
          </button>
          <button
            v-if="canCreateInActiveTeam"
            class="btn btn-primary"
            type="button"
            @click="showCreateModal = true"
          >
            <Plus :size="16" /> Neuen Workspace anlegen
          </button>
        </div>
      </div>

      <!-- Team switcher: only relevant for the workspace list (team is the container of workspaces) -->
      <div v-if="tenantTeams.length > 0 && !needsTenantChoice" class="team-bar">
        <span class="team-bar-label">
          <Building2 :size="14" /> Team:
        </span>
        <div class="team-tabs">
          <button
            v-for="m in tenantTeams"
            :key="m.teamId"
            type="button"
            class="team-tab"
            :class="{ active: activeMembership?.teamId === m.teamId }"
            @click="selectTeam(m.teamId)"
          >
            <span>{{ m.teamName }}</span>
            <span class="role-pill">{{ TEAM_ROLE_LABELS[m.role] }}</span>
          </button>
        </div>
      </div>

      <div v-if="errorMsg" class="alert-error">{{ errorMsg }}</div>

      <div v-if="loading" class="loading-box">Workspaces werden geladen …</div>

      <div v-else-if="needsTenantChoice" class="projects-grid" aria-label="Mandanten">
        <article
          v-for="tenant in tenants"
          :key="tenant.id"
          class="project-card"
          role="button"
          tabindex="0"
          :aria-label="`Mandant „${tenant.name}“ öffnen`"
          @click="selectTenant(tenant.id)"
          @keydown.enter.self="selectTenant(tenant.id)"
          @keydown.space.self.prevent="selectTenant(tenant.id)"
        >
          <div class="card-top">
            <div class="card-title-row">
              <h2 class="card-title"><Building2 :size="16" class="tenant-card-icon" /> {{ tenant.name }}</h2>
              <div class="card-header-right">
                <span v-if="tenant.isTenantAdmin" class="badge badge-archi">Mandanten-Admin</span>
                <span v-if="inbox.unreadForTenant(tenant.id) > 0" class="badge badge-warning">
                  {{ inbox.unreadForTenant(tenant.id) }} neu
                </span>
              </div>
            </div>
          </div>
          <div class="card-meta tenant-card-meta">
            <span>{{ tenant.teamIds.length }} {{ tenant.teamIds.length === 1 ? 'Team' : 'Teams' }}</span>
          </div>
        </article>
      </div>

      <div v-else-if="!activeMembership" class="empty-state">
        <h3>Noch keinem Team zugeordnet</h3>
        <p v-if="auth.isSuperAdmin">
          Du bist als Super Admin angemeldet. Verwalte Teams &amp; Einladungen in den Mandanten- oder
          System-Einstellungen, oder ordne dich selbst einem Team zu, um dessen Workspaces zu sehen.
        </p>
        <p v-else-if="isCurrentTenantAdmin">
          Du bist Mandanten-Admin in „{{ currentTenant?.name }}“, aber noch keinem Team zugeordnet.
          Lege in den Mandanten-Einstellungen ein Team an oder weise dich einem Team zu.
        </p>
        <p v-else>
          Bitte wende dich an deine Mandanten-Administration, damit du einem Team zugewiesen oder eingeladen wirst.
        </p>
        <div v-if="auth.isSuperAdmin || isCurrentTenantAdmin" style="display: flex; gap: 8px; flex-wrap: wrap; justify-content: center">
          <button
            v-if="currentTenant && (auth.isSuperAdmin || isCurrentTenantAdmin)"
            class="btn"
            :class="auth.isSuperAdmin ? 'btn-secondary' : 'btn-primary'"
            type="button"
            @click="router.push({ name: 'tenant-admin', params: { tenantId: currentTenant.id, tab: 'teams' } })"
          >
            <Settings :size="15" /> Mandanten-Einstellungen
          </button>
          <button
            v-if="auth.isSuperAdmin"
            class="btn btn-primary"
            type="button"
            @click="router.push({ name: 'platform-admin-tenants' })"
          >
            <Settings :size="15" /> System-Einstellungen
          </button>
        </div>
      </div>

      <div v-else-if="projects.length === 0" class="empty-state">
        <h3>Noch keine Workspaces im Team „{{ activeMembership.teamName }}“</h3>
        <p v-if="canCreateInActiveTeam">
          Lege den ersten leeren Workspace für dein Team an und starte direkt im Modell-Workspace.
        </p>
        <p v-else>
          Sobald jemand mit der Rolle Bearbeiten in diesem Team einen Workspace anlegt, erscheint es hier automatisch.
        </p>
        <button
          v-if="canCreateInActiveTeam"
          class="btn btn-primary"
          type="button"
          @click="showCreateModal = true"
        >
          <Plus :size="16" /> Neuen Workspace anlegen
        </button>
      </div>

      <div v-else-if="filteredProjects.length === 0" class="empty-state">
        <h3>Keine Treffer</h3>
        <p>Kein Workspace passt zu „{{ searchQuery }}“. Gesucht wird in Name und Beschreibung.</p>
        <button class="btn btn-secondary" type="button" @click="searchQuery = ''">Suche zurücksetzen</button>
      </div>

      <template v-else>
      <section v-for="group in projectGroups" :key="group.key" class="project-group">
      <h2 v-if="group.title" class="group-title">
        {{ group.title }} <span class="group-count">{{ group.items.length }}</span>
      </h2>
      <div class="projects-grid">
        <article
          v-for="proj in group.items"
          :key="proj.id"
          class="project-card"
          :class="{ 'menu-open': openMenuProjectId === proj.id }"
          role="button"
          tabindex="0"
          :aria-label="
            proj.currentUserRole === 'Editor'
              ? `Workspace „${proj.name}“ öffnen`
              : `Workspace „${proj.name}“ ansehen`
          "
          @click="handleCardClick(proj.id)"
          @keydown.enter.self="openProject(proj.id)"
          @keydown.space.self.prevent="openProject(proj.id)"
        >
          <div class="card-top">
            <div class="card-title-row">
              <h2 class="card-title">{{ proj.name }}</h2>
              <div class="card-header-right">
                <span v-if="proj.isEmpty" class="badge badge-warning">Leer</span>
                <span v-else class="badge badge-archi">Aktiv</span>

                <AskAiButton
                  v-if="!proj.isEmpty"
                  :label="proj.name"
                  :prompt="`Gib mir einen Überblick über den Workspace „${proj.name}“ und sage, was ich zuerst angehen sollte.`"
                  :focus="{ source: 'workspace', label: proj.name, projectId: proj.id }"
                />

                <div v-if="hasCardMenuActions(proj)" class="card-menu-wrap" @click.stop>
                  <button
                    class="icon-btn card-menu-trigger"
                    :class="{ active: openMenuProjectId === proj.id }"
                    type="button"
                    title="Workspace-Aktionen"
                    aria-label="Workspace-Aktionen"
                    aria-haspopup="menu"
                    :aria-expanded="openMenuProjectId === proj.id"
                    @click="toggleCardMenu(proj.id)"
                  >
                    <MoreHorizontal :size="16" />
                  </button>

                  <div v-if="openMenuProjectId === proj.id" class="card-menu" role="menu">
                    <button
                      v-if="proj.isEmpty && proj.canManageProject"
                      class="card-menu-item"
                      type="button"
                      role="menuitem"
                      @click="openSettings(proj, 'data')"
                    >
                      <Upload :size="14" />
                      <span>Daten importieren</span>
                    </button>
                    <button title="Katalogreferenzen werden als eigenständige Modellelemente exportiert."
                      v-else-if="!proj.isEmpty"
                      class="card-menu-item"
                      type="button"
                      role="menuitem"
                      :disabled="exportingProjectId === proj.id"
                      @click="handleMenuExport(proj)"
                    >
                      <Download :size="14" />
                      <span>
                        {{ exportingProjectId === proj.id ? 'Exportiert …' : 'JSON exportieren' }}
                      </span>
                    </button>

                    <button
                      v-if="!proj.isEmpty"
                      title="ArchiMate-Bestand im Open Exchange Format (AMEFF) exportieren."
                      class="card-menu-item"
                      type="button"
                      role="menuitem"
                      :disabled="exportingProjectId === proj.id"
                      @click="handleMenuExportArchiMate(proj)"
                    >
                      <FileCode2 :size="14" />
                      <span>
                        {{ exportingProjectId === proj.id ? 'Exportiert …' : 'ArchiMate-XML exportieren' }}
                      </span>
                    </button>

                    <button
                      v-if="!proj.isEmpty && proj.canManageProject"
                      class="card-menu-item"
                      type="button"
                      role="menuitem"
                      @click="openSettings(proj, 'data', 'archimate')"
                    >
                      <Upload :size="14" />
                      <span>ArchiMate-XML importieren …</span>
                    </button>

                    <button
                      v-if="proj.canManageProject"
                      class="card-menu-item"
                      type="button"
                      role="menuitem"
                      @click="openSettings(proj, 'access')"
                    >
                      <Users :size="14" />
                      <span>Freigaben verwalten</span>
                    </button>

                    <button
                      v-if="proj.canManageProject"
                      class="card-menu-item"
                      type="button"
                      role="menuitem"
                      @click="openSettings(proj, 'general')"
                    >
                      <Pencil :size="14" />
                      <span>Bearbeiten</span>
                    </button>

                    <div
                      v-if="proj.canManageProject"
                      class="card-menu-divider"
                      role="separator"
                    />

                    <button
                      v-if="proj.canManageProject"
                      class="card-menu-item danger"
                      type="button"
                      role="menuitem"
                      @click="openSettings(proj, 'data')"
                    >
                      <Trash2 :size="14" />
                      <span>Löschen</span>
                    </button>
                  </div>
                </div>
              </div>
            </div>
            <p class="card-desc">
              {{ proj.description || 'Keine Beschreibung hinterlegt.' }}
            </p>
          </div>

          <div class="card-stats">
            <span class="stat-pill">
              <Box :size="13" /> {{ proj.elementCount }} Elemente
            </span>
            <span class="stat-pill">
              <LayoutGrid :size="13" /> {{ proj.viewCount }} Views
            </span>
            <span
              v-if="activeMembership && proj.teamId !== activeMembership.teamId"
              class="stat-pill stat-shared"
              :title="`Geteilter Workspace von ${proj.teamName}`"
            >
              <Users :size="12" /> Geteilt · {{ proj.teamName }}
            </span>
            <span
              v-else-if="(proj.sharedTeamCount ?? 0) > 0"
              class="stat-pill stat-shared"
              :title="`Für ${proj.sharedTeamCount} weitere Abteilung(en) freigegeben`"
            >
              <Users :size="12" /> +{{ proj.sharedTeamCount }} Abt.
            </span>
            <span class="stat-date">Erstellt: {{ formatDate(proj.createdAt) }}</span>
          </div>
        </article>
      </div>
      </section>
      </template>
      </template>
    </main>

    <!-- Create Project Modal -->
    <CreateWorkspaceFromJsonModal
      v-if="showCreateFromJsonModal && editableTenantTeams.length > 0"
      :teams="editableTenantTeams"
      :default-team-id="activeMembership?.teamId"
      @close="showCreateFromJsonModal = false"
    />

    <div v-if="showCreateModal" class="modal-backdrop" @click.self="showCreateModal = false">
      <div class="modal-card">
        <div class="modal-header">
          <h3 class="modal-title">
            <Plus :size="18" />
            Neuen Workspace anlegen
          </h3>
          <button class="icon-btn" type="button" @click="showCreateModal = false">
            <X :size="17" />
          </button>
        </div>

        <form @submit.prevent="createProject">
          <div class="modal-body">
            <div v-if="createError" class="alert-error">{{ createError }}</div>

            <div class="alert-info">
              Der Workspace wird im Team <strong>{{ activeMembership?.teamName }}</strong> angelegt
              und ist ausschliesslich für Mitglieder dieses Teams sichtbar.
            </div>

            <div class="form-group">
              <label class="form-label" for="proj-name">Workspace-Name *</label>
              <input
                id="proj-name"
                v-model="newName"
                type="text"
                class="form-input"
                placeholder="z. B. Energiehandel Applikationsarchitektur"
                autofocus
                required
              />
            </div>

            <div class="form-group">
              <label class="form-label" for="proj-desc">Beschreibung</label>
              <textarea
                id="proj-desc"
                v-model="newDescription"
                class="form-textarea"
                placeholder="Optionale Workspace-Beschreibung …"
              />
            </div>
          </div>

          <div class="modal-footer">
            <button class="btn btn-secondary" type="button" @click="showCreateModal = false">
              Abbrechen
            </button>
            <button class="btn btn-primary" type="submit" :disabled="creating">
              {{ creating ? 'Wird angelegt …' : 'Workspace anlegen & öffnen' }}
            </button>
          </div>
        </form>
      </div>
    </div>

    <!-- MCP Server & Personal Access Tokens Modal -->
  </div>
</template>

<style scoped>
.projects-shell {
  min-height: 100vh;
  display: flex;
  flex-direction: column;
  background: var(--bg-app);
}

.projects-main {
  width: 100%;
  max-width: 1160px;
  margin: 0 auto;
  padding: 24px 24px 48px;
}

.team-bar {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
  margin-bottom: 20px;
  padding: 10px 14px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
}

.team-bar-label {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  font-size: 12px;
  font-weight: 700;
  color: var(--text-secondary);
}

.team-tabs {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 6px;
}

.team-tab {
  display: inline-flex;
  align-items: center;
  gap: 7px;
  padding: 6px 11px;
  border-radius: 8px;
  border: 1px solid var(--border);
  background: var(--bg-subtle);
  font-size: 12.5px;
  font-weight: 600;
  color: var(--text-primary);
  cursor: pointer;
  transition: border-color 0.14s ease, background 0.14s ease;
}

.team-tab:hover {
  border-color: var(--accent);
}

.team-tab.active {
  border-color: var(--accent);
  background: var(--accent-soft);
  color: var(--accent);
}

.role-pill {
  font-size: 10.5px;
  font-weight: 600;
  padding: 1px 6px;
  border-radius: 999px;
  background: rgba(15, 23, 42, 0.08);
  color: var(--text-secondary);
}

.team-tab.active .role-pill {
  background: #ffffff;
  color: var(--accent);
}

.home-switch {
  display: inline-flex;
  gap: 2px;
  padding: 3px;
  margin-bottom: 18px;
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  background: var(--bg-subtle);
}

.home-switch-btn {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  padding: 6px 12px;
  border: 0;
  border-radius: var(--radius-sm);
  background: transparent;
  color: var(--text-secondary);
  font: inherit;
  font-size: 13px;
  font-weight: 600;
  cursor: pointer;
  position: relative;
}

.home-switch-btn.active {
  background: var(--bg-surface);
  color: var(--accent);
  box-shadow: var(--shadow-xs);
}

.home-count {
  min-width: 18px;
  padding: 0 5px;
  border-radius: 999px;
  background: var(--border);
  color: var(--text-primary);
  font-size: 11px;
  text-align: center;
}

.home-dot {
  width: 7px;
  height: 7px;
  border-radius: 50%;
  background: var(--warning);
}

.page-head {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 16px;
  margin-bottom: 24px;
  flex-wrap: wrap;
}

.page-head h1 {
  margin: 0 0 6px;
  font-size: 22px;
  font-weight: 800;
}

.page-head p {
  margin: 0;
  color: var(--text-secondary);
  max-width: 680px;
}

.head-actions {
  display: flex;
  align-items: center;
  gap: 8px;
}

.loading-box,
.empty-state {
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  padding: 40px 24px;
  text-align: center;
  color: var(--text-secondary);
}

.empty-state h3 {
  margin: 0 0 6px;
  color: var(--text-primary);
}

.empty-state p {
  margin: 0 0 18px;
}

.project-group + .project-group {
  margin-top: 28px;
}

.group-title {
  display: flex;
  align-items: center;
  gap: 8px;
  margin: 0 0 12px;
  font-size: 13px;
  font-weight: 700;
  color: var(--text-secondary);
}

.group-count {
  padding: 0 7px;
  border-radius: 999px;
  background: var(--bg-hover);
  color: var(--text-muted);
  font-size: 11px;
  line-height: 18px;
}

.projects-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(330px, 1fr));
  gap: 16px;
}

.project-card {
  position: relative;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  padding: 18px 20px;
  display: flex;
  flex-direction: column;
  justify-content: space-between;
  gap: 14px;
  box-shadow: var(--shadow-xs);
  cursor: pointer;
  transition: border-color 0.14s ease, box-shadow 0.14s ease;
}

.project-card:hover {
  border-color: var(--accent);
  box-shadow: var(--shadow-sm);
}

.project-card:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 2px;
}

.project-card.menu-open {
  z-index: 20;
}

.card-title-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  margin-bottom: 6px;
}

.tenant-card-icon {
  vertical-align: -2px;
  margin-right: 4px;
  color: var(--text-muted);
}

.tenant-card-meta {
  color: var(--text-muted);
  font-size: 12px;
}

.card-title {
  margin: 0;
  font-size: 16px;
  font-weight: 700;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  transition: color 0.14s ease;
}

.project-card:hover .card-title {
  color: var(--accent);
}

.card-header-right {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-shrink: 0;
}

.card-menu-wrap {
  position: relative;
}

.card-menu-trigger {
  width: 28px;
  height: 28px;
  border-radius: var(--radius-sm);
  color: var(--text-secondary);
}

.card-menu-trigger:hover,
.card-menu-trigger.active {
  background: var(--bg-hover);
  color: var(--text-primary);
}

.card-menu {
  position: absolute;
  top: calc(100% + 5px);
  right: 0;
  min-width: 185px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  box-shadow: var(--shadow-md);
  padding: 4px;
  z-index: 30;
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.card-menu-item {
  display: flex;
  align-items: center;
  gap: 8px;
  width: 100%;
  padding: 7px 10px;
  border: none;
  border-radius: var(--radius-sm);
  background: transparent;
  color: var(--text-primary);
  font-size: 12.5px;
  font-weight: 500;
  text-align: left;
  cursor: pointer;
  transition: background 0.12s ease, color 0.12s ease;
}

.card-menu-item:hover:not(:disabled) {
  background: var(--bg-hover);
}

.card-menu-item:disabled {
  opacity: 0.5;
  cursor: not-allowed;
}

.card-menu-item.danger {
  color: var(--danger);
}

.card-menu-item.danger:hover:not(:disabled) {
  background: var(--danger-soft);
  color: var(--danger);
}

.card-menu-divider {
  height: 1px;
  background: var(--border);
  margin: 3px 4px;
}

.card-desc {
  margin: 0;
  font-size: 12.5px;
  color: var(--text-secondary);
  min-height: 36px;
}

.card-stats {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 10px;
  font-size: 12px;
  color: var(--text-secondary);
  padding-top: 10px;
  border-top: 1px solid var(--border);
}

.stat-pill {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  font-weight: 500;
}

.stat-date {
  margin-left: auto;
  font-size: 11px;
  color: var(--text-muted);
}
</style>
