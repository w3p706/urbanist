<script setup lang="ts">
import { triggerDownload } from "@/utils/projectJsonExport"
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import {
  Building2,
  Download,
  KeyRound,
  Layers,
  MailPlus,
  MoreHorizontal,
  Pencil,
  Plug,
  Plus,
  Power,
  RefreshCw,
  ShieldCheck,
  Sparkles,
  Trash2,
  Upload,
  UserCheck,
  UserPlus,
  UserX,
  Users,
  X,
} from 'lucide-vue-next'
import { api } from '@/services/api'
import { useAuthStore } from '@/stores/auth'
import { useToastStore } from '@/stores/toast'
import AdminAiProvidersTab from '@/components/AdminAiProvidersTab.vue'
import GlobalBar from '@/components/shell/GlobalBar.vue'
import {
  MCP_SCOPE_LABELS,
  TEAM_ROLE_LABELS,
  type AdminInvitationDto,
  type AdminPersonalAccessTokenDto,
  type AdminTeamDto,
  type AdminTeamMemberDto,
  type AdminUserDto,
  type TeamRole,
} from '@/types/models'

const auth = useAuthStore()
const toast = useToastStore()

const activeTab = ref<'teams' | 'tenant' | 'users' | 'ai' | 'mcp'>('teams')
const aiTabRef = ref<InstanceType<typeof AdminAiProvidersTab> | null>(null)
const loading = ref(true)
const teams = ref<AdminTeamDto[]>([])
const users = ref<AdminUserDto[]>([])
const mcpTokens = ref<AdminPersonalAccessTokenDto[]>([])
const mcpTokenSearch = ref('')

const adminTenants = ref<Awaited<ReturnType<typeof api.listAllTenants>>>([])
const managementTenant = ref(sessionStorage.getItem('ea_management_tenant_id') ?? '')
const administrator = ref('')
const assigningTenantAdmin = ref(false)
const tenantMembers = ref<Awaited<ReturnType<typeof api.tenantMembers>>>([])

// Create Tenant modal
const showCreateTenantModal = ref(false)
const newTenantName = ref('')
const newTenantAdminId = ref('')
const creatingTenant = ref(false)

const activeManagementTenantName = computed(
  () => adminTenants.value.find(t => t.id === managementTenant.value)?.name ?? 'Aktiver Mandant',
)

const activeUsersForTenantAdmin = computed(() => users.value.filter(u => u.isActive))

async function removeTenantMembership(member: { id: string; displayName: string }) {
  if (
    !window.confirm(
      `„${member.displayName}“ den Zugriff auf diesen Mandanten sowie alle zugehörigen Teams und Workspaces entziehen?`,
    )
  ) {
    return
  }
  try {
    await api.removeTenantMember(managementTenant.value, member.id)
    toast.info(`Mandantenzugriff für „${member.displayName}“ entzogen.`)
    await loadAll()
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Zugriff konnte nicht entzogen werden.')
  }
}

async function handleAssignTenantAdmin() {
  if (!managementTenant.value || !administrator.value) return
  assigningTenantAdmin.value = true
  try {
    await api.setTenantAdmin(managementTenant.value, administrator.value, true)
    administrator.value = ''
    await changeManagementTenant()
    toast.success('Mandanten-Administrator zugewiesen.')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Zuweisung fehlgeschlagen.')
  } finally {
    assigningTenantAdmin.value = false
  }
}

const managedTenant = computed(() => adminTenants.value.find(t => t.id === managementTenant.value))
const changingTenant = ref(false)
const tenantMenuOpen = ref(false)

function closeTenantMenu() {
  tenantMenuOpen.value = false
}

function onDocumentClick() {
  if (tenantMenuOpen.value) tenantMenuOpen.value = false
}

function onDocumentKeyDown(event: KeyboardEvent) {
  if (event.key === 'Escape' && tenantMenuOpen.value) tenantMenuOpen.value = false
}

function triggerTenantAction(action: 'export' | 'rename' | 'status' | 'delete') {
  closeTenantMenu()
  void manageTenant(action)
}

const tenantImportFile = ref<HTMLInputElement | null>(null)

async function importTenant(event: Event) {
  const input = event.target as HTMLInputElement
  const file = input.files?.[0]
  input.value = ''
  if (!file || changingTenant.value) return
  changingTenant.value = true
  try {
    const tenant = await api.importTenant(await file.text())
    managementTenant.value = tenant.id
    await changeManagementTenant()
    toast.success(`Mandant „${tenant.name}“ importiert.`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Mandantenimport fehlgeschlagen.')
  } finally {
    changingTenant.value = false
  }
}

async function manageTenant(action: 'rename' | 'status' | 'delete' | 'export') {
  const tenant = managedTenant.value
  if (!tenant || changingTenant.value) return
  changingTenant.value = true
  try {
    if (action === 'export') {
      const data = await api.exportTenant(tenant.id)
      triggerDownload(new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' }), `mandant-${tenant.id}.json`)
      return
    }
    if (action === 'rename') {
      const name = window.prompt('Neuer Mandantenname', tenant.name)?.trim()
      if (!name || name === tenant.name) return
      if (name.length > 200) { toast.error('Der Name darf maximal 200 Zeichen enthalten.'); return }
      await api.updateTenant(tenant.id, { name })
    } else if (action === 'delete') {
      if (!window.confirm(`Mandant „${tenant.name}“ mit allen Teams und Workspaces endgültig löschen?`)) return
      await api.deleteTenant(tenant.id)
    } else {
      if (tenant.isActive && !window.confirm(`Mandant „${tenant.name}“ deaktivieren und den Zugriff für alle Mitglieder sperren?`)) return
      await api.updateTenant(tenant.id, { isActive: !tenant.isActive })
    }
    await loadAll()
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Die Mandantenaktion ist fehlgeschlagen.')
  } finally {
    changingTenant.value = false
  }
}

async function handleCreateTenant() {
  if (!newTenantName.value.trim() || !newTenantAdminId.value) return
  creatingTenant.value = true
  try {
    const tenant = await api.createTenant(newTenantName.value.trim(), newTenantAdminId.value)
    managementTenant.value = tenant.id
    showCreateTenantModal.value = false
    newTenantName.value = ''
    newTenantAdminId.value = ''
    await changeManagementTenant()
    toast.success(`Mandant „${tenant.name}“ angelegt.`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Mandant konnte nicht angelegt werden.')
  } finally {
    creatingTenant.value = false
  }
}

async function changeManagementTenant() {
  sessionStorage.setItem('ea_management_tenant_id', managementTenant.value)
  selectedTeamId.value = null
  await loadAll()
}

const selectedTeamId = ref<string | null>(null)
const teamMembers = ref<AdminTeamMemberDto[]>([])
const teamInvitations = ref<AdminInvitationDto[]>([])
const loadingTeamDetails = ref(false)

// Create Team modal
const showCreateTeamModal = ref(false)
const newTeamName = ref('')
const newTeamDesc = ref('')
const creatingTeam = ref(false)

// Invite User form
const inviteEmail = ref('')
const inviteRole = ref<TeamRole>('Editor')
const sendingInvite = ref(false)

// Assign existing user to team form
const assignUserId = ref('')
const assignRole = ref<TeamRole>('Editor')
const assigningMember = ref(false)

// Direct Create User modal
const showCreateUserModal = ref(false)
const newUserEmail = ref('')
const newUserDisplayName = ref('')
const newUserPassword = ref('')
const newUserIsSuperAdmin = ref(false)
const newUserInitialTeamId = ref('')
const newUserInitialRole = ref<TeamRole>('Editor')
const creatingUser = ref(false)

// Password Reset modal
const resetTargetUser = ref<AdminUserDto | null>(null)
const directResetPassword = ref('')
const resettingPassword = ref(false)
const sendingResetEmail = ref(false)

const ALL_ROLES: TeamRole[] = ['Editor', 'Commenter', 'Viewer']

const selectedTeam = computed(
  () => teams.value.find((t) => t.id === selectedTeamId.value) ?? null,
)

const availableUsersForSelectedTeam = computed(() => {
  const memberIds = new Set(teamMembers.value.map((m) => m.userId))
  return users.value.filter((u) => !memberIds.has(u.id))
})

const filteredMcpTokens = computed(() => {
  const q = mcpTokenSearch.value.trim().toLowerCase()
  if (!q) return mcpTokens.value
  return mcpTokens.value.filter(
    (t) =>
      t.name.toLowerCase().includes(q) ||
      t.userDisplayName.toLowerCase().includes(q) ||
      t.userEmail.toLowerCase().includes(q) ||
      (t.scopedProjectName?.toLowerCase().includes(q) ?? false) ||
      t.tokenHint.toLowerCase().includes(q),
  )
})

const activeMcpTokenCount = computed(
  () => mcpTokens.value.filter((t) => t.status === 'Active').length,
)

async function loadAll() {
  loading.value = true
  try {
    if (auth.isSuperAdmin) {
      adminTenants.value = await api.listAllTenants()
      if (!adminTenants.value.some(t => t.id === managementTenant.value)) {
        managementTenant.value = adminTenants.value[0]?.id ?? ''
        sessionStorage.setItem('ea_management_tenant_id', managementTenant.value)
      }
    }
    if (!auth.isSuperAdmin) managementTenant.value = sessionStorage.getItem('ea_active_tenant_id') ?? ''
    tenantMembers.value = managementTenant.value ? await api.tenantMembers(managementTenant.value) : []
    const [tList, uList, patList] = await Promise.all([
      managementTenant.value ? api.adminGetTeams() : Promise.resolve([]),
      auth.isSuperAdmin ? api.adminGetUsers() : Promise.resolve([]),
      auth.isSuperAdmin ? api.adminGetMcpTokens() : Promise.resolve([]),
    ])
    teams.value = tList
    users.value = uList
    mcpTokens.value = patList

    if (tList.length > 0) {
      if (!selectedTeamId.value || !tList.some((t) => t.id === selectedTeamId.value)) {
        selectedTeamId.value = tList[0].id
      }
      await loadTeamDetails(selectedTeamId.value)
    } else {
      selectedTeamId.value = null
      teamMembers.value = []
      teamInvitations.value = []
    }
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Admin-Daten konnten nicht geladen werden.')
  } finally {
    loading.value = false
  }
}

async function loadTeamDetails(teamId: string) {
  loadingTeamDetails.value = true
  try {
    const [members, invites] = await Promise.all([
      api.adminGetTeamMembers(teamId),
      api.adminGetTeamInvitations(teamId),
    ])
    teamMembers.value = members
    teamInvitations.value = invites
    assignUserId.value = ''
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Team-Details konnten nicht geladen werden.')
  } finally {
    loadingTeamDetails.value = false
  }
}

watch(selectedTeamId, (newId) => {
  if (newId) {
    void loadTeamDetails(newId)
  }
})

onMounted(() => {
  void loadAll()
  document.addEventListener('click', onDocumentClick)
  document.addEventListener('keydown', onDocumentKeyDown)
})

onBeforeUnmount(() => {
  document.removeEventListener('click', onDocumentClick)
  document.removeEventListener('keydown', onDocumentKeyDown)
})

async function handleCreateTeam() {
  if (!newTeamName.value.trim()) return
  creatingTeam.value = true
  try {
    const created = await api.adminCreateTeam({
      name: newTeamName.value.trim(),
      description: newTeamDesc.value.trim() || undefined,
    })
    toast.success(`Team „${created.name}“ erstellt.`)
    showCreateTeamModal.value = false
    newTeamName.value = ''
    newTeamDesc.value = ''
    await loadAll()
    selectedTeamId.value = created.id
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Team konnte nicht erstellt werden.')
  } finally {
    creatingTeam.value = false
  }
}

async function handleDeleteTeam(team: AdminTeamDto) {
  if (!window.confirm(`Team „${team.name}“ wirklich löschen?`)) return
  try {
    await api.adminDeleteTeam(team.id)
    toast.info(`Team „${team.name}“ gelöscht.`)
    await loadAll()
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Team konnte nicht gelöscht werden.')
  }
}

async function handleSendInvitation() {
  if (!selectedTeamId.value || !inviteEmail.value.trim()) return
  sendingInvite.value = true
  try {
    const inv = await api.adminCreateTeamInvitation(selectedTeamId.value, {
      email: inviteEmail.value.trim(),
      role: inviteRole.value,
    })
    toast.success(`Einladung an ${inv.email} wurde in die Mail-Outbox eingereiht.`)
    inviteEmail.value = ''
    await Promise.all([loadTeamDetails(selectedTeamId.value), refreshTeamCounts()])
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Einladung konnte nicht erstellt werden.')
  } finally {
    sendingInvite.value = false
  }
}

async function handleRevokeInvitation(inv: AdminInvitationDto) {
  if (!selectedTeamId.value) return
  try {
    await api.adminRevokeInvitation(inv.id)
    toast.info(`Einladung für ${inv.email} widerrufen.`)
    await Promise.all([loadTeamDetails(selectedTeamId.value), refreshTeamCounts()])
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Einladung konnte nicht widerrufen werden.')
  }
}

async function handleAssignExistingMember() {
  if (!selectedTeamId.value || !assignUserId.value) return
  assigningMember.value = true
  try {
    await api.adminUpsertTeamMember(selectedTeamId.value, assignUserId.value, assignRole.value)
    toast.success('Mitglied zum Team hinzugefügt.')
    await Promise.all([loadTeamDetails(selectedTeamId.value), refreshTeamCounts(), auth.refreshMe()])
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Mitglied konnte nicht zugewiesen werden.')
  } finally {
    assigningMember.value = false
  }
}

async function handleChangeMemberRole(member: AdminTeamMemberDto, newRole: TeamRole) {
  try {
    await api.adminUpsertTeamMember(member.teamId, member.userId, newRole)
    member.role = newRole
    toast.success(`Rolle für ${member.displayName} auf ${newRole} geändert.`)
    if (member.userId === auth.user?.id) {
      await auth.refreshMe()
    }
    users.value = await api.adminGetUsers()
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Rolle konnte nicht geändert werden.')
  }
}

async function handleRemoveMember(member: AdminTeamMemberDto) {
  if (!window.confirm(`${member.displayName} aus dem Team entfernen?`)) return
  try {
    await api.adminRemoveTeamMember(member.teamId, member.userId)
    toast.info(`${member.displayName} aus dem Team entfernt.`)
    await Promise.all([loadTeamDetails(member.teamId), refreshTeamCounts(), auth.refreshMe()])
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Mitglied konnte nicht entfernt werden.')
  }
}

async function handleCreateUser() {
  if (!newUserEmail.value.trim() || !newUserDisplayName.value.trim() || newUserPassword.value.length < 8) {
    toast.error('Bitte E-Mail, Anzeigename und ein Passwort mit mindestens 8 Zeichen angeben.')
    return
  }
  creatingUser.value = true
  try {
    const created = await api.adminCreateUser({
      email: newUserEmail.value.trim(),
      displayName: newUserDisplayName.value.trim(),
      password: newUserPassword.value,
      isSuperAdmin: newUserIsSuperAdmin.value,
      initialTeamId: newUserInitialTeamId.value || null,
      initialTeamRole: newUserInitialTeamId.value ? newUserInitialRole.value : null,
    })
    toast.success(`Benutzer „${created.displayName}“ angelegt.`)
    showCreateUserModal.value = false
    newUserEmail.value = ''
    newUserDisplayName.value = ''
    newUserPassword.value = ''
    newUserIsSuperAdmin.value = false
    newUserInitialTeamId.value = ''
    await loadAll()
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Benutzer konnte nicht angelegt werden.')
  } finally {
    creatingUser.value = false
  }
}

async function handleToggleUserActive(u: AdminUserDto) {
  try {
    const updated = await api.adminUpdateUser(u.id, { isActive: !u.isActive })
    u.isActive = updated.isActive
    toast.info(
      updated.isActive
        ? `Konto „${u.displayName}“ aktiviert.`
        : `Konto „${u.displayName}“ deaktiviert.`,
    )
    if (selectedTeamId.value) {
      await loadTeamDetails(selectedTeamId.value)
    }
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Benutzerstatus konnte nicht geändert werden.')
  }
}

async function handleToggleSuperAdmin(u: AdminUserDto) {
  try {
    const updated = await api.adminUpdateUser(u.id, { isSuperAdmin: !u.isSuperAdmin })
    u.isSuperAdmin = updated.isSuperAdmin
    toast.info(
      updated.isSuperAdmin
        ? `„${u.displayName}“ ist jetzt Super Admin.`
        : `Super-Admin-Recht für „${u.displayName}“ entfernt.`,
    )
    if (u.id === auth.user?.id) {
      await auth.refreshMe()
    }
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Super-Admin-Status konnte nicht geändert werden.')
  }
}

function openPasswordResetModal(u: AdminUserDto) {
  resetTargetUser.value = u
  directResetPassword.value = ''
}

async function handleSendPasswordResetEmail() {
  if (!resetTargetUser.value) return
  sendingResetEmail.value = true
  try {
    await api.adminSendPasswordReset(resetTargetUser.value.id)
    toast.success(`Passwort-Reset-Link für ${resetTargetUser.value.email} wurde in die Mail-Outbox eingereiht.`)
    resetTargetUser.value = null
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Reset-Mail konnte nicht gesendet werden.')
  } finally {
    sendingResetEmail.value = false
  }
}

async function handleSetDirectPassword() {
  if (!resetTargetUser.value) return
  if (directResetPassword.value.length < 8) {
    toast.error('Das neue Passwort muss mindestens 8 Zeichen lang sein.')
    return
  }
  resettingPassword.value = true
  try {
    await api.adminUpdateUser(resetTargetUser.value.id, { newPassword: directResetPassword.value })
    toast.success(`Passwort für „${resetTargetUser.value.displayName}“ direkt aktualisiert.`)
    resetTargetUser.value = null
    directResetPassword.value = ''
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Passwort konnte nicht gesetzt werden.')
  } finally {
    resettingPassword.value = false
  }
}

async function refreshTeamCounts() {
  const [tList, uList] = await Promise.all([api.adminGetTeams(), api.adminGetUsers()])
  teams.value = tList
  users.value = uList
}

async function handleAdminRevokeMcpToken(token: AdminPersonalAccessTokenDto) {
  if (
    !window.confirm(
      `MCP-Token „${token.name}“ von ${token.userDisplayName} (${token.tokenHint}) wirklich sofort widerrufen?`,
    )
  ) {
    return
  }
  try {
    await api.adminRevokeMcpToken(token.id)
    mcpTokens.value = mcpTokens.value.map((t) =>
      t.id === token.id
        ? { ...t, status: 'Revoked', revokedAt: new Date().toISOString() }
        : t,
    )
    toast.info(`MCP-Token „${token.name}“ wurde widerrufen.`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Token konnte nicht widerrufen werden.')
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
  <div class="admin-shell">
    <GlobalBar />

    <main class="admin-main">
      <!-- Tenant Context Bar (Mandanten-Kontext) -->
      <section v-if="auth.isSuperAdmin" class="tenant-context-bar">
        <div v-if="managedTenant" class="tenant-context-left">
          <span class="tenant-context-label">
            <Building2 :size="14" /> Aktiver Mandant:
          </span>
          <select
            v-if="adminTenants.length > 1"
            v-model="managementTenant"
            class="form-select tenant-context-select"
            aria-label="Mandant auswählen"
            @change="changeManagementTenant"
          >
            <option v-for="tenant in adminTenants" :key="tenant.id" :value="tenant.id">
              {{ tenant.name }}{{ tenant.isActive ? '' : ' (deaktiviert)' }}
            </option>
          </select>
          <span v-else class="tenant-context-name">{{ activeManagementTenantName }}</span>
          <span v-if="!managedTenant.isActive" class="badge badge-warning">Deaktiviert</span>
          <span class="tenant-context-meta">
            {{ teams.length }} {{ teams.length === 1 ? 'Team' : 'Teams' }} ·
            {{ tenantMembers.length }} {{ tenantMembers.length === 1 ? 'Mitglied' : 'Mitglieder' }}
          </span>
        </div>

        <div class="tenant-context-actions">
          <input ref="tenantImportFile" type="file" accept=".json,application/json" hidden @change="importTenant" />
          <button
            class="btn btn-secondary btn-sm"
            type="button"
            title="JSON-Export als neuen Mandanten importieren"
            :disabled="changingTenant"
            @click="tenantImportFile?.click()"
          >
            <Upload :size="14" /> Importieren
          </button>
          <button
            class="btn btn-primary btn-sm"
            type="button"
            @click="showCreateTenantModal = true"
          >
            <Plus :size="14" /> Neuer Mandant
          </button>

          <div v-if="managedTenant" class="tenant-menu-wrap" @click.stop>
            <button
              class="btn btn-secondary btn-sm tenant-menu-trigger"
              :class="{ active: tenantMenuOpen }"
              type="button"
              title="Aktionen für aktuellen Mandanten"
              aria-label="Mandanten-Aktionen"
              aria-haspopup="menu"
              :aria-expanded="tenantMenuOpen"
              :disabled="changingTenant"
              @click="tenantMenuOpen = !tenantMenuOpen"
            >
              <MoreHorizontal :size="15" />
            </button>

            <div v-if="tenantMenuOpen" class="tenant-menu" role="menu">
              <button
                class="tenant-menu-item"
                type="button"
                role="menuitem"
                @click="triggerTenantAction('rename')"
              >
                <Pencil :size="14" />
                <span>Umbenennen</span>
              </button>
              <button
                class="tenant-menu-item"
                type="button"
                role="menuitem"
                @click="triggerTenantAction('export')"
              >
                <Download :size="14" />
                <span>Als JSON exportieren</span>
              </button>
              <div class="tenant-menu-divider" role="separator" />
              <button
                class="tenant-menu-item"
                type="button"
                role="menuitem"
                @click="triggerTenantAction('status')"
              >
                <Power :size="14" />
                <span>{{ managedTenant.isActive ? 'Mandant deaktivieren' : 'Mandant reaktivieren' }}</span>
              </button>
              <button
                class="tenant-menu-item danger"
                type="button"
                role="menuitem"
                @click="triggerTenantAction('delete')"
              >
                <Trash2 :size="14" />
                <span>Mandant löschen</span>
              </button>
            </div>
          </div>
        </div>
      </section>

      <div class="admin-toolbar">
        <div class="tab-group">
          <button
            type="button"
            class="tab-pill"
            :class="{ active: activeTab === 'teams' }"
            @click="activeTab = 'teams'"
          >
            <Layers :size="14" /> Teams &amp; Einladungen ({{ teams.length }})
          </button>
          <button
            type="button"
            class="tab-pill"
            :class="{ active: activeTab === 'tenant' }"
            @click="activeTab = 'tenant'"
          >
            <ShieldCheck :size="14" /> Mandantenzugriff ({{ tenantMembers.length }})
          </button>
          <span v-if="auth.isSuperAdmin" class="tab-divider" aria-hidden="true" />
          <button
            v-if="auth.isSuperAdmin"
            type="button"
            class="tab-pill"
            :class="{ active: activeTab === 'users' }"
            @click="activeTab = 'users'"
          >
            <Users :size="14" /> Benutzer ({{ users.length }})
          </button>
          <button
            v-if="auth.isSuperAdmin"
            type="button"
            class="tab-pill"
            :class="{ active: activeTab === 'ai' }"
            @click="activeTab = 'ai'"
          >
            <Sparkles :size="14" /> KI-Anbieter &amp; Modelle
          </button>
          <button
            v-if="auth.isSuperAdmin"
            type="button"
            class="tab-pill"
            :class="{ active: activeTab === 'mcp' }"
            @click="activeTab = 'mcp'"
          >
            <Plug :size="14" /> MCP-Tokens ({{ activeMcpTokenCount }})
          </button>
        </div>

        <div class="toolbar-actions">
          <button
            class="btn btn-secondary btn-sm"
            type="button"
            @click="activeTab === 'ai' ? aiTabRef?.loadProviders() : loadAll()"
          >
            <RefreshCw :size="14" /> Aktualisieren
          </button>
          <button
            v-if="activeTab === 'teams'"
            class="btn btn-primary btn-sm"
            type="button"
            @click="showCreateTeamModal = true"
          >
            <Plus :size="15" /> Neues Team
          </button>
          <button
            v-else-if="activeTab === 'users'"
            class="btn btn-primary btn-sm"
            type="button"
            @click="showCreateUserModal = true"
          >
            <UserPlus :size="15" /> Benutzer direkt anlegen
          </button>
        </div>
      </div>

      <div v-if="loading" class="panel-box">Daten werden geladen …</div>

      <!-- TAB 1: TEAMS & INVITATIONS -->
      <div v-else-if="activeTab === 'teams'" class="teams-layout">
        <aside class="teams-sidebar panel-box">
          <div class="section-head">
            <h3>Teams</h3>
          </div>

          <div v-if="teams.length === 0" class="empty-hint">Noch keine Teams vorhanden.</div>

          <div v-else class="team-list">
            <div
              v-for="t in teams"
              :key="t.id"
              class="team-item"
              :class="{ active: t.id === selectedTeamId }"
              @click="selectedTeamId = t.id"
            >
              <div class="team-item-top">
                <strong>{{ t.name }}</strong>
                <button
                  v-if="t.projectCount === 0"
                  class="icon-btn danger"
                  type="button"
                  title="Leeres Team löschen"
                  @click.stop="handleDeleteTeam(t)"
                >
                  <Trash2 :size="13" />
                </button>
              </div>
              <div class="team-item-stats">
                <span>{{ t.memberCount }} Mitgl.</span>
                <span>· {{ t.projectCount }} Workspaces</span>
                <span v-if="t.pendingInvitationCount > 0">
                  · {{ t.pendingInvitationCount }} Einl.
                </span>
              </div>
            </div>
          </div>
        </aside>

        <section v-if="selectedTeam" class="team-detail-col">
          <div class="panel-box">
            <div class="team-detail-head">
              <div>
                <h2>{{ selectedTeam.name }}</h2>
                <p>{{ selectedTeam.description || 'Keine Beschreibung hinterlegt.' }}</p>
              </div>
              <span class="badge badge-neutral">{{ selectedTeam.projectCount }} Workspaces</span>
            </div>
          </div>

          <!-- Invite new or existing user via Email Outbox -->
          <div class="panel-box">
            <h3 class="box-title"><MailPlus :size="15" /> Benutzer per E-Mail einladen</h3>
            <p class="box-sub">
              Versendet einen zeitlich begrenzten Einladungslink über die Mail-Outbox. Neue Benutzer
              legen darüber ihr Passwort selbst fest; bestehende Konten treten dem Team direkt bei.
            </p>
            <form class="inline-form" @submit.prevent="handleSendInvitation">
              <input
                v-model="inviteEmail"
                type="email"
                class="form-input"
                placeholder="kollege@unternehmen.de"
                required
              />
              <select v-model="inviteRole" class="form-select role-select">
                <option v-for="r in ALL_ROLES" :key="r" :value="r">
                  {{ TEAM_ROLE_LABELS[r] }}
                </option>
              </select>
              <button class="btn btn-primary btn-sm" type="submit" :disabled="sendingInvite">
                <MailPlus :size="14" /> {{ sendingInvite ? 'Sendet …' : 'Einladen' }}
              </button>
            </form>
          </div>

          <!-- Members list + direct assignment -->
          <div class="panel-box">
            <div class="section-head">
              <h3 class="box-title"><Users :size="15" /> Team-Mitglieder ({{ teamMembers.length }})</h3>
            </div>

            <form
              v-if="availableUsersForSelectedTeam.length > 0"
              class="inline-form assign-row"
              @submit.prevent="handleAssignExistingMember"
            >
              <select v-model="assignUserId" class="form-select" required>
                <option value="" disabled>Bestehenden Benutzer direkt zuweisen …</option>
                <option v-for="u in availableUsersForSelectedTeam" :key="u.id" :value="u.id">
                  {{ u.displayName }} ({{ u.email }})
                </option>
              </select>
              <select v-model="assignRole" class="form-select role-select">
                <option v-for="r in ALL_ROLES" :key="r" :value="r">
                  {{ TEAM_ROLE_LABELS[r] }}
                </option>
              </select>
              <button
                class="btn btn-secondary btn-sm"
                type="submit"
                :disabled="!assignUserId || assigningMember"
              >
                <Plus :size="14" /> Hinzufügen
              </button>
            </form>

            <div v-if="loadingTeamDetails" class="empty-hint">Lädt Mitglieder …</div>
            <div v-else-if="teamMembers.length === 0" class="empty-hint">
              Noch keine Mitglieder in diesem Team.
            </div>
            <table v-else class="data-table">
              <thead>
                <tr>
                  <th>Name</th>
                  <th>E-Mail</th>
                  <th>Rolle</th>
                  <th>Status</th>
                  <th />
                </tr>
              </thead>
              <tbody>
                <tr v-for="m in teamMembers" :key="m.userId">
                  <td><strong>{{ m.displayName }}</strong></td>
                  <td>{{ m.email }}</td>
                  <td>
                    <select
                      class="form-select compact-select"
                      :value="m.role"
                      @change="handleChangeMemberRole(m, ($event.target as HTMLSelectElement).value as TeamRole)"
                    >
                      <option v-for="r in ALL_ROLES" :key="r" :value="r">
                        {{ TEAM_ROLE_LABELS[r] }}
                      </option>
                    </select>
                  </td>
                  <td>
                    <span class="badge" :class="m.isActive ? 'badge-archi' : 'badge-warning'">
                      {{ m.isActive ? 'Aktiv' : 'Gesperrt' }}
                    </span>
                  </td>
                  <td class="cell-right">
                    <button
                      class="icon-btn danger"
                      type="button"
                      title="Aus Team entfernen"
                      @click="handleRemoveMember(m)"
                    >
                      <Trash2 :size="14" />
                    </button>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>

          <!-- Invitations table -->
          <div class="panel-box">
            <h3 class="box-title">Einladungen ({{ teamInvitations.length }})</h3>
            <div v-if="teamInvitations.length === 0" class="empty-hint">
              Noch keine Einladungen für dieses Team versendet.
            </div>
            <table v-else class="data-table">
              <thead>
                <tr>
                  <th>E-Mail</th>
                  <th>Rolle</th>
                  <th>Status</th>
                  <th>Gültig bis</th>
                  <th />
                </tr>
              </thead>
              <tbody>
                <tr v-for="inv in teamInvitations" :key="inv.id">
                  <td>{{ inv.email }}</td>
                  <td>{{ TEAM_ROLE_LABELS[inv.role] }}</td>
                  <td>
                    <span
                      class="badge"
                      :class="
                        inv.status === 'Accepted'
                          ? 'badge-archi'
                          : inv.status === 'Pending'
                            ? 'badge-warning'
                            : 'badge-neutral'
                      "
                    >
                      {{ inv.status }}
                    </span>
                  </td>
                  <td>
                    <span v-if="inv.status === 'Accepted'" class="muted-text">—</span>
                    <template v-else>{{ formatDate(inv.expiresAt) }}</template>
                  </td>
                  <td class="cell-right">
                    <button
                      v-if="inv.status === 'Pending'"
                      class="btn btn-ghost btn-xs"
                      type="button"
                      @click="handleRevokeInvitation(inv)"
                    >
                      Widerrufen
                    </button>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </section>
      </div>

      <!-- TAB 2: TENANT ACCESS & ADMINISTRATORS -->
      <div v-else-if="activeTab === 'tenant'" class="tenant-access-stack">
        <div v-if="auth.isSuperAdmin" class="panel-box">
          <h3 class="box-title"><ShieldCheck :size="15" /> Mandanten-Administrator zuweisen</h3>
          <p class="box-sub">
            Mandanten-Administratoren können Teams, Einladungen und den Mandantenzugriff für
            <strong>{{ activeManagementTenantName }}</strong> eigenständig verwalten.
          </p>
          <form class="inline-form" @submit.prevent="handleAssignTenantAdmin">
            <select v-model="administrator" class="form-select" required>
              <option disabled value="">Aktiven Benutzer auswählen …</option>
              <option v-for="u in activeUsersForTenantAdmin" :key="u.id" :value="u.id">
                {{ u.displayName }} ({{ u.email }})
              </option>
            </select>
            <button
              class="btn btn-primary btn-sm"
              type="submit"
              :disabled="!administrator || !managementTenant || assigningTenantAdmin"
            >
              <ShieldCheck :size="14" />
              {{ assigningTenantAdmin ? 'Wird zugewiesen …' : 'Als Administrator zuweisen' }}
            </button>
          </form>
        </div>

        <div class="panel-box">
          <div class="section-head">
            <h3 class="box-title">
              <Users :size="15" /> Personen mit Zugriff auf diesen Mandanten ({{ tenantMembers.length }})
            </h3>
          </div>
          <p class="box-sub">
            Übersicht aller Benutzer, die aktuell Mitglied mindestens eines Teams in diesem Mandanten
            oder Mandanten-Administrator sind. Beim Entziehen des Zugriffs wird die Person aus allen
            Teams dieses Mandanten entfernt und verliert sofort den Zugriff auf dessen Workspaces.
          </p>

          <div v-if="tenantMembers.length === 0" class="empty-hint">
            Diesem Mandanten sind aktuell keine Personen zugeordnet.
          </div>

          <table v-else class="data-table">
            <thead>
              <tr>
                <th>Name</th>
                <th>E-Mail</th>
                <th>Mandanten-Rolle</th>
                <th />
              </tr>
            </thead>
            <tbody>
              <tr v-for="member in tenantMembers" :key="member.id">
                <td><strong>{{ member.displayName }}</strong></td>
                <td>{{ member.email }}</td>
                <td>
                  <span class="badge" :class="member.isTenantAdmin ? 'badge-archi' : 'badge-neutral'">
                    {{ member.isTenantAdmin ? 'Mandanten-Admin' : 'Mitglied' }}
                  </span>
                </td>
                <td class="cell-right">
                  <button
                    v-if="auth.isSuperAdmin || !member.isTenantAdmin"
                    class="btn btn-ghost btn-xs danger-text"
                    type="button"
                    title="Person aus diesem Mandanten und allen zugehörigen Teams entfernen"
                    @click="removeTenantMembership(member)"
                  >
                    <UserX :size="13" /> Zugriff entziehen
                  </button>
                  <span v-else class="muted-text">Nur Super Admin</span>
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>

      <!-- TAB 3: USERS -->
      <div v-else-if="activeTab === 'users'" class="panel-box">
        <table class="data-table">
          <thead>
            <tr>
              <th>Benutzer</th>
              <th>E-Mail</th>
              <th>Teams &amp; Rollen</th>
              <th>Status</th>
              <th>Rechte</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="u in users" :key="u.id">
              <td>
                <strong>{{ u.displayName }}</strong>
                <span v-if="u.isSuperAdmin" class="badge badge-archi" style="margin-left: 6px">
                  Super Admin
                </span>
              </td>
              <td>{{ u.email }}</td>
              <td>
                <div v-if="u.memberships.length === 0" class="muted-text">Keinem Team zugewiesen</div>
                <div v-else class="membership-chips">
                  <span v-for="m in u.memberships" :key="m.teamId" class="member-chip">
                    {{ m.teamName }} · <strong>{{ TEAM_ROLE_LABELS[m.role] }}</strong>
                  </span>
                </div>
              </td>
              <td>
                <span class="badge" :class="u.isActive ? 'badge-archi' : 'badge-warning'">
                  {{ u.isActive ? 'Aktiv' : 'Deaktiviert' }}
                </span>
              </td>
              <td class="cell-actions">
                <div class="cell-actions-inner">
                  <button
                    class="btn btn-ghost btn-xs"
                    type="button"
                    @click="openPasswordResetModal(u)"
                  >
                    <KeyRound :size="13" /> Passwort
                  </button>
                  <button
                    class="btn btn-ghost btn-xs"
                    type="button"
                    @click="handleToggleSuperAdmin(u)"
                  >
                    <ShieldCheck :size="13" />
                    {{ u.isSuperAdmin ? 'Super Admin entziehen' : 'Zum Super Admin' }}
                  </button>
                  <button
                    class="btn btn-ghost btn-xs"
                    type="button"
                    @click="handleToggleUserActive(u)"
                  >
                    <UserX v-if="u.isActive" :size="13" />
                    <UserCheck v-else :size="13" />
                    {{ u.isActive ? 'Sperren' : 'Aktivieren' }}
                  </button>
                </div>
              </td>
            </tr>
          </tbody>
        </table>
      </div>

      <!-- TAB 3: AI PROVIDERS & MODELS -->
      <AdminAiProvidersTab v-else-if="activeTab === 'ai'" ref="aiTabRef" />

      <!-- TAB 4: MCP PERSONAL ACCESS TOKENS -->
      <div v-else class="panel-box">
        <div class="mcp-admin-head">
          <div>
            <h3 style="margin: 0">Ausgestellte MCP Personal Access Tokens</h3>
            <p class="muted-text" style="margin: 4px 0 0">
              Systemweite Übersicht aller Benutzer-PATs für externe KI-Clients (Streamable HTTP).
              Widerrufene Tokens oder deaktivierte Benutzer verlieren sofort den Zugriff.
            </p>
          </div>
          <input
            v-model="mcpTokenSearch"
            type="search"
            class="form-input mcp-search-input"
            placeholder="Nach Benutzer, Token oder Workspace filtern …"
          />
        </div>

        <div v-if="filteredMcpTokens.length === 0" class="empty-hint" style="padding: 18px 0">
          Keine MCP-Tokens gefunden.
        </div>

        <table v-else class="data-table">
          <thead>
            <tr>
              <th>Benutzer</th>
              <th>Token &amp; Hint</th>
              <th>Scopes</th>
              <th>Workspace-Bindung</th>
              <th>Zuletzt genutzt</th>
              <th>Ablauf</th>
              <th>Status</th>
              <th>Aktion</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="t in filteredMcpTokens" :key="t.id">
              <td>
                <strong>{{ t.userDisplayName }}</strong>
                <div class="muted-text">{{ t.userEmail }}</div>
              </td>
              <td>
                <strong>{{ t.name }}</strong>
                <div class="muted-text"><code>{{ t.tokenHint }}</code></div>
              </td>
              <td>
                <div class="membership-chips">
                  <span v-for="s in t.scopes" :key="s" class="member-chip">
                    {{ MCP_SCOPE_LABELS[s] }}
                  </span>
                </div>
              </td>
              <td>
                <span v-if="t.scopedProjectName" class="badge badge-archi">
                  {{ t.scopedProjectName }}
                </span>
                <span v-else class="muted-text">Alle Workspaces des Mandanten</span>
              </td>
              <td>{{ t.lastUsedAt ? formatDate(t.lastUsedAt) : '—' }}</td>
              <td>{{ t.expiresAt ? formatDate(t.expiresAt) : 'Unbegrenzt' }}</td>
              <td>
                <span
                  class="badge"
                  :class="
                    t.status === 'Active' && t.userIsActive
                      ? 'badge-archi'
                      : t.status === 'Expired'
                        ? 'badge-warning'
                        : 'badge-neutral'
                  "
                >
                  {{
                    t.status === 'Active'
                      ? t.userIsActive
                        ? 'Aktiv'
                        : 'Benutzer gesperrt'
                      : t.status === 'Expired'
                        ? 'Abgelaufen'
                        : 'Widerrufen'
                  }}
                </span>
              </td>
              <td class="cell-actions">
                <div class="cell-actions-inner">
                  <button
                    v-if="t.status !== 'Revoked'"
                    class="btn btn-ghost btn-xs"
                    type="button"
                    style="color: #dc2626"
                    @click="handleAdminRevokeMcpToken(t)"
                  >
                    <Trash2 :size="13" /> Widerrufen
                  </button>
                </div>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </main>

    <!-- Create Tenant Modal -->
    <div v-if="showCreateTenantModal" class="modal-backdrop" @click.self="showCreateTenantModal = false">
      <div class="modal-card">
        <div class="modal-header">
          <h3 class="modal-title"><Building2 :size="17" /> Neuen Mandanten anlegen</h3>
          <button class="icon-btn" type="button" @click="showCreateTenantModal = false">
            <X :size="16" />
          </button>
        </div>
        <form @submit.prevent="handleCreateTenant">
          <div class="modal-body">
            <p class="box-sub" style="margin-top: 0">
              Mandanten trennen Teams, Workspaces und Benutzerzugriffe vollständig voneinander.
            </p>
            <div class="form-group">
              <label class="form-label" for="new-tenant-name">Mandantenname *</label>
              <input
                id="new-tenant-name"
                v-model.trim="newTenantName"
                type="text"
                maxlength="200"
                class="form-input"
                placeholder="z. B. Tochtergesellschaft Nord"
                required
              />
            </div>
            <div class="form-group">
              <label class="form-label" for="new-tenant-admin">Initialer Mandanten-Administrator *</label>
              <select id="new-tenant-admin" v-model="newTenantAdminId" class="form-select" required>
                <option disabled value="">Aktiven Benutzer auswählen …</option>
                <option v-for="u in activeUsersForTenantAdmin" :key="u.id" :value="u.id">
                  {{ u.displayName }} ({{ u.email }})
                </option>
              </select>
            </div>
          </div>
          <div class="modal-footer">
            <button class="btn btn-secondary" type="button" @click="showCreateTenantModal = false">
              Abbrechen
            </button>
            <button
              class="btn btn-primary"
              type="submit"
              :disabled="!newTenantName || !newTenantAdminId || creatingTenant"
            >
              {{ creatingTenant ? 'Wird angelegt …' : 'Mandant anlegen' }}
            </button>
          </div>
        </form>
      </div>
    </div>

    <!-- Create Team Modal -->
    <div v-if="showCreateTeamModal" class="modal-backdrop" @click.self="showCreateTeamModal = false">
      <div class="modal-card">
        <div class="modal-header">
          <h3 class="modal-title"><Layers :size="17" /> Neues Team anlegen</h3>
          <button class="icon-btn" type="button" @click="showCreateTeamModal = false">
            <X :size="16" />
          </button>
        </div>
        <form @submit.prevent="handleCreateTeam">
          <div class="modal-body">
            <div class="form-group">
              <label class="form-label" for="team-name">Teamname *</label>
              <input
                id="team-name"
                v-model="newTeamName"
                type="text"
                class="form-input"
                placeholder="z. B. Netzbetrieb &amp; Infrastruktur"
                required
              />
            </div>
            <div class="form-group">
              <label class="form-label" for="team-desc">Beschreibung</label>
              <textarea
                id="team-desc"
                v-model="newTeamDesc"
                class="form-textarea"
                placeholder="Optionale Beschreibung des Mandanten / Bereichs …"
              />
            </div>
          </div>
          <div class="modal-footer">
            <button class="btn btn-secondary" type="button" @click="showCreateTeamModal = false">
              Abbrechen
            </button>
            <button class="btn btn-primary" type="submit" :disabled="creatingTeam">
              {{ creatingTeam ? 'Erstellt …' : 'Team anlegen' }}
            </button>
          </div>
        </form>
      </div>
    </div>

    <!-- Direct Create User Modal -->
    <div v-if="showCreateUserModal" class="modal-backdrop" @click.self="showCreateUserModal = false">
      <div class="modal-card">
        <div class="modal-header">
          <h3 class="modal-title"><UserPlus :size="17" /> Benutzer direkt anlegen</h3>
          <button class="icon-btn" type="button" @click="showCreateUserModal = false">
            <X :size="16" />
          </button>
        </div>
        <form @submit.prevent="handleCreateUser">
          <div class="modal-body">
            <div class="form-group">
              <label class="form-label" for="u-name">Anzeigename *</label>
              <input id="u-name" v-model="newUserDisplayName" type="text" class="form-input" required />
            </div>
            <div class="form-group">
              <label class="form-label" for="u-email">E-Mail *</label>
              <input id="u-email" v-model="newUserEmail" type="email" class="form-input" required />
            </div>
            <div class="form-group">
              <label class="form-label" for="u-pass">Initialpasswort (mind. 8 Zeichen) *</label>
              <input
                id="u-pass"
                v-model="newUserPassword"
                type="password"
                class="form-input"
                minlength="8"
                required
              />
            </div>
            <div class="form-group">
              <label class="form-label" for="u-team">Initiales Team (optional)</label>
              <select id="u-team" v-model="newUserInitialTeamId" class="form-select">
                <option value="">Kein initiales Team</option>
                <option v-for="t in teams" :key="t.id" :value="t.id">{{ t.name }}</option>
              </select>
            </div>
            <div v-if="newUserInitialTeamId" class="form-group">
              <label class="form-label" for="u-role">Rolle im Team</label>
              <select id="u-role" v-model="newUserInitialRole" class="form-select">
                <option v-for="r in ALL_ROLES" :key="r" :value="r">{{ TEAM_ROLE_LABELS[r] }}</option>
              </select>
            </div>
            <div class="form-group">
              <label class="checkbox-label">
                <input v-model="newUserIsSuperAdmin" type="checkbox" />
                <span>Super Admin (darf Teams und Benutzer verwalten)</span>
              </label>
            </div>
          </div>
          <div class="modal-footer">
            <button class="btn btn-secondary" type="button" @click="showCreateUserModal = false">
              Abbrechen
            </button>
            <button class="btn btn-primary" type="submit" :disabled="creatingUser">
              {{ creatingUser ? 'Erstellt …' : 'Benutzer anlegen' }}
            </button>
          </div>
        </form>
      </div>
    </div>

    <!-- Password Reset Modal -->
    <div v-if="resetTargetUser" class="modal-backdrop" @click.self="resetTargetUser = null">
      <div class="modal-card">
        <div class="modal-header">
          <h3 class="modal-title"><KeyRound :size="17" /> Passwort zurücksetzen</h3>
          <button class="icon-btn" type="button" @click="resetTargetUser = null">
            <X :size="16" />
          </button>
        </div>
        <div class="modal-body">
          <p class="box-sub" style="margin-top: 0">
            Benutzer: <strong>{{ resetTargetUser.displayName }}</strong> ({{ resetTargetUser.email }})
          </p>

          <div class="reset-option-box">
            <h4 class="reset-option-title">Option 1: Reset-Link per E-Mail senden (empfohlen)</h4>
            <p class="box-sub">
              Sendet einen 24 Stunden gültigen Link über die Mail-Outbox, damit der Benutzer selbst
              ein neues Passwort festlegen kann.
            </p>
            <button
              class="btn btn-primary btn-sm"
              type="button"
              :disabled="!resetTargetUser.isActive || sendingResetEmail"
              @click="handleSendPasswordResetEmail"
            >
              <MailPlus :size="14" />
              {{ sendingResetEmail ? 'Sendet …' : 'Reset-Link per E-Mail senden' }}
            </button>
          </div>

          <form class="reset-option-box" @submit.prevent="handleSetDirectPassword">
            <h4 class="reset-option-title">Option 2: Neues Passwort direkt setzen</h4>
            <div class="form-group" style="margin-bottom: 10px">
              <label class="form-label" for="direct-reset-pw">Neues Passwort (mind. 8 Zeichen)</label>
              <input
                id="direct-reset-pw"
                v-model="directResetPassword"
                type="password"
                class="form-input"
                minlength="8"
                required
              />
            </div>
            <button class="btn btn-secondary btn-sm" type="submit" :disabled="resettingPassword">
              <KeyRound :size="14" />
              {{ resettingPassword ? 'Speichert …' : 'Passwort direkt setzen' }}
            </button>
          </form>
        </div>
        <div class="modal-footer">
          <button class="btn btn-secondary" type="button" @click="resetTargetUser = null">
            Schliessen
          </button>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.admin-shell {
  min-height: 100vh;
  background: var(--bg-app);
  display: flex;
  flex-direction: column;
}

.admin-main {
  width: 100%;
  max-width: 1220px;
  margin: 0 auto;
  padding: 24px 24px 48px;
}

.tenant-context-bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
  margin-bottom: 16px;
  padding: 10px 16px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
}

.tenant-context-left {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.tenant-context-label {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  font-size: 12px;
  font-weight: 700;
  color: var(--text-secondary);
}

.tenant-context-select {
  height: 30px;
  padding: 0 28px 0 10px;
  font-size: 12.5px;
  font-weight: 600;
  min-width: 180px;
  max-width: 280px;
}

.tenant-context-name {
  font-size: 13px;
  font-weight: 700;
  color: var(--text-primary);
}

.tenant-context-meta {
  font-size: 12px;
  color: var(--text-muted);
}

.tenant-context-actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.tenant-menu-wrap {
  position: relative;
}

.tenant-menu-trigger {
  padding: 0 8px;
}

.tenant-menu-trigger.active {
  border-color: var(--accent);
  color: var(--accent);
  background: var(--accent-soft);
}

.tenant-menu {
  position: absolute;
  top: calc(100% + 6px);
  right: 0;
  z-index: 40;
  min-width: 210px;
  padding: 5px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  box-shadow: var(--shadow-md, 0 10px 25px rgba(15, 23, 42, 0.12));
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.tenant-menu-item {
  display: flex;
  align-items: center;
  gap: 8px;
  width: 100%;
  padding: 7px 10px;
  border: none;
  border-radius: 6px;
  background: transparent;
  font-size: 12.5px;
  font-weight: 500;
  color: var(--text-primary);
  cursor: pointer;
  text-align: left;
  transition: background 0.12s ease;
}

.tenant-menu-item:hover {
  background: var(--bg-subtle);
}

.tenant-menu-item.danger {
  color: var(--danger, #dc2626);
}

.tenant-menu-item.danger:hover {
  background: rgba(220, 38, 38, 0.08);
}

.tenant-menu-divider {
  height: 1px;
  background: var(--border);
  margin: 4px 6px;
}

.tab-divider {
  width: 1px;
  height: 18px;
  background: var(--border);
  align-self: center;
  margin: 0 2px;
}

.tenant-access-stack {
  display: flex;
  flex-direction: column;
  gap: 16px;
}

.danger-text {
  color: var(--danger, #dc2626);
}

.admin-toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  margin-bottom: 18px;
  flex-wrap: wrap;
}

.tab-group {
  display: inline-flex;
  gap: 6px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: 9px;
  padding: 4px;
}

.tab-pill {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  border: none;
  background: transparent;
  padding: 7px 12px;
  border-radius: 6px;
  font-size: 12.5px;
  font-weight: 600;
  color: var(--text-secondary);
  cursor: pointer;
}

.tab-pill.active {
  background: var(--accent-soft);
  color: var(--accent);
}

.toolbar-actions {
  display: flex;
  align-items: center;
  gap: 8px;
}

.panel-box {
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  padding: 18px 20px;
}

.teams-layout {
  display: grid;
  grid-template-columns: 300px 1fr;
  gap: 16px;
  align-items: start;
}

.team-detail-col {
  display: flex;
  flex-direction: column;
  gap: 16px;
}

.section-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 12px;
}

.section-head h3,
.box-title {
  margin: 0;
  font-size: 14px;
  font-weight: 700;
  display: inline-flex;
  align-items: center;
  gap: 6px;
}

.box-sub {
  margin: 6px 0 12px;
  font-size: 12px;
  color: var(--text-secondary);
}

.team-list {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.team-item {
  padding: 10px 12px;
  border-radius: 8px;
  border: 1px solid var(--border);
  cursor: pointer;
  transition: border-color 0.14s ease, background 0.14s ease;
}

.team-item:hover {
  border-color: var(--accent);
}

.team-item.active {
  border-color: var(--accent);
  background: var(--accent-soft);
}

.team-item-top {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  font-size: 13px;
}

.team-item-stats {
  display: flex;
  flex-wrap: wrap;
  gap: 0 4px;
  font-size: 11px;
  color: var(--text-muted);
  margin-top: 3px;
}

.team-detail-head {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 12px;
}

.team-detail-head h2 {
  margin: 0 0 4px;
  font-size: 18px;
}

.team-detail-head p {
  margin: 0;
  font-size: 12.5px;
  color: var(--text-secondary);
}

.inline-form {
  display: flex;
  gap: 8px;
  align-items: center;
  flex-wrap: wrap;
}

.inline-form .form-input,
.inline-form .form-select {
  flex: 1;
  min-width: 180px;
}

.inline-form .role-select {
  flex: 0 0 150px;
  min-width: 130px;
}

.assign-row {
  margin-bottom: 14px;
}

.data-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 12.5px;
  margin-top: 8px;
}

.data-table th {
  text-align: left;
  font-size: 11px;
  font-weight: 700;
  text-transform: uppercase;
  letter-spacing: 0.03em;
  color: var(--text-muted);
  padding: 8px 10px;
  border-bottom: 1px solid var(--border);
}

.data-table td {
  padding: 9px 10px;
  border-bottom: 1px solid var(--border);
  vertical-align: middle;
}

.compact-select {
  padding: 4px 8px;
  font-size: 12px;
  max-width: 140px;
}

.cell-right {
  text-align: right;
}

/* The flex layout lives on an inner wrapper: `display: flex` on the <td> itself breaks the table row layout. */
.cell-actions-inner {
  display: flex;
  gap: 6px;
  flex-wrap: wrap;
}

.membership-chips {
  display: flex;
  flex-wrap: wrap;
  gap: 5px;
}

.member-chip {
  font-size: 11.5px;
  padding: 2px 8px;
  border-radius: 999px;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
}

.muted-text,
.empty-hint {
  font-size: 12.5px;
  color: var(--text-muted);
  padding: 8px 0;
}

.checkbox-label {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: 12.5px;
  cursor: pointer;
}

.reset-option-box {
  padding: 12px 14px;
  border-radius: 8px;
  border: 1px solid var(--border);
  background: var(--bg-subtle);
  margin-bottom: 12px;
}

.reset-option-title {
  margin: 0 0 6px;
  font-size: 13px;
  font-weight: 700;
}

.mcp-admin-head {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 14px;
  flex-wrap: wrap;
  margin-bottom: 14px;
}

.mcp-search-input {
  width: 280px;
  max-width: 100%;
}

@media (max-width: 860px) {
  .teams-layout {
    grid-template-columns: 1fr;
  }
}
</style>
