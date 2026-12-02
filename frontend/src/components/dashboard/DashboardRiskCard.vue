<script setup lang="ts">
import { computed } from 'vue'
import { ShieldAlert } from 'lucide-vue-next'
import DashboardCard from './DashboardCard.vue'
import AskAiButton from '@/components/ui/AskAiButton.vue'
import DashboardKpi from './DashboardKpi.vue'
import type { DashboardRiskDto } from '@/types/models'
import type { DashboardKpiKey } from '@/utils/dashboardLinks'

/** Card "Risiken": single points of failure with their SLA budget, support ends and the rules of the consistency check. */
const props = defineProps<{ risk: DashboardRiskDto }>()
const emit = defineEmits<{
  kpi: [key: DashboardKpiKey]
  rule: [ruleId: string]
}>()

const topRules = computed(() => props.risk.rules.slice(0, 5))
const slaHint = computed(() =>
  props.risk.spofWithSlaCount === 0
    ? 'Keine Single Points of Failure mit hinterlegtem SLA'
    : `Summe des jährlichen Ausfallbudgets von ${props.risk.spofWithSlaCount} Single Points of Failure mit SLA`,
)
const slaValue = computed(() =>
  props.risk.spofWithSlaCount === 0 ? '–' : `${new Intl.NumberFormat('de-CH', { maximumFractionDigits: 1 }).format(props.risk.slaDowntimeBudgetHours)} h`,
)
</script>

<template>
  <DashboardCard title="Risiken" :icon="ShieldAlert">
    <template #actions>
      <AskAiButton
        label="Risiken"
        prompt="Welche Risiken (Single Points of Failure, Support-Ende, Konsistenz) sind am kritischsten und was empfiehlst du?"
        :focus="{ source: 'dashboard-card', label: 'Risiken' }"
      />
    </template>
    <div class="dash-kpi-grid">
      <DashboardKpi label="Single Points of Failure" :value="risk.spofCount" :tone="risk.spofCount > 0 ? 'danger' : 'success'" clickable hint="Auswirkung im Modell öffnen" @select="emit('kpi', 'spof')" />
      <DashboardKpi label="Ausfallbudget mit SLA" :value="slaValue" :hint="slaHint" />
      <DashboardKpi label="Support abgelaufen" :value="risk.techSupportExpired" :tone="risk.techSupportExpired > 0 ? 'danger' : 'success'" clickable @select="emit('kpi', 'techExpired')" />
      <DashboardKpi label="Support endet bald" :value="risk.techSupportExpiringSoon" :tone="risk.techSupportExpiringSoon > 0 ? 'warning' : 'success'" clickable @select="emit('kpi', 'techExpiring')" />
      <DashboardKpi label="Fehler im Konsistenz-Check" :value="risk.consistencyErrors" :tone="risk.consistencyErrors > 0 ? 'danger' : 'success'" clickable @select="emit('kpi', 'consistencyErrors')" />
      <DashboardKpi label="Warnungen" :value="risk.consistencyWarnings" :tone="risk.consistencyWarnings > 0 ? 'warning' : 'success'" clickable @select="emit('kpi', 'consistencyWarnings')" />
    </div>

    <div>
      <h3 class="dash-sub-title">Häufigste Befunde nach Regel</h3>
      <p v-if="topRules.length === 0" class="dash-empty">Keine Befunde in den Regeln des Konsistenz-Checks.</p>
      <ul v-else class="rule-list">
        <li v-for="rule in topRules" :key="rule.ruleId">
          <button type="button" class="rule-row" @click="emit('rule', rule.ruleId)">
            <span class="rule-title">{{ rule.title }}</span>
            <span class="rule-meta">
              <span v-if="rule.errorCount > 0" class="rule-pill error">{{ rule.errorCount }} Fehler</span>
              <span v-if="rule.warningCount > 0" class="rule-pill warning">{{ rule.warningCount }} Warnungen</span>
              <span class="rule-ws">{{ rule.workspacesAffected }} {{ rule.workspacesAffected === 1 ? 'Workspace' : 'Workspaces' }}</span>
            </span>
          </button>
        </li>
      </ul>
    </div>
  </DashboardCard>
</template>

<style scoped>
.rule-list {
  list-style: none;
  margin: 0;
  padding: 0;
  display: flex;
  flex-direction: column;
  gap: 0.25rem;
}
.rule-row {
  width: 100%;
  display: flex;
  flex-direction: column;
  gap: 0.125rem;
  padding: 0.5rem 0.625rem;
  text-align: left;
  font: inherit;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  cursor: pointer;
  color: var(--text-primary);
}
.rule-row:hover {
  background: var(--bg-hover);
}
.rule-row:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 1px;
}
.rule-title {
  font-size: 0.8125rem;
  font-weight: 600;
}
.rule-meta {
  display: flex;
  flex-wrap: wrap;
  gap: 0.375rem;
  align-items: center;
  font-size: 0.75rem;
  color: var(--text-secondary);
}
.rule-pill {
  padding: 0 0.375rem;
  border-radius: 999px;
  font-weight: 600;
}
.rule-pill.error {
  background: var(--danger-soft);
  color: var(--text-primary);
}
.rule-pill.warning {
  background: var(--warning-soft);
  color: var(--text-primary);
}
</style>
