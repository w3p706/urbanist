<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRouter, type RouteLocationNormalized } from 'vue-router'
import {
  Activity,
  AlertTriangle,
  ArrowLeft,
  ChevronLeft,
  ChevronRight,
  Cpu,
  ExternalLink,
  Layers,
  PanelLeftClose,
  PanelLeftOpen,
  RefreshCw,
  Save,
} from 'lucide-vue-next'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import { usePortfolioFilters } from '@/composables/usePortfolioFilters'
import { usePortfolioNavigation } from '@/composables/usePortfolioNavigation'
import { usePortfolioPreferences } from '@/composables/usePortfolioPreferences'
import {
  ALL_TECHNOLOGY_STANDARD_STATUSES,
  ELEMENT_TYPE_META,
  PORTFOLIO_HISTORY_TYPE_LABELS,
  PORTFOLIO_MISSING_FIELD_LABELS,
  TECHNOLOGY_STANDARD_STATUS_LABELS,
  type PortfolioHistoryEntryDto,
  type TechnologyPortfolioItemDto,
  type TechnologyStandardStatus,
} from '@/types/models'
import { adjacentElementId } from '@/utils/portfolioFilters'
import { isEditableTarget } from '@/utils/workspaceAreas'
import { formatPortfolioCurrency } from '@/utils/portfolioCalculator'
import {
  TECHNOLOGY_DETAIL_TABS,
  TECHNOLOGY_DETAIL_TAB_LABELS,
  portfolioSubpageLocation,
  technologyDetailLocation,
  type TechnologyDetailTab,
} from '@/utils/portfolioRoutes'

/**
 * Detail page of a technology (REQ-IA-08 PF-47): tabs "Standard & Lebenszyklus" and "Verwendung" – the history stays as
 * a third tab. The owner and the review live in the context panel (PF-43), links lead to the detail page of the
 * application.
 */
const props = defineProps<{
  elementId: string
  tab: TechnologyDetailTab
}>()

const emit = defineEmits<{
  'open-impact': [elementId: string]
  'show-in-model': [elementId: string]
}>()

const workspace = useWorkspaceStore()
const toast = useToastStore()
const router = useRouter()
const filters = usePortfolioFilters()
const nav = usePortfolioNavigation()
const prefs = usePortfolioPreferences()

const activeTab = computed(() => props.tab)
const item = computed<TechnologyPortfolioItemDto | null>(() => workspace.getTechnologyItemForElement(props.elementId))
const canEdit = computed(() => Boolean(item.value?.canEdit))

const supportEndDraft = ref('')
const costDraft = ref('')
const currencyCode = computed(() => workspace.portfolioConfig?.currencyCode ?? 'CHF')
const statusDraft = ref<TechnologyStandardStatus | ''>('')
const noteDraft = ref('')
const savingTech = ref(false)
const isTechDirty = ref(false)
const hasExternalUpdate = ref(false)

const historyEntries = ref<PortfolioHistoryEntryDto[]>([])
const loadingHistory = ref(false)

function syncTechDraft(current: TechnologyPortfolioItemDto | null) {
  if (!current) return
  supportEndDraft.value = current.vendorSupportEndDate ?? ''
  costDraft.value = current.technologyAnnualCost != null ? String(current.technologyAnnualCost) : ''
  statusDraft.value = current.technologyStandardStatus ?? ''
  isTechDirty.value = false
}

watch(
  () => props.elementId,
  () => {
    hasExternalUpdate.value = false
    noteDraft.value = ''
    syncTechDraft(item.value)
    if (activeTab.value === 'history') void fetchHistory()
  },
  { immediate: true },
)

// Preserve open local drafts on incoming SignalR updates
watch(
  () => [item.value?.vendorSupportEndDate ?? null, item.value?.technologyStandardStatus ?? null, item.value?.technologyAnnualCost ?? null] as const,
  () => {
    if (!item.value) return
    if (!isTechDirty.value) {
      syncTechDraft(item.value)
    } else if (
      supportEndDraft.value !== (item.value.vendorSupportEndDate ?? '') ||
      statusDraft.value !== (item.value.technologyStandardStatus ?? '') ||
      costDraft.value !== (item.value.technologyAnnualCost != null ? String(item.value.technologyAnnualCost) : '')
    ) {
      hasExternalUpdate.value = true
    }
  },
)

function reloadFromServer() {
  hasExternalUpdate.value = false
  syncTechDraft(item.value)
}

async function fetchHistory() {
  loadingHistory.value = true
  try {
    historyEntries.value = await workspace.loadPortfolioHistory({ elementId: props.elementId, limit: 100 })
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Historie konnte nicht geladen werden.')
  } finally {
    loadingHistory.value = false
  }
}

watch(activeTab, (tab) => {
  if (tab === 'history') void fetchHistory()
})
onMounted(() => {
  if (activeTab.value === 'history') void fetchHistory()
})

async function saveGovernance(): Promise<boolean> {
  if (!canEdit.value || savingTech.value) return false
  const costText = costDraft.value.trim().replace(',', '.')
  const parsedCost = costText === '' ? null : Number(costText)
  if (parsedCost !== null && (!Number.isFinite(parsedCost) || parsedCost < 0)) {
    toast.error('Jährliche Kosten müssen eine nicht-negative Zahl sein.')
    return false
  }
  const prevUndoId = workspace.lastUndoEntryId
  savingTech.value = true
  try {
    await workspace.patchTechnologyGovernance(props.elementId, {
      vendorSupportEndDate: supportEndDraft.value.trim() || null,
      technologyStandardStatus: statusDraft.value || null,
      technologyAnnualCost: parsedCost,
      justification: noteDraft.value.trim() || null,
    })
    noteDraft.value = ''
    isTechDirty.value = false
    hasExternalUpdate.value = false
    toast.success('Technologiedaten gespeichert.', workspace.consumeUndoToastAction(prevUndoId))
    return true
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Technologiedaten konnten nicht gespeichert werden.')
    return false
  } finally {
    savingTech.value = false
  }
}

function formatDateTime(iso: string): string {
  const d = new Date(iso)
  if (Number.isNaN(d.getTime())) return iso
  return d.toLocaleString('de-CH', { year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit' })
}

const missingLabels = computed(() => (item.value?.missingFields ?? []).map((f) => PORTFOLIO_MISSING_FIELD_LABELS[f] || f))

// ─── Unsaved changes (PF-44) ────────────────────────────────────────────────────────────────────

const leaveRequest = ref<RouteLocationNormalized | null>(null)
let bypassGuard = false

const removeGuard = router.beforeEach((to, from) => {
  if (bypassGuard || !isTechDirty.value) return true
  const sameView =
    to.name === from.name &&
    to.params.elementId === from.params.elementId &&
    (to.params.tab || 'standard') === (from.params.tab || 'standard')
  if (sameView) return true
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
  if (await saveGovernance()) await proceedToRequested()
}

async function leaveDiscard() {
  syncTechDraft(item.value)
  await proceedToRequested()
}

// ─── Navigation ─────────────────────────────────────────────────────────────────────────────────

const orderedIds = computed(() => filters.sortedTechnologies.value.map((t) => t.elementId))
const previousId = computed(() => adjacentElementId(orderedIds.value, props.elementId, 'prev'))
const nextId = computed(() => adjacentElementId(orderedIds.value, props.elementId, 'next'))
const positionLabel = computed(() => {
  const index = orderedIds.value.indexOf(props.elementId)
  return index < 0 ? '' : `${index + 1} / ${orderedIds.value.length}`
})

function goToTechnology(elementId: string | null) {
  if (elementId) nav.replaceTechnology(elementId, props.tab)
}

function goToTab(tab: TechnologyDetailTab) {
  if (tab === props.tab || !nav.projectId.value) return
  void router.push(technologyDetailLocation(nav.projectId.value, props.elementId, tab, nav.filterQuery.value))
}

function backToList() {
  if (!nav.projectId.value) return
  void router.push(portfolioSubpageLocation(nav.projectId.value, 'technologies', nav.filterQuery.value))
}

function onWindowKeydown(event: KeyboardEvent) {
  if (!event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return
  if (event.key !== 'ArrowLeft' && event.key !== 'ArrowRight') return
  if (isEditableTarget(event.target)) return
  event.preventDefault()
  goToTechnology(event.key === 'ArrowLeft' ? previousId.value : nextId.value)
}
window.addEventListener('keydown', onWindowKeydown)

const rootEl = ref<HTMLElement | null>(null)
const pageWidth = ref(0)
let resizeObserver: ResizeObserver | null = null
onMounted(() => {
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

const autoCollapsed = computed(() => pageWidth.value > 0 && pageWidth.value < 1100)
const listOpen = computed(() => !prefs.detailListCollapsed && !autoCollapsed.value)
const listSearch = ref('')
const listItems = computed(() => {
  const q = listSearch.value.trim().toLowerCase()
  const all = filters.sortedTechnologies.value
  return q ? all.filter((t) => `${t.title} ${t.alias}`.toLowerCase().includes(q)) : all
})
</script>

<template>
  <div ref="rootEl" class="detail-page">
    <aside v-if="listOpen" class="detail-list" aria-label="Technologien der aktuellen Filterung">
      <div class="detail-list-head">
        <button type="button" class="back-link" @click="backToList"><ArrowLeft :size="13" /> Liste</button>
        <button type="button" class="icon-btn" title="Kurzliste einklappen" aria-label="Kurzliste einklappen" @click="prefs.detailListCollapsed = true">
          <PanelLeftClose :size="15" />
        </button>
      </div>
      <input v-model="listSearch" type="search" class="form-input list-search" placeholder="Suchen …" aria-label="Kurzliste durchsuchen" />
      <ul class="detail-list-items" role="listbox" aria-label="Technologien">
        <li v-for="t in listItems" :key="t.elementId" role="option" :aria-selected="t.elementId === elementId">
          <button type="button" class="detail-list-item" :class="{ active: t.elementId === elementId }" :title="t.title" @click="goToTechnology(t.elementId)">
            {{ t.title }}
          </button>
        </li>
        <li v-if="listItems.length === 0" class="detail-list-empty">Keine Treffer.</li>
      </ul>
    </aside>

    <section class="detail-main" aria-label="Technologiedetails">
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
            <button type="button" class="back-link" @click="backToList"><ArrowLeft :size="13" /> Technologien</button>
            <span class="crumb-sep" aria-hidden="true">›</span>
            <Cpu :size="15" class="title-icon" />
            <h2 class="crumb-title" :title="item?.title">{{ item?.title || 'Technologie' }}</h2>
            <span v-if="item?.alias" class="alias-tag">{{ item.alias }}</span>
            <span v-if="!canEdit && item" class="readonly-tag">Schreibgeschützt</span>
          </nav>
        </div>
        <div class="detail-head-right">
          <span v-if="positionLabel" class="position">{{ positionLabel }}</span>
          <button type="button" class="icon-btn" title="Vorherige Technologie (Alt + ←)" aria-label="Vorherige Technologie" :disabled="!previousId" @click="goToTechnology(previousId)">
            <ChevronLeft :size="16" />
          </button>
          <button type="button" class="icon-btn" title="Nächste Technologie (Alt + →)" aria-label="Nächste Technologie" :disabled="!nextId" @click="goToTechnology(nextId)">
            <ChevronRight :size="16" />
          </button>
          <button type="button" class="icon-btn" title="Auswirkung anzeigen" aria-label="Auswirkung anzeigen" @click="emit('open-impact', elementId)">
            <Activity :size="15" />
          </button>
          <button type="button" class="icon-btn" title="Im Modell öffnen" aria-label="Im Modell öffnen" @click="emit('show-in-model', elementId)">
            <ExternalLink :size="15" />
          </button>
        </div>
      </header>

      <dl v-if="item" class="metrics">
        <div class="metric"><dt>Typ</dt><dd>{{ ELEMENT_TYPE_META[item.elementType]?.label || item.elementType }}</dd></div>
        <div class="metric">
          <dt>Standardstatus</dt>
          <dd>{{ item.technologyStandardStatus ? TECHNOLOGY_STANDARD_STATUS_LABELS[item.technologyStandardStatus] : 'Ohne Status' }}</dd>
        </div>
        <div class="metric"><dt>Supportende</dt><dd>{{ item.vendorSupportEndDate || '–' }}</dd></div>
        <div class="metric">
          <dt>Jährliche Kosten</dt>
          <dd>
            {{ formatPortfolioCurrency(item.technologyAnnualCost, currencyCode) }}
            <span v-if="item.technologyAnnualCost" class="muted-hint">
              {{ (item.costSharingApplications ?? 0) > 0 ? `· verteilt auf ${item.costSharingApplications} Applikationen` : '· wird nicht umgelegt' }}
            </span>
          </dd>
        </div>
        <div class="metric">
          <dt>Owner</dt>
          <dd>
            <button type="button" class="link-btn" title="Im Kontextpanel öffnen: Eigenschaften › Verantwortung" @click="workspace.requestInspectorSection('ownership')">
              {{ item.ownerDisplayName || 'Nicht zugeordnet' }}
            </button>
          </dd>
        </div>
        <div class="metric">
          <dt>Pflegebedarf</dt>
          <dd :class="{ warn: missingLabels.length > 0 }" :title="missingLabels.join(', ')">
            {{ missingLabels.length > 0 ? `${missingLabels.length} offen` : 'Vollständig' }}
          </dd>
        </div>
      </dl>

      <div class="detail-tabs" role="tablist" aria-label="Bereiche der Detailseite">
        <button
          v-for="t in TECHNOLOGY_DETAIL_TABS"
          :key="t"
          type="button"
          role="tab"
          class="detail-tab"
          :class="{ active: activeTab === t }"
          :aria-selected="activeTab === t"
          @click="goToTab(t)"
        >
          {{ TECHNOLOGY_DETAIL_TAB_LABELS[t] }}
          <span v-if="t === 'standard' && isTechDirty" class="dirty-dot" role="img" aria-label="Ungespeicherte Änderungen" title="Ungespeicherte Änderungen" />
        </button>
      </div>

      <div v-if="hasExternalUpdate" class="external-update-banner">
        <AlertTriangle :size="14" />
        <span>Externe Änderung empfangen – dein lokaler Entwurf bleibt erhalten.</span>
        <button type="button" class="btn btn-xs btn-secondary" @click="reloadFromServer">
          <RefreshCw :size="11" /> Serverstand übernehmen
        </button>
      </div>

      <div v-if="!item" class="detail-missing">
        Diese Technologie wurde nicht gefunden oder ist im Workspace nicht mehr vorhanden.
        <button type="button" class="btn btn-secondary btn-sm" @click="backToList">Zur Liste</button>
      </div>

      <div v-else class="detail-content">
        <template v-if="activeTab === 'standard'">
          <form class="gov-form" @submit.prevent="saveGovernance">
            <div class="gov-grid">
              <div class="form-group">
                <label class="form-label" for="tech-standard-status">Standardstatus</label>
                <select id="tech-standard-status" v-model="statusDraft" class="form-select" :disabled="!canEdit" @change="isTechDirty = true">
                  <option value="">– Nicht angegeben –</option>
                  <option v-for="st in ALL_TECHNOLOGY_STANDARD_STATUSES" :key="st" :value="st">
                    {{ TECHNOLOGY_STANDARD_STATUS_LABELS[st] }}
                  </option>
                </select>
              </div>
              <div class="form-group">
                <label class="form-label" for="tech-support-end">Hersteller-Supportende</label>
                <input id="tech-support-end" v-model="supportEndDraft" type="date" class="form-input" :disabled="!canEdit" @input="isTechDirty = true" />
              </div>
              <div class="form-group">
                <label class="form-label" for="tech-annual-cost">Jährliche Kosten ({{ currencyCode }})</label>
                <input
                  id="tech-annual-cost"
                  v-model="costDraft"
                  type="number"
                  min="0"
                  step="0.01"
                  inputmode="decimal"
                  class="form-input"
                  :disabled="!canEdit"
                  placeholder="z. B. 1200"
                  @input="isTechDirty = true"
                />
                <p class="muted-hint">
                  Wird gleichmässig auf alle Applikationen umgelegt, die diese Technologie nutzen (ausgemusterte ausgenommen).
                </p>
              </div>
            </div>
          </form>
        </template>

        <template v-else-if="activeTab === 'usage'">
          <div v-if="item.linkedApplications.length > 1" class="shared-hint">
            <Layers :size="14" />
            <span>
              Diese Technologie wird gemeinsam von <strong>{{ item.linkedApplications.length }} Applikationen</strong>
              genutzt. Angaben werden einmal am semantischen Element gepflegt.
            </span>
          </div>
          <section class="panel-section">
            <h4 class="panel-title">Verknüpfte Applikationen ({{ item.linkedApplications.length }})</h4>
            <p v-if="item.linkedApplications.length === 0" class="muted-hint">
              Aktuell über keine direkte Serving-Beziehung (oder Technology-Service-Realisierung) mit einer Applikation verknüpft.
            </p>
            <div v-else class="linked-list">
              <button v-for="app in item.linkedApplications" :key="app.elementId" type="button" class="linked-chip" @click="nav.openApplication(app.elementId)">
                <strong>{{ app.title }}</strong>
                <span class="chip-meta">
                  {{
                    app.linkKind === 'ViaTechnologyService' && app.viaTechnologyServiceTitle
                      ? `über ${app.viaTechnologyServiceTitle}`
                      : app.linkKind === 'Derived'
                        ? 'abgeleitet (Infrastruktur-Hierarchie)'
                        : 'Direkt (Serving)'
                  }}
                </span>
              </button>
            </div>
          </section>
        </template>

        <template v-else>
          <div v-if="loadingHistory" class="muted-hint">Historie wird geladen …</div>
          <div v-else-if="historyEntries.length === 0" class="muted-hint">
            Noch keine protokollierten Änderungen für dieses Technologieelement.
          </div>
          <div v-else class="history-list">
            <div v-for="entry in historyEntries" :key="entry.id" class="history-item">
              <div class="history-head">
                <span class="badge badge-neutral">{{ PORTFOLIO_HISTORY_TYPE_LABELS[entry.changeType] || entry.changeType }}</span>
                <span class="history-meta">{{ formatDateTime(entry.changedAt) }} · <strong>{{ entry.changedByDisplayName }}</strong></span>
              </div>
              <div class="history-summary">{{ entry.summary }}</div>
              <div v-if="entry.justification" class="history-just">{{ entry.justification }}</div>
            </div>
          </div>
        </template>
      </div>

      <footer v-if="item && canEdit && activeTab === 'standard'" class="detail-foot">
        <input v-model="noteDraft" type="text" maxlength="2000" class="form-input" placeholder="Änderungsnotiz für die Historie (optional) …" aria-label="Änderungsnotiz" />
        <button type="button" class="btn btn-primary" :disabled="savingTech || !isTechDirty" @click="saveGovernance">
          <Save :size="14" /> {{ savingTech ? 'Speichert …' : 'Speichern' }}
        </button>
      </footer>
    </section>

    <div v-if="leaveRequest" class="leave-backdrop">
      <div class="leave-dialog" role="alertdialog" aria-modal="true" aria-labelledby="leave-title" aria-describedby="leave-text">
        <h2 id="leave-title">Änderungen speichern?</h2>
        <p id="leave-text">Auf dieser Seite gibt es ungespeicherte Änderungen.</p>
        <div class="leave-actions">
          <button type="button" class="btn btn-ghost btn-sm" @click="leaveRequest = null">Abbrechen</button>
          <button type="button" class="btn btn-secondary btn-sm" @click="leaveDiscard">Verwerfen</button>
          <button type="button" class="btn btn-primary btn-sm" :disabled="savingTech" @click="leaveSave">Speichern</button>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.detail-page {
  flex: 1;
  min-width: 0;
  min-height: 0;
  display: flex;
  background: var(--bg-app);
  position: relative;
}

.detail-list {
  flex: 0 0 240px;
  width: 240px;
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 10px;
  border-right: 1px solid var(--border);
  background: var(--bg-surface);
}

.detail-list-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.list-search {
  width: 100%;
}

.detail-list-items {
  flex: 1;
  min-height: 0;
  margin: 0;
  padding: 0;
  list-style: none;
  overflow-y: auto;
}

.detail-list-item {
  display: block;
  width: 100%;
  padding: 6px 8px;
  border: 0;
  border-left: 3px solid transparent;
  border-radius: var(--radius-sm);
  background: transparent;
  font: inherit;
  font-size: 12.5px;
  text-align: left;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
  cursor: pointer;
}

.detail-list-item:hover {
  background: var(--bg-hover);
}

.detail-list-item.active {
  border-left-color: var(--accent);
  background: var(--accent-soft);
  font-weight: 700;
}

.detail-list-empty {
  padding: 8px;
  font-size: 12px;
  color: var(--text-muted);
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
  padding: 10px 16px 6px;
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

.alias-tag {
  flex: none;
  padding: 1px 6px;
  border: 1px solid var(--border);
  border-radius: 4px;
  background: var(--bg-subtle);
  color: var(--text-muted);
  font-size: 11px;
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

.metrics {
  display: flex;
  flex-wrap: wrap;
  gap: 4px 24px;
  margin: 0;
  padding: 2px 16px 10px;
  flex-shrink: 0;
}

.metric {
  display: flex;
  align-items: baseline;
  gap: 6px;
  font-size: 12.5px;
}

.metric dt {
  color: var(--text-muted);
}

.metric dd {
  margin: 0;
  font-weight: 600;
  color: var(--text-primary);
}

.metric dd.warn {
  color: #92400e;
}

.link-btn {
  padding: 0;
  border: 0;
  background: none;
  color: var(--accent);
  font: inherit;
  font-weight: 600;
  cursor: pointer;
}

.link-btn:hover {
  text-decoration: underline;
}

.detail-tabs {
  display: flex;
  flex-wrap: wrap;
  gap: 2px;
  padding: 0 12px;
  background: var(--bg-subtle);
  border-top: 1px solid var(--border);
  border-bottom: 1px solid var(--border);
  flex-shrink: 0;
}

.detail-tab {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  padding: 9px 12px;
  border: 0;
  border-bottom: 2px solid transparent;
  background: transparent;
  font: inherit;
  font-size: 12.5px;
  font-weight: 600;
  color: var(--text-secondary);
  cursor: pointer;
  white-space: nowrap;
}

.detail-tab.active {
  color: var(--accent);
  border-bottom-color: var(--accent);
}

.dirty-dot {
  width: 7px;
  height: 7px;
  border-radius: 999px;
  background: #d97706;
}

.detail-content {
  flex: 1;
  min-height: 0;
  padding: 14px 16px 18px;
  overflow-y: auto;
}

.detail-missing {
  padding: 28px;
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: 10px;
  color: var(--text-secondary);
}

.detail-foot {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 10px 16px;
  border-top: 1px solid var(--border);
  background: var(--bg-surface);
  flex-shrink: 0;
}

.detail-foot .form-input {
  flex: 1;
}

.leave-backdrop {
  position: absolute;
  inset: 0;
  z-index: 40;
  display: flex;
  align-items: center;
  justify-content: center;
  background: rgba(15, 23, 42, 0.3);
}

.leave-dialog {
  width: min(380px, calc(100% - 32px));
  padding: 18px 20px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  box-shadow: var(--shadow-lg);
}

.leave-dialog h2 {
  margin: 0 0 6px;
  font-size: 15px;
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


.external-update-banner {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  padding: 8px 18px;
  background: #fffbeb;
  border-bottom: 1px solid #fde68a;
  color: #92400e;
  font-size: 12px;
}

.shared-hint {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 9px 12px;
  background: var(--accent-soft);
  border: 1px solid #b5d5e8;
  border-radius: 8px;
  font-size: 12px;
  color: var(--accent);
}

.gov-form {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.gov-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
}

.panel-section {
  border-top: 1px solid var(--border);
  padding-top: 12px;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.panel-title {
  margin: 0;
  font-size: 13px;
  font-weight: 700;
}

.muted-hint {
  margin: 0;
  font-size: 12px;
  color: var(--text-muted);
}

.linked-list {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}

.linked-chip {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  padding: 5px 10px;
  border-radius: 7px;
  border: 1px solid var(--border-strong);
  background: var(--bg-surface);
  color: var(--text-primary);
  font-size: 12px;
  cursor: pointer;
}

.chip-meta {
  font-size: 11px;
  color: var(--text-muted);
}

.history-list {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.history-item {
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 9px 12px;
  background: var(--bg-subtle);
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.history-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 8px;
}

.history-meta {
  font-size: 11px;
  color: var(--text-muted);
}

.history-summary {
  font-size: 12.5px;
}

.history-just {
  font-size: 11.5px;
  color: var(--text-secondary);
}

.readonly-tag {
  margin-left: 8px;
  padding: 1px 6px;
  border-radius: 999px;
  background: var(--warning-soft);
  color: #92400e;
  font-size: 10.5px;
  font-weight: 600;
}

.title-icon {
  color: var(--accent);
  flex: none;
}

.form-group {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.gov-form {
  max-width: 720px;
}
</style>
