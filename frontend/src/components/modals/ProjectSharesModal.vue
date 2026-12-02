<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { X, Users, Plus, Trash2, Building2, ShieldCheck } from 'lucide-vue-next'
import { api } from '@/services/api'
import { useToastStore } from '@/stores/toast'
import type {
  ProjectSharesResponseDto,
  ProjectTeamOptionDto,
  TeamRole,
} from '@/types/models'

const props = defineProps<{
  projectId: string
  projectName: string
  /** Rendered inline (tab "Zugriff & Abteilungen" of the settings area) instead of as a modal dialog. */
  embedded?: boolean
}>()

const emit = defineEmits<{
  close: []
  updated: []
}>()

const toast = useToastStore()

const loading = ref(true)
const saving = ref(false)
const errorMsg = ref('')
const shareInfo = ref<ProjectSharesResponseDto | null>(null)
const availableTeams = ref<ProjectTeamOptionDto[]>([])

const selectedTeamId = ref('')
const selectedRole = ref<TeamRole>('Editor')

const ROLE_DESCRIPTIONS: Record<TeamRole, string> = {
  Editor: 'Bearbeiten (eigene Abteilungs-Packages & offene Bereiche)',
  Commenter: 'Kommentieren (Ansehen, Export & Kommentare)',
  Viewer: 'Lesen (Ansehen & Export)',
}

const selectableTeams = computed(() => {
  if (!shareInfo.value) return []
  const usedIds = new Set<string>([
    shareInfo.value.ownerTeamId,
    ...shareInfo.value.shares.map((s) => s.teamId),
  ])
  return availableTeams.value.filter((t) => !usedIds.has(t.id))
})

async function loadData() {
  loading.value = true
  errorMsg.value = ''
  try {
    const [sharesRes, teamsRes] = await Promise.all([
      api.getProjectShares(props.projectId),
      api.getAvailableTeamsForProject(props.projectId),
    ])
    shareInfo.value = sharesRes
    availableTeams.value = teamsRes
    if (!selectedTeamId.value && selectableTeams.value.length > 0) {
      selectedTeamId.value = selectableTeams.value[0].id
    }
  } catch (err) {
    errorMsg.value =
      err instanceof Error ? err.message : 'Freigaben konnten nicht geladen werden.'
  } finally {
    loading.value = false
  }
}

onMounted(() => {
  void loadData()
})

async function handleAddShare() {
  if (!selectedTeamId.value || saving.value) return
  saving.value = true
  errorMsg.value = ''
  try {
    const added = await api.upsertProjectShare(
      props.projectId,
      selectedTeamId.value,
      selectedRole.value,
    )
    if (shareInfo.value) {
      shareInfo.value = {
        ...shareInfo.value,
        shares: [...shareInfo.value.shares.filter((s) => s.teamId !== added.teamId), added].sort(
          (a, b) => a.teamName.localeCompare(b.teamName),
        ),
      }
    }
    selectedTeamId.value = selectableTeams.value[0]?.id ?? ''
    toast.success(`Workspace für Abteilung „${added.teamName}“ freigegeben.`)
    emit('updated')
  } catch (err) {
    errorMsg.value = err instanceof Error ? err.message : 'Freigabe konnte nicht gespeichert werden.'
  } finally {
    saving.value = false
  }
}

async function handleRoleChange(teamId: string, nextRole: TeamRole) {
  saving.value = true
  errorMsg.value = ''
  try {
    const updated = await api.upsertProjectShare(props.projectId, teamId, nextRole)
    if (shareInfo.value) {
      shareInfo.value = {
        ...shareInfo.value,
        shares: shareInfo.value.shares.map((s) => (s.teamId === teamId ? updated : s)),
      }
    }
    toast.success(`Zugriffsrolle für „${updated.teamName}“ aktualisiert.`)
    emit('updated')
  } catch (err) {
    errorMsg.value = err instanceof Error ? err.message : 'Rolle konnte nicht geändert werden.'
  } finally {
    saving.value = false
  }
}

async function handleRemoveShare(teamId: string, teamName: string) {
  if (!window.confirm(`Workspace-Freigabe für Abteilung „${teamName}“ wirklich entfernen?`)) {
    return
  }
  saving.value = true
  errorMsg.value = ''
  try {
    await api.removeProjectShare(props.projectId, teamId)
    if (shareInfo.value) {
      shareInfo.value = {
        ...shareInfo.value,
        shares: shareInfo.value.shares.filter((s) => s.teamId !== teamId),
      }
    }
    if (!selectedTeamId.value && selectableTeams.value.length > 0) {
      selectedTeamId.value = selectableTeams.value[0].id
    }
    toast.info(`Freigabe für „${teamName}“ entfernt.`)
    emit('updated')
  } catch (err) {
    errorMsg.value = err instanceof Error ? err.message : 'Freigabe konnte nicht entfernt werden.'
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <div :class="embedded ? 'embedded-host' : 'modal-backdrop'" @click.self="!embedded && emit('close')">
    <div class="modal-card shares-modal" :class="{ 'is-embedded': embedded }">
      <div class="modal-header">
        <h3 class="modal-title">
          <Users :size="18" />
          Freigaben
        </h3>
        <button v-if="!embedded" class="icon-btn" type="button" @click="emit('close')">
          <X :size="17" />
        </button>
      </div>

      <div class="modal-body">
        <div class="alert-info">
          Workspace: <strong>{{ projectName }}</strong> — Freigegebene Abteilungen können gemeinsame
          Bausteine wiederverwenden und zugewiesene Abteilungs-Packages eigenständig pflegen.
        </div>

        <div v-if="errorMsg" class="alert-error">{{ errorMsg }}</div>

        <div v-if="loading" class="shares-loading">Freigaben werden geladen …</div>

        <template v-else-if="shareInfo">
          <!-- Primary Owner Team -->
          <div class="share-section-label">Primäres Workspace-Owner-Team</div>
          <div class="share-row owner-row">
            <div class="share-team-info">
              <ShieldCheck :size="15" class="owner-icon" />
              <span class="share-team-name">{{ shareInfo.ownerTeamName }}</span>
            </div>
            <span class="owner-badge">Vollzugriff &amp; Verwaltung</span>
          </div>

          <!-- Shared Department Teams -->
          <div class="share-section-label">
            Freigegebene Abteilungs-Teams ({{ shareInfo.shares.length }})
          </div>

          <div v-if="shareInfo.shares.length === 0" class="shares-empty">
            Dieser Workspace ist derzeit nur für das primäre Owner-Team sichtbar.
          </div>

          <div v-else class="shares-list">
            <div v-for="share in shareInfo.shares" :key="share.teamId" class="share-row">
              <div class="share-team-info">
                <Building2 :size="14" class="dept-icon" />
                <span class="share-team-name">{{ share.teamName }}</span>
              </div>
              <div class="share-row-controls">
                <select
                  class="form-select share-role-select"
                  :value="share.role"
                  :disabled="saving"
                  @change="
                    handleRoleChange(
                      share.teamId,
                      ($event.target as HTMLSelectElement).value as TeamRole,
                    )
                  "
                >
                  <option value="Editor">Bearbeiten</option>
                  <option value="Commenter">Kommentieren</option>
                  <option value="Viewer">Lesen</option>
                </select>
                <button
                  class="icon-btn icon-btn-danger"
                  type="button"
                  title="Freigabe entfernen"
                  :disabled="saving"
                  @click="handleRemoveShare(share.teamId, share.teamName)"
                >
                  <Trash2 :size="14" />
                </button>
              </div>
            </div>
          </div>

          <!-- Add new Team Share -->
          <div class="share-add-box">
            <div class="share-section-label">Weitere Abteilung freigeben</div>
            <div v-if="selectableTeams.length === 0" class="shares-empty">
              Alle vorhandenen Teams haben bereits Zugriff auf diesen Workspace.
            </div>
            <form v-else class="share-add-form" @submit.prevent="handleAddShare">
              <select v-model="selectedTeamId" class="form-select" :disabled="saving">
                <option v-for="t in selectableTeams" :key="t.id" :value="t.id">
                  {{ t.name }}
                </option>
              </select>
              <select v-model="selectedRole" class="form-select" :disabled="saving">
                <option value="Editor">{{ ROLE_DESCRIPTIONS.Editor }}</option>
                <option value="Commenter">{{ ROLE_DESCRIPTIONS.Commenter }}</option>
                <option value="Viewer">{{ ROLE_DESCRIPTIONS.Viewer }}</option>
              </select>
              <button
                class="btn btn-primary btn-sm"
                type="submit"
                :disabled="saving || !selectedTeamId"
              >
                <Plus :size="14" /> Freigeben
              </button>
            </form>
          </div>
        </template>
      </div>

      <div v-if="!embedded" class="modal-footer">
        <button class="btn btn-secondary" type="button" @click="emit('close')">Schliessen</button>
      </div>
    </div>
  </div>
</template>

<style scoped>
.shares-modal {
  max-width: 560px;
}

.shares-loading {
  padding: 20px 0;
  text-align: center;
  color: var(--text-muted);
  font-size: 0.85rem;
}

.share-section-label {
  font-size: 0.72rem;
  font-weight: 700;
  text-transform: uppercase;
  letter-spacing: 0.04em;
  color: var(--text-muted);
  margin: 14px 0 6px;
}

.shares-list {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.share-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  padding: 8px 10px;
  border: 1px solid var(--border);
  border-radius: var(--radius-sm);
  background: var(--bg-surface);
}

.owner-row {
  background: var(--bg-subtle);
}

.share-team-info {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
}

.owner-icon {
  color: var(--accent);
  flex-shrink: 0;
}

.dept-icon {
  color: var(--text-muted);
  flex-shrink: 0;
}

.share-team-name {
  font-size: 0.85rem;
  font-weight: 600;
  color: var(--text-primary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.owner-badge {
  font-size: 0.72rem;
  font-weight: 600;
  padding: 2px 8px;
  border-radius: 999px;
  background: var(--accent-soft, rgba(37, 99, 235, 0.1));
  color: var(--accent);
}

.share-row-controls {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-shrink: 0;
}

.share-role-select {
  width: auto;
  min-width: 155px;
  padding: 4px 8px;
  font-size: 0.78rem;
}

.shares-empty {
  font-size: 0.8rem;
  color: var(--text-muted);
  padding: 8px 10px;
  border: 1px dashed var(--border);
  border-radius: var(--radius-sm);
}

.share-add-box {
  margin-top: 14px;
  padding-top: 10px;
  border-top: 1px solid var(--border);
}

.share-add-form {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.icon-btn-danger:hover {
  color: var(--danger, #dc2626);
}
</style>
