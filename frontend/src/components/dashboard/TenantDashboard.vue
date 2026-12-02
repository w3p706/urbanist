<script setup lang="ts">
import { computed, nextTick, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { Download, Printer, RefreshCw } from 'lucide-vue-next'
import { api } from '@/services/api'
import { useAuthStore } from '@/stores/auth'
import { useToastStore } from '@/stores/toast'
import DashboardActionCenter from './DashboardActionCenter.vue'
import DashboardBriefing from './DashboardBriefing.vue'
import DashboardFindingsList from './DashboardFindingsList.vue'
import DashboardGovernanceCard from './DashboardGovernanceCard.vue'
import DashboardPortfolioCard from './DashboardPortfolioCard.vue'
import DashboardRiskCard from './DashboardRiskCard.vue'
import DashboardTransformationCard from './DashboardTransformationCard.vue'
import DashboardWorkspaceChooser from './DashboardWorkspaceChooser.vue'
import DashboardWorkspaceTable from './DashboardWorkspaceTable.vue'
import type { DashboardFilterRequest, DashboardScope, PortfolioRecommendation, TenantDashboardDto } from '@/types/models'
import { downloadDashboardCsv, printDashboard } from '@/utils/dashboardExport'
import { describeScope } from '@/utils/dashboardLabels'
import {
  KPI_DRILLDOWNS,
  resolveKpiClick,
  ruleCountKey,
  ruleDrilldown,
  type DashboardKpiKey,
  type KpiWorkspace,
} from '@/utils/dashboardLinks'
import { formatRelativeTime } from '@/utils/relativeTime'

/**
 * "Übersicht" of the home page: one cockpit across all workspaces of the active tenant the person may read. The filter
 * (scope, workspace, target state) lives in the URL; every number leads into the matching area of a workspace.
 */
const route = useRoute()
const router = useRouter()
const auth = useAuthStore()
const toast = useToastStore()

const SCOPES: Array<{ value: DashboardScope; label: string }> = [
  { value: 'tenant', label: 'Mandant' },
  { value: 'team', label: 'Abteilung' },
  { value: 'mine', label: 'Meine Verantwortung' },
]

function one(value: unknown): string | null {
  const v = Array.isArray(value) ? value[0] : value
  return typeof v === 'string' && v ? v : null
}

const scope = ref<DashboardScope>(
  one(route.query.scope) === 'team' ? 'team' : one(route.query.scope) === 'mine' ? 'mine' : 'tenant',
)
const teamId = ref<string | null>(one(route.query.team))
const projectId = ref<string | null>(one(route.query.ws))
const plateauId = ref<string | null>(one(route.query.plateau))

const data = ref<TenantDashboardDto | null>(null)
const loading = ref(true)
const error = ref('')
let requestSeq = 0

const quadrant = ref<PortfolioRecommendation | null>(null)
const riskOnly = ref(false)
const listAnchor = ref<HTMLElement | null>(null)
const chooser = ref<{ title: string; workspaces: KpiWorkspace[]; drilldown: string } | null>(null)
const briefing = ref<InstanceType<typeof DashboardBriefing> | null>(null)

const filter = computed<DashboardFilterRequest>(() => ({
  scope: scope.value,
  teamId: scope.value === 'team' ? teamId.value : null,
  projectId: projectId.value,
  plateauId: projectId.value ? plateauId.value : null,
}))

async function load(refresh = false) {
  const seq = ++requestSeq
  loading.value = true
  error.value = ''
  try {
    const result = await api.getTenantDashboard(filter.value, refresh)
    if (seq !== requestSeq) return
    data.value = result
    // The server drops a plateau that does not belong to the chosen workspace.
    plateauId.value = result.filter.plateauId
  } catch (err) {
    if (seq !== requestSeq) return
    error.value = err instanceof Error ? err.message : 'Die Übersicht konnte nicht geladen werden.'
  } finally {
    if (seq === requestSeq) loading.value = false
  }
}

function syncQuery() {
  const query: Record<string, string> = { ...(route.query as Record<string, string>), tab: 'dashboard' }
  for (const key of ['scope', 'team', 'ws', 'plateau']) delete query[key]
  if (scope.value !== 'tenant') query.scope = scope.value
  if (scope.value === 'team' && teamId.value) query.team = teamId.value
  if (projectId.value) query.ws = projectId.value
  if (projectId.value && plateauId.value) query.plateau = plateauId.value
  void router.replace({ query })
}

function setScope(next: DashboardScope) {
  if (scope.value === next) return
  scope.value = next
  if (next === 'team' && !teamId.value) {
    const teams = data.value?.teams ?? []
    teamId.value = teams.find((t) => t.id === auth.activeTeamId)?.id ?? teams[0]?.id ?? null
  }
}

function setWorkspace(id: string) {
  projectId.value = id || null
  plateauId.value = null
}

watch([scope, teamId, projectId, plateauId], () => {
  quadrant.value = null
  riskOnly.value = false
  briefing.value?.reset()
  syncQuery()
  void load()
})

onMounted(() => void load())

function onKpi(key: DashboardKpiKey) {
  navigateKpi(key, KPI_DRILLDOWNS[key], key)
}

function onRule(ruleId: string) {
  const title = data.value?.risk.rules.find((r) => r.ruleId === ruleId)?.title ?? 'Regel'
  navigateKpi(ruleCountKey(ruleId), ruleDrilldown(ruleId), title)
}

function navigateKpi(key: string, drilldown: string, title: string) {
  if (!data.value) return
  const result = resolveKpiClick(data.value.workspaceHealth, key, drilldown)
  if (result.kind === 'navigate') {
    void router.push(result.location)
  } else if (result.kind === 'choose') {
    chooser.value = { title: kpiTitle(title), workspaces: result.workspaces, drilldown: result.drilldown }
  }
}

const KPI_TITLES: Partial<Record<DashboardKpiKey, string>> = {
  missingOwner: 'Ohne Owner',
  inactiveOwner: 'Owner inaktiv',
  overdueReviews: 'Reviews überfällig',
  emptyViews: 'Leere Views',
  notApprovedViews: 'Nicht freigegebene Views',
  criticalEntities: 'Kritische Entitäten',
  syncOverdue: 'Überfällige Synchronisationspunkte',
  syncOpen: 'Synchronisationspunkte mit offenen Kriterien',
  exceptionsExpired: 'Abgelaufene Ausnahmen',
  exceptionsExpiring: 'Ausnahmen, die bald ablaufen',
  successionGaps: 'Terminlücken bei Ablösungen',
  successionOpen: 'Nachfolge offen',
  successionWithout: 'Ersatzlos ausser Betrieb',
  successionReplaced: 'Applikationen, die abgelöst werden',
  spof: 'Single Points of Failure',
  techExpired: 'Technologien ohne Support',
  techExpiring: 'Technologien mit baldigem Support-Ende',
  consistencyErrors: 'Fehler im Konsistenz-Check',
  consistencyWarnings: 'Warnungen im Konsistenz-Check',
  capabilityUncovered: 'Applikationen ohne Capability',
  capabilityRedundant: 'Redundante Capabilities',
  needsMaintenance: 'Applikationen mit Pflegebedarf',
}

function kpiTitle(keyOrTitle: string): string {
  return KPI_TITLES[keyOrTitle as DashboardKpiKey] ?? keyOrTitle
}

/** The filtered list sits below the cards; scroll to it so the click has a visible effect. */
async function scrollToList() {
  await nextTick()
  const reduceMotion = window.matchMedia?.('(prefers-reduced-motion: reduce)').matches
  listAnchor.value?.scrollIntoView({ behavior: reduceMotion ? 'auto' : 'smooth', block: 'start' })
}

function toggleQuadrant(rec: PortfolioRecommendation) {
  riskOnly.value = false
  quadrant.value = quadrant.value === rec ? null : rec
  if (quadrant.value) void scrollToList()
}

function toggleRisk() {
  quadrant.value = null
  riskOnly.value = !riskOnly.value
  if (riskOnly.value) void scrollToList()
}

function resetListFilter() {
  quadrant.value = null
  riskOnly.value = false
}

function exportCsv() {
  if (!data.value) return
  try {
    toast.success(`„${downloadDashboardCsv(data.value)}“ wurde heruntergeladen.`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'CSV-Export fehlgeschlagen.')
  }
}

const scopeText = computed(() => (data.value ? describeScope(data.value.filter, data.value) : ''))
const generatedText = computed(() =>
  data.value ? new Date(data.value.generatedAt).toLocaleString('de-CH', { dateStyle: 'medium', timeStyle: 'short' }) : '',
)
const basisHint = computed(() => {
  if (!data.value) return ''
  const n = data.value.workspaceCount
  return `Basierend auf ${n} ${n === 1 ? 'Workspace' : 'Workspaces'}, die du lesen darfst.`
})
</script>

<template>
  <div class="tenant-dashboard" aria-live="polite">
    <div class="print-only print-head">
      <strong>Mandanten-Übersicht</strong> · {{ scopeText }} · Stand {{ generatedText }}
    </div>

    <div class="filter-bar no-print" role="group" aria-label="Filter der Übersicht">
      <div class="scope-switch" role="tablist" aria-label="Bereich">
        <button
          v-for="s in SCOPES"
          :key="s.value"
          type="button"
          role="tab"
          class="scope-btn"
          :class="{ active: scope === s.value }"
          :aria-selected="scope === s.value"
          @click="setScope(s.value)"
        >
          {{ s.label }}
        </button>
      </div>

      <label v-if="scope === 'team'" class="field">
        <span>Abteilung</span>
        <select :value="teamId ?? ''" @change="teamId = ($event.target as HTMLSelectElement).value || null">
          <option v-for="t in data?.teams ?? []" :key="t.id" :value="t.id">{{ t.name }}</option>
        </select>
      </label>

      <label class="field">
        <span>Workspace</span>
        <select :value="projectId ?? ''" @change="setWorkspace(($event.target as HTMLSelectElement).value)">
          <option value="">Alle Workspaces</option>
          <option v-for="w in data?.workspaces ?? []" :key="w.id" :value="w.id">{{ w.name }}</option>
        </select>
      </label>

      <label v-if="projectId && (data?.plateaus.length ?? 0) > 0" class="field">
        <span>Zielbild</span>
        <select :value="plateauId ?? ''" @change="plateauId = ($event.target as HTMLSelectElement).value || null">
          <option value="">Aktives Zielbild</option>
          <option v-for="p in data?.plateaus ?? []" :key="p.elementId" :value="p.elementId">{{ p.title }}</option>
        </select>
      </label>

      <div class="bar-actions">
        <button type="button" class="btn btn-secondary" :disabled="loading" @click="load(true)">
          <RefreshCw :size="14" /> Aktualisieren
        </button>
        <button type="button" class="btn btn-secondary" :disabled="!data" @click="exportCsv">
          <Download :size="14" /> CSV
        </button>
        <button type="button" class="btn btn-secondary" :disabled="!data" @click="printDashboard">
          <Printer :size="14" /> Als PDF speichern
        </button>
      </div>
    </div>

    <p v-if="error" class="dash-error" role="alert">
      {{ error }}
      <button type="button" class="btn btn-ghost" @click="load(true)">Erneut versuchen</button>
    </p>

    <div v-if="loading && !data" class="dash-loading">Übersicht wird geladen …</div>

    <template v-if="data">
      <p class="meta no-print">
        {{ basisHint }} Stand {{ formatRelativeTime(data.generatedAt) }}.
        <span v-if="loading" class="meta-busy">Wird aktualisiert …</span>
      </p>

      <p v-if="data.workspaceCount === 0" class="empty-hint">
        Im gewählten Bereich gibt es nichts auszuwerten. Wähle einen anderen Bereich oder lege einen Workspace an.
      </p>

      <DashboardActionCenter v-if="data.actions.length > 0" :actions="data.actions" />

      <div class="grid" :class="{ busy: loading }">
        <DashboardPortfolioCard
          :portfolio="data.portfolio"
          :active-quadrant="quadrant"
          :risk-cost-active="riskOnly"
          @quadrant="toggleQuadrant"
          @cost-risk="toggleRisk"
          @kpi="onKpi"
        />
        <DashboardTransformationCard :transformation="data.transformation" @kpi="onKpi" />
        <DashboardRiskCard :risk="data.risk" @kpi="onKpi" @rule="onRule" />
        <DashboardGovernanceCard :governance="data.governance" @kpi="onKpi" />
      </div>

      <div ref="listAnchor" class="list-anchor">
        <DashboardFindingsList
          :findings="data.findings"
          :applications="data.portfolio.applications"
          :quadrant="quadrant"
          :risk-only="riskOnly"
          @reset-filter="resetListFilter"
        />
      </div>

      <DashboardWorkspaceTable :rows="data.workspaceHealth" />

      <DashboardBriefing ref="briefing" :filter="filter" />
    </template>

    <DashboardWorkspaceChooser
      v-if="chooser"
      :title="chooser.title"
      :workspaces="chooser.workspaces"
      :drilldown="chooser.drilldown"
      @close="chooser = null"
    />
  </div>
</template>

<style scoped>
.tenant-dashboard {
  display: flex;
  flex-direction: column;
  gap: 1rem;
}
.filter-bar {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-end;
  gap: 0.75rem;
  padding: 0.75rem 1rem;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
}
.scope-switch {
  display: inline-flex;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  padding: 2px;
  gap: 2px;
}
.scope-btn {
  padding: 0.375rem 0.75rem;
  font: inherit;
  font-size: 0.8125rem;
  color: var(--text-secondary);
  background: transparent;
  border: 0;
  border-radius: var(--radius-sm);
  cursor: pointer;
}
.scope-btn:hover {
  background: var(--bg-hover);
}
.scope-btn.active {
  background: var(--bg-surface);
  color: var(--text-primary);
  font-weight: 650;
  box-shadow: var(--shadow-xs);
}
.scope-btn:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 1px;
}
.field {
  display: flex;
  flex-direction: column;
  gap: 0.125rem;
  font-size: 0.6875rem;
  color: var(--text-muted);
}
.field select {
  min-width: 11rem;
  padding: 0.375rem 0.5rem;
  font: inherit;
  font-size: 0.8125rem;
  color: var(--text-primary);
  background: var(--bg-surface);
  border: 1px solid var(--border-strong);
  border-radius: var(--radius-sm);
}
.bar-actions {
  margin-left: auto;
  display: flex;
  flex-wrap: wrap;
  gap: 0.375rem;
}
.meta {
  margin: 0;
  font-size: 0.8125rem;
  color: var(--text-secondary);
}
.meta-busy {
  margin-left: 0.5rem;
  color: var(--text-muted);
}
.empty-hint,
.dash-loading {
  margin: 0;
  padding: 1rem;
  font-size: 0.875rem;
  color: var(--text-secondary);
  background: var(--bg-surface);
  border: 1px dashed var(--border-strong);
  border-radius: var(--radius-lg);
}
.dash-error {
  margin: 0;
  padding: 0.625rem 0.875rem;
  font-size: 0.8125rem;
  color: var(--text-primary);
  background: var(--danger-soft);
  border-radius: var(--radius-md);
  display: flex;
  align-items: center;
  gap: 0.75rem;
}
.list-anchor {
  scroll-margin-top: 72px;
}
.grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 1rem;
  transition: opacity 0.15s;
}
.grid.busy {
  opacity: 0.6;
}
@media (max-width: 1000px) {
  .grid {
    grid-template-columns: minmax(0, 1fr);
  }
}
.print-only {
  display: none;
}
</style>

<style>
/* Print view of the tenant overview ("Als PDF speichern"): A4 landscape, only the overview, no controls. */
@media print {
  @page {
    size: A4 landscape;
    margin: 10mm;
  }
  body * {
    visibility: hidden;
  }
  .tenant-dashboard,
  .tenant-dashboard * {
    visibility: visible;
  }
  .tenant-dashboard {
    position: absolute;
    left: 0;
    top: 0;
    width: 100%;
  }
  .tenant-dashboard .no-print {
    display: none !important;
  }
  .tenant-dashboard .print-only {
    display: block !important;
    font-size: 11pt;
    margin-bottom: 4mm;
  }
  .tenant-dashboard {
    zoom: 0.68;
  }
  .tenant-dashboard .dash-card {
    break-inside: avoid;
    box-shadow: none;
  }
  /* The printout shows the top findings only; the complete list is part of the CSV. */
  .tenant-dashboard .rows > li:nth-child(n + 11) {
    display: none;
  }
  .tenant-dashboard .grid {
    grid-template-columns: repeat(2, minmax(0, 1fr)) !important;
    opacity: 1 !important;
  }
}
</style>
