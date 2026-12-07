<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { AlertTriangle, Layers, RefreshCw } from 'lucide-vue-next'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import { usePortfolioNavigation } from '@/composables/usePortfolioNavigation'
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
import { formatPortfolioCurrency } from '@/utils/portfolioCalculator'
import type { TechnologyPanelTab } from '@/utils/elementDetailTabs'

/**
 * Portfolio panel of a technology (REQ-IA-08 PF-47) inside the element detail view: standard status and lifecycle
 * ("Betrieb & Lebenszyklus"), usage by applications ("Zusammenhänge") and the history. The detail view owns the tab
 * bar and the one save bar; this panel exposes its draft state for it.
 */
const props = defineProps<{
  elementId: string
  tab: TechnologyPanelTab
}>()

const emit = defineEmits<{
  /** A section of the element properties is requested (e.g. the owner). */
  'open-section': [section: string]
}>()

const workspace = useWorkspaceStore()
const toast = useToastStore()
const nav = usePortfolioNavigation()

const activeTab = computed(() => props.tab)
const item = computed<TechnologyPortfolioItemDto | null>(() => workspace.getTechnologyItemForElement(props.elementId))
const canEdit = computed(() => Boolean(item.value?.canEdit))

const supportEndDraft = ref('')
// type="number" inputs write numbers into v-model, so the draft is not always a string
const costDraft = ref<string | number>('')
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
      String(costDraft.value ?? '') !== (item.value.technologyAnnualCost != null ? String(item.value.technologyAnnualCost) : '')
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
  const costText = String(costDraft.value ?? '').trim().replace(',', '.')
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

function discardAll() {
  noteDraft.value = ''
  hasExternalUpdate.value = false
  syncTechDraft(item.value)
}

function formatDateTime(iso: string): string {
  const d = new Date(iso)
  if (Number.isNaN(d.getTime())) return iso
  return d.toLocaleString('de-CH', { year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit' })
}

const missingLabels = computed(() => (item.value?.missingFields ?? []).map((f) => PORTFOLIO_MISSING_FIELD_LABELS[f] || f))

const dirtyTabs = computed<Record<TechnologyPanelTab, boolean>>(() => ({
  standard: isTechDirty.value,
  usage: false,
  history: false,
}))

defineExpose({
  hasUnsaved: isTechDirty,
  dirtyTabs,
  saveAllDirty: saveGovernance,
  discardAll,
  noteDraft,
  saveBlocked: computed(() => false),
})
</script>

<template>
  <div class="detail-page">
    <section class="detail-main" aria-label="Technologiedetails">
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
            <button type="button" class="link-btn" title="Verantwortung in der Übersicht öffnen" @click="emit('open-section', 'ownership')">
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

      <div v-if="hasExternalUpdate" class="external-update-banner">
        <AlertTriangle :size="14" />
        <span>Externe Änderung empfangen – dein lokaler Entwurf bleibt erhalten.</span>
        <button type="button" class="btn btn-xs btn-secondary" @click="reloadFromServer">
          <RefreshCw :size="11" /> Serverstand übernehmen
        </button>
      </div>

      <div v-if="!item" class="detail-missing">
        Diese Technologie wurde nicht gefunden oder ist im Workspace nicht mehr vorhanden.
      </div>

      <div v-else class="detail-content">
        <template v-if="activeTab === 'standard'">
          <form class="gov-form" @submit.prevent>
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

    </section>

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

.detail-main {
  flex: 1;
  min-width: 0;
  min-height: 0;
  display: flex;
  flex-direction: column;
  container-type: inline-size;
  container-name: detail;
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

.form-group {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.gov-form {
  max-width: 720px;
}
</style>
