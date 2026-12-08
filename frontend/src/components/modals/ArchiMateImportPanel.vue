<script setup lang="ts">
import { ref, watch } from 'vue'
import { CheckCircle2, Eye, FileCode2, Upload, X } from 'lucide-vue-next'
import { api, ApiError } from '@/services/api'
import ArchiMateImportSummary from '@/components/modals/ArchiMateImportSummary.vue'
import ImportFeedbackPanel from '@/components/modals/ImportFeedbackPanel.vue'
import type {
  ArchiMateConflictPolicy,
  ArchiMateImportMode,
  ArchiMateImportResultDto,
  ImportErrorDto,
} from '@/types/models'

const props = defineProps<{
  projectId: string
  projectName: string
  mode: ArchiMateImportMode
  embedded?: boolean
}>()

const emit = defineEmits<{
  close: []
  imported: [result: ArchiMateImportResultDto]
}>()

const rawXml = ref('')
const selectedFileName = ref('')
const conflictPolicy = ref<ArchiMateConflictPolicy>('keep')
const strict = ref(false)
const checking = ref(false)
const submitting = ref(false)
const errorMessage = ref('')
const validationErrors = ref<ImportErrorDto[]>([])
const previewResult = ref<ArchiMateImportResultDto | null>(null)
const importResult = ref<ArchiMateImportResultDto | null>(null)

// Invalidate preview whenever input or options change so dry-run stays consistent with the final import.
watch([rawXml, conflictPolicy, strict, () => props.mode], () => {
  previewResult.value = null
  errorMessage.value = ''
  validationErrors.value = []
})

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
    errorMessage.value = 'Bitte eine ArchiMate-XML-Datei auswählen oder XML-Text einfügen.'
    return
  }

  checking.value = true
  errorMessage.value = ''
  validationErrors.value = []
  previewResult.value = null
  importResult.value = null

  try {
    const result = await api.importProjectArchiMate(props.projectId, trimmed, {
      mode: props.mode,
      conflictPolicy: props.mode === 'merge' ? conflictPolicy.value : undefined,
      strict: strict.value,
      dryRun: true,
    })
    previewResult.value = result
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
  if (!trimmed || !previewResult.value) return

  submitting.value = true
  errorMessage.value = ''
  validationErrors.value = []

  try {
    const result = await api.importProjectArchiMate(props.projectId, trimmed, {
      mode: props.mode,
      conflictPolicy: props.mode === 'merge' ? conflictPolicy.value : undefined,
      strict: strict.value,
      dryRun: false,
    })
    importResult.value = result
    previewResult.value = null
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

function resetForAnotherImport() {
  rawXml.value = ''
  selectedFileName.value = ''
  previewResult.value = null
  importResult.value = null
  errorMessage.value = ''
  validationErrors.value = []
}
</script>

<template>
  <div :class="embedded ? 'embedded-host' : 'modal-backdrop'" @click.self="!embedded && !submitting && emit('close')">
    <div class="modal-card modal-lg" :class="{ 'is-embedded': embedded }">
      <div class="modal-header">
        <h3 class="modal-title">
          <FileCode2 :size="18" />
          {{
            mode === 'merge'
              ? `ArchiMate-XML in „${projectName}“ zusammenführen`
              : `ArchiMate-XML-Import in „${projectName}“`
          }}
        </h3>
        <button v-if="!embedded" class="icon-btn" type="button" aria-label="Schliessen" @click="emit('close')">
          <X :size="17" />
        </button>
      </div>

      <div class="modal-body">
        <template v-if="importResult">
          <div class="alert-success import-success-box">
            <div class="success-head">
              <CheckCircle2 :size="18" />
              <strong>ArchiMate-XML-Import erfolgreich abgeschlossen!</strong>
            </div>
            <ArchiMateImportSummary :result="importResult" :mode="mode" />
          </div>

          <ImportFeedbackPanel
            :structured-warnings="importResult.warnings"
            path-column-label="Pfad / XPath"
          />
        </template>

        <template v-else>
          <div class="alert-info">
            <template v-if="mode === 'empty'">
              Importiert eine <strong>ArchiMate-XML-Datei</strong> (Open Exchange Format aus Archi, Sparx EA,
              BiZZdesign oder Urbanist) atomar in diesen leeren Workspace. Prüfe zuerst die Vorschau.
            </template>
            <template v-else>
              Importiert Views oder Teilmodelle aus einer <strong>ArchiMate-XML-Datei</strong> in diesen Workspace.
              Katalogreferenzen und Packages mit fremder Pflegehoheit bleiben geschützt. Prüfe zuerst die Vorschau.
            </template>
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
            <span v-else class="form-hint">oder XML direkt unten einfügen</span>
          </div>

          <div class="form-group">
            <label class="form-label" :for="`import-xml-text-${mode}`">XML-Inhalt</label>
            <textarea
              :id="`import-xml-text-${mode}`"
              v-model="rawXml"
              class="form-textarea xml-textarea"
              placeholder='&lt;?xml version="1.0" encoding="UTF-8"?&gt; &lt;model xmlns="http://www.opengroup.org/xsd/archimate/3.0/" ...&gt;'
              spellcheck="false"
              :disabled="checking || submitting"
            />
          </div>

          <div v-if="mode === 'merge'" class="options-block">
            <div class="form-label">Konfliktrichtlinie</div>
            <div class="policy-options">
              <label class="policy-option" :class="{ active: conflictPolicy === 'keep' }">
                <input
                  v-model="conflictPolicy"
                  type="radio"
                  value="keep"
                  :disabled="checking || submitting"
                />
                <div>
                  <strong>Bestehende behalten &amp; ergänzen</strong>
                  <span class="policy-hint">
                    Vorhandene Elemente bleiben unverändert; nur leere Felder und fehlende Tags werden ergänzt.
                    Importierte Views werden neu angelegt.
                  </span>
                </div>
              </label>
              <label class="policy-option" :class="{ active: conflictPolicy === 'update' }">
                <input
                  v-model="conflictPolicy"
                  type="radio"
                  value="update"
                  :disabled="checking || submitting"
                />
                <div>
                  <strong>Bestehende aktualisieren</strong>
                  <span class="policy-hint">
                    Aktualisiert passende Elemente und nicht gesperrte Views; Katalogreferenzen und fremde
                    Pflegehoheiten werden nicht überschrieben.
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
                Bricht den Import bei Verstössen gegen die ArchiMate-Beziehungsmatrix mit einer Fehlermeldung ab,
                statt unzulässige Beziehungen zu überspringen.
              </span>
            </div>
          </label>

          <div v-if="previewResult" class="preview-box">
            <div class="preview-head">
              <Eye :size="15" />
              <strong>Vorschau (noch nicht gespeichert)</strong>
            </div>
            <ArchiMateImportSummary :result="previewResult" :mode="mode" is-preview />
            <ImportFeedbackPanel
              :structured-warnings="previewResult.warnings"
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
          <button
            v-if="mode === 'merge'"
            class="btn btn-secondary"
            type="button"
            @click="resetForAnotherImport"
          >
            Weitere Datei importieren
          </button>
          <button class="btn btn-primary" type="button" @click="emit('close')">
            Zum Workspace
          </button>
        </template>
        <template v-else>
          <button
            v-if="!embedded"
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
            :disabled="checking || submitting || !rawXml.trim()"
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

.xml-textarea {
  min-height: 180px;
  font-family: var(--font-mono);
  font-size: 12px;
  line-height: 1.5;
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

.policy-option input {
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

.strict-checkbox input {
  margin-top: 2px;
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
</style>
