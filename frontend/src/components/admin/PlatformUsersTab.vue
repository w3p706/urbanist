<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import {
  KeyRound,
  MailPlus,
  Search,
  ShieldCheck,
  UserCheck,
  UserPlus,
  UserX,
  X,
} from 'lucide-vue-next'
import { api } from '@/services/api'
import { useAuthStore } from '@/stores/auth'
import { useToastStore } from '@/stores/toast'
import {
  TEAM_ROLE_LABELS,
  type AdminTeamDto,
  type AdminTenantSummaryDto,
  type AdminUserDto,
  type TeamRole,
} from '@/types/models'

const props = defineProps<{
  users: AdminUserDto[]
  tenants: AdminTenantSummaryDto[]
  loading: boolean
}>()

const emit = defineEmits<{
  reload: []
}>()

const auth = useAuthStore()
const toast = useToastStore()

const ALL_ROLES: TeamRole[] = ['Editor', 'Commenter', 'Viewer']

const searchQuery = ref('')
const statusFilter = ref<'all' | 'active' | 'blocked' | 'superadmin'>('all')

// Create User modal
const showCreateUserModal = ref(false)
const newUserDisplayName = ref('')
const newUserEmail = ref('')
const newUserPassword = ref('')
const newUserIsSuperAdmin = ref(false)
const newUserTenantId = ref('')
const newUserTeams = ref<AdminTeamDto[]>([])
const loadingNewUserTeams = ref(false)
const newUserInitialTeamId = ref('')
const newUserInitialRole = ref<TeamRole>('Editor')
const creatingUser = ref(false)

// Password Reset modal
const resetTargetUser = ref<AdminUserDto | null>(null)
const directResetPassword = ref('')
const resettingPassword = ref(false)
const sendingResetEmail = ref(false)

const filteredUsers = computed(() => {
  const q = searchQuery.value.trim().toLowerCase()
  return props.users.filter((u) => {
    if (statusFilter.value === 'active' && !u.isActive) return false
    if (statusFilter.value === 'blocked' && u.isActive) return false
    if (statusFilter.value === 'superadmin' && !u.isSuperAdmin) return false
    if (!q) return true
    return u.displayName.toLowerCase().includes(q) || u.email.toLowerCase().includes(q)
  })
})

interface UserTenantGroup {
  tenantId: string
  tenantName: string
  isTenantAdmin: boolean
  teams: Array<{ teamId: string; teamName: string; role: TeamRole }>
}

function groupedTenantsForUser(u: AdminUserDto): UserTenantGroup[] {
  const groups = new Map<string, UserTenantGroup>()

  for (const t of u.tenants ?? []) {
    groups.set(t.tenantId, {
      tenantId: t.tenantId,
      tenantName: t.tenantName || 'Mandant',
      isTenantAdmin: t.isTenantAdmin,
      teams: [],
    })
  }

  for (const tm of u.teamMemberships ?? []) {
    const existing = groups.get(tm.tenantId)
    if (existing) {
      existing.teams.push({ teamId: tm.teamId, teamName: tm.teamName, role: tm.role })
    } else {
      groups.set(tm.tenantId, {
        tenantId: tm.tenantId,
        tenantName: tm.tenantName || 'Mandant',
        isTenantAdmin: false,
        teams: [{ teamId: tm.teamId, teamName: tm.teamName, role: tm.role }],
      })
    }
  }

  // Fallback for legacy payloads without tenant-grouped arrays
  if (groups.size === 0 && u.memberships.length > 0) {
    groups.set('default', {
      tenantId: 'default',
      tenantName: 'Teams',
      isTenantAdmin: false,
      teams: u.memberships.map((m) => ({ teamId: m.teamId, teamName: m.teamName, role: m.role })),
    })
  }

  return Array.from(groups.values())
}

watch(newUserTenantId, async (tenantId) => {
  newUserInitialTeamId.value = ''
  newUserTeams.value = []
  if (!tenantId) return
  loadingNewUserTeams.value = true
  try {
    newUserTeams.value = await api.getTenantTeams(tenantId)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Teams des Mandanten konnten nicht geladen werden.')
  } finally {
    loadingNewUserTeams.value = false
  }
})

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
    newUserTenantId.value = ''
    newUserInitialTeamId.value = ''
    emit('reload')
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
    toast.info(updated.isActive ? `Konto „${u.displayName}“ aktiviert.` : `Konto „${u.displayName}“ gesperrt.`)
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
</script>

<template>
  <section class="panel-box">
    <div class="users-toolbar">
      <div class="users-filters">
        <label class="search-field">
          <Search :size="14" />
          <input
            v-model="searchQuery"
            type="search"
            class="form-input search-input"
            placeholder="Name oder E-Mail suchen …"
            aria-label="Benutzer suchen"
          />
        </label>
        <select v-model="statusFilter" class="form-select filter-select" aria-label="Benutzerfilter">
          <option value="all">Alle ({{ users.length }})</option>
          <option value="active">Aktiv</option>
          <option value="blocked">Gesperrt</option>
          <option value="superadmin">Super Admins</option>
        </select>
      </div>
      <button class="btn btn-primary btn-sm" type="button" @click="showCreateUserModal = true">
        <UserPlus :size="14" /> Benutzer anlegen
      </button>
    </div>

    <div v-if="loading && users.length === 0" class="empty-hint">Benutzer werden geladen …</div>
    <div v-else-if="filteredUsers.length === 0" class="empty-hint">Keine passenden Benutzer gefunden.</div>
    <table v-else class="data-table">
      <thead>
        <tr>
          <th>Benutzer</th>
          <th>E-Mail</th>
          <th>Mandanten &amp; Teams</th>
          <th>Status</th>
          <th>Aktionen</th>
        </tr>
      </thead>
      <tbody>
        <tr v-for="u in filteredUsers" :key="u.id">
          <td>
            <strong>{{ u.displayName }}</strong>
            <span v-if="u.isSuperAdmin" class="badge badge-archi" style="margin-left: 6px">Super Admin</span>
          </td>
          <td>{{ u.email }}</td>
          <td>
            <div v-if="groupedTenantsForUser(u).length === 0" class="muted-text">
              Keinem Mandanten zugewiesen
            </div>
            <div v-else class="tenant-groups">
              <div v-for="g in groupedTenantsForUser(u)" :key="g.tenantId" class="tenant-group-row">
                <span class="tenant-group-name">{{ g.tenantName }}</span>
                <span v-if="g.isTenantAdmin" class="badge badge-archi">Mandanten-Admin</span>
                <span v-for="m in g.teams" :key="m.teamId" class="member-chip">
                  {{ m.teamName }} · <strong>{{ TEAM_ROLE_LABELS[m.role] }}</strong>
                </span>
              </div>
            </div>
          </td>
          <td>
            <span class="badge" :class="u.isActive ? 'badge-archi' : 'badge-warning'">
              {{ u.isActive ? 'Aktiv' : 'Gesperrt' }}
            </span>
          </td>
          <td>
            <div class="cell-actions-inner">
              <button class="btn btn-ghost btn-xs" type="button" @click="openPasswordResetModal(u)">
                <KeyRound :size="13" /> Passwort
              </button>
              <button class="btn btn-ghost btn-xs" type="button" @click="handleToggleSuperAdmin(u)">
                <ShieldCheck :size="13" />
                {{ u.isSuperAdmin ? 'Super Admin entziehen' : 'Zum Super Admin' }}
              </button>
              <button class="btn btn-ghost btn-xs" type="button" @click="handleToggleUserActive(u)">
                <UserX v-if="u.isActive" :size="13" />
                <UserCheck v-else :size="13" />
                {{ u.isActive ? 'Sperren' : 'Aktivieren' }}
              </button>
            </div>
          </td>
        </tr>
      </tbody>
    </table>

    <!-- Create User Modal -->
    <div v-if="showCreateUserModal" class="modal-backdrop" @click.self="showCreateUserModal = false">
      <div class="modal-card">
        <div class="modal-header">
          <h3 class="modal-title"><UserPlus :size="17" /> Benutzer anlegen</h3>
          <button class="icon-btn" type="button" aria-label="Schliessen" @click="showCreateUserModal = false">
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
              <label class="form-label" for="u-tenant">Mandant (optional)</label>
              <select id="u-tenant" v-model="newUserTenantId" class="form-select">
                <option value="">Kein initialer Mandant</option>
                <option v-for="t in tenants" :key="t.id" :value="t.id">
                  {{ t.name }}{{ t.isActive ? '' : ' (deaktiviert)' }}
                </option>
              </select>
            </div>
            <div v-if="newUserTenantId" class="form-group">
              <label class="form-label" for="u-team">Initiales Team (optional)</label>
              <select
                id="u-team"
                v-model="newUserInitialTeamId"
                class="form-select"
                :disabled="loadingNewUserTeams"
              >
                <option value="">
                  {{ loadingNewUserTeams ? 'Teams werden geladen …' : 'Kein initiales Team' }}
                </option>
                <option v-for="t in newUserTeams" :key="t.id" :value="t.id">{{ t.name }}</option>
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
                <span>Super Admin (darf alle Mandanten, Benutzer und Systemeinstellungen verwalten)</span>
              </label>
            </div>
          </div>
          <div class="modal-footer">
            <button class="btn btn-secondary" type="button" @click="showCreateUserModal = false">Abbrechen</button>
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
          <button class="icon-btn" type="button" aria-label="Schliessen" @click="resetTargetUser = null">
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
              Sendet einen 24 Stunden gültigen Link über die Mail-Outbox, damit die Person selbst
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
          <button class="btn btn-secondary" type="button" @click="resetTargetUser = null">Schliessen</button>
        </div>
      </div>
    </div>
  </section>
</template>

<style scoped>
.users-toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
  margin-bottom: 12px;
}

.users-filters {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
  flex: 1;
}

.search-field {
  position: relative;
  display: inline-flex;
  align-items: center;
  min-width: 220px;
  max-width: 300px;
  flex: 1;
}

.search-field > svg {
  position: absolute;
  left: 10px;
  color: var(--text-muted);
  pointer-events: none;
}

.search-input {
  padding-left: 30px;
}

.filter-select {
  width: auto;
  min-width: 150px;
}

.tenant-groups {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.tenant-group-row {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 5px;
}

.tenant-group-name {
  font-size: 12px;
  font-weight: 700;
  color: var(--text-primary);
  margin-right: 2px;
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
</style>
