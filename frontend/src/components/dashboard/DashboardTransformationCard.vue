<script setup lang="ts">
import { computed } from 'vue'
import { Route } from 'lucide-vue-next'
import DashboardCard from './DashboardCard.vue'
import AskAiButton from '@/components/ui/AskAiButton.vue'
import DashboardKpi from './DashboardKpi.vue'
import type { DashboardTransformationDto } from '@/types/models'
import type { DashboardKpiKey } from '@/utils/dashboardLinks'

/** Card "Transformation": synchronization points, successions and exceptions. */
const props = defineProps<{ transformation: DashboardTransformationDto }>()
const emit = defineEmits<{ kpi: [key: DashboardKpiKey] }>()

const sp = computed(() => props.transformation.syncPoints)
const progress = computed(() => (sp.value.criteriaTotal === 0 ? 0 : Math.round((100 * sp.value.criteriaFulfilled) / sp.value.criteriaTotal)))
const successions = computed(() => props.transformation.successions)
const exceptions = computed(() => props.transformation.exceptions)
</script>

<template>
  <DashboardCard title="Transformation" :icon="Route">
    <template #actions>
      <AskAiButton
        label="Transformation"
        prompt="Wo hakt es bei der Transformation (Synchronisationspunkte, Ablösungen, Ausnahmen) und was ist am dringendsten?"
        :focus="{ source: 'dashboard-card', label: 'Transformation' }"
      />
    </template>
    <div>
      <h3 class="dash-sub-title">Synchronisationspunkte</h3>
      <p v-if="sp.total === 0" class="dash-empty">Keine Synchronisationspunkte im gewählten Bereich.</p>
      <template v-else>
        <div class="progress-row">
          <div class="progress" role="progressbar" :aria-valuenow="progress" aria-valuemin="0" aria-valuemax="100" aria-label="Erfüllte Abnahmekriterien">
            <span class="progress-fill" :style="{ width: `${progress}%` }" />
          </div>
          <span class="progress-text">{{ sp.criteriaFulfilled }} von {{ sp.criteriaTotal }} Abnahmekriterien erfüllt</span>
        </div>
        <div class="dash-kpi-grid">
          <DashboardKpi label="Überfällig" :value="sp.overdue" :tone="sp.overdue > 0 ? 'danger' : 'success'" clickable hint="Zieldatum überschritten, Abnahmekriterien offen" @select="emit('kpi', 'syncOverdue')" />
          <DashboardKpi label="Mit offenen Kriterien" :value="sp.open" :tone="sp.open > 0 ? 'warning' : 'success'" clickable @select="emit('kpi', 'syncOpen')" />
          <DashboardKpi label="Gesamt" :value="sp.total" />
        </div>
      </template>
    </div>

    <div>
      <h3 class="dash-sub-title">Ablösungen</h3>
      <div class="dash-kpi-grid">
        <DashboardKpi label="Wird abgelöst" :value="successions.replaced" clickable @select="emit('kpi', 'successionReplaced')" />
        <DashboardKpi label="Terminlücken" :value="successions.gaps" :tone="successions.gaps > 0 ? 'danger' : 'success'" clickable hint="Der Nachfolger geht erst nach der Ausserbetriebnahme des Vorgängers live" @select="emit('kpi', 'successionGaps')" />
        <DashboardKpi label="Nachfolge offen" :value="successions.openSuccession" :tone="successions.openSuccession > 0 ? 'warning' : 'success'" clickable @select="emit('kpi', 'successionOpen')" />
        <DashboardKpi label="Ersatzlos" :value="successions.withoutSuccessor" clickable @select="emit('kpi', 'successionWithout')" />
      </div>
      <p v-if="successions.incompleteDates > 0" class="dash-muted note">
        Bei {{ successions.incompleteDates }} Ablösungen fehlen Termine für die Lückenprüfung.
      </p>
    </div>

    <div>
      <h3 class="dash-sub-title">Ausnahmen</h3>
      <div class="dash-kpi-grid">
        <DashboardKpi label="Abgelaufen" :value="exceptions.expired" :tone="exceptions.expired > 0 ? 'danger' : 'success'" clickable @select="emit('kpi', 'exceptionsExpired')" />
        <DashboardKpi label="Läuft in 90 Tagen ab" :value="exceptions.expiringSoon" :tone="exceptions.expiringSoon > 0 ? 'warning' : 'success'" clickable @select="emit('kpi', 'exceptionsExpiring')" />
        <DashboardKpi label="Offen gesamt" :value="exceptions.open" />
      </div>
    </div>
  </DashboardCard>
</template>

<style scoped>
.progress-row {
  display: flex;
  flex-direction: column;
  gap: 0.25rem;
  margin-bottom: 0.5rem;
}
.progress {
  height: 0.5rem;
  background: var(--bg-hover);
  border-radius: 999px;
  overflow: hidden;
}
.progress-fill {
  display: block;
  height: 100%;
  background: var(--accent);
  border-radius: 999px;
}
.progress-text {
  font-size: 0.75rem;
  color: var(--text-secondary);
}
.note {
  margin-top: 0.5rem;
}
</style>
