<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { CheckCircle2, Eye, FileCode2, Upload, X } from 'lucide-vue-next'
import { api, ApiError } from '@/services/api'
import { useToastStore } from '@/stores/toast'
import ArchiMateImportSummary from '@/components/modals/ArchiMateImportSummary.vue'
import ImportFeedbackPanel from '@/components/modals/ImportFeedbackPanel.vue'
import type {
  AdminTeamDto,
  ImportErrorDto,
  ImportWarningDto,
  TenantArchiMateImportResultDto,
  TenantArchiMateWorkspaceMode,
} from '@/types/models'

const props = defineProps<{
  tenantId: string
  tenantName: string
  teams?: AdminTeamDto[]
}>()

const emit = defineEmits<{
  close: []
  imported: [result: TenantArchiMateImportResultDto]
}>()

const toast = useToastStore()

const loadedTeams = ref<AdminTeamDto[]>(props.teams ?? [])
const loadingTeams = ref(false)
const selectedTeamId = ref(props.teams?.[0]?.id ?? '')
const workspaceMode = ref<TenantArchiMateWorkspaceMode>('split')
const strict = ref(false)
const rawXml = ref('')
const selectedFileName = ref('')
const checking = ref(false)
const submitting = ref(false)
const errorMessage = ref('')
const validationErrors = ref<ImportErrorDto[]>([])
const previewResult = ref<TenantArchiMateImportResultDto | null>(null)
const importResult = ref<TenantArchiMateImportResultDto | null>(null)

async function ensureTeamsLoaded() {
  if (props.teams && props.teams.length > 0) {
    loadedTeams.value = props.teams
    if (!selectedTeamId.value) selectedTeamId.value = props.teams[0].id
    return
  }
  loadingTeams.value = true
  try {
    const list = await api.getTenantTeams(props.tenantId)
    loadedTeams.value = list
    if (!selectedTeamId.value && list.length > 0) {
      selectedTeamId.value = list[0].id
    }
  } catch (err) {
    errorMessage.value = err instanceof Error ? err.message : 'Teams konnten nicht geladen werden.'
  } finally {
    loadingTeams.value = false
  }
}

onMounted(() => {
  void ensureTeamsLoaded()
})

watch([rawXml, selectedTeamId, workspaceMode, strict], () => {
  previewResult.value = null
  errorMessage.value = ''
  validationErrors.value = []
})

function flattenWarnings(res: TenantArchiMateImportResultDto | null): ImportWarningDto[] {
  if (!res) return []
  const multi = res.workspacesCreated.length > 1
  const workspaceWarnings = res.workspacesCreated.flatMap((ws) =>
    ws.result.warnings.map((w) => ({
      ...w,
      message: multi ? `[${ws.name}] ${w.message}` : w.message,
    })),
  )
  return [...res.warnings, ...workspaceWarnings]
}

const previewWarnings = computed(() => flattenWarnings(previewResult.value))
const finalWarnings = computed(() => flattenWarnings(importResult.value))

function onFileChange(event: Event) {
  const input = event.target as HTMLInputElement
  const file = input.files?.[0]
  input.value = ''
  if (!file) return

  selectedFileName.value = file.name
  const reader = new FileReader()
  reader.onload = () => {
    rawXml.value = typeof reader.result === 'string' ? reader.result : ''
    previewResult.value = null
    importResult.value = null
    errorMessage.value = ''
    validationErrors.value = []
  }
  reader.readAsText(file, 'utf-8')
}

async function runDryRun() {
  const trimmed = rawXml.value.trim()
  if (!trimmed) {
    errorMessage.value = 'Bitte zuerst eine ArchiMate-XML-Datei auswählen.'
    return
  }
  if (!selectedTeamId.value) {
    errorMessage.value = 'Bitte ein Ziel-Team auswählen.'
    return
  }

  checking.value = true
  errorMessage.value = ''
  validationErrors.value = []
  previewResult.value = null
  importResult.value = null

  try {
    previewResult.value = await api.importTenantArchiMate(props.tenantId, trimmed, {
      teamId: selectedTeamId.value,
      workspaceMode: workspaceMode.value,
      strict: strict.value,
      dryRun: true,
    })
  } catch (err) {
    if (err instanceof ApiError) {
      errorMessage.value = err.message
      validationErrors.value = err.errors ?? []
    } else {
      errorMessage.value = err instanceof Error ? err.message : 'Vorschau konnte nicht geprüft werden.'
    }
  } finally {
    checking.value = false
  }
}

async function runImport() {
  const trimmed = rawXml.value.trim()
  if (!trimmed || !selectedTeamId.value || !previewResult.value) return

  submitting.value = true
  errorMessage.value = ''
  validationErrors.value = []

  try {
    const result = await api.importTenantArchiMate(props.tenantId, trimmed, {
      teamId: selectedTeamId.value,
      workspaceMode: workspaceMode.value,
      strict: strict.value,
      dryRun: false,
    })
    importResult.value = result
    previewResult.value = null
    const count = result.workspacesCreated.length
    toast.success(
      count === 1
        ? `Workspace „${result.workspacesCreated[0].name}“ in „${props.tenantName}“ importiert.`
        : `${count} Workspaces in „${props.tenantName}“ importiert.`,
    )
    emit('imported', result)
  } catch (err) {
    if (err instanceof ApiError) {
      errorMessage.value = err.message
      validationErrors.value = err.errors ?? []
    } else {
      errorMessage.value = err instanceof Error ? err.message : 'Mandanten-Import fehlgeschlagen.'
    }
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <div class="modal-backdrop" @click.self="!checking && !submitting && emit('close')">
    <div class="modal-card modal-lg">
      <div class="modal-header">
        <h3 class="modal-title">
          <FileCode2 :size="18" />
          ArchiMate-XML in „{{ tenantName }}“ importieren
        </h3>
        <button
          class="icon-btn"
          type="button"
          aria-label="Schliessen"
          :disabled="checking || submitting"
          @click="emit('close')"
        >
          <X :size="17" />
        </button>
      </div>

      <div class="modal-body">
        <template v-if="importResult">
          <div class="alert-success import-success-box">
            <div class="success-head">
              <CheckCircle2 :size="18" />
              <strong>
                {{ importResult.workspacesCreated.length }}
                {{ importResult.workspacesCreated.length === 1 ? 'Workspace' : 'Workspaces' }} erfolgreich
                importiert!
              </strong>
            </div>

            <div class="ws-list">
              <div v-for="ws in importResult.workspacesCreated" :key="ws.projectId || ws.name" class="ws-card">
                <div class="ws-card-title">{{ ws.name }}</div>
                <ArchiMateImportSummary :result="ws.result" mode="empty" compact />
              </div>
            </div>
          </div>

          <ImportFeedbackPanel
            :structured-warnings="finalWarnings"
            path-column-label="Pfad / XPath"
          />
        </template>

        <template v-else>
          <div class="alert-info">
            Importiert eine <strong>ArchiMate-XML-Datei</strong> (AMEFF) in das gewählte Ziel-Team von
            <strong>{{ tenantName }}</strong>. Bestehende Workspaces werden niemals überschrieben.
          </div>

          <div class="upload-row">
            <label class="btn btn-secondary file-picker">
              <Upload :size="15" />
              XML-Datei auswählen (.xml / .archimate.xml)
              <input
                type="file"
                accept=".xml,.archimate.xml,application/xml,text/xml"
                hidden
                :disabled="checking || submitting"
                @change="onFileChange"
              />
            </label>
            <span v-if="selectedFileName" class="file-name">{{ selectedFileName }}</span>
            <span v-else class="form-hint">ArchiMate Open Exchange Format (bis 50 MB)</span>
          </div>

          <div class="form-group">
            <label class="form-label" for="tenant-archimate-team">Ziel-Team *</label>
            <select
              id="tenant-archimate-team"
              v-model="selectedTeamId"
              class="form-select"
              :disabled="loadingTeams || checking || submitting || loadedTeams.length === 0"
              required
            >
              <option value="" disabled>
                {{ loadingTeams ? 'Teams werden geladen …' : 'Ziel-Team auswählen …' }}
              </option>
              <option v-for="t in loadedTeams" :key="t.id" :value="t.id">
                {{ t.name }}
              </option>
            </select>
            <p v-if="!loadingTeams && loadedTeams.length === 0" class="form-hint">
              In diesem Mandanten existiert noch kein Team. Bitte lege zuerst ein Team an.
            </p>
          </div>

          <div class="options-block">
            <div class="form-label">Workspace-Aufteilung</div>
            <div class="policy-options">
              <label class="policy-option" :class="{ active: workspaceMode === 'split' }">
                <input
                  v-model="workspaceMode"
                  type="radio"
                  value="split"
                  :disabled="checking || submitting"
                />
                <div>
                  <strong>Automatisch in Workspaces aufteilen</strong>
                  <span class="policy-hint">
                    Stellt erkannte Workspaces aus einem Mandanten-Export als getrennte neue Workspaces wieder
                    her. Ohne Workspace-Struktur entsteht automatisch ein einzelner Workspace.
                  </span>
                </div>
              </label>
              <label class="policy-option" :class="{ active: workspaceMode === 'single' }">
                <input
                  v-model="workspaceMode"
                  type="radio"
                  value="single"
                  :disabled="checking || submitting"
                />
                <div>
                  <strong>Alles in einen neuen Workspace importieren</strong>
                  <span class="policy-hint">
                    Führt alle Modelle, Packages und Views der Datei in einem einzigen neuen Workspace
                    zusammen.
                  </span>
                </div>
              </label>
            </div>
          </div>

          <label class="strict-checkbox">
            <input
              v-model="strict"
              type="checkbox"
              :disabled="checking || submitting"
            />
            <div>
              <strong>Strenge Beziehungsprüfung</strong>
              <span class="policy-hint">
                Bricht bei Verstössen gegen die ArchiMate-Beziehungsmatrix mit Fehler ab, statt unzulässige
                Beziehungen zu überspringen.
              </span>
            </div>
          </label>

          <div v-if="previewResult" class="preview-box">
            <div class="preview-head">
              <Eye :size="15" />
              <strong>
                Vorschau: {{ previewResult.workspacesCreated.length }}
                {{ previewResult.workspacesCreated.length === 1 ? 'Workspace' : 'Workspaces' }} (noch nicht
                gespeichert)
              </strong>
            </div>

            <div class="ws-list">
              <div v-for="ws in previewResult.workspacesCreated" :key="ws.name" class="ws-card">
                <div class="ws-card-title">{{ ws.name }}</div>
                <ArchiMateImportSummary :result="ws.result" mode="empty" is-preview compact />
              </div>
            </div>

            <ImportFeedbackPanel
              :structured-warnings="previewWarnings"
              path-column-label="Pfad / XPath"
            />
          </div>

          <ImportFeedbackPanel
            :error-message="errorMessage"
            :validation-errors="validationErrors"
            path-column-label="Pfad / XPath"
          />
        </template>
      </div>

      <div class="modal-footer">
        <template v-if="importResult">
          <button class="btn btn-primary" type="button" @click="emit('close')">
            Schliessen
          </button>
        </template>
        <template v-else>
          <button
            class="btn btn-secondary"
            type="button"
            :disabled="checking || submitting"
            @click="emit('close')"
          >
            Abbrechen
          </button>
          <button
            class="btn btn-secondary"
            type="button"
            :disabled="checking || submitting || !rawXml.trim() || !selectedTeamId"
            @click="runDryRun"
          >
            {{ checking ? 'Vorschau wird geprüft …' : previewResult ? 'Vorschau aktualisieren' : 'Vorschau prüfen' }}
          </button>
          <button
            v-if="previewResult"
            class="btn btn-primary"
            type="button"
            :disabled="checking || submitting"
            @click="runImport"
          >
            {{ submitting ? 'Wird importiert …' : 'Jetzt importieren' }}
          </button>
        </template>
      </div>
    </div>
  </div>
</template>

<style scoped>
.upload-row {
  display: flex;
  align-items: center;
  gap: 10px;
  margin-bottom: 12px;
  flex-wrap: wrap;
}

.file-picker {
  cursor: pointer;
}

.file-name {
  font-family: var(--font-mono);
  font-size: 12px;
  color: var(--text-primary);
  background: var(--bg-subtle);
  padding: 3px 8px;
  border-radius: 4px;
  border: 1px solid var(--border);
}

.options-block {
  margin-bottom: 12px;
}

.policy-options {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(240px, 1fr));
  gap: 8px;
  margin-top: 4px;
}

.policy-option {
  display: flex;
  align-items: flex-start;
  gap: 8px;
  padding: 10px 12px;
  border: 1px solid var(--border);
  border-radius: var(--radius-sm);
  background: var(--bg-surface);
  cursor: pointer;
}

.policy-option.active {
  border-color: var(--accent);
  background: var(--accent-soft);
}

.policy-option input,
.strict-checkbox input {
  margin-top: 2px;
}

.policy-option strong,
.strict-checkbox strong {
  display: block;
  font-size: 12.5px;
  margin-bottom: 2px;
}

.policy-hint {
  display: block;
  font-size: 11.5px;
  color: var(--text-secondary);
  line-height: 1.4;
}

.strict-checkbox {
  display: flex;
  align-items: flex-start;
  gap: 8px;
  padding: 10px 12px;
  border: 1px solid var(--border);
  border-radius: var(--radius-sm);
  background: var(--bg-surface);
  cursor: pointer;
  margin-bottom: 12px;
}

.preview-box {
  border: 1px solid var(--border);
  border-radius: var(--radius-sm);
  background: var(--bg-subtle);
  padding: 12px;
  margin-bottom: 12px;
}

.preview-head {
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: 13px;
  margin-bottom: 10px;
  color: var(--text-primary);
}

.ws-list {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.ws-card {
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-sm);
  padding: 10px;
}

.ws-card-title {
  font-size: 13px;
  font-weight: 700;
  color: var(--text-primary);
  margin-bottom: 8px;
}

.import-success-box {
  padding: 16px;
}

.success-head {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: 14px;
  margin-bottom: 12px;
}
</style>
