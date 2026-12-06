<script setup lang="ts">
import { computed, ref } from 'vue'
import { AlertTriangle, ListChecks, XCircle, Info } from 'lucide-vue-next'
import DashboardCard from './DashboardCard.vue'
import AskAiButton from '@/components/ui/AskAiButton.vue'
import type { DashboardApplicationDto, DashboardCategory, DashboardFindingDto, PortfolioRecommendation } from '@/types/models'
import { drilldownLocation } from '@/utils/dashboardLinks'
import { CATEGORY_LABELS, SEVERITY_LABELS, TIME_META, formatMoney } from '@/utils/dashboardLabels'

/**
 * Detail list below the cards. By default it lists the findings (most severe first) of all workspaces in scope; with a
 * TIME quadrant or the cost-at-risk tile selected it lists the matching applications instead.
 */
const props = defineProps<{
  findings: DashboardFindingDto[]
  applications: DashboardApplicationDto[]
  quadrant: PortfolioRecommendation | null
  riskOnly: boolean
}>()

const emit = defineEmits<{ 'reset-filter': [] }>()

const PAGE = 25
const category = ref<DashboardCategory | 'all'>('all')
const visible = ref(PAGE)

const categories = computed(() => {
  const present = new Set(props.findings.map((f) => f.category))
  return (Object.keys(CATEGORY_LABELS) as DashboardCategory[]).filter((c) => present.has(c))
})

const filteredFindings = computed(() =>
  category.value === 'all' ? props.findings : props.findings.filter((f) => f.category === category.value),
)

const listingApplications = computed(() => props.quadrant !== null || props.riskOnly)
const filteredApplications = computed(() =>
  props.applications.filter((a) => (props.quadrant ? a.recommendation === props.quadrant : true) && (props.riskOnly ? a.atRisk : true)),
)

const title = computed(() => {
  if (!listingApplications.value) return 'Wichtigste Befunde'
  if (props.quadrant) return `Applikationen: ${TIME_META[props.quadrant].label}`
  return 'Applikationen mit Kosten im Risiko'
})

const shownFindings = computed(() => filteredFindings.value.slice(0, visible.value))
const shownApplications = computed(() => filteredApplications.value.slice(0, visible.value))
const total = computed(() => (listingApplications.value ? filteredApplications.value.length : filteredFindings.value.length))

function severityIcon(severity: DashboardFindingDto['severity']) {
  return severity === 'Error' ? XCircle : severity === 'Warning' ? AlertTriangle : Info
}
</script>

<template>
  <DashboardCard :title="title" :icon="ListChecks" :subtitle="`${total} Einträge`">
    <template #actions>
      <button v-if="listingApplications" type="button" class="btn btn-ghost no-print" @click="emit('reset-filter')">
        Filter zurücksetzen
      </button>
    </template>

    <template v-if="listingApplications">
      <p v-if="shownApplications.length === 0" class="dash-empty">Keine Applikationen für diesen Filter.</p>
      <ul v-else class="rows">
        <li v-for="app in shownApplications" :key="`${app.projectId}:${app.elementId}`">
          <router-link :to="drilldownLocation(app.projectId, `portfolio/application?elementId=${app.elementId}`)" class="row">
            <span class="row-main">
              <span class="row-title">{{ app.title }}</span>
              <span class="row-sub">{{ app.projectName }}</span>
            </span>
            <span class="row-tags">
              <span class="tag" :style="{ background: TIME_META[app.recommendation].bg }">{{ TIME_META[app.recommendation].label }}</span>
              <span
                v-if="(app.totalAnnualCost ?? app.annualOperatingCost) != null"
                class="tag plain"
                :title="app.annualOperatingCost != null && app.totalAnnualCost != null && app.totalAnnualCost !== app.annualOperatingCost ? `Eigene Kosten ${formatMoney(app.annualOperatingCost, app.currencyCode)} + anteilige Technologiekosten` : 'Total inkl. anteiliger Technologiekosten'"
              >{{ formatMoney((app.totalAnnualCost ?? app.annualOperatingCost) as number, app.currencyCode) }}</span>
              <span v-if="app.atRisk" class="tag risk"><AlertTriangle :size="11" aria-hidden="true" /> Im Risiko</span>
            </span>
          </router-link>
        </li>
      </ul>
    </template>

    <template v-else>
      <div v-if="categories.length > 1" class="chips no-print" role="group" aria-label="Kategorie">
        <button type="button" class="chip" :class="{ active: category === 'all' }" :aria-pressed="category === 'all'" @click="category = 'all'">Alle</button>
        <button v-for="c in categories" :key="c" type="button" class="chip" :class="{ active: category === c }" :aria-pressed="category === c" @click="category = c">
          {{ CATEGORY_LABELS[c] }}
        </button>
      </div>
      <p v-if="shownFindings.length === 0" class="dash-empty">Keine Befunde im gewählten Bereich.</p>
      <ul v-else class="rows">
        <li v-for="(f, index) in shownFindings" :key="`${f.projectId}:${f.code}:${f.elementId ?? ''}:${index}`" class="row-item">
          <router-link :to="drilldownLocation(f.projectId, f.drilldown)" class="row">
            <component :is="severityIcon(f.severity)" :size="16" class="sev" :class="`sev-${f.severity}`" :aria-label="SEVERITY_LABELS[f.severity]" role="img" />
            <span class="row-main">
              <span class="row-title">{{ f.message }}</span>
              <span class="row-sub">{{ f.projectName }} · {{ CATEGORY_LABELS[f.category] }}</span>
            </span>
          </router-link>
          <AskAiButton
            class="no-print"
            :label="f.elementTitle ?? f.message"
            :prompt="`Erkläre mir diesen Befund und wie ich ihn beheben kann: ${f.message}`"
            :focus="{ source: 'finding', label: f.elementTitle ?? f.message, projectId: f.projectId, entityId: f.elementId }"
          />
        </li>
      </ul>
    </template>

    <button v-if="total > visible" type="button" class="btn btn-secondary more no-print" @click="visible += PAGE">
      Weitere {{ Math.min(PAGE, total - visible) }} anzeigen
    </button>
  </DashboardCard>
</template>

<style scoped>
.row-item {
  display: flex;
  align-items: center;
  gap: 0.25rem;
}
.row-item > .row {
  flex: 1;
  min-width: 0;
}
.chips {
  display: flex;
  flex-wrap: wrap;
  gap: 0.375rem;
}
.chip {
  padding: 0.25rem 0.625rem;
  font: inherit;
  font-size: 0.75rem;
  color: var(--text-secondary);
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  border-radius: 999px;
  cursor: pointer;
}
.chip:hover,
.chip.active {
  border-color: var(--accent);
  background: var(--accent-soft);
  color: var(--text-primary);
}
.rows {
  list-style: none;
  margin: 0;
  padding: 0;
  display: flex;
  flex-direction: column;
  gap: 0.25rem;
}
.row {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 0.625rem;
  padding: 0.5rem 0.625rem;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  color: var(--text-primary);
  text-decoration: none;
}
.row:hover {
  background: var(--bg-hover);
}
.row-main {
  display: flex;
  flex-direction: column;
  min-width: 0;
  flex: 1;
}
.row-title {
  font-size: 0.8125rem;
  font-weight: 550;
}
.row-sub {
  font-size: 0.75rem;
  color: var(--text-muted);
}
.sev {
  margin-top: 0.125rem;
  flex-shrink: 0;
}
.sev-Error {
  color: var(--danger);
}
.sev-Warning {
  color: var(--warning);
}
.sev-Info {
  color: var(--text-muted);
}
.row-tags {
  display: flex;
  flex-wrap: wrap;
  gap: 0.25rem;
  justify-content: flex-end;
}
.tag {
  display: inline-flex;
  align-items: center;
  gap: 0.25rem;
  padding: 0.0625rem 0.5rem;
  font-size: 0.6875rem;
  font-weight: 600;
  color: var(--text-primary);
  border-radius: 999px;
}
.tag.plain {
  background: var(--bg-hover);
}
.tag.risk {
  background: var(--warning-soft);
}
.more {
  align-self: flex-start;
}
</style>
