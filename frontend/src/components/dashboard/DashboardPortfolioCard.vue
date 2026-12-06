<script setup lang="ts">
import { computed } from 'vue'
import { LayoutGrid } from 'lucide-vue-next'
import DashboardCard from './DashboardCard.vue'
import AskAiButton from '@/components/ui/AskAiButton.vue'
import DashboardKpi from './DashboardKpi.vue'
import type { DashboardPortfolioDto, PortfolioRecommendation } from '@/types/models'
import type { DashboardKpiKey } from '@/utils/dashboardLinks'
import { TIME_META, formatMoney } from '@/utils/dashboardLabels'

/**
 * Card "Portfolio": the TIME matrix of all applications in scope (a click filters the list below the cards to that
 * quadrant), costs per currency and the gaps in capability coverage.
 */
const props = defineProps<{
  portfolio: DashboardPortfolioDto
  activeQuadrant: PortfolioRecommendation | null
  riskCostActive: boolean
}>()

const emit = defineEmits<{
  quadrant: [rec: PortfolioRecommendation]
  'cost-risk': []
  kpi: [key: DashboardKpiKey]
}>()

const counts = computed<Record<PortfolioRecommendation, number>>(() => ({
  Invest: props.portfolio.time.invest,
  Migrate: props.portfolio.time.migrate,
  Sustain: props.portfolio.time.sustain,
  Retire: props.portfolio.time.retire,
  Unclassified: props.portfolio.time.unclassified,
}))

// Same layout as the portfolio matrix: business suitability up, technical suitability to the right.
const QUADRANTS: Array<{ rec: PortfolioRecommendation; hint: string }> = [
  { rec: 'Migrate', hint: 'Fachlich hoch, technisch gering' },
  { rec: 'Invest', hint: 'Fachlich hoch, technisch hoch' },
  { rec: 'Retire', hint: 'Fachlich gering, technisch gering' },
  { rec: 'Sustain', hint: 'Fachlich gering, technisch hoch' },
]

const targetSummary = computed(() => {
  const p = props.portfolio
  return `${p.inTarget} im Zielbild · ${p.transition} im Übergang · ${p.outOfTarget} ausserhalb · ${p.noTargetStatus} ohne Status`
})
</script>

<template>
  <DashboardCard title="Portfolio" :icon="LayoutGrid" :subtitle="`${portfolio.totalApplications} Applikationen`">
    <template #actions>
      <AskAiButton
        label="Portfolio"
        prompt="Wie steht es um mein Applikationsportfolio und welche Handlungsempfehlungen sollte ich zuerst angehen?"
        :focus="{ source: 'dashboard-card', label: 'Portfolio' }"
      />
    </template>
    <p v-if="portfolio.totalApplications === 0" class="dash-empty">Im gewählten Bereich gibt es keine Applikationen.</p>
    <template v-else>
      <div>
        <h3 class="dash-sub-title">Handlungsempfehlungen (TIME)</h3>
        <div class="time-wrap">
          <span class="axis axis-y">Fachliche Eignung</span>
          <div class="time-grid" role="group" aria-label="TIME-Matrix">
            <button
              v-for="q in QUADRANTS"
              :key="q.rec"
              type="button"
              class="time-cell"
              :class="{ active: activeQuadrant === q.rec }"
              :style="{ background: TIME_META[q.rec].bg, '--cell-color': TIME_META[q.rec].color }"
              :title="q.hint"
              :aria-pressed="activeQuadrant === q.rec"
              :aria-label="`${TIME_META[q.rec].label}: ${counts[q.rec]} Applikationen`"
              @click="emit('quadrant', q.rec)"
            >
              <span class="time-count">{{ counts[q.rec] }}</span>
              <span class="time-label">{{ TIME_META[q.rec].label }}</span>
            </button>
          </div>
          <span class="axis axis-x">Technische Eignung</span>
        </div>
        <button
          type="button"
          class="time-unclassified"
          :class="{ active: activeQuadrant === 'Unclassified' }"
          :aria-pressed="activeQuadrant === 'Unclassified'"
          @click="emit('quadrant', 'Unclassified')"
        >
          {{ counts.Unclassified }} nicht bewertet
        </button>
      </div>

      <div v-if="portfolio.costs.length > 0">
        <h3 class="dash-sub-title">Betriebskosten pro Jahr</h3>
        <div class="dash-kpi-grid">
          <template v-for="c in portfolio.costs" :key="c.currencyCode">
            <DashboardKpi :label="`Gesamt (${c.currencyCode})`" :value="formatMoney(c.totalCost, c.currencyCode)" :hint="`${c.applicationsWithCost} Applikationen mit Kostenangabe, inkl. anteiliger Technologiekosten`" />
            <DashboardKpi
              :label="`Im Risiko (${c.currencyCode})`"
              :value="formatMoney(c.costAtRisk, c.currencyCode)"
              :tone="c.costAtRisk > 0 ? 'warning' : 'neutral'"
              :clickable="c.costAtRisk > 0"
              hint="Migrieren, ausser Betrieb nehmen oder Technologie ohne Herstellersupport"
              :class="{ 'risk-active': riskCostActive }"
              @select="emit('cost-risk')"
            />
          </template>
        </div>
        <p v-if="portfolio.costs.length > 1" class="dash-muted currency-note">
          Währungen werden nicht umgerechnet.
        </p>
      </div>

      <div>
        <h3 class="dash-sub-title">Abdeckung und Pflege</h3>
        <div class="dash-kpi-grid">
          <DashboardKpi
            label="Ohne Capability"
            :value="portfolio.uncoveredCapabilities"
            :tone="portfolio.uncoveredCapabilities > 0 ? 'warning' : 'success'"
            clickable
            @select="emit('kpi', 'capabilityUncovered')"
          />
          <DashboardKpi
            label="Redundante Capability"
            :value="portfolio.redundantCapabilities"
            :tone="portfolio.redundantCapabilities > 0 ? 'warning' : 'success'"
            clickable
            @select="emit('kpi', 'capabilityRedundant')"
          />
          <DashboardKpi
            label="Pflegebedarf"
            :value="portfolio.applicationsNeedingMaintenance"
            :tone="portfolio.applicationsNeedingMaintenance > 0 ? 'warning' : 'success'"
            clickable
            @select="emit('kpi', 'needsMaintenance')"
          />
        </div>
        <p class="dash-muted target-line">Zielbild: {{ targetSummary }}</p>
      </div>
    </template>
  </DashboardCard>
</template>

<style scoped>
.time-wrap {
  display: grid;
  grid-template-columns: auto 1fr;
  grid-template-rows: auto auto;
  gap: 0.25rem 0.5rem;
  align-items: stretch;
}
.axis {
  font-size: 0.6875rem;
  color: var(--text-muted);
}
.axis-y {
  writing-mode: vertical-rl;
  transform: rotate(180deg);
  text-align: center;
}
.axis-x {
  grid-column: 2;
  text-align: center;
}
.time-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 2px;
}
.time-cell {
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  justify-content: center;
  gap: 0.125rem;
  min-height: 4.5rem;
  padding: 0.5rem 0.75rem;
  border: 2px solid transparent;
  border-radius: var(--radius-md);
  font: inherit;
  cursor: pointer;
  text-align: left;
  color: var(--text-primary);
}
.time-cell:hover {
  border-color: var(--cell-color);
}
.time-cell.active {
  border-color: var(--cell-color);
  box-shadow: inset 0 0 0 1px var(--cell-color);
}
.time-cell:focus-visible,
.time-unclassified:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 1px;
}
.time-count {
  font-size: 1.5rem;
  font-weight: 700;
  line-height: 1.1;
  font-variant-numeric: tabular-nums;
}
.time-label {
  font-size: 0.75rem;
  color: var(--text-secondary);
}
.time-unclassified {
  margin-top: 0.5rem;
  padding: 0.25rem 0.625rem;
  font: inherit;
  font-size: 0.75rem;
  color: var(--text-secondary);
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  border-radius: 999px;
  cursor: pointer;
}
.time-unclassified:hover,
.time-unclassified.active {
  border-color: var(--accent);
  background: var(--accent-soft);
}
.currency-note,
.target-line {
  margin-top: 0.5rem;
}
</style>
