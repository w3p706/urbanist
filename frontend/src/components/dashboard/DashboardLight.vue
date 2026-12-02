<script setup lang="ts">
import { AlertTriangle, CheckCircle2, MinusCircle, XCircle } from 'lucide-vue-next'
import type { DashboardTrafficLight } from '@/types/models'
import { TRAFFIC_LIGHT_LABELS } from '@/utils/dashboardLabels'

/** Traffic light with icon and text: the state is never colour alone. */
defineProps<{ value: DashboardTrafficLight; compact?: boolean }>()
</script>

<template>
  <span class="dash-light" :class="`light-${value}`" :title="TRAFFIC_LIGHT_LABELS[value]">
    <CheckCircle2 v-if="value === 'green'" :size="14" aria-hidden="true" />
    <AlertTriangle v-else-if="value === 'yellow'" :size="14" aria-hidden="true" />
    <XCircle v-else-if="value === 'red'" :size="14" aria-hidden="true" />
    <MinusCircle v-else :size="14" aria-hidden="true" />
    <span :class="{ 'sr-only': compact }">{{ TRAFFIC_LIGHT_LABELS[value] }}</span>
  </span>
</template>

<style scoped>
.dash-light {
  display: inline-flex;
  align-items: center;
  gap: 0.25rem;
  font-size: 0.75rem;
  font-weight: 550;
  white-space: nowrap;
}
.dash-light {
  color: var(--text-secondary);
}
.light-green svg {
  color: var(--success);
}
.light-yellow svg {
  color: var(--warning);
}
.light-red svg {
  color: var(--danger);
}
.light-none svg {
  color: var(--text-muted);
}
.sr-only {
  position: absolute;
  width: 1px;
  height: 1px;
  overflow: hidden;
  clip: rect(0 0 0 0);
  white-space: nowrap;
}
</style>
