<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRoute } from 'vue-router'
import { Loader2, X } from 'lucide-vue-next'
import ArchiMateIcon from '@/components/ArchiMateIcon.vue'
import ElementPropertiesForm from '@/components/inspector/ElementPropertiesForm.vue'
import ApplicationDetailPage from '@/components/portfolio/ApplicationDetailPage.vue'
import CapabilityDetailPage from '@/components/portfolio/CapabilityDetailPage.vue'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import { ELEMENT_TYPE_META } from '@/types/models'
import type { InspectorSectionId } from '@/utils/inspectorSectionState'
import { resolveElementEditorTabs, resolveInitialEditorTab, type ElementEditorTab } from '@/utils/elementEditorTabs'
import type { ApplicationDetailTab, CapabilityDetailTab } from '@/utils/portfolioRoutes'

/**
 * Context-sensitive editor popup of a model element, opened from the radial menu on the canvas. It shows the general
 * properties of every element and, for applications in the portfolio, the tabs of the application detail page, so
 * almost everything stored about the object can be edited in one place. Unsaved input of all tabs is kept while
 * switching tabs; closing asks first.
 */
const props = defineProps<{
  elementId: string
  initialTab?: string | null
}>()

const emit = defineEmits<{
  close: []
  'open-impact': [elementId: string]
  'create-relationship': [payload: { sourceElementId: string }]
  'open-publication': []
}>()

const workspace = useWorkspaceStore()
const toast = useToastStore()
const route = useRoute()

const element = computed(() => workspace.elementById.get(props.elementId) ?? null)
const meta = computed(() => (element.value ? ELEMENT_TYPE_META[element.value.elementType] : null))
const canEdit = computed(() => workspace.canEditElement(props.elementId))
const isApplication = computed(() => element.value?.elementType === 'ArchiMate_ApplicationComponent')
const isCapability = computed(() => element.value?.elementType === 'ArchiMate_Capability')
const portfolioReady = computed(
  () => (!isApplication.value && !isCapability.value) || Boolean(workspace.portfolioConfig),
)

const tabs = computed<ElementEditorTab[]>(() =>
  element.value
    ? resolveElementEditorTabs({
        elementType: element.value.elementType,
        hasApplicationPortfolioItem: Boolean(workspace.getPortfolioItemForElement(props.elementId)),
        hasCapabilityPortfolioItem: Boolean(workspace.getCapabilityItemForElement(props.elementId)),
      })
    : [],
)

const activeTabId = ref(resolveInitialEditorTab(tabs.value, props.initialTab))
const activeTab = computed(() => tabs.value.find((t) => t.id === activeTabId.value) ?? tabs.value[0] ?? null)
const visitedPanels = ref(new Set<string>([activeTab.value?.panel ?? 'properties']))

// Tabs can appear once the portfolio has loaded: honour the requested tab then
watch(tabs, (list) => {
  if (!list.some((t) => t.id === activeTabId.value)) {
    activeTabId.value = resolveInitialEditorTab(list, props.initialTab)
  } else if (props.initialTab && activeTabId.value !== props.initialTab && list.some((t) => t.id === props.initialTab)) {
    if (!formDirty.value) activeTabId.value = props.initialTab
  }
})

watch(activeTab, (tab) => {
  if (tab) visitedPanels.value.add(tab.panel)
})

const applicationTab = computed<ApplicationDetailTab>(() => {
  if (activeTab.value?.panel === 'application' && activeTab.value.panelTab) {
    return activeTab.value.panelTab as ApplicationDetailTab
  }
  const last = [...tabs.value].find((t) => t.panel === 'application')
  return lastApplicationTab.value ?? (last?.panelTab as ApplicationDetailTab | undefined) ?? 'scores'
})
const lastApplicationTab = ref<ApplicationDetailTab | null>(null)
watch(activeTab, (tab) => {
  if (tab?.panel === 'application' && tab.panelTab) lastApplicationTab.value = tab.panelTab as ApplicationDetailTab
})

const hiddenSections = computed<InspectorSectionId[]>(() =>
  tabs.value.some((t) => t.panel === 'application') ? ['layout', 'data'] : ['layout'],
)

const formRef = ref<InstanceType<typeof ElementPropertiesForm> | null>(null)
const appRef = ref<InstanceType<typeof ApplicationDetailPage> | null>(null)
const capRef = ref<InstanceType<typeof CapabilityDetailPage> | null>(null)
const formDirty = ref(false)
const appDirty = computed(() => Boolean(appRef.value?.hasUnsaved))
const capDirty = computed(() => Boolean(capRef.value?.hasUnsaved))
const dirty = computed(() => formDirty.value || appDirty.value || capDirty.value)

const capabilityTab = computed<CapabilityDetailTab>(() =>
  activeTab.value?.panel === 'capability' && activeTab.value.panelTab
    ? (activeTab.value.panelTab as CapabilityDetailTab)
    : 'assessment',
)
function onCapabilityTabChange(tab: CapabilityDetailTab) {
  selectTab(`capability:${tab}`)
}

watch(dirty, (value) => {
  workspace.elementEditorDirty = value
})

function isTabDirty(tab: ElementEditorTab): boolean {
  if (tab.panel === 'properties') return formDirty.value
  if (tab.panel === 'application' && tab.panelTab) return Boolean(appRef.value?.dirtyTabs[tab.panelTab as ApplicationDetailTab])
  if (tab.panel === 'capability' && tab.panelTab) return Boolean(capRef.value?.dirtyTabs[tab.panelTab as CapabilityDetailTab])
  return false
}

function selectTab(id: string) {
  activeTabId.value = id
}

function onApplicationTabChange(tab: ApplicationDetailTab) {
  activeTabId.value = `application:${tab}`
}

async function openPropertiesSection(section: string) {
  activeTabId.value = 'properties'
  await nextTick()
  await formRef.value?.jumpToSection(section)
}

// ─── Closing: ask when there is unsaved input ─────────────────────────────────────────────
const confirmClose = ref(false)
const savingAll = ref(false)

function requestClose() {
  if (dirty.value) {
    confirmClose.value = true
    return
  }
  emit('close')
}

function discardAndClose() {
  formRef.value?.discard()
  appRef.value?.discardAll()
  capRef.value?.discardAll()
  confirmClose.value = false
  emit('close')
}

async function saveAndClose() {
  const prevUndoId = workspace.lastUndoEntryId
  savingAll.value = true
  try {
    let ok = true
    const elTitle = element.value?.title ?? 'Element'
    await workspace.runUndoGroup(
      `Änderungen an „${elTitle}“ gespeichert`,
      async () => {
        if (formDirty.value && formRef.value && !(await formRef.value.save())) {
          ok = false
          return
        }
        if (appDirty.value && appRef.value && !(await appRef.value.saveAllDirty())) {
          ok = false
        }
        if (capDirty.value && capRef.value && !(await capRef.value.saveAllDirty())) {
          ok = false
        }
      },
      { elementId: props.elementId },
    )
    if (!ok) return
    const action = workspace.consumeUndoToastAction(prevUndoId)
    if (action) {
      toast.success(`Änderungen an „${elTitle}“ gespeichert.`, action)
    }
    confirmClose.value = false
    emit('close')
  } finally {
    savingAll.value = false
  }
}

function onKeydown(event: KeyboardEvent) {
  if (event.key !== 'Escape' || event.defaultPrevented) return
  event.preventDefault()
  if (confirmClose.value) confirmClose.value = false
  else requestClose()
}

function onCreateRelationship(payload: { sourceElementId: string }) {
  emit('create-relationship', payload)
}

// The element was deleted (here or by someone else): nothing left to edit
watch(
  () => Boolean(element.value),
  (exists) => {
    if (!exists) {
      toast.info('Das Element wurde gelöscht.')
      emit('close')
    }
  },
)

// Leaving the page (other area, other view by link) closes the popup
watch(
  () => route.fullPath,
  () => emit('close'),
)

const cardRef = ref<HTMLElement | null>(null)
onMounted(() => {
  window.addEventListener('keydown', onKeydown)
  if ((isApplication.value || isCapability.value) && !workspace.portfolioConfig && !workspace.portfolioLoading) {
    void workspace.ensurePortfolioLoaded().catch(() => {})
  }
  void nextTick(() => cardRef.value?.focus())
})

onBeforeUnmount(() => {
  window.removeEventListener('keydown', onKeydown)
  workspace.elementEditorDirty = false
})
</script>

<template>
  <div class="modal-backdrop element-editor-backdrop" @click.self="requestClose">
    <div
      ref="cardRef"
      class="modal-card element-editor-card"
      role="dialog"
      aria-modal="true"
      aria-labelledby="element-editor-title"
      tabindex="-1"
    >
      <header class="modal-header editor-header">
        <div class="editor-title-wrap">
          <span
            v-if="element"
            class="editor-type-icon"
            :title="meta?.label"
          >
            <ArchiMateIcon :type="element.elementType" :size="18" />
          </span>
          <div class="editor-title-text">
            <h3 id="element-editor-title" class="modal-title">
              {{ element?.title ?? 'Element' }}
              <span v-if="element?.alias" class="editor-alias">{{ element.alias }}</span>
            </h3>
            <span class="editor-subtitle">
              {{ meta?.label }}
              <template v-if="element"> · {{ workspace.getPackagePathLabel(element.packageId) }}</template>
            </span>
          </div>
          <span v-if="!canEdit" class="readonly-tag">Schreibgeschützt</span>
        </div>
        <button class="icon-btn" type="button" title="Schliessen (Esc)" aria-label="Schliessen" @click="requestClose">
          <X :size="17" />
        </button>
      </header>

      <div v-if="tabs.length > 1" class="editor-tabs" role="tablist" aria-label="Bereiche">
        <button
          v-for="tab in tabs"
          :key="tab.id"
          type="button"
          role="tab"
          class="editor-tab"
          :class="{ active: activeTab?.id === tab.id, 'is-portfolio': tab.panel !== 'properties' }"
          :aria-selected="activeTab?.id === tab.id"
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

      <div class="editor-body">
        <div v-show="activeTab?.panel === 'properties'" class="inspector-scroll editor-panel editor-properties">
          <ElementPropertiesForm
            v-if="element && visitedPanels.has('properties')"
            ref="formRef"
            :element-id="elementId"
            :hidden-sections="hiddenSections"
            @dirty-change="formDirty = $event"
            @open-impact="emit('open-impact', $event)"
            @create-relationship="onCreateRelationship"
            @open-publication="emit('open-publication')"
            @open-portfolio-matrix="selectTab(isCapability ? 'capability:assessment' : 'application:scores')"
          />
        </div>

        <div
          v-if="visitedPanels.has('application') && isApplication"
          v-show="activeTab?.panel === 'application'"
          class="editor-panel editor-application"
        >
          <div v-if="!portfolioReady" class="editor-loading">
            <Loader2 :size="16" class="spin" /> Portfolio wird geladen …
          </div>
          <ApplicationDetailPage
            v-else
            ref="appRef"
            embedded
            :element-id="elementId"
            :tab="applicationTab"
            @update:tab="onApplicationTabChange"
            @open-section="openPropertiesSection"
            @open-impact="emit('open-impact', $event)"
          />
        </div>

        <div
          v-if="visitedPanels.has('capability') && isCapability"
          v-show="activeTab?.panel === 'capability'"
          class="editor-panel editor-application"
        >
          <div v-if="!portfolioReady" class="editor-loading">
            <Loader2 :size="16" class="spin" /> Portfolio wird geladen …
          </div>
          <CapabilityDetailPage
            v-else
            ref="capRef"
            embedded
            :element-id="elementId"
            :tab="capabilityTab"
            @update:tab="onCapabilityTabChange"
            @open-section="openPropertiesSection"
            @open-impact="emit('open-impact', $event)"
          />
        </div>
      </div>

      <div v-if="confirmClose" class="editor-confirm-backdrop">
        <div class="editor-confirm" role="alertdialog" aria-labelledby="editor-confirm-title">
          <h4 id="editor-confirm-title">Ungespeicherte Änderungen</h4>
          <p>Du hast Änderungen, die noch nicht gespeichert sind. Was möchtest du tun?</p>
          <div class="editor-confirm-actions">
            <button type="button" class="btn btn-ghost btn-sm" :disabled="savingAll" @click="confirmClose = false">
              Abbrechen
            </button>
            <button type="button" class="btn btn-secondary btn-sm" :disabled="savingAll" @click="discardAndClose">
              Verwerfen
            </button>
            <button type="button" class="btn btn-primary btn-sm" :disabled="savingAll" @click="saveAndClose">
              {{ savingAll ? 'Speichert …' : 'Speichern & schliessen' }}
            </button>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.element-editor-card {
  position: relative;
  max-width: min(1120px, 94vw);
  height: 86vh;
  max-height: 86vh;
  outline: none;
}

.editor-header {
  gap: 12px;
  padding: 14px 18px;
}

.editor-title-wrap {
  display: flex;
  align-items: center;
  gap: 10px;
  min-width: 0;
}

.editor-type-icon {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 32px;
  height: 32px;
  flex-shrink: 0;
  border-radius: var(--radius-md);
  background: var(--bg-subtle);
  border: 1px solid var(--border);
}

.editor-title-text {
  display: flex;
  flex-direction: column;
  min-width: 0;
}

.editor-title-text .modal-title {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.editor-alias {
  padding: 1px 6px;
  border-radius: var(--radius-sm);
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  font-size: 11px;
  font-weight: 600;
  color: var(--text-secondary);
}

.editor-subtitle {
  font-size: 12px;
  color: var(--text-muted);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.readonly-tag {
  flex-shrink: 0;
  padding: 2px 8px;
  border-radius: 999px;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  font-size: 11px;
  font-weight: 600;
  color: var(--text-secondary);
}

.editor-tabs {
  display: flex;
  gap: 2px;
  padding: 0 14px;
  border-bottom: 1px solid var(--border);
  overflow-x: auto;
  flex-shrink: 0;
}

.editor-tab {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  padding: 10px 12px 9px;
  border: none;
  border-bottom: 2px solid transparent;
  background: none;
  font-size: 13px;
  font-weight: 600;
  color: var(--text-secondary);
  white-space: nowrap;
  cursor: pointer;
}

.editor-tab:hover {
  color: var(--text-primary);
}

.editor-tab.active {
  color: var(--accent);
  border-bottom-color: var(--accent);
}

.editor-tab.is-portfolio:first-of-type,
.editor-tab:not(.is-portfolio) + .editor-tab.is-portfolio {
  margin-left: 10px;
  position: relative;
}

.editor-tab:not(.is-portfolio) + .editor-tab.is-portfolio::before {
  content: '';
  position: absolute;
  left: -7px;
  top: 10px;
  bottom: 10px;
  width: 1px;
  background: var(--border);
}

.dirty-dot {
  width: 7px;
  height: 7px;
  border-radius: 999px;
  background: var(--warning);
}

.editor-body {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
  background: var(--bg-app);
}

.editor-panel {
  flex: 1;
  min-height: 0;
}

.editor-properties {
  overflow-y: auto;
  background: var(--bg-surface);
}

.editor-properties > :deep(.element-properties-form) {
  max-width: 760px;
  margin: 0 auto;
}

.editor-application {
  display: flex;
  flex-direction: column;
}

.editor-loading {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 24px;
  color: var(--text-muted);
  font-size: 13px;
}

.spin {
  animation: spin 1s linear infinite;
}

@keyframes spin {
  to {
    transform: rotate(360deg);
  }
}

.editor-confirm-backdrop {
  position: absolute;
  inset: 0;
  display: flex;
  align-items: center;
  justify-content: center;
  background: rgba(15, 23, 42, 0.25);
  z-index: 5;
}

.editor-confirm {
  width: min(420px, 90%);
  padding: 18px 20px;
  border-radius: var(--radius-lg);
  background: var(--bg-surface);
  border: 1px solid var(--border);
  box-shadow: var(--shadow-lg);
}

.editor-confirm h4 {
  margin: 0 0 6px;
  font-size: 14.5px;
}

.editor-confirm p {
  margin: 0 0 14px;
  font-size: 13px;
  color: var(--text-secondary);
}

.editor-confirm-actions {
  display: flex;
  justify-content: flex-end;
  gap: 8px;
}
</style>
