<script setup lang="ts">
import { computed } from 'vue'
import { UserCheck } from 'lucide-vue-next'
import DashboardCard from './DashboardCard.vue'
import AskAiButton from '@/components/ui/AskAiButton.vue'
import DashboardKpi from './DashboardKpi.vue'
import DashboardLight from './DashboardLight.vue'
import type { DashboardGovernanceDto } from '@/types/models'
import type { DashboardKpiKey } from '@/utils/dashboardLinks'

/** Card "Qualität": average quality score with traffic light (≥ 85 / 50–84 / < 50), owners, reviews and views. */
const props = defineProps<{ governance: DashboardGovernanceDto }>()
const emit = defineEmits<{ kpi: [key: DashboardKpiKey] }>()

const segments = computed(() => {
  const g = props.governance
  const total = g.good + g.needsAttention + g.critical
  if (total === 0) return []
  return [
    { key: 'good', label: 'Gut', count: g.good, pct: (100 * g.good) / total },
    { key: 'attention', label: 'Verbesserungsbedarf', count: g.needsAttention, pct: (100 * g.needsAttention) / total },
    { key: 'critical', label: 'Kritisch', count: g.critical, pct: (100 * g.critical) / total },
  ].filter((s) => s.count > 0)
})
</script>

<template>
  <DashboardCard title="Qualität" :icon="UserCheck" :subtitle="`${governance.totalEntities} Entitäten`">
    <template #actions>
      <AskAiButton
        label="Qualität"
        prompt="Wo ist die Qualität meiner Entitäten am schwächsten und was sollte ich zuerst verbessern?"
        :focus="{ source: 'dashboard-card', label: 'Qualität' }"
      />
    </template>
    <p v-if="governance.totalEntities === 0" class="dash-empty">Im gewählten Bereich gibt es keine Entitäten.</p>
    <template v-else>
      <div class="score-row">
        <span class="score-value">{{ governance.averageQuality }} %</span>
        <div class="score-meta">
          <span class="score-title">Ø Qualitätsscore</span>
          <DashboardLight :value="governance.qualityLight" />
        </div>
      </div>

      <div v-if="segments.length > 0" class="dist" role="img" :aria-label="segments.map((s) => `${s.label}: ${s.count}`).join(', ')">
        <span v-for="s in segments" :key="s.key" class="dist-seg" :class="`seg-${s.key}`" :style="{ width: `${s.pct}%` }" :title="`${s.label}: ${s.count}`" />
      </div>
      <ul v-if="segments.length > 0" class="dist-legend">
        <li v-for="s in segments" :key="s.key"><span class="dot" :class="`seg-${s.key}`" /> {{ s.label }} ({{ s.count }})</li>
      </ul>

      <div class="dash-kpi-grid">
        <DashboardKpi label="Ohne Owner" :value="governance.missingOwner" :tone="governance.missingOwner > 0 ? 'warning' : 'success'" clickable @select="emit('kpi', 'missingOwner')" />
        <DashboardKpi label="Owner inaktiv" :value="governance.inactiveOwner" :tone="governance.inactiveOwner > 0 ? 'danger' : 'success'" clickable hint="Owner ohne aktiven Workspace-Zugriff" @select="emit('kpi', 'inactiveOwner')" />
        <DashboardKpi label="Reviews überfällig" :value="governance.overdueReviews" :tone="governance.overdueReviews > 0 ? 'warning' : 'success'" clickable @select="emit('kpi', 'overdueReviews')" />
        <DashboardKpi label="Leere Views" :value="governance.emptyViews" :tone="governance.emptyViews > 0 ? 'warning' : 'success'" clickable @select="emit('kpi', 'emptyViews')" />
        <DashboardKpi label="Nicht freigegebene Views" :value="governance.notApprovedViews" clickable @select="emit('kpi', 'notApprovedViews')" />
        <DashboardKpi label="Kritische Entitäten" :value="governance.critical" :tone="governance.critical > 0 ? 'danger' : 'success'" clickable @select="emit('kpi', 'criticalEntities')" />
      </div>
    </template>
  </DashboardCard>
</template>

<style scoped>
.score-row {
  display: flex;
  align-items: center;
  gap: 0.875rem;
}
.score-value {
  font-size: 2rem;
  font-weight: 700;
  line-height: 1;
  font-variant-numeric: tabular-nums;
}
.score-meta {
  display: flex;
  flex-direction: column;
  gap: 0.125rem;
}
.score-title {
  font-size: 0.75rem;
  color: var(--text-secondary);
}
.dist {
  display: flex;
  gap: 2px;
  height: 0.625rem;
}
.dist-seg {
  display: block;
  height: 100%;
  border-radius: 3px;
}
.seg-good {
  background: var(--success);
}
.seg-attention {
  background: var(--warning);
}
.seg-critical {
  background: var(--danger);
}
.dist-legend {
  list-style: none;
  display: flex;
  flex-wrap: wrap;
  gap: 0.25rem 0.875rem;
  margin: -0.375rem 0 0;
  padding: 0;
  font-size: 0.75rem;
  color: var(--text-secondary);
}
.dot {
  display: inline-block;
  width: 0.5rem;
  height: 0.5rem;
  border-radius: 50%;
  margin-right: 0.25rem;
}
</style>
