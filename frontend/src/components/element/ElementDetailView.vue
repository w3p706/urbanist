<script setup lang="ts">
import { computed, nextTick, onMounted, ref, watch } from 'vue'
import { Loader2, RotateCcw, Save } from 'lucide-vue-next'
import ElementPropertiesForm from '@/components/inspector/ElementPropertiesForm.vue'
import ApplicationDetailPage from '@/components/portfolio/ApplicationDetailPage.vue'
import CapabilityDetailPage from '@/components/portfolio/CapabilityDetailPage.vue'
import TechnologyDetailPage from '@/components/portfolio/TechnologyDetailPage.vue'
import DataObjectDetailPage from '@/components/portfolio/DataObjectDetailPage.vue'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import { isDataElementType, isTechnologyElementType } from '@/types/models'
import {
  elementHasNotationSection,
  resolveElementDetailKind,
  resolveElementDetailTabs,
  resolveInitialTab,
  type ApplicationPanelTab,
  type CapabilityPanelTab,
  type DataPanelTab,
  type ElementDetailKind,
  type ElementDetailTab,
  type ElementDetailTabId,
  type TechnologyPanelTab,
} from '@/utils/elementDetailTabs'

/**
 * Element-Steckbrief: the one detail view of a model element, shared by the element dialog (radial menu) and the
 * portfolio detail pages. A flat tab bar ordered by task, one properties form whose sections are spread over the tabs,
 * the embedded portfolio detail page of the element kind for the portfolio data, and one save bar that saves every tab
 * with changes (one undo entry). Unsaved input of all tabs is kept while switching tabs.
 */
const props = withDefaults(
  defineProps<{
    elementId: string
    layout?: 'dialog' | 'page'
  }>(),
  { layout: 'dialog' },
)

/** Active tab; legacy ids (`properties`, `application:data`, `scores` …) are accepted and mapped. */
const tabModel = defineModel<string | null>('tab', { default: null })

const emit = defineEmits<{
  'open-impact': [elementId: string]
  'show-in-model': [elementId: string]
  'create-relationship': [payload: { sourceElementId: string }]
  'open-publication': []
  'dirty-change': [dirty: boolean]
}>()

const workspace = useWorkspaceStore()
const toast = useToastStore()

interface PanelHandle {
  hasUnsaved: boolean
  dirtyTabs: Record<string, boolean>
  saveAllDirty: () => Promise<boolean>
  discardAll: () => void
  noteDraft: string
  saveBlocked: boolean
}

const element = computed(() => workspace.elementById.get(props.elementId) ?? null)
const canEdit = computed(() => workspace.canEditElement(props.elementId))

// ─── Portfolio data the tabs depend on ───────────────────────────────────────────────────────
const needsPortfolio = computed(() => {
  const type = element.value?.elementType
  return type === 'ArchiMate_ApplicationComponent' || type === 'ArchiMate_Capability' || isTechnologyElementType(type)
})
const needsDataPortfolio = computed(() => isDataElementType(element.value?.elementType))
const portfolioLoading = computed(
  () =>
    (needsPortfolio.value && !workspace.portfolioConfig) ||
    (needsDataPortfolio.value && !workspace.dataPortfolio && workspace.dataPortfolioLoading),
)

onMounted(() => {
  if (needsPortfolio.value && !workspace.portfolioConfig && !workspace.portfolioLoading) {
    void workspace.ensurePortfolioLoaded().catch(() => {})
  }
  if (needsDataPortfolio.value) {
    void workspace.ensureDataPortfolioLoaded().catch(() => {})
  }
})

// ─── Tabs ──────────────────────────────────────────────────────────────────────────────────────
const hasModelSections = computed(() => {
  const el = element.value
  if (!el) return false
  return elementHasNotationSection(el) || Boolean(el.catalogReference) || workspace.canEditPackage(el.packageId)
})

const tabContext = computed(() => ({
  elementType: element.value?.elementType ?? 'ArchiMate_BusinessActor',
  hasApplicationPortfolioItem: Boolean(workspace.getPortfolioItemForElement(props.elementId)),
  hasCapabilityPortfolioItem: Boolean(workspace.getCapabilityItemForElement(props.elementId)),
  hasTechnologyPortfolioItem: Boolean(workspace.getTechnologyItemForElement(props.elementId)),
  hasDataPortfolioItem: Boolean(workspace.getDataItemForElement(props.elementId)),
  hasModelSections: hasModelSections.value,
}))

const kind = computed<ElementDetailKind>(() => resolveElementDetailKind(tabContext.value))
const tabs = computed<ElementDetailTab[]>(() => (element.value ? resolveElementDetailTabs(tabContext.value) : []))
const activeTabId = computed<ElementDetailTabId>(() => resolveInitialTab(tabs.value, tabModel.value))
const activeTab = computed(() => tabs.value.find((t) => t.id === activeTabId.value) ?? tabs.value[0] ?? null)

function selectTab(id: ElementDetailTabId) {
  tabModel.value = id
}

// Sections of the properties form shown by the active tab; the form instance is shared so drafts survive tab switches
const formSections = computed(() => activeTab.value?.sections ?? [])
const showForm = computed(() => formSections.value.length > 0)

// ─── Embedded portfolio detail page ───────────────────────────────────────────────────────────
const panelVisited = ref(false)
const lastPanelTab = ref<string | null>(null)
watch(
  activeTab,
  (tab) => {
    if (tab?.panel) {
      panelVisited.value = true
      lastPanelTab.value = tab.panel.tab
    }
  },
  { immediate: true },
)

const showPanel = computed(() => Boolean(activeTab.value?.panel))
const panelTab = computed(() => activeTab.value?.panel?.tab ?? lastPanelTab.value)

const DEFAULT_PANEL_TAB = {
  application: 'scores',
  capability: 'assessment',
  technology: 'standard',
  data: 'compliance',
} as const

function panelTabFor<T extends string>(fallback: T): T {
  return (panelTab.value as T | null) ?? fallback
}

const applicationPanelTab = computed(() => panelTabFor<ApplicationPanelTab>(DEFAULT_PANEL_TAB.application))
const capabilityPanelTab = computed(() => panelTabFor<CapabilityPanelTab>(DEFAULT_PANEL_TAB.capability))
const technologyPanelTab = computed(() => panelTabFor<TechnologyPanelTab>(DEFAULT_PANEL_TAB.technology))
const dataPanelTab = computed(() => panelTabFor<DataPanelTab>(DEFAULT_PANEL_TAB.data))

/** A panel asks for one of its inner tabs: show the detail tab that contains it. */
function onPanelTab(panelTabId: string) {
  const target = tabs.value.find((t) => t.panel?.tab === panelTabId)
  if (target) selectTab(target.id)
}

const formRef = ref<InstanceType<typeof ElementPropertiesForm> | null>(null)
const appRef = ref<InstanceType<typeof ApplicationDetailPage> | null>(null)
const capRef = ref<InstanceType<typeof CapabilityDetailPage> | null>(null)
const techRef = ref<InstanceType<typeof TechnologyDetailPage> | null>(null)
const dataRef = ref<InstanceType<typeof DataObjectDetailPage> | null>(null)

const panel = computed<PanelHandle | null>(
  () => (appRef.value ?? capRef.value ?? techRef.value ?? dataRef.value) as unknown as PanelHandle | null,
)

// ─── Dirty state ─────────────────────────────────────────────────────────────────────────────────
const formDirty = ref(false)
const panelDirty = computed(() => Boolean(panel.value?.hasUnsaved))
const dirty = computed(() => formDirty.value || panelDirty.value)
watch(dirty, (value) => emit('dirty-change', value))

function isTabDirty(tab: ElementDetailTab): boolean {
  if (formDirty.value && tab.sections.length > 0) {
    const dirtySections = formRef.value?.dirtySections
    if (dirtySections && tab.sections.some((s) => dirtySections.has(s))) return true
  }
  if (tab.panel && panel.value?.dirtyTabs[tab.panel.tab]) return true
  return false
}

// ─── Save / discard ─────────────────────────────────────────────────────────────────────────────
const saving = ref(false)

/** Saves every tab with changes as one undo entry. Returns false if something could not be saved. */
async function saveAll(): Promise<boolean> {
  if (saving.value) return false
  const prevUndoId = workspace.lastUndoEntryId
  const title = element.value?.title ?? 'Element'
  saving.value = true
  try {
    let ok = true
    await workspace.runUndoGroup(
      `Änderungen an „${title}“ gespeichert`,
      async () => {
        if (formDirty.value && formRef.value && !(await formRef.value.save())) {
          ok = false
          return
        }
        if (panelDirty.value && panel.value && !(await panel.value.saveAllDirty())) ok = false
      },
      { elementId: props.elementId },
    )
    if (!ok) return false
    const action = workspace.consumeUndoToastAction(prevUndoId)
    if (action) toast.success(`Änderungen an „${title}“ gespeichert.`, action)
    return true
  } finally {
    saving.value = false
  }
}

function discardAll() {
  formRef.value?.discard()
  panel.value?.discardAll()
}

const panelNote = computed({
  get: () => panel.value?.noteDraft ?? '',
  set: (value: string) => {
    if (panel.value) panel.value.noteDraft = value
  },
})

const saveBlocked = computed(() => Boolean(panel.value?.saveBlocked))
const showNote = computed(() => canEdit.value && panelDirty.value)

// ─── Requests from the children ──────────────────────────────────────────────────────────────────
const bodyRef = ref<HTMLElement | null>(null)

async function openSection(section: string) {
  const target = tabs.value.find((t) => (t.sections as string[]).includes(section))
  selectTab(target?.id ?? 'overview')
  await nextTick()
  bodyRef.value?.querySelector<HTMLElement>(`[data-section-id="${CSS.escape(section)}"]`)?.scrollIntoView({
    block: 'start',
    behavior: 'smooth',
  })
}

function openPortfolioMatrix() {
  const target = tabs.value.find((t) => t.id === 'assessment') ?? tabs.value.find((t) => t.panel)
  if (target) selectTab(target.id)
}

defineExpose({ dirty, saving, saveAll, discardAll, selectTab, tabs, activeTabId })
</script>

<template>
  <div class="element-detail" :class="`layout-${layout}`">
    <div v-if="tabs.length > 1 || portfolioLoading" class="detail-tabbar">
      <div class="detail-tabs" role="tablist" aria-label="Bereiche">
        <button
          v-for="tab in tabs"
          :key="tab.id"
          type="button"
          role="tab"
          class="detail-tab"
          :class="{ active: activeTabId === tab.id }"
          :aria-selected="activeTabId === tab.id"
          :data-tab-id="tab.id"
          @click="selectTab(tab.id)"
        >
          {{ tab.label }}
          <span
            v-if="isTabDirty(tab)"
            class="dirty-dot"
            role="img"
            aria-label="Ungespeicherte Änderungen"
            title="Ungespeicherte Änderungen"
          />
        </button>
      </div>
      <span v-if="portfolioLoading" class="detail-loading"><Loader2 :size="14" class="spin" /> Portfolio wird geladen …</span>
    </div>

    <div ref="bodyRef" class="detail-body">
      <div v-show="showForm" class="detail-form">
        <ElementPropertiesForm
          v-if="element"
          ref="formRef"
          flat
          :element-id="elementId"
          :visible-sections="formSections"
          :hidden-sections="['layout']"
          @dirty-change="formDirty = $event"
          @open-impact="emit('open-impact', $event)"
          @create-relationship="emit('create-relationship', $event)"
          @open-publication="emit('open-publication')"
          @open-portfolio-matrix="openPortfolioMatrix"
        />
      </div>

      <template v-if="panelVisited">
        <div v-if="kind === 'application'" v-show="showPanel" class="detail-panel">
          <ApplicationDetailPage
            ref="appRef"
            :element-id="elementId"
            :tab="applicationPanelTab"
            @update:tab="onPanelTab"
            @open-section="openSection"
            @open-impact="emit('open-impact', $event)"
            @show-in-model="emit('show-in-model', $event)"
          />
        </div>
        <div v-else-if="kind === 'capability'" v-show="showPanel" class="detail-panel">
          <CapabilityDetailPage
            ref="capRef"
            :element-id="elementId"
            :tab="capabilityPanelTab"
            @update:tab="onPanelTab"
            @open-section="openSection"
            @open-impact="emit('open-impact', $event)"
            @show-in-model="emit('show-in-model', $event)"
          />
        </div>
        <div v-else-if="kind === 'technology'" v-show="showPanel" class="detail-panel">
          <TechnologyDetailPage
            ref="techRef"
            :element-id="elementId"
            :tab="technologyPanelTab"
            @open-section="openSection"
            @open-impact="emit('open-impact', $event)"
            @show-in-model="emit('show-in-model', $event)"
          />
        </div>
        <div v-else-if="kind === 'data'" v-show="showPanel" class="detail-panel">
          <DataObjectDetailPage
            ref="dataRef"
            :element-id="elementId"
            :tab="dataPanelTab"
            @open-impact="emit('open-impact', $event)"
            @show-in-model="emit('show-in-model', $event)"
          />
        </div>
      </template>
    </div>

    <footer v-if="canEdit || dirty" class="detail-foot">
      <input
        v-if="showNote"
        v-model="panelNote"
        type="text"
        maxlength="2000"
        class="form-input foot-note"
        placeholder="Änderungsnotiz für die Historie (optional) …"
        aria-label="Änderungsnotiz"
      />
      <span v-else class="foot-spacer" />
      <button v-if="dirty" type="button" class="btn btn-ghost btn-sm" :disabled="saving" @click="discardAll">
        <RotateCcw :size="14" /> Verwerfen
      </button>
      <button
        type="button"
        class="btn btn-primary btn-sm"
        :disabled="!dirty || saving || saveBlocked"
        @click="saveAll"
      >
        <Save :size="14" /> {{ saving ? 'Speichert …' : 'Speichern' }}
      </button>
    </footer>
  </div>
</template>

<style scoped>
.element-detail {
  flex: 1;
  min-width: 0;
  min-height: 0;
  display: flex;
  flex-direction: column;
  background: var(--bg-surface);
}

.detail-tabbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 0 14px;
  border-bottom: 1px solid var(--border);
  flex-shrink: 0;
}

.detail-tabs {
  display: flex;
  gap: 2px;
  min-width: 0;
  overflow-x: auto;
}

.detail-tab {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  padding: 10px 12px 9px;
  border: none;
  border-bottom: 2px solid transparent;
  background: none;
  font: inherit;
  font-size: 13px;
  font-weight: 600;
  color: var(--text-secondary);
  white-space: nowrap;
  cursor: pointer;
}

.detail-tab:hover {
  color: var(--text-primary);
}

.detail-tab.active {
  color: var(--accent);
  border-bottom-color: var(--accent);
}

.dirty-dot {
  width: 7px;
  height: 7px;
  border-radius: 999px;
  background: var(--warning);
}

.detail-loading {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  flex-shrink: 0;
  font-size: 12px;
  color: var(--text-muted);
}

.spin {
  animation: spin 1s linear infinite;
}

@keyframes spin {
  to {
    transform: rotate(360deg);
  }
}

.detail-body {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  display: flex;
  flex-direction: column;
}

.detail-form {
  width: 100%;
  max-width: 820px;
  margin: 0 auto;
}

.layout-page .detail-form {
  margin: 0;
}

/* The portfolio pages are scroll areas of their own; inside the one body they simply grow with their content */
.detail-panel {
  flex: none;
  display: flex;
  flex-direction: column;
  min-width: 0;
  background: var(--bg-app);
}

.detail-panel :deep(.detail-page),
.detail-panel :deep(.cap-detail),
.detail-panel :deep(.data-detail) {
  flex: none;
}

.detail-foot {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  gap: 8px;
  padding: 10px 16px;
  border-top: 1px solid var(--border);
  background: var(--bg-surface);
  flex-shrink: 0;
}

.foot-note {
  flex: 1;
  min-width: 0;
}

.foot-spacer {
  flex: 1;
}
</style>
