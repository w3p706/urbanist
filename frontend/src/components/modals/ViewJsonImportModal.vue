<script setup lang="ts">
import { computed, ref } from 'vue'
import { X, Upload, FileJson, CheckCircle2 } from 'lucide-vue-next'
import { api, ApiError } from '@/services/api'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import ImportFeedbackPanel from '@/components/modals/ImportFeedbackPanel.vue'
import type {
  ImportErrorDto,
  ViewImportElementMatchMode,
  ViewImportResultDto,
} from '@/types/models'

const props = defineProps<{
  defaultPackageId?: string | null
}>()

const emit = defineEmits<{
  close: []
}>()

const workspace = useWorkspaceStore()
const toast = useToastStore()

const editablePackages = computed(() =>
  workspace.packages
    .filter((p) => workspace.canEditPackage(p.id))
    .map((p) => ({
      id: p.id,
      label: workspace.getPackagePathLabel(p.id),
    })),
)

function pickInitialPackageId(): string {
  const candidates = [props.defaultPackageId, workspace.activeView?.packageId]
  for (const id of candidates) {
    if (id && editablePackages.value.some((p) => p.id === id)) {
      return id
    }
  }
  return editablePackages.value[0]?.id ?? ''
}

const targetPackageId = ref(pickInitialPackageId())
const viewName = ref('')
const elementMatchMode = ref<ViewImportElementMatchMode>('reuseById')
const rawJson = ref('')
const selectedFileName = ref('')
const submitting = ref(false)
const errorMessage = ref('')
const validationErrors = ref<ImportErrorDto[]>([])
const importResult = ref<ViewImportResultDto | null>(null)

function onFileChange(event: Event) {
  const input = event.target as HTMLInputElement
  const file = input.files?.[0]
  input.value = ''
  if (!file) return
  selectedFileName.value = file.name
  const reader = new FileReader()
  reader.onload = () => {
    rawJson.value = typeof reader.result === 'string' ? reader.result : ''
    errorMessage.value = ''
    validationErrors.value = []
  }
  reader.readAsText(file, 'utf-8')
}

async function runImport() {
  if (!workspace.project) return
  if (!targetPackageId.value) {
    errorMessage.value = 'Bitte ein Ziel-Package auswählen.'
    return
  }

  const trimmed = rawJson.value.trim()
  if (!trimmed) {
    errorMessage.value = 'Bitte eine JSON-Datei auswählen oder JSON-Text einfügen.'
    return
  }

  try {
    JSON.parse(trimmed)
  } catch (err) {
    errorMessage.value = `Ungültiges JSON-Format: ${err instanceof Error ? err.message : 'Syntaxfehler'}`
    validationErrors.value = []
    return
  }

  submitting.value = true
  errorMessage.value = ''
  validationErrors.value = []
  importResult.value = null

  try {
    const result = await api.importViewJson(
      workspace.project.id,
      {
        targetPackageId: targetPackageId.value,
        viewName: viewName.value.trim() || null,
        elementMatchMode: elementMatchMode.value,
      },
      trimmed,
    )
    importResult.value = result
    await workspace.reloadAfterImport()
    await workspace.setActiveView(result.viewId)
    toast.success(`View „${result.viewName}“ importiert.`)
  } catch (err) {
    if (err instanceof ApiError) {
      errorMessage.value = err.message
      validationErrors.value = err.errors ?? []
    } else {
      errorMessage.value = err instanceof Error ? err.message : 'View-Import fehlgeschlagen.'
    }
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <div class="modal-backdrop" @click.self="emit('close')">
    <div class="modal-card modal-lg">
      <div class="modal-header">
        <h3 class="modal-title">
          <FileJson :size="18" />
          View aus JSON importieren
        </h3>
        <button class="icon-btn" type="button" aria-label="Schliessen" @click="emit('close')">
          <X :size="17" />
        </button>
      </div>

      <div class="modal-body">
        <template v-if="importResult">
          <div class="alert-success import-success-box">
            <div class="success-head">
              <CheckCircle2 :size="18" />
              <strong>View „{{ importResult.viewName }}“ erfolgreich importiert!</strong>
            </div>
            <div class="counts-grid">
              <div class="count-card">
                <span class="count-num">{{ importResult.elementsReused }}</span>
                <span class="count-lbl">Elemente wiederverwendet</span>
              </div>
              <div class="count-card">
                <span class="count-num">{{ importResult.elementsCreated }}</span>
                <span class="count-lbl">Elemente neu angelegt</span>
              </div>
              <div class="count-card">
                <span class="count-num">{{ importResult.relationshipsReused }}</span>
                <span class="count-lbl">Beziehungen wiederverwendet</span>
              </div>
              <div class="count-card">
                <span class="count-num">{{ importResult.relationshipsCreated }}</span>
                <span class="count-lbl">Beziehungen neu angelegt</span>
              </div>
              <div class="count-card">
                <span class="count-num">{{ importResult.nodesImported }}</span>
                <span class="count-lbl">Darstellungen</span>
              </div>
              <div class="count-card">
                <span class="count-num">{{ importResult.edgesImported }}</span>
                <span class="count-lbl">Beziehungsdarstellungen</span>
              </div>
            </div>
          </div>

          <ImportFeedbackPanel :warnings="importResult.warnings" />
        </template>

        <template v-else>
          <div class="alert-info">
            Importiert eine View im Format <code>ea-view-v1</code> atomar in ein editierbares Package. Bei
            Schema- oder Referenzfehlern wird nichts gespeichert.
          </div>

          <div class="two-col">
            <div class="form-group">
              <label class="form-label" for="view-import-pkg">Ziel-Package *</label>
              <select
                id="view-import-pkg"
                v-model="targetPackageId"
                class="form-select"
                :disabled="submitting || editablePackages.length === 0"
                required
              >
                <option value="" disabled>Package wählen …</option>
                <option v-for="opt in editablePackages" :key="opt.id" :value="opt.id">
                  {{ opt.label }}
                </option>
              </select>
            </div>

            <div class="form-group">
              <label class="form-label" for="view-import-name">View-Name (optional)</label>
              <input
                id="view-import-name"
                v-model="viewName"
                type="text"
                maxlength="200"
                class="form-input"
                placeholder="Leer lassen für Namen aus der Datei"
                :disabled="submitting"
              />
            </div>
          </div>

          <div class="form-group">
            <span class="form-label">Element-Abgleich</span>
            <div class="match-mode-grid">
              <label class="match-option" :class="{ active: elementMatchMode === 'reuseById' }">
                <input
                  v-model="elementMatchMode"
                  type="radio"
                  value="reuseById"
                  :disabled="submitting"
                />
                <div>
                  <strong>Vorhandene Elemente wiederverwenden (Standard)</strong>
                  <span class="match-hint">
                    Elemente mit gleicher ID und gleichem Typ im Workspace werden ohne Überschreibung wiederverwendet.
                  </span>
                </div>
              </label>
              <label class="match-option" :class="{ active: elementMatchMode === 'alwaysCreateNew' }">
                <input
                  v-model="elementMatchMode"
                  type="radio"
                  value="alwaysCreateNew"
                  :disabled="submitting"
                />
                <div>
                  <strong>Alle Elemente neu anlegen</strong>
                  <span class="match-hint">
                    Alle Elemente, Beziehungen und die View erhalten neue IDs im gewählten Ziel-Package.
                  </span>
                </div>
              </label>
            </div>
          </div>

          <div class="upload-row">
            <label class="btn btn-secondary file-picker">
              <Upload :size="15" />
              JSON-Datei auswählen (.json)
              <input type="file" accept=".json,application/json" hidden @change="onFileChange" />
            </label>
            <span v-if="selectedFileName" class="file-name">{{ selectedFileName }}</span>
            <span v-else class="form-hint">oder JSON direkt unten einfügen</span>
          </div>

          <div class="form-group">
            <label class="form-label" for="view-import-json">JSON-Inhalt</label>
            <textarea
              id="view-import-json"
              v-model="rawJson"
              class="form-textarea json-textarea"
              placeholder='{ "format": "ea-view-v1", "schemaVersion": "1.0", "view": { ... } }'
              spellcheck="false"
              :disabled="submitting"
            />
          </div>

          <ImportFeedbackPanel
            :error-message="errorMessage"
            :validation-errors="validationErrors"
          />
        </template>
      </div>

      <div class="modal-footer">
        <template v-if="importResult">
          <button class="btn btn-primary" type="button" @click="emit('close')">
            Zur View
          </button>
        </template>
        <template v-else>
          <button class="btn btn-secondary" type="button" :disabled="submitting" @click="emit('close')">
            Abbrechen
          </button>
          <button
            class="btn btn-primary"
            type="button"
            :disabled="submitting || !targetPackageId || !rawJson.trim()"
            @click="runImport"
          >
            {{ submitting ? 'Wird importiert & validiert …' : 'View importieren' }}
          </button>
        </template>
      </div>
    </div>
  </div>
</template>

<style scoped>
.two-col {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 10px;
}

.match-mode-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 8px;
}

.match-option {
  display: flex;
  align-items: flex-start;
  gap: 8px;
  padding: 9px 10px;
  border-radius: var(--radius-sm);
  border: 1.5px solid var(--border);
  background: var(--bg-surface);
  cursor: pointer;
  font-size: 12px;
}

.match-option.active {
  border-color: var(--accent);
  background: var(--accent-soft);
}

.match-option input {
  margin-top: 2px;
}

.match-option strong {
  display: block;
  font-size: 12px;
  margin-bottom: 2px;
}

.match-hint {
  display: block;
  font-size: 11px;
  color: var(--text-secondary);
  line-height: 1.35;
}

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

.json-textarea {
  min-height: 185px;
  font-family: var(--font-mono);
  font-size: 12px;
  line-height: 1.5;
}

.import-success-box {
  padding: 16px;
}

.success-head {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: 14px;
  margin-bottom: 14px;
}

.counts-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(110px, 1fr));
  gap: 8px;
}

.count-card {
  background: #ffffff;
  border: 1px solid #bbf7d0;
  border-radius: var(--radius-sm);
  padding: 10px 8px;
  text-align: center;
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.count-num {
  font-size: 20px;
  font-weight: 700;
  color: #15803d;
}

.count-lbl {
  font-size: 11px;
  color: var(--text-secondary);
}

@media (max-width: 680px) {
  .two-col,
  .match-mode-grid {
    grid-template-columns: 1fr;
  }
}
</style>
