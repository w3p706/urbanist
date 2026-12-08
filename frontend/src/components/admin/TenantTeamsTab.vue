<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { Layers, MailPlus, Pencil, Plus, Trash2, Users, X } from 'lucide-vue-next'
import { api } from '@/services/api'
import { useAuthStore } from '@/stores/auth'
import { useToastStore } from '@/stores/toast'
import {
  TEAM_ROLE_LABELS,
  type AdminInvitationDto,
  type AdminTeamDto,
  type AdminTeamMemberDto,
  type AdminUserDto,
  type TeamRole,
  type TenantMemberDto,
} from '@/types/models'

const props = defineProps<{
  tenantId: string
  teams: AdminTeamDto[]
  tenantMembers: TenantMemberDto[]
  platformUsers: AdminUserDto[]
}>()

const emit = defineEmits<{
  reload: []
}>()

const auth = useAuthStore()
const toast = useToastStore()

const ALL_ROLES: TeamRole[] = ['Editor', 'Commenter', 'Viewer']

const INVITATION_STATUS_LABELS: Record<AdminInvitationDto['status'], string> = {
  Pending: 'Offen',
  Accepted: 'Angenommen',
  Revoked: 'Widerrufen',
  Expired: 'Abgelaufen',
}

const selectedTeamId = ref<string | null>(props.teams[0]?.id ?? null)
const teamMembers = ref<AdminTeamMemberDto[]>([])
const teamInvitations = ref<AdminInvitationDto[]>([])
const loadingTeamDetails = ref(false)

// Create Team modal
const showCreateTeamModal = ref(false)
const newTeamName = ref('')
const newTeamDesc = ref('')
const creatingTeam = ref(false)

// Edit Team modal
const showEditTeamModal = ref(false)
const editTeamName = ref('')
const editTeamDesc = ref('')
const savingTeam = ref(false)

// Invite User form
const inviteEmail = ref('')
const inviteRole = ref<TeamRole>('Editor')
const sendingInvite = ref(false)

// Assign existing user form
const assignUserId = ref('')
const assignRole = ref<TeamRole>('Editor')
const assigningMember = ref(false)

const selectedTeam = computed(() => props.teams.find((t) => t.id === selectedTeamId.value) ?? null)

const memberUserIds = computed(() => new Set(teamMembers.value.map((m) => m.userId)))

const tenantCandidates = computed(() =>
  props.tenantMembers.filter((m) => m.isActive !== false && !memberUserIds.value.has(m.id)),
)

const externalPlatformCandidates = computed(() => {
  if (!auth.isSuperAdmin) return []
  const tenantIds = new Set(props.tenantMembers.map((m) => m.id))
  return props.platformUsers.filter(
    (u) => u.isActive && !tenantIds.has(u.id) && !memberUserIds.value.has(u.id),
  )
})

const selectedCandidateIsExternal = computed(
  () =>
    Boolean(assignUserId.value) &&
    externalPlatformCandidates.value.some((u) => u.id === assignUserId.value),
)

const hasAnyAssignCandidate = computed(
  () => tenantCandidates.value.length > 0 || externalPlatformCandidates.value.length > 0,
)

async function loadTeamDetails(teamId: string) {
  loadingTeamDetails.value = true
  try {
    const [members, invites] = await Promise.all([
      api.getTenantTeamMembers(props.tenantId, teamId),
      api.getTenantTeamInvitations(props.tenantId, teamId),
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

watch(
  () => [props.tenantId, props.teams] as const,
  ([, list]) => {
    if (list.length === 0) {
      selectedTeamId.value = null
      teamMembers.value = []
      teamInvitations.value = []
      return
    }
    if (!selectedTeamId.value || !list.some((t) => t.id === selectedTeamId.value)) {
      selectedTeamId.value = list[0].id
    } else {
      void loadTeamDetails(selectedTeamId.value)
    }
  },
  { immediate: true },
)

watch(selectedTeamId, (newId) => {
  if (newId) {
    void loadTeamDetails(newId)
  }
})

async function handleCreateTeam() {
  if (!newTeamName.value.trim()) return
  creatingTeam.value = true
  try {
    const created = await api.createTenantTeam(props.tenantId, {
      name: newTeamName.value.trim(),
      description: newTeamDesc.value.trim() || undefined,
    })
    toast.success(`Team „${created.name}“ erstellt.`)
    showCreateTeamModal.value = false
    newTeamName.value = ''
    newTeamDesc.value = ''
    selectedTeamId.value = created.id
    emit('reload')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Team konnte nicht erstellt werden.')
  } finally {
    creatingTeam.value = false
  }
}

function openEditTeamModal() {
  if (!selectedTeam.value) return
  editTeamName.value = selectedTeam.value.name
  editTeamDesc.value = selectedTeam.value.description
  showEditTeamModal.value = true
}

async function handleUpdateTeam() {
  if (!selectedTeam.value || !editTeamName.value.trim()) return
  savingTeam.value = true
  try {
    const updated = await api.updateTenantTeam(props.tenantId, selectedTeam.value.id, {
      name: editTeamName.value.trim(),
      description: editTeamDesc.value.trim(),
    })
    toast.success(`Team „${updated.name}“ gespeichert.`)
    showEditTeamModal.value = false
    emit('reload')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Team konnte nicht gespeichert werden.')
  } finally {
    savingTeam.value = false
  }
}

async function handleDeleteTeam(team: AdminTeamDto) {
  if (!window.confirm(`Team „${team.name}“ wirklich löschen?`)) return
  try {
    await api.deleteTenantTeam(props.tenantId, team.id)
    toast.info(`Team „${team.name}“ gelöscht.`)
    emit('reload')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Team konnte nicht gelöscht werden.')
  }
}

async function handleAssignExistingMember() {
  if (!selectedTeamId.value || !assignUserId.value) return
  assigningMember.value = true
  try {
    await api.upsertTenantTeamMember(props.tenantId, selectedTeamId.value, assignUserId.value, assignRole.value)
    toast.success('Mitglied zum Team hinzugefügt.')
    await loadTeamDetails(selectedTeamId.value)
    if (assignUserId.value === auth.user?.id) {
      await auth.refreshMe()
    }
    emit('reload')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Mitglied konnte nicht zugewiesen werden.')
  } finally {
    assigningMember.value = false
  }
}

async function handleChangeMemberRole(member: AdminTeamMemberDto, newRole: TeamRole) {
  try {
    await api.upsertTenantTeamMember(props.tenantId, member.teamId, member.userId, newRole)
    member.role = newRole
    toast.success(`Rolle für ${member.displayName} auf „${TEAM_ROLE_LABELS[newRole]}“ geändert.`)
    if (member.userId === auth.user?.id) {
      await auth.refreshMe()
    }
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Rolle konnte nicht geändert werden.')
  }
}

async function handleRemoveMember(member: AdminTeamMemberDto) {
  if (!window.confirm(`${member.displayName} aus dem Team entfernen?`)) return
  try {
    await api.removeTenantTeamMember(props.tenantId, member.teamId, member.userId)
    toast.info(`${member.displayName} aus dem Team entfernt.`)
    await loadTeamDetails(member.teamId)
    if (member.userId === auth.user?.id) {
      await auth.refreshMe()
    }
    emit('reload')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Mitglied konnte nicht entfernt werden.')
  }
}

async function handleSendInvitation() {
  if (!selectedTeamId.value || !inviteEmail.value.trim()) return
  sendingInvite.value = true
  try {
    const inv = await api.createTenantTeamInvitation(props.tenantId, selectedTeamId.value, {
      email: inviteEmail.value.trim(),
      role: inviteRole.value,
    })
    toast.success(`Einladung an ${inv.email} wurde in die Mail-Outbox eingereiht.`)
    inviteEmail.value = ''
    await loadTeamDetails(selectedTeamId.value)
    emit('reload')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Einladung konnte nicht erstellt werden.')
  } finally {
    sendingInvite.value = false
  }
}

async function handleRevokeInvitation(inv: AdminInvitationDto) {
  if (!selectedTeamId.value) return
  try {
    await api.revokeTenantInvitation(props.tenantId, inv.id)
    toast.info(`Einladung für ${inv.email} widerrufen.`)
    await loadTeamDetails(selectedTeamId.value)
    emit('reload')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Einladung konnte nicht widerrufen werden.')
  }
}

function formatDate(iso: string) {
  try {
    return new Intl.DateTimeFormat('de-CH', {
      dateStyle: 'medium',
      timeStyle: 'short',
    }).format(new Date(iso))
  } catch {
    return iso
  }
}
</script>

<template>
  <div class="teams-layout">
    <aside class="teams-sidebar panel-box">
      <div class="section-head">
        <h3>Teams</h3>
        <button class="btn btn-primary btn-sm" type="button" @click="showCreateTeamModal = true">
          <Plus :size="14" /> Team anlegen
        </button>
      </div>

      <div v-if="teams.length === 0" class="empty-hint">Noch keine Teams vorhanden.</div>

      <div v-else class="team-list">
        <div
          v-for="t in teams"
          :key="t.id"
          class="team-item"
          :class="{ active: t.id === selectedTeamId }"
          role="button"
          tabindex="0"
          @click="selectedTeamId = t.id"
          @keydown.enter="selectedTeamId = t.id"
          @keydown.space.prevent="selectedTeamId = t.id"
        >
          <div class="team-item-top">
            <strong>{{ t.name }}</strong>
            <button
              v-if="t.projectCount === 0"
              class="icon-btn danger"
              type="button"
              title="Leeres Team löschen"
              aria-label="Leeres Team löschen"
              @click.stop="handleDeleteTeam(t)"
            >
              <Trash2 :size="13" />
            </button>
          </div>
          <div class="team-item-stats">
            <span>{{ t.memberCount }} Mitgl.</span>
            <span>· {{ t.projectCount }} Workspaces</span>
            <span v-if="t.pendingInvitationCount > 0">· {{ t.pendingInvitationCount }} Einl.</span>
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
          <div class="team-detail-actions">
            <span class="badge badge-neutral">
              {{ selectedTeam.projectCount }} {{ selectedTeam.projectCount === 1 ? 'Workspace' : 'Workspaces' }}
            </span>
            <button class="btn btn-secondary btn-sm" type="button" @click="openEditTeamModal">
              <Pencil :size="13" /> Team bearbeiten
            </button>
            <button
              v-if="selectedTeam.projectCount === 0"
              class="btn btn-danger-outline btn-sm"
              type="button"
              @click="handleDeleteTeam(selectedTeam)"
            >
              <Trash2 :size="13" /> Team löschen
            </button>
          </div>
        </div>
      </div>

      <!-- Team-Mitglieder -->
      <div class="panel-box">
        <div class="section-head">
          <h3 class="box-title"><Users :size="15" /> Team-Mitglieder ({{ teamMembers.length }})</h3>
        </div>

        <form v-if="hasAnyAssignCandidate" class="inline-form assign-row" @submit.prevent="handleAssignExistingMember">
          <select v-model="assignUserId" class="form-select" aria-label="Bestehendes Mitglied auswählen" required>
            <option value="" disabled>Bestehendes Mitglied hinzufügen …</option>
            <optgroup v-if="tenantCandidates.length > 0" label="In diesem Mandanten">
              <option v-for="u in tenantCandidates" :key="u.id" :value="u.id">
                {{ u.displayName }} ({{ u.email }})
              </option>
            </optgroup>
            <optgroup v-if="externalPlatformCandidates.length > 0" label="Weitere aktive Benutzer">
              <option v-for="u in externalPlatformCandidates" :key="u.id" :value="u.id">
                {{ u.displayName }} ({{ u.email }})
              </option>
            </optgroup>
          </select>
          <select v-model="assignRole" class="form-select role-select" aria-label="Rolle im Team">
            <option v-for="r in ALL_ROLES" :key="r" :value="r">
              {{ TEAM_ROLE_LABELS[r] }}
            </option>
          </select>
          <button class="btn btn-secondary btn-sm" type="submit" :disabled="!assignUserId || assigningMember">
            <Plus :size="14" /> Hinzufügen
          </button>
        </form>
        <p v-if="selectedCandidateIsExternal" class="form-hint" style="margin: -6px 0 12px">
          Hinweis: Mit dem Hinzufügen erhält die Person automatisch Zugriff auf diesen Mandanten.
        </p>

        <div v-if="loadingTeamDetails" class="empty-hint">Mitglieder werden geladen …</div>
        <div v-else-if="teamMembers.length === 0" class="empty-hint">Noch keine Mitglieder in diesem Team.</div>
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
                  :aria-label="`Rolle für ${m.displayName}`"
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
                  aria-label="Aus Team entfernen"
                  @click="handleRemoveMember(m)"
                >
                  <Trash2 :size="14" />
                </button>
              </td>
            </tr>
          </tbody>
        </table>
      </div>

      <!-- Einladungen -->
      <div class="panel-box">
        <h3 class="box-title"><MailPlus :size="15" /> Per E-Mail einladen</h3>
        <p class="box-sub">
          Versendet einen zeitlich begrenzten Einladungslink über die Mail-Outbox. Neue Benutzer
          legen darüber ein eigenes Passwort fest; bestehende Konten treten dem Team direkt bei.
        </p>
        <form class="inline-form" style="margin-bottom: 14px" @submit.prevent="handleSendInvitation">
          <input
            v-model="inviteEmail"
            type="email"
            class="form-input"
            placeholder="kollege@beispiel.ch"
            required
          />
          <select v-model="inviteRole" class="form-select role-select" aria-label="Rolle für Einladung">
            <option v-for="r in ALL_ROLES" :key="r" :value="r">
              {{ TEAM_ROLE_LABELS[r] }}
            </option>
          </select>
          <button class="btn btn-secondary btn-sm" type="submit" :disabled="sendingInvite">
            <MailPlus :size="14" /> {{ sendingInvite ? 'Sendet …' : 'Einladen' }}
          </button>
        </form>

        <h4 class="sub-box-title">Einladungen ({{ teamInvitations.length }})</h4>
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
                  {{ INVITATION_STATUS_LABELS[inv.status] }}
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

    <section v-else class="panel-box empty-hint">
      Wähle links ein Team aus oder lege ein neues Team an.
    </section>

    <!-- Create Team Modal -->
    <div v-if="showCreateTeamModal" class="modal-backdrop" @click.self="showCreateTeamModal = false">
      <div class="modal-card">
        <div class="modal-header">
          <h3 class="modal-title"><Layers :size="17" /> Neues Team anlegen</h3>
          <button class="icon-btn" type="button" aria-label="Schliessen" @click="showCreateTeamModal = false">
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
                maxlength="200"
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
                placeholder="Optionale Beschreibung des Teams …"
              />
            </div>
          </div>
          <div class="modal-footer">
            <button class="btn btn-secondary" type="button" @click="showCreateTeamModal = false">Abbrechen</button>
            <button class="btn btn-primary" type="submit" :disabled="creatingTeam">
              {{ creatingTeam ? 'Wird erstellt …' : 'Team anlegen' }}
            </button>
          </div>
        </form>
      </div>
    </div>

    <!-- Edit Team Modal -->
    <div v-if="showEditTeamModal" class="modal-backdrop" @click.self="showEditTeamModal = false">
      <div class="modal-card">
        <div class="modal-header">
          <h3 class="modal-title"><Pencil :size="16" /> Team bearbeiten</h3>
          <button class="icon-btn" type="button" aria-label="Schliessen" @click="showEditTeamModal = false">
            <X :size="16" />
          </button>
        </div>
        <form @submit.prevent="handleUpdateTeam">
          <div class="modal-body">
            <div class="form-group">
              <label class="form-label" for="edit-team-name">Teamname *</label>
              <input
                id="edit-team-name"
                v-model="editTeamName"
                type="text"
                maxlength="200"
                class="form-input"
                required
              />
            </div>
            <div class="form-group">
              <label class="form-label" for="edit-team-desc">Beschreibung</label>
              <textarea id="edit-team-desc" v-model="editTeamDesc" class="form-textarea" />
            </div>
          </div>
          <div class="modal-footer">
            <button class="btn btn-secondary" type="button" @click="showEditTeamModal = false">Abbrechen</button>
            <button class="btn btn-primary" type="submit" :disabled="savingTeam">
              {{ savingTeam ? 'Speichert …' : 'Speichern' }}
            </button>
          </div>
        </form>
      </div>
    </div>
  </div>
</template>

<style scoped>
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

.team-item:hover,
.team-item.active {
  border-color: var(--accent);
}

.team-item.active {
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
  flex-wrap: wrap;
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

.team-detail-actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.sub-box-title {
  margin: 0 0 8px;
  font-size: 13px;
  font-weight: 700;
}

.assign-row {
  margin-bottom: 14px;
}

.compact-select {
  padding: 4px 8px;
  font-size: 12px;
  max-width: 150px;
}

@media (max-width: 860px) {
  .teams-layout {
    grid-template-columns: 1fr;
  }
}
</style>
