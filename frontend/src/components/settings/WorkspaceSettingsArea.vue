<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { CheckCircle2, Download, FileCode2, Save, Trash2 } from 'lucide-vue-next'
import { api } from '@/services/api'
import { useToastStore } from '@/stores/toast'
import { useWorkspaceStore } from '@/stores/workspace'
import { isArchiMateElement, type ArchiMateImportResultDto } from '@/types/models'
import { exportProjectAsArchiMate, formatArchiMateExportToast } from '@/utils/archimateExport'
import { exportProjectAsJson } from '@/utils/projectJsonExport'
import { resolveSettingsTab, type SettingsTab } from '@/utils/workspaceAreas'
import SettingsPageLayout, { type SettingsPageTab } from '@/components/shell/SettingsPageLayout.vue'
import ProjectSharesModal from '@/components/modals/ProjectSharesModal.vue'
import JsonImportModal from '@/components/modals/JsonImportModal.vue'
import ArchiMateImportPanel from '@/components/modals/ArchiMateImportPanel.vue'
import ArchiMateImportSummary from '@/components/modals/ArchiMateImportSummary.vue'
import ImportFeedbackPanel from '@/components/modals/ImportFeedbackPanel.vue'
import PortfolioConfigModal from '@/components/portfolio/PortfolioConfigModal.vue'

/**
 * Area "Einstellungen" (REQ-IA-03 BN-42, REQ-IA-10): general data, team shares, portfolio criteria and data
 * (import, export, delete). Uses the shared SettingsPageLayout without a refresh button or tab counters.
 */
const props = defineProps<{ tab?: string }>()

const emit = defineEmits<{
  'show-in-model': []
}>()

const route = useRoute()
const router = useRouter()
const workspace = useWorkspaceStore()
const toast = useToastStore()

const emptyImportFormat = ref<'json' | 'archimate'>(
  route.query.format === 'archimate' ? 'archimate' : 'json',
)

watch(
  () => route.query.format,
  (fmt) => {
    if (fmt === 'archimate' || fmt === 'json') {
      emptyImportFormat.value = fmt
    }
  },
)

const activeTab = computed<SettingsTab>(() => resolveSettingsTab(props.tab))

watch(
  activeTab,
  (tab) => {
    workspace.areaState.settings.tab = tab
  },
  { immediate: true },
)

const pageTitle = computed(() => workspace.project?.name ?? 'Workspace wird geladen …')

const metricsSubtitle = computed(() => {
  if (!workspace.project) return null
  const models = workspace.modelRoots.length
  const elements = workspace.elements.length
  const views = workspace.views.length
  const shares = workspace.teamShares.length
  return [
    `${models} ${models === 1 ? 'Modell' : 'Modelle'}`,
    `${elements} ${elements === 1 ? 'Element' : 'Elemente'}`,
    `${views} ${views === 1 ? 'View' : 'Views'}`,
    `${shares} ${shares === 1 ? 'Freigabe' : 'Freigaben'}`,
  ].join(' · ')
})

const tabs = computed<SettingsPageTab[]>(() => {
  const projectId = workspace.project?.id
  if (!projectId) return []
  return [
    { key: 'general', label: 'Allgemein', to: { name: 'project-settings', params: { projectId, tab: 'general' } } },
    {
      key: 'access',
      label: 'Zugriff & Abteilungen',
      to: { name: 'project-settings', params: { projectId, tab: 'access' } },
    },
    {
      key: 'portfolio',
      label: 'Portfolio & Zielbild',
      to: { name: 'project-settings', params: { projectId, tab: 'portfolio' } },
    },
    { key: 'data', label: 'Daten', to: { name: 'project-settings', params: { projectId, tab: 'data' } } },
  ]
})

// ---------------------------------------------------------------- general
const nameDraft = ref('')
const descriptionDraft = ref('')
const saving = ref(false)

function resetDrafts() {
  nameDraft.value = workspace.project?.name ?? ''
  descriptionDraft.value = workspace.project?.description ?? ''
}

watch(() => [workspace.project?.id, workspace.project?.name, workspace.project?.description] as const, resetDrafts, {
  immediate: true,
})

const generalDirty = computed(
  () =>
    nameDraft.value.trim() !== (workspace.project?.name ?? '') ||
    descriptionDraft.value.trim() !== (workspace.project?.description ?? ''),
)

async function saveGeneral() {
  if (saving.value || !workspace.project) return
  const name = nameDraft.value.trim()
  if (!name) {
    toast.error('Bitte einen Workspace-Namen angeben.')
    return
  }
  saving.value = true
  try {
    const updated = await workspace.updateProject({ name, description: descriptionDraft.value.trim() })
    toast.success(`Workspace „${updated.name}“ gespeichert.`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Workspace konnte nicht gespeichert werden.')
  } finally {
    saving.value = false
  }
}

// ---------------------------------------------------------------- portfolio
const portfolioError = ref<string | null>(null)

async function loadPortfolioConfig() {
  portfolioError.value = null
  try {
    await workspace.ensurePortfolioLoaded()
  } catch (err) {
    portfolioError.value = err instanceof Error ? err.message : 'Portfolio-Konfiguration konnte nicht geladen werden.'
  }
}

watch(
  activeTab,
  (tab) => {
    if (tab === 'portfolio') void loadPortfolioConfig()
  },
  { immediate: true },
)

onMounted(resetDrafts)

// ---------------------------------------------------------------- data
const exportingFormat = ref<'json' | 'archimate' | null>(null)
const deleting = ref(false)
const lastEmptyArchiMateResult = ref<ArchiMateImportResultDto | null>(null)

watch(
  () => workspace.project?.id,
  () => {
    lastEmptyArchiMateResult.value = null
  },
)

const hasArchiMateElements = computed(() =>
  workspace.elements.some((el) => isArchiMateElement(el.elementType)),
)

async function exportJson() {
  if (!workspace.project || exportingFormat.value) return
  exportingFormat.value = 'json'
  try {
    const filename = await exportProjectAsJson(workspace.project.id, workspace.project.name)
    toast.success(`Workspace als „${filename}“ exportiert.`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'JSON-Export fehlgeschlagen.')
  } finally {
    exportingFormat.value = null
  }
}

async function exportArchiMate() {
  if (!workspace.project || exportingFormat.value) return
  exportingFormat.value = 'archimate'
  try {
    const outcome = await exportProjectAsArchiMate(workspace.project.id, workspace.project.name)
    toast.success(formatArchiMateExportToast('Workspace', outcome))
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'ArchiMate-XML-Export fehlgeschlagen.')
  } finally {
    exportingFormat.value = null
  }
}

async function onImported() {
  await workspace.reloadAfterImport()
  toast.success('JSON-Modellbestand erfolgreich importiert und geladen.')
}

async function onArchiMateImported(result: ArchiMateImportResultDto) {
  const wasEmpty = workspace.isEmpty
  if (wasEmpty) {
    lastEmptyArchiMateResult.value = result
  }
  await workspace.reloadAfterImport()
  toast.success('ArchiMate-XML-Bestand erfolgreich importiert und geladen.')
}

async function deleteWorkspace() {
  const project = workspace.project
  if (!project || deleting.value) return
  if (
    !window.confirm(
      `Workspace „${project.name}“ inklusive aller Modelle, Elemente und Views unwiderruflich löschen?`,
    )
  ) {
    return
  }
  deleting.value = true
  try {
    await api.deleteProject(project.id)
    await workspace.unloadProject()
    toast.info(`Workspace „${project.name}“ gelöscht.`)
    await router.push({ name: 'projects' })
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Workspace konnte nicht gelöscht werden.')
  } finally {
    deleting.value = false
  }
}
</script>

<template>
  <SettingsPageLayout
    :title="pageTitle"
    :subtitle="metricsSubtitle"
    nav-label="Workspace-Einstellungen"
    :tabs="tabs"
    :active-tab="activeTab"
  >
    <template v-if="workspace.project?.teamName" #badge>
      <span class="badge badge-archi" title="Owner-Team dieses Workspaces">
        {{ workspace.project.teamName }}
      </span>
    </template>

    <template v-if="workspace.project">
      <!-- Allgemein -->
      <section v-if="activeTab === 'general'" class="settings-card" aria-labelledby="settings-general-title">
        <h2 id="settings-general-title" class="settings-title">Allgemein</h2>
        <form class="settings-form" @submit.prevent="saveGeneral">
          <div>
            <label class="form-label" for="settings-name">Workspace-Name</label>
            <input
              id="settings-name"
              v-model="nameDraft"
              type="text"
              class="form-input"
              maxlength="200"
              :disabled="saving"
            />
          </div>
          <div>
            <label class="form-label" for="settings-description">Beschreibung</label>
            <textarea
              id="settings-description"
              v-model="descriptionDraft"
              class="form-textarea"
              rows="4"
              maxlength="2000"
              :disabled="saving"
            />
          </div>
          <div class="settings-actions">
            <button class="btn btn-primary btn-sm" type="submit" :disabled="saving || !generalDirty">
              <Save :size="14" /> {{ saving ? 'Speichert …' : 'Speichern' }}
            </button>
            <button
              v-if="generalDirty"
              class="btn btn-secondary btn-sm"
              type="button"
              :disabled="saving"
              @click="resetDrafts"
            >
              Verwerfen
            </button>
          </div>
        </form>
      </section>

      <!-- Zugriff & Abteilungen -->
      <ProjectSharesModal
        v-else-if="activeTab === 'access'"
        embedded
        :project-id="workspace.project.id"
        :project-name="workspace.project.name"
        @close="emit('show-in-model')"
      />

      <!-- Portfolio & Zielbild -->
      <template v-else-if="activeTab === 'portfolio'">
        <div v-if="portfolioError" class="alert-error">{{ portfolioError }}</div>
        <p v-else-if="!workspace.portfolioConfig" class="settings-loading">Portfolio-Konfiguration wird geladen …</p>
        <PortfolioConfigModal
          v-else
          :key="workspace.project.id"
          embedded
          @close="emit('show-in-model')"
        />
      </template>

      <!-- Daten -->
      <template v-else>
        <section class="settings-card" aria-labelledby="settings-export-title">
          <h2 id="settings-export-title" class="settings-title">Export</h2>
          <p class="settings-hint">
            <strong>JSON</strong> (<code>ea-model-v1</code>) sichert den gesamten Workspace über alle Notationen
            verlustfrei; Katalogreferenzen werden als eigenständige Modellelemente exportiert.
            <strong>ArchiMate-XML</strong> (AMEFF) exportiert ausschliesslich ArchiMate-Inhalte für Werkzeuge wie
            Archi, Sparx EA oder BiZZdesign.
          </p>
          <div class="settings-actions">
            <button
              class="btn btn-secondary btn-sm"
              type="button"
              :disabled="Boolean(exportingFormat) || workspace.isEmpty"
              @click="exportJson"
            >
              <Download :size="14" /> {{ exportingFormat === 'json' ? 'Exportiert …' : 'JSON exportieren' }}
            </button>
            <button
              class="btn btn-secondary btn-sm"
              type="button"
              :disabled="Boolean(exportingFormat) || workspace.isEmpty || !hasArchiMateElements"
              :title="
                !hasArchiMateElements && !workspace.isEmpty
                  ? 'Dieser Workspace enthält keine ArchiMate-Elemente.'
                  : 'ArchiMate-Bestand im Open Exchange Format (AMEFF) exportieren'
              "
              @click="exportArchiMate"
            >
              <FileCode2 :size="14" />
              {{ exportingFormat === 'archimate' ? 'Exportiert …' : 'ArchiMate-XML exportieren' }}
            </button>
          </div>
        </section>

        <template v-if="workspace.isEmpty">
          <div class="import-format-switch" role="tablist" aria-label="Importformat wählen">
            <button
              type="button"
              role="tab"
              class="format-tab"
              :class="{ active: emptyImportFormat === 'json' }"
              :aria-selected="emptyImportFormat === 'json'"
              @click="emptyImportFormat = 'json'"
            >
              JSON (<code>ea-model-v1</code>)
            </button>
            <button
              type="button"
              role="tab"
              class="format-tab"
              :class="{ active: emptyImportFormat === 'archimate' }"
              :aria-selected="emptyImportFormat === 'archimate'"
              @click="emptyImportFormat = 'archimate'"
            >
              ArchiMate-XML
            </button>
          </div>

          <JsonImportModal
            v-if="emptyImportFormat === 'json'"
            embedded
            :project-id="workspace.project.id"
            :project-name="workspace.project.name"
            @close="emit('show-in-model')"
            @imported="onImported"
          />
          <ArchiMateImportPanel
            v-else
            embedded
            mode="empty"
            :project-id="workspace.project.id"
            :project-name="workspace.project.name"
            @close="emit('show-in-model')"
            @imported="onArchiMateImported"
          />
        </template>
        <template v-else>
          <section
            v-if="lastEmptyArchiMateResult"
            class="settings-card import-done-card"
            aria-labelledby="settings-archimate-done-title"
          >
            <div class="import-done-head">
              <div class="import-done-title-wrap">
                <CheckCircle2 :size="18" />
                <h2 id="settings-archimate-done-title" class="settings-title">
                  ArchiMate-XML-Import erfolgreich abgeschlossen!
                </h2>
              </div>
              <button
                class="btn btn-primary btn-sm"
                type="button"
                @click="emit('show-in-model')"
              >
                Zum Workspace
              </button>
            </div>
            <ArchiMateImportSummary :result="lastEmptyArchiMateResult" mode="empty" />
            <ImportFeedbackPanel
              :structured-warnings="lastEmptyArchiMateResult.warnings"
              path-column-label="Pfad / XPath"
            />
          </section>

          <section class="settings-card" aria-labelledby="settings-import-title">
            <h2 id="settings-import-title" class="settings-title">JSON-Import</h2>
            <p class="settings-hint">Ein JSON-Import ist nur in einen leeren Workspace möglich.</p>
          </section>

          <ArchiMateImportPanel
            embedded
            mode="merge"
            :project-id="workspace.project.id"
            :project-name="workspace.project.name"
            @close="emit('show-in-model')"
            @imported="onArchiMateImported"
          />
        </template>

        <section class="settings-card settings-danger" aria-labelledby="settings-delete-title">
          <h2 id="settings-delete-title" class="settings-title">Workspace löschen</h2>
          <p class="settings-hint">
            Löscht den Workspace mit allen Modellen, Elementen, Views und Kommentaren. Das kann nicht rückgängig
            gemacht werden.
          </p>
          <div class="settings-actions">
            <button class="btn btn-danger-outline btn-sm" type="button" :disabled="deleting" @click="deleteWorkspace">
              <Trash2 :size="14" /> {{ deleting ? 'Löscht …' : 'Workspace löschen' }}
            </button>
          </div>
        </section>
      </template>
    </template>
  </SettingsPageLayout>
</template>

<style scoped>
.settings-card {
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  padding: 18px 20px;
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.settings-danger {
  border-color: #fca5a5;
}

.settings-title {
  margin: 0;
  font-size: 14px;
  font-weight: 700;
}

.settings-hint {
  margin: 0;
  font-size: 12.5px;
  color: var(--text-secondary);
}

.settings-form {
  display: flex;
  flex-direction: column;
  gap: 12px;
  max-width: 560px;
}

.settings-actions {
  display: flex;
  gap: 8px;
  flex-wrap: wrap;
}

.settings-loading {
  color: var(--text-muted);
  font-size: 13px;
}

.import-format-switch {
  display: inline-flex;
  gap: 4px;
  padding: 4px;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  align-self: flex-start;
}

.format-tab {
  border: 1px solid transparent;
  background: transparent;
  color: var(--text-secondary);
  border-radius: var(--radius-sm);
  padding: 6px 12px;
  font: inherit;
  font-size: 12.5px;
  font-weight: 600;
  cursor: pointer;
  display: inline-flex;
  align-items: center;
  gap: 5px;
}

.format-tab:hover {
  color: var(--text-primary);
}

.format-tab.active {
  background: var(--bg-surface);
  color: var(--text-primary);
  border-color: var(--border);
  box-shadow: var(--shadow-sm);
}

.format-tab code {
  font-family: var(--font-mono);
  font-size: 11px;
}

.import-done-card {
  border-color: #bbf7d0;
  background: #f0fdf4;
}

.import-done-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  flex-wrap: wrap;
}

.import-done-title-wrap {
  display: flex;
  align-items: center;
  gap: 8px;
  color: #166534;
}
</style>
