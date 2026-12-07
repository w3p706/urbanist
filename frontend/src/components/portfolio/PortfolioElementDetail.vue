<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRouter, type RouteLocationNormalized } from 'vue-router'
import { Activity, ChevronLeft, ChevronRight, ExternalLink, PanelLeftOpen } from 'lucide-vue-next'
import ElementDetailView from '@/components/element/ElementDetailView.vue'
import PortfolioShortList, { type PortfolioShortListItem } from '@/components/portfolio/PortfolioShortList.vue'
import { usePortfolioFilters } from '@/composables/usePortfolioFilters'
import { usePortfolioNavigation } from '@/composables/usePortfolioNavigation'
import { usePortfolioPreferences } from '@/composables/usePortfolioPreferences'
import { useWorkspaceStore } from '@/stores/workspace'
import { ELEMENT_TYPE_META, dataLevelOf } from '@/types/models'
import { adjacentElementId } from '@/utils/portfolioFilters'
import {
  applicationDetailLocation,
  capabilityDetailLocation,
  dataObjectDetailLocation,
  portfolioSubpageLocation,
  resolveDetailTabParam,
  technologyDetailLocation,
  type ElementDetailTabId,
  type PortfolioSubpage,
} from '@/utils/portfolioRoutes'
import { isEditableTarget } from '@/utils/workspaceAreas'

/**
 * Detail page of an application, technology, capability or data object in the area "Portfolio" (REQ-IA-08 PF-40 …
 * PF-46): short list on the left, page header (title, type, previous/next, "Im Modell", "Zur Liste") and the shared
 * element detail view (Steckbrief) with description, tags and owner right next to the portfolio data. Leaving with
 * unsaved input asks first (PF-44).
 */
const props = defineProps<{
  kind: 'application' | 'technology' | 'capability' | 'data'
  elementId: string
  /** The `:tab` of the route as it is in the URL. */
  tab?: string | null
}>()

const emit = defineEmits<{
  'open-impact': [elementId: string]
  'show-in-model': [elementId: string]
}>()

const workspace = useWorkspaceStore()
const router = useRouter()
const filters = usePortfolioFilters()
const nav = usePortfolioNavigation()
const prefs = usePortfolioPreferences()

const viewRef = ref<InstanceType<typeof ElementDetailView> | null>(null)
const element = computed(() => workspace.elementById.get(props.elementId) ?? null)
const canEdit = computed(() => workspace.canEditElement(props.elementId))
const dirty = computed(() => Boolean(viewRef.value?.dirty))

// ─── Kind specific: list, labels, locations ─────────────────────────────────────────────────────
const SUBPAGE: Record<typeof props.kind, PortfolioSubpage> = {
  application: 'applications',
  technology: 'technologies',
  capability: 'capabilities',
  data: 'data',
}
const LABELS: Record<typeof props.kind, { plural: string; previous: string; next: string }> = {
  application: { plural: 'Applikationen', previous: 'Vorherige Applikation', next: 'Nächste Applikation' },
  technology: { plural: 'Technologien', previous: 'Vorherige Technologie', next: 'Nächste Technologie' },
  capability: { plural: 'Capabilities', previous: 'Vorherige Capability', next: 'Nächste Capability' },
  data: { plural: 'Objekte', previous: 'Vorheriges Objekt', next: 'Nächstes Objekt' },
}
const labels = computed(() => LABELS[props.kind])

const listItems = computed<PortfolioShortListItem[]>(() => {
  switch (props.kind) {
    case 'application':
      return filters.sortedApplications.value.map((a) => ({ elementId: a.elementId, title: a.title, alias: a.alias }))
    case 'technology':
      return filters.sortedTechnologies.value.map((t) => ({ elementId: t.elementId, title: t.title, alias: t.alias }))
    case 'capability':
      return filters.filteredCapabilities.value.map((c) => ({
        elementId: c.elementId,
        title: c.title,
        prefix: `L${c.level}`,
        suffix: c.activeApplicationCount,
      }))
    default:
      return filters.sortedDataObjects.value.map((o) => ({
        elementId: o.elementId,
        title: o.title,
        prefix: dataLevelOf(o.elementType),
        warn: o.conflictCodes.length > 0,
      }))
  }
})

const orderedIds = computed(() => listItems.value.map((i) => i.elementId))
const previousId = computed(() => adjacentElementId(orderedIds.value, props.elementId, 'prev'))
const nextId = computed(() => adjacentElementId(orderedIds.value, props.elementId, 'next'))
const positionLabel = computed(() => {
  const index = orderedIds.value.indexOf(props.elementId)
  return index < 0 ? '' : `${index + 1} / ${orderedIds.value.length}`
})

function locationFor(elementId: string, tab: ElementDetailTabId | null) {
  const projectId = nav.projectId.value
  const query = nav.filterQuery.value
  switch (props.kind) {
    case 'application':
      return applicationDetailLocation(projectId, elementId, tab, query)
    case 'technology':
      return technologyDetailLocation(projectId, elementId, tab, query)
    case 'capability':
      return capabilityDetailLocation(projectId, elementId, tab, query)
    default:
      return dataObjectDetailLocation(projectId, elementId, tab, query)
  }
}

/** The tab of the URL; old ids are accepted (the router redirects them, this keeps the first render right). */
const activeTab = computed<string | null>({
  get: () => resolveDetailTabParam(props.tab) ?? null,
  set: (value) => {
    const next = resolveDetailTabParam(value)
    if (!nav.projectId.value || next === resolveDetailTabParam(props.tab)) return
    void router.replace(locationFor(props.elementId, next))
  },
})

function goTo(elementId: string | null) {
  if (!elementId || elementId === props.elementId) return
  void router.replace(locationFor(elementId, resolveDetailTabParam(props.tab)))
}

function backToList() {
  if (!nav.projectId.value) return
  void router.push(portfolioSubpageLocation(nav.projectId.value, SUBPAGE[props.kind], nav.filterQuery.value))
}

function onWindowKeydown(event: KeyboardEvent) {
  if (!event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return
  if (event.key !== 'ArrowLeft' && event.key !== 'ArrowRight') return
  if (isEditableTarget(event.target)) return
  event.preventDefault()
  goTo(event.key === 'ArrowLeft' ? previousId.value : nextId.value)
}

// ─── Unsaved changes: ask before leaving the element or the page (PF-44) ───────────────────────
const leaveRequest = ref<RouteLocationNormalized | null>(null)
const leaving = ref(false)
let bypassGuard = false

const removeGuard = router.beforeEach((to, from) => {
  if (bypassGuard || !dirty.value) return true
  // Same element (tab, filters in the URL): nothing is lost
  if (to.name === from.name && to.params.elementId === from.params.elementId) return true
  leaveRequest.value = to
  return false
})

async function proceedToRequested() {
  const target = leaveRequest.value
  leaveRequest.value = null
  if (!target) return
  bypassGuard = true
  try {
    await router.push(target.fullPath)
  } finally {
    bypassGuard = false
  }
}

async function leaveSave() {
  leaving.value = true
  try {
    if (await viewRef.value?.saveAll()) await proceedToRequested()
  } finally {
    leaving.value = false
  }
}

async function leaveDiscard() {
  viewRef.value?.discardAll()
  await proceedToRequested()
}

// ─── Short list: closes by itself below 1100 px of work area (PF-41, PF-52) ───────────────────────
const rootEl = ref<HTMLElement | null>(null)
const pageWidth = ref(0)
let resizeObserver: ResizeObserver | null = null

onMounted(() => {
  window.addEventListener('keydown', onWindowKeydown)
  workspace.selectElement(props.elementId, null)
  if (!rootEl.value) return
  pageWidth.value = rootEl.value.clientWidth
  if (typeof ResizeObserver !== 'undefined') {
    resizeObserver = new ResizeObserver((entries) => {
      const width = entries[0]?.contentRect.width
      if (typeof width === 'number') pageWidth.value = Math.round(width)
    })
    resizeObserver.observe(rootEl.value)
  }
})

onBeforeUnmount(() => {
  removeGuard()
  resizeObserver?.disconnect()
  window.removeEventListener('keydown', onWindowKeydown)
})

watch(
  () => props.elementId,
  (id) => workspace.selectElement(id, null),
)

const autoCollapsed = computed(() => pageWidth.value > 0 && pageWidth.value < 1100)
const listOpen = computed(() => !prefs.detailListCollapsed && !autoCollapsed.value)
</script>

<template>
  <div ref="rootEl" class="portfolio-detail">
    <PortfolioShortList
      :items="listItems"
      :active-id="elementId"
      :label="labels.plural"
      :force-collapsed="autoCollapsed"
      @select="goTo"
      @back="backToList"
    />

    <section class="detail-main" :aria-label="`${labels.plural} – Details`">
      <header class="detail-head">
        <div class="detail-head-left">
          <button
            v-if="!listOpen"
            type="button"
            class="icon-btn"
            :disabled="autoCollapsed"
            :title="autoCollapsed ? 'Kurzliste bei schmaler Arbeitsfläche eingeklappt' : 'Kurzliste ausklappen'"
            :aria-label="autoCollapsed ? 'Kurzliste bei schmaler Arbeitsfläche eingeklappt' : 'Kurzliste ausklappen'"
            @click="prefs.detailListCollapsed = false"
          >
            <PanelLeftOpen :size="15" />
          </button>
          <nav class="crumbs" aria-label="Pfad">
            <button type="button" class="back-link" @click="backToList">← Zur Liste</button>
            <span class="crumb-sep" aria-hidden="true">›</span>
            <h2 class="crumb-title" :title="element?.title">{{ element?.title || 'Element' }}</h2>
            <span v-if="element?.alias" class="alias-tag">{{ element.alias }}</span>
            <span v-if="element" class="type-tag">{{ ELEMENT_TYPE_META[element.elementType]?.label }}</span>
            <span v-if="element && !canEdit" class="readonly-tag">Schreibgeschützt</span>
          </nav>
        </div>
        <div class="detail-head-right">
          <span v-if="positionLabel" class="position">{{ positionLabel }}</span>
          <button type="button" class="icon-btn" :title="`${labels.previous} (Alt + ←)`" :aria-label="labels.previous" :disabled="!previousId" @click="goTo(previousId)">
            <ChevronLeft :size="16" />
          </button>
          <button type="button" class="icon-btn" :title="`${labels.next} (Alt + →)`" :aria-label="labels.next" :disabled="!nextId" @click="goTo(nextId)">
            <ChevronRight :size="16" />
          </button>
          <button type="button" class="icon-btn" title="Auswirkung anzeigen" aria-label="Auswirkung anzeigen" @click="emit('open-impact', elementId)">
            <Activity :size="15" />
          </button>
          <button type="button" class="btn btn-secondary btn-sm" @click="emit('show-in-model', elementId)">
            <ExternalLink :size="13" /> Im Modell
          </button>
        </div>
      </header>

      <ElementDetailView
        v-if="element"
        ref="viewRef"
        v-model:tab="activeTab"
        layout="page"
        :element-id="elementId"
        @open-impact="emit('open-impact', $event)"
        @show-in-model="emit('show-in-model', $event)"
      />
      <div v-else class="detail-missing">
        Dieses Element wurde nicht gefunden oder ist im Workspace nicht mehr vorhanden.
        <button type="button" class="btn btn-secondary btn-sm" @click="backToList">Zur Liste</button>
      </div>
    </section>

    <!-- Unsaved changes (PF-44) -->
    <div v-if="leaveRequest" class="leave-backdrop">
      <div class="leave-dialog" role="alertdialog" aria-modal="true" aria-labelledby="leave-title" aria-describedby="leave-text">
        <h2 id="leave-title">Änderungen speichern?</h2>
        <p id="leave-text">Auf dieser Seite gibt es ungespeicherte Änderungen.</p>
        <div class="leave-actions">
          <button type="button" class="btn btn-ghost btn-sm" :disabled="leaving" @click="leaveRequest = null">Abbrechen</button>
          <button type="button" class="btn btn-secondary btn-sm" :disabled="leaving" @click="leaveDiscard">Verwerfen</button>
          <button type="button" class="btn btn-primary btn-sm" :disabled="leaving" @click="leaveSave">Speichern</button>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.portfolio-detail {
  flex: 1;
  min-width: 0;
  min-height: 0;
  display: flex;
  background: var(--bg-app);
  position: relative;
}

.detail-main {
  flex: 1;
  min-width: 0;
  min-height: 0;
  display: flex;
  flex-direction: column;
  container-type: inline-size;
  container-name: detail;
}

.detail-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  padding: 10px 16px 8px;
  flex-shrink: 0;
}

.detail-head-left,
.detail-head-right {
  display: flex;
  align-items: center;
  gap: 6px;
  min-width: 0;
}

.crumbs {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
}

.back-link {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  padding: 2px 4px;
  border: 0;
  border-radius: var(--radius-sm);
  background: transparent;
  color: var(--text-secondary);
  font: inherit;
  font-size: 12.5px;
  font-weight: 600;
  white-space: nowrap;
  cursor: pointer;
}

.back-link:hover {
  background: var(--bg-hover);
  color: var(--text-primary);
}

.crumb-sep {
  color: var(--text-muted);
}

.crumb-title {
  margin: 0;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  font-size: 16px;
  font-weight: 700;
}

.alias-tag,
.type-tag {
  flex: none;
  padding: 1px 6px;
  border: 1px solid var(--border);
  border-radius: 4px;
  background: var(--bg-subtle);
  color: var(--text-muted);
  font-size: 11px;
  white-space: nowrap;
}

.position {
  margin-right: 4px;
  font-size: 11.5px;
  color: var(--text-muted);
  font-variant-numeric: tabular-nums;
}

.readonly-tag {
  background: var(--warning-soft);
  color: #92400e;
  padding: 1px 7px;
  border-radius: 999px;
  font-weight: 600;
  font-size: 11px;
  white-space: nowrap;
}

.detail-missing {
  padding: 28px;
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: 10px;
  color: var(--text-secondary);
}

.leave-backdrop {
  position: absolute;
  inset: 0;
  z-index: 20;
  display: flex;
  align-items: center;
  justify-content: center;
  background: rgba(15, 23, 42, 0.35);
}

.leave-dialog {
  width: min(420px, 90%);
  padding: 18px 20px;
  border-radius: var(--radius-lg);
  background: var(--bg-surface);
  border: 1px solid var(--border);
  box-shadow: var(--shadow-lg);
}

.leave-dialog h2 {
  margin: 0 0 6px;
  font-size: 14.5px;
}

.leave-dialog p {
  margin: 0 0 14px;
  font-size: 13px;
  color: var(--text-secondary);
}

.leave-actions {
  display: flex;
  justify-content: flex-end;
  gap: 8px;
}
</style>
