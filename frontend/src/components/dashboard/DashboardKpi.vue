<script setup lang="ts">
import { computed } from 'vue'
import { AlertTriangle, CheckCircle2, ChevronRight } from 'lucide-vue-next'

/**
 * One number of the tenant overview. Clickable tiles are buttons that lead into the workspace area behind the number.
 * The tone is never conveyed by colour alone: warning and critical tiles carry an icon, success a check mark.
 */
const props = withDefaults(
  defineProps<{
    label: string
    value: number | string
    tone?: 'neutral' | 'warning' | 'danger' | 'success'
    hint?: string
    /** Clickable only if there is something behind the number. */
    clickable?: boolean
  }>(),
  { tone: 'neutral', hint: undefined, clickable: false },
)

const emit = defineEmits<{ select: [] }>()

const isActive = computed(() => props.clickable && Number(props.value) !== 0)
const toneLabel = computed(() =>
  props.tone === 'danger' ? 'kritisch' : props.tone === 'warning' ? 'Warnung' : props.tone === 'success' ? 'in Ordnung' : '',
)
</script>

<template>
  <component
    :is="isActive ? 'button' : 'div'"
    class="dash-kpi"
    :class="[`tone-${tone}`, { clickable: isActive, 'is-text': typeof value === 'string' }]"
    :type="isActive ? 'button' : undefined"
    :title="hint"
    :aria-label="`${label}: ${value}${toneLabel ? ', ' + toneLabel : ''}`"
    @click="isActive && emit('select')"
  >
    <span class="dash-kpi-label">
      <AlertTriangle v-if="tone === 'danger' || tone === 'warning'" :size="12" aria-hidden="true" />
      <CheckCircle2 v-else-if="tone === 'success'" :size="12" aria-hidden="true" />
      {{ label }}
    </span>
    <span class="dash-kpi-value">{{ value }}</span>
    <ChevronRight v-if="isActive" :size="14" class="dash-kpi-go" aria-hidden="true" />
  </component>
</template>

<style scoped>
.dash-kpi {
  position: relative;
  display: flex;
  flex-direction: column;
  gap: 0.125rem;
  padding: 0.5rem 0.625rem;
  text-align: left;
  font: inherit;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  border-left-width: 3px;
  border-radius: var(--radius-md);
  color: var(--text-primary);
}
.dash-kpi.clickable {
  cursor: pointer;
  padding-right: 1.5rem;
}
.dash-kpi.clickable:hover {
  background: var(--bg-hover);
  border-color: var(--border-strong);
}
.dash-kpi.clickable:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 1px;
}
.tone-danger {
  border-left-color: var(--danger);
}
.tone-warning {
  border-left-color: var(--warning);
}
.tone-success {
  border-left-color: var(--success);
}
.dash-kpi-label {
  display: inline-flex;
  align-items: center;
  gap: 0.25rem;
  font-size: 0.75rem;
  color: var(--text-secondary);
  line-height: 1.25;
}
.dash-kpi-value {
  font-size: 1.375rem;
  font-weight: 700;
  line-height: 1.2;
  font-variant-numeric: tabular-nums;
}
.dash-kpi.is-text .dash-kpi-value {
  font-size: 1.0625rem;
}
.dash-kpi-go {
  position: absolute;
  right: 0.5rem;
  top: 50%;
  transform: translateY(-50%);
  color: var(--text-muted);
}
</style>

<style>
@media print {
  .dash-kpi .dash-kpi-go {
    display: none;
  }
}
</style>
