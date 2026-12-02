<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { Download, Save, Trash2 } from 'lucide-vue-next'
import { api } from '@/services/api'
import { useToastStore } from '@/stores/toast'
import { useWorkspaceStore } from '@/stores/workspace'
import { exportProjectAsJson } from '@/utils/projectJsonExport'
import { resolveSettingsTab, type SettingsTab } from '@/utils/workspaceAreas'
import ProjectSharesModal from '@/components/modals/ProjectSharesModal.vue'
import JsonImportModal from '@/components/modals/JsonImportModal.vue'
import PortfolioConfigModal from '@/components/portfolio/PortfolioConfigModal.vue'

/**
 * Area "Einstellungen" (REQ-IA-03 BN-42): general data, team shares, portfolio criteria and data (import, export,
 * delete). The existing dialogs are embedded without their modal frame. No context panel.
 */
const props = defineProps<{ tab?: string }>()

const emit = defineEmits<{
  'show-in-model': []
}>()

const router = useRouter()
const workspace = useWorkspaceStore()
const toast = useToastStore()

const activeTab = computed<SettingsTab>(() => resolveSettingsTab(props.tab))

const tabs: Array<{ key: SettingsTab; label: string }> = [
  { key: 'general', label: 'Allgemein' },
  { key: 'access', label: 'Zugriff & Abteilungen' },
  { key: 'portfolio', label: 'Portfolio & Zielbild' },
  { key: 'data', label: 'Daten' },
]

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
const exporting = ref(false)
const deleting = ref(false)

async function exportJson() {
  if (!workspace.project || exporting.value) return
  exporting.value = true
  try {
    const filename = await exportProjectAsJson(workspace.project.id, workspace.project.name)
    toast.success(`Workspace als „${filename}“ exportiert.`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'JSON-Export fehlgeschlagen.')
  } finally {
    exporting.value = false
  }
}

async function onImported() {
  await workspace.reloadAfterImport()
  toast.success('JSON-Modellbestand erfolgreich importiert und geladen.')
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
  <div class="settings-area">
    <nav class="settings-tabs" aria-label="Einstellungen">
      <template v-if="workspace.project">
        <router-link
          v-for="t in tabs"
          :key="t.key"
          :to="{ name: 'project-settings', params: { projectId: workspace.project.id, tab: t.key } }"
          class="settings-tab"
          :class="{ active: activeTab === t.key }"
          :aria-current="activeTab === t.key ? 'page' : undefined"
        >
          {{ t.label }}
        </router-link>
      </template>
    </nav>

    <div v-if="workspace.project" class="settings-page">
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
            <button class="btn btn-primary" type="submit" :disabled="saving || !generalDirty">
              <Save :size="14" /> {{ saving ? 'Speichert …' : 'Speichern' }}
            </button>
            <button v-if="generalDirty" class="btn btn-secondary" type="button" :disabled="saving" @click="resetDrafts">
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
          <h2 id="settings-export-title" class="settings-title">JSON-Export</h2>
          <p class="settings-hint">
            Exportiert den gesamten Workspace im Format <code>ea-model-v1</code>. Katalogreferenzen werden als
            eigenständige Modellelemente exportiert.
          </p>
          <div class="settings-actions">
            <button class="btn btn-secondary" type="button" :disabled="exporting || workspace.isEmpty" @click="exportJson">
              <Download :size="14" /> {{ exporting ? 'Exportiert …' : 'JSON exportieren' }}
            </button>
          </div>
        </section>

        <JsonImportModal
          v-if="workspace.isEmpty"
          embedded
          :project-id="workspace.project.id"
          :project-name="workspace.project.name"
          @close="emit('show-in-model')"
          @imported="onImported"
        />
        <section v-else class="settings-card" aria-labelledby="settings-import-title">
          <h2 id="settings-import-title" class="settings-title">JSON-Import</h2>
          <p class="settings-hint">Ein Import ist nur in einen leeren Workspace möglich.</p>
        </section>

        <section class="settings-card settings-danger" aria-labelledby="settings-delete-title">
          <h2 id="settings-delete-title" class="settings-title">Workspace löschen</h2>
          <p class="settings-hint">
            Löscht den Workspace mit allen Modellen, Elementen, Views und Kommentaren. Das kann nicht rückgängig
            gemacht werden.
          </p>
          <div class="settings-actions">
            <button class="btn btn-danger-outline" type="button" :disabled="deleting" @click="deleteWorkspace">
              <Trash2 :size="14" /> {{ deleting ? 'Löscht …' : 'Workspace löschen' }}
            </button>
          </div>
        </section>
      </template>
    </div>
  </div>
</template>

<style scoped>
.settings-area {
  flex: 1;
  min-width: 0;
  min-height: 0;
  display: flex;
  flex-direction: column;
  background: var(--bg-app);
}

.settings-tabs {
  display: flex;
  gap: 4px;
  padding: 8px 20px 0;
  border-bottom: 1px solid var(--border);
  background: var(--bg-surface);
  flex-shrink: 0;
}

.settings-tab {
  padding: 8px 14px;
  font-size: 13px;
  font-weight: 600;
  color: var(--text-secondary);
  text-decoration: none;
  border-bottom: 2px solid transparent;
  margin-bottom: -1px;
}

.settings-tab:hover {
  color: var(--text-primary);
}

.settings-tab:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: -2px;
  border-radius: 4px;
}

.settings-tab.active {
  color: var(--accent);
  border-bottom-color: var(--accent);
}

.settings-page {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  padding: 20px;
  display: flex;
  flex-direction: column;
  gap: 16px;
  width: 100%;
  max-width: 1000px;
  margin: 0 auto;
}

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
  font-size: 15px;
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
  gap: 14px;
  max-width: 560px;
}

.settings-actions {
  display: flex;
  gap: 8px;
}

.settings-loading {
  color: var(--text-muted);
  font-size: 13px;
}
</style>
