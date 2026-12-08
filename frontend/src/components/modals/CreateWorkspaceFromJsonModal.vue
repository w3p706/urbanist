<script setup lang="ts">
import { ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { CheckCircle2, Eye, FileCode2, FileJson, Upload, X } from 'lucide-vue-next'
import { api, ApiError } from '@/services/api'
import { useToastStore } from '@/stores/toast'
import ArchiMateImportSummary from '@/components/modals/ArchiMateImportSummary.vue'
import ImportFeedbackPanel from '@/components/modals/ImportFeedbackPanel.vue'
import type {
  ArchiMateImportResultDto,
  CreateProjectFromImportResultDto,
  ImportErrorDto,
  ProjectSummaryDto,
  UserTeamMembershipDto,
} from '@/types/models'

const props = defineProps<{
  teams: UserTeamMembershipDto[]
  defaultTeamId?: string | null
}>()

const emit = defineEmits<{
  close: []
}>()

const router = useRouter()
const toast = useToastStore()

function pickInitialTeamId(): string {
  if (props.defaultTeamId && props.teams.some((t) => t.teamId === props.defaultTeamId)) {
    return props.defaultTeamId
  }
  return props.teams[0]?.teamId ?? ''
}

const importFormat = ref<'json' | 'archimate'>('json')
const selectedTeamId = ref(pickInitialTeamId())
const name = ref('')
const nameTouched = ref(false)
const description = ref('')
const rawJson = ref('')
const rawXml = ref('')
const strict = ref(false)
const selectedFileName = ref('')
const checking = ref(false)
const submitting = ref(false)
const errorMessage = ref('')
const validationErrors = ref<ImportErrorDto[]>([])
const importOutcome = ref<CreateProjectFromImportResultDto | null>(null)
const stagedXmlProject = ref<ProjectSummaryDto | null>(null)
const xmlPreviewResult = ref<ArchiMateImportResultDto | null>(null)
const xmlImportOutcome = ref<{ project: ProjectSummaryDto; result: ArchiMateImportResultDto } | null>(null)

watch([rawXml, strict], () => {
  xmlPreviewResult.value = null
  errorMessage.value = ''
  validationErrors.value = []
})

watch(importFormat, () => {
  errorMessage.value = ''
  validationErrors.value = []
})

function stripJsonExtension(fileName: string): string {
  return fileName.replace(/\.v1\.json$/i, '').replace(/\.json$/i, '').trim()
}

function stripXmlExtension(fileName: string): string {
  return fileName.replace(/\.archimate\.xml$/i, '').replace(/\.xml$/i, '').trim()
}

function tryPrefillFromJson(text: string, fallbackFileName?: string) {
  if (nameTouched.value || name.value.trim()) return
  try {
    const parsed = JSON.parse(text) as { metadata?: { description?: unknown } }
    const metaDesc =
      typeof parsed?.metadata?.description === 'string' ? parsed.metadata.description.trim() : ''
    if (metaDesc) {
      name.value = metaDesc.slice(0, 200)
      return
    }
  } catch {
    // Syntax check runs on submit; ignore during prefill.
  }
  if (fallbackFileName) {
    const base = stripJsonExtension(fallbackFileName)
    if (base) name.value = base.slice(0, 200)
  }
}

function tryPrefillFromXml(text: string, fallbackFileName?: string) {
  if (nameTouched.value || name.value.trim()) return
  try {
    const parser = new DOMParser()
    const doc = parser.parseFromString(text, 'application/xml')
    const root = doc.documentElement
    if (root && root.localName === 'model') {
      const nameEls = Array.from(root.children).filter((el) => el.localName === 'name')
      const preferred =
        nameEls.find((el) => el.getAttribute('xml:lang')?.toLowerCase().startsWith('de')) ??
        nameEls.find((el) => !el.getAttribute('xml:lang')) ??
        nameEls[0]
      const modelName = preferred?.textContent?.trim() ?? ''
      if (modelName) {
        name.value = modelName.slice(0, 200)
        return
      }
    }
  } catch {
    // Server validates XML; ignore during prefill.
  }
  if (fallbackFileName) {
    const base = stripXmlExtension(fallbackFileName)
    if (base) name.value = base.slice(0, 200)
  }
}

function onFileChange(event: Event) {
  const input = event.target as HTMLInputElement
  const file = input.files?.[0]
  input.value = ''
  if (!file) return
  selectedFileName.value = file.name
  const isXmlFile = /\.xml$/i.test(file.name)
  if (isXmlFile) {
    importFormat.value = 'archimate'
  } else if (/\.json$/i.test(file.name)) {
    importFormat.value = 'json'
  }

  const reader = new FileReader()
  reader.onload = () => {
    const text = typeof reader.result === 'string' ? reader.result : ''
    errorMessage.value = ''
    validationErrors.value = []
    if (isXmlFile || (!/\.json$/i.test(file.name) && text.trimStart().startsWith('<'))) {
      importFormat.value = 'archimate'
      rawXml.value = text
      xmlPreviewResult.value = null
      tryPrefillFromXml(text, file.name)
    } else {
      if (stagedXmlProject.value) {
        void cleanupStagedProject()
      }
      importFormat.value = 'json'
      rawJson.value = text
      tryPrefillFromJson(text, file.name)
    }
  }
  reader.readAsText(file, 'utf-8')
}

async function cleanupStagedProject() {
  const staged = stagedXmlProject.value
  stagedXmlProject.value = null
  xmlPreviewResult.value = null
  if (staged) {
    await api.deleteProject(staged.id).catch(() => {})
  }
}

async function handleClose() {
  if (checking.value || submitting.value) return
  await cleanupStagedProject()
  emit('close')
}

async function runJsonImport() {
  const trimmedName = name.value.trim()
  if (!trimmedName) {
    errorMessage.value = 'Bitte einen Workspace-Namen angeben.'
    return
  }
  if (!selectedTeamId.value) {
    errorMessage.value = 'Bitte ein Team auswählen.'
    return
  }

  const trimmedJson = rawJson.value.trim()
  if (!trimmedJson) {
    errorMessage.value = 'Bitte eine JSON-Datei auswählen oder JSON-Text einfügen.'
    return
  }

  let parsedModel: unknown
  try {
    parsedModel = JSON.parse(trimmedJson)
  } catch (err) {
    errorMessage.value = `Ungültiges JSON-Format: ${err instanceof Error ? err.message : 'Syntaxfehler'}`
    validationErrors.value = []
    return
  }

  if (typeof parsedModel !== 'object' || parsedModel === null || Array.isArray(parsedModel)) {
    errorMessage.value = 'Bitte wähle eine gültige JSON-Datei im Format ea-model-v1 aus.'
    validationErrors.value = []
    return
  }

  submitting.value = true
  errorMessage.value = ''
  validationErrors.value = []
  importOutcome.value = null

  try {
    await cleanupStagedProject()
    const res = await api.createProjectFromJson({
      name: trimmedName,
      description: description.value.trim() || null,
      teamId: selectedTeamId.value,
      model: parsedModel,
    })

    const warnings = res.importResult.warnings ?? []
    if (warnings.length > 0) {
      importOutcome.value = res
      toast.success(`Workspace „${res.project.name}“ aus JSON angelegt.`)
      return
    }

    toast.success(`Workspace „${res.project.name}“ aus JSON angelegt.`)
    emit('close')
    await router.push({ name: 'workspace', params: { projectId: res.project.id } })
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

async function runXmlDryRun() {
  const trimmedName = name.value.trim()
  if (!trimmedName) {
    errorMessage.value = 'Bitte einen Workspace-Namen angeben.'
    return
  }
  if (!selectedTeamId.value) {
    errorMessage.value = 'Bitte ein Team auswählen.'
    return
  }

  const trimmedXml = rawXml.value.trim()
  if (!trimmedXml) {
    errorMessage.value = 'Bitte eine ArchiMate-XML-Datei auswählen oder XML-Text einfügen.'
    return
  }

  checking.value = true
  errorMessage.value = ''
  validationErrors.value = []
  xmlPreviewResult.value = null

  let createdFresh = false
  let targetProject = stagedXmlProject.value
  try {
    if (!targetProject) {
      targetProject = await api.createProject({
        name: trimmedName,
        description: description.value.trim() || undefined,
        teamId: selectedTeamId.value,
      })
      createdFresh = true
    }

    const preview = await api.importProjectArchiMate(targetProject.id, trimmedXml, {
      mode: 'empty',
      strict: strict.value,
      dryRun: true,
    })
    stagedXmlProject.value = targetProject
    xmlPreviewResult.value = preview
  } catch (err) {
    if (createdFresh && targetProject) {
      await api.deleteProject(targetProject.id).catch(() => {})
      stagedXmlProject.value = null
    }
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

async function runXmlImport() {
  const staged = stagedXmlProject.value
  const trimmedXml = rawXml.value.trim()
  const trimmedName = name.value.trim()
  const trimmedDesc = description.value.trim()
  if (!staged || !xmlPreviewResult.value || !trimmedXml || !trimmedName) return

  submitting.value = true
  errorMessage.value = ''
  validationErrors.value = []

  try {
    let finalProject = staged
    if (trimmedName !== staged.name || trimmedDesc !== (staged.description ?? '')) {
      finalProject = await api.updateProject(staged.id, {
        name: trimmedName,
        description: trimmedDesc,
      })
    }

    const result = await api.importProjectArchiMate(finalProject.id, trimmedXml, {
      mode: 'empty',
      strict: strict.value,
      dryRun: false,
    })

    stagedXmlProject.value = null
    xmlPreviewResult.value = null

    if (result.warnings.length > 0) {
      xmlImportOutcome.value = { project: finalProject, result }
      toast.success(`Workspace „${finalProject.name}“ aus ArchiMate-XML angelegt.`)
      return
    }

    toast.success(`Workspace „${finalProject.name}“ aus ArchiMate-XML angelegt.`)
    emit('close')
    await router.push({ name: 'workspace', params: { projectId: finalProject.id } })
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

async function openCreatedWorkspace() {
  const projectId = importOutcome.value?.project.id ?? xmlImportOutcome.value?.project.id
  if (!projectId) return
  emit('close')
  await router.push({ name: 'workspace', params: { projectId } })
}
</script>

<template>
  <div class="modal-backdrop" @click.self="handleClose">
    <div class="modal-card modal-lg">
      <div class="modal-header">
        <h3 class="modal-title">
          <component :is="importFormat === 'archimate' ? FileCode2 : FileJson" :size="18" />
          {{ importFormat === 'archimate' ? 'Workspace aus ArchiMate-XML anlegen' : 'Workspace aus JSON anlegen' }}
        </h3>
        <button class="icon-btn" type="button" aria-label="Schliessen" :disabled="checking || submitting" @click="handleClose">
          <X :size="17" />
        </button>
      </div>

      <div class="modal-body">
        <template v-if="importOutcome">
          <div class="alert-success import-success-box">
            <div class="success-head">
              <CheckCircle2 :size="18" />
              <strong>Workspace „{{ importOutcome.project.name }}“ erfolgreich angelegt!</strong>
            </div>
            <div class="counts-grid">
              <div class="count-card">
                <span class="count-num">{{ importOutcome.importResult.modelRootsImported }}</span>
                <span class="count-lbl">Modelle</span>
              </div>
              <div class="count-card">
                <span class="count-num">{{ importOutcome.importResult.packagesImported }}</span>
                <span class="count-lbl">Packages</span>
              </div>
              <div class="count-card">
                <span class="count-num">{{ importOutcome.importResult.elementsImported }}</span>
                <span class="count-lbl">Elemente</span>
              </div>
              <div class="count-card">
                <span class="count-num">{{ importOutcome.importResult.relationshipsImported }}</span>
                <span class="count-lbl">Beziehungen</span>
              </div>
              <div class="count-card">
                <span class="count-num">{{ importOutcome.importResult.viewsImported }}</span>
                <span class="count-lbl">Views</span>
              </div>
              <div class="count-card">
                <span class="count-num">{{ importOutcome.importResult.nodesImported }}</span>
                <span class="count-lbl">Darstellungen</span>
              </div>
              <div class="count-card">
                <span class="count-num">{{ importOutcome.importResult.edgesImported }}</span>
                <span class="count-lbl">Beziehungsdarstellungen</span>
              </div>
            </div>
          </div>

          <ImportFeedbackPanel :warnings="importOutcome.importResult.warnings ?? []" />
        </template>

        <template v-else-if="xmlImportOutcome">
          <div class="alert-success import-success-box">
            <div class="success-head">
              <CheckCircle2 :size="18" />
              <strong>Workspace „{{ xmlImportOutcome.project.name }}“ erfolgreich angelegt!</strong>
            </div>
            <ArchiMateImportSummary :result="xmlImportOutcome.result" mode="empty" />
          </div>

          <ImportFeedbackPanel
            :structured-warnings="xmlImportOutcome.result.warnings"
            path-column-label="Pfad / XPath"
          />
        </template>

        <template v-else>
          <div class="format-switch" role="tablist" aria-label="Importformat wählen">
            <button
              type="button"
              role="tab"
              class="format-tab"
              :class="{ active: importFormat === 'json' }"
              :aria-selected="importFormat === 'json'"
              :disabled="checking || submitting || Boolean(stagedXmlProject)"
              @click="importFormat = 'json'"
            >
              JSON (<code>ea-model-v1</code>)
            </button>
            <button
              type="button"
              role="tab"
              class="format-tab"
              :class="{ active: importFormat === 'archimate' }"
              :aria-selected="importFormat === 'archimate'"
              :disabled="checking || submitting"
              @click="importFormat = 'archimate'"
            >
              ArchiMate-XML
            </button>
          </div>

          <div class="alert-info">
            <template v-if="importFormat === 'json'">
              Legt einen neuen Workspace im gewählten Team an und importiert das Modell im Format
              <code>ea-model-v1</code> atomar. Bei Validierungsfehlern wird kein leerer Workspace erstellt.
            </template>
            <template v-else>
              Legt einen neuen Workspace im gewählten Team an und importiert eine ArchiMate-XML-Datei (AMEFF)
              über die zweistufige Vorschau.
            </template>
          </div>

          <div class="two-col">
            <div class="form-group">
              <label class="form-label" for="ws-import-team">Team *</label>
              <select
                id="ws-import-team"
                v-model="selectedTeamId"
                class="form-select"
                :disabled="checking || submitting || teams.length === 0 || Boolean(stagedXmlProject)"
                required
              >
                <option value="" disabled>Team wählen …</option>
                <option v-for="t in teams" :key="t.teamId" :value="t.teamId">
                  {{ t.teamName }}
                </option>
              </select>
            </div>

            <div class="form-group">
              <label class="form-label" for="ws-import-name">Workspace-Name *</label>
              <input
                id="ws-import-name"
                v-model="name"
                type="text"
                maxlength="200"
                class="form-input"
                placeholder="z. B. Energiehandel Applikationsarchitektur"
                :disabled="checking || submitting"
                required
                @input="nameTouched = true"
              />
            </div>
          </div>

          <div class="form-group">
            <label class="form-label" for="ws-import-desc">Beschreibung</label>
            <textarea
              id="ws-import-desc"
              v-model="description"
              class="form-textarea desc-textarea"
              maxlength="2000"
              placeholder="Optionale Workspace-Beschreibung …"
              :disabled="checking || submitting"
            />
          </div>

          <div class="upload-row">
            <label class="btn btn-secondary file-picker">
              <Upload :size="15" />
              {{ importFormat === 'archimate' ? 'Datei auswählen (.xml / .archimate.xml)' : 'Datei auswählen (.json / .xml)' }}
              <input
                type="file"
                accept=".json,.xml,.archimate.xml,application/json,application/xml,text/xml"
                hidden
                :disabled="checking || submitting"
                @change="onFileChange"
              />
            </label>
            <span v-if="selectedFileName" class="file-name">{{ selectedFileName }}</span>
            <span v-else class="form-hint">
              {{ importFormat === 'archimate' ? 'oder XML direkt unten einfügen' : 'oder Inhalt direkt unten einfügen' }}
            </span>
          </div>

          <template v-if="importFormat === 'json'">
            <div class="form-group">
              <label class="form-label" for="ws-import-json">JSON-Inhalt</label>
              <textarea
                id="ws-import-json"
                v-model="rawJson"
                class="form-textarea json-textarea"
                placeholder='{ "schemaVersion": "1.0", "modelRoots": [...], ... }'
                spellcheck="false"
                :disabled="submitting"
                @blur="tryPrefillFromJson(rawJson, selectedFileName || undefined)"
              />
            </div>

            <ImportFeedbackPanel
              :error-message="errorMessage"
              :validation-errors="validationErrors"
            />
          </template>

          <template v-else>
            <div class="form-group">
              <label class="form-label" for="ws-import-xml">XML-Inhalt</label>
              <textarea
                id="ws-import-xml"
                v-model="rawXml"
                class="form-textarea json-textarea"
                placeholder='&lt;?xml version="1.0" encoding="UTF-8"?&gt; &lt;model xmlns="http://www.opengroup.org/xsd/archimate/3.0/" ...&gt;'
                spellcheck="false"
                :disabled="checking || submitting"
                @blur="tryPrefillFromXml(rawXml, selectedFileName || undefined)"
              />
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

            <div v-if="xmlPreviewResult" class="preview-box">
              <div class="preview-head">
                <Eye :size="15" />
                <strong>Vorschau (noch nicht gespeichert)</strong>
              </div>
              <ArchiMateImportSummary :result="xmlPreviewResult" mode="empty" is-preview />
              <ImportFeedbackPanel
                :structured-warnings="xmlPreviewResult.warnings"
                path-column-label="Pfad / XPath"
              />
            </div>

            <ImportFeedbackPanel
              :error-message="errorMessage"
              :validation-errors="validationErrors"
              path-column-label="Pfad / XPath"
            />
          </template>
        </template>
      </div>

      <div class="modal-footer">
        <template v-if="importOutcome || xmlImportOutcome">
          <button class="btn btn-primary" type="button" @click="openCreatedWorkspace">
            Zum Workspace
          </button>
        </template>
        <template v-else-if="importFormat === 'json'">
          <button class="btn btn-secondary" type="button" :disabled="submitting" @click="handleClose">
            Abbrechen
          </button>
          <button
            class="btn btn-primary"
            type="button"
            :disabled="submitting || !selectedTeamId || !name.trim() || !rawJson.trim()"
            @click="runJsonImport"
          >
            {{ submitting ? 'Wird importiert & validiert …' : 'Workspace importieren' }}
          </button>
        </template>
        <template v-else>
          <button
            class="btn btn-secondary"
            type="button"
            :disabled="checking || submitting"
            @click="handleClose"
          >
            Abbrechen
          </button>
          <button
            class="btn btn-secondary"
            type="button"
            :disabled="checking || submitting || !selectedTeamId || !name.trim() || !rawXml.trim()"
            @click="runXmlDryRun"
          >
            {{ checking ? 'Vorschau wird geprüft …' : xmlPreviewResult ? 'Vorschau aktualisieren' : 'Vorschau prüfen' }}
          </button>
          <button
            v-if="xmlPreviewResult"
            class="btn btn-primary"
            type="button"
            :disabled="checking || submitting"
            @click="runXmlImport"
          >
            {{ submitting ? 'Wird importiert …' : 'Jetzt importieren' }}
          </button>
        </template>
      </div>
    </div>
  </div>
</template>

<style scoped>
.format-switch {
  display: inline-flex;
  gap: 4px;
  padding: 4px;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  margin-bottom: 12px;
}

.format-tab {
  border: 1px solid transparent;
  background: transparent;
  color: var(--text-secondary);
  border-radius: var(--radius-sm);
  padding: 5px 11px;
  font: inherit;
  font-size: 12.5px;
  font-weight: 600;
  cursor: pointer;
  display: inline-flex;
  align-items: center;
  gap: 5px;
}

.format-tab:hover:not(:disabled) {
  color: var(--text-primary);
}

.format-tab.active {
  background: var(--bg-surface);
  color: var(--text-primary);
  border-color: var(--border);
  box-shadow: var(--shadow-sm);
}

.format-tab:disabled {
  opacity: 0.6;
  cursor: not-allowed;
}

.format-tab code {
  font-family: var(--font-mono);
  font-size: 11px;
}

.two-col {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 10px;
}

.desc-textarea {
  min-height: 62px;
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
  min-height: 175px;
  font-family: var(--font-mono);
  font-size: 12px;
  line-height: 1.5;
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

.counts-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(95px, 1fr));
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
  .two-col {
    grid-template-columns: 1fr;
  }
}
</style>
