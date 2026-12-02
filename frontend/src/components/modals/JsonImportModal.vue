<script setup lang="ts">
import { ref } from 'vue'
import { X, Upload, FileJson, CheckCircle2, AlertTriangle } from 'lucide-vue-next'
import { api, ApiError } from '@/services/api'
import type { ImportErrorDto, ImportResultDto } from '@/types/models'

const props = defineProps<{
  projectId: string
  projectName: string
  /** Rendered inline (tab "Daten" of the settings area) instead of as a modal dialog. */
  embedded?: boolean
}>()

const emit = defineEmits<{
  close: []
  imported: [result: ImportResultDto]
}>()

const rawJson = ref('')
const selectedFileName = ref('')
const submitting = ref(false)
const errorMessage = ref('')
const validationErrors = ref<ImportErrorDto[]>([])
const importResult = ref<ImportResultDto | null>(null)

function onFileChange(event: Event) {
  const input = event.target as HTMLInputElement
  const file = input.files?.[0]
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
  const trimmed = rawJson.value.trim()
  if (!trimmed) {
    errorMessage.value = 'Bitte eine JSON-Datei auswählen oder JSON-Text einfügen.'
    return
  }

  // Client-side JSON syntax sanity check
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
    const result = await api.importProjectJson(props.projectId, trimmed)
    importResult.value = result
    emit('imported', result)
  } catch (err) {
    if (err instanceof ApiError) {
      errorMessage.value = err.message
      validationErrors.value = err.errors ?? []
    } else {
      errorMessage.value = err instanceof Error ? err.message : 'Import fehlgeschlagen.'
    }
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <div :class="embedded ? 'embedded-host' : 'modal-backdrop'" @click.self="!embedded && emit('close')">
    <div class="modal-card modal-lg" :class="{ 'is-embedded': embedded }">
      <div class="modal-header">
        <h3 class="modal-title">
          <FileJson :size="18" />
          JSON-Import in „{{ projectName }}“
        </h3>
        <button v-if="!embedded" class="icon-btn" type="button" @click="emit('close')">
          <X :size="17" />
        </button>
      </div>

      <div class="modal-body">
        <template v-if="importResult">
          <div class="alert-success import-success-box">
            <div class="success-head">
              <CheckCircle2 :size="18" />
              <strong>Import erfolgreich abgeschlossen!</strong>
            </div>
            <div class="counts-grid">
              <div class="count-card">
                <span class="count-num">{{ importResult.modelRootsImported }}</span>
                <span class="count-lbl">Modelle</span>
              </div>
              <div class="count-card">
                <span class="count-num">{{ importResult.packagesImported }}</span>
                <span class="count-lbl">Packages</span>
              </div>
              <div class="count-card">
                <span class="count-num">{{ importResult.elementsImported }}</span>
                <span class="count-lbl">Elemente</span>
              </div>
              <div class="count-card">
                <span class="count-num">{{ importResult.relationshipsImported }}</span>
                <span class="count-lbl">Beziehungen</span>
              </div>
              <div class="count-card">
                <span class="count-num">{{ importResult.viewsImported }}</span>
                <span class="count-lbl">Views</span>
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
        </template>

        <template v-else>
          <div class="alert-info">
            Der JSON-Import füllt ein <strong>leeres Workspace</strong> atomar mit Modellen, Packages,
            Elementen, Beziehungen und Views. Bei Schema- oder Referenzfehlern wird nichts
            gespeichert.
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
            <label class="form-label" for="import-json-text">JSON-Inhalt</label>
            <textarea
              id="import-json-text"
              v-model="rawJson"
              class="form-textarea json-textarea"
              placeholder='{ "schemaVersion": "1.0", "modelRoots": [...], ... }'
              spellcheck="false"
            />
          </div>

          <div v-if="errorMessage" class="alert-error">
            <div class="err-head">
              <AlertTriangle :size="16" />
              <strong>{{ errorMessage }}</strong>
            </div>

            <div v-if="validationErrors.length > 0" class="error-table-wrap">
              <table class="error-table">
                <thead>
                  <tr>
                    <th>JSON-Pfad</th>
                    <th>Entitäts-ID</th>
                    <th>Fehlermeldung</th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="(err, idx) in validationErrors" :key="idx">
                    <td><code>{{ err.jsonPath || '$' }}</code></td>
                    <td><code>{{ err.entityId || '—' }}</code></td>
                    <td>{{ err.message }}</td>
                  </tr>
                </tbody>
              </table>
            </div>
          </div>
        </template>
      </div>

      <div class="modal-footer">
        <template v-if="importResult">
          <button class="btn btn-primary" type="button" @click="emit('close')">
            Zum Workspace
          </button>
        </template>
        <template v-else>
          <button v-if="!embedded" class="btn btn-secondary" type="button" @click="emit('close')">Abbrechen</button>
          <button
            class="btn btn-primary"
            type="button"
            :disabled="submitting || !rawJson.trim()"
            @click="runImport"
          >
            {{ submitting ? 'Wird importiert & validiert …' : 'JSON importieren' }}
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

.json-textarea {
  min-height: 210px;
  font-family: var(--font-mono);
  font-size: 12px;
  line-height: 1.5;
}

.err-head {
  display: flex;
  align-items: center;
  gap: 7px;
}

.error-table-wrap {
  margin-top: 10px;
  max-height: 220px;
  overflow: auto;
  border-radius: var(--radius-sm);
  border: 1px solid #fecaca;
  background: #ffffff;
}

.error-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 12px;
  color: var(--text-primary);
}

.error-table th,
.error-table td {
  text-align: left;
  padding: 7px 9px;
  border-bottom: 1px solid #fee2e2;
  vertical-align: top;
}

.error-table th {
  background: #fff5f5;
  font-weight: 600;
  color: #991b1b;
  position: sticky;
  top: 0;
}

.error-table code {
  font-family: var(--font-mono);
  font-size: 11px;
  word-break: break-all;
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
  grid-template-columns: repeat(auto-fit, minmax(90px, 1fr));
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
</style>
