<script setup lang="ts">
import { computed } from 'vue'
import { QUALITY_LEVEL_LABELS, type QualityLevel } from '@/types/models'

const props = withDefaults(
  defineProps<{
    score: number
    level: QualityLevel
    showLabel?: boolean
  }>(),
  { showLabel: false },
)

const clamped = computed(() => Math.max(0, Math.min(100, Math.round(props.score))))
</script>

<template>
  <div
    class="quality-score"
    :class="`level-${level}`"
    :title="`Qualität ${clamped} % – ${QUALITY_LEVEL_LABELS[level]}`"
  >
    <span class="dot" aria-hidden="true" />
    <div class="bar" role="meter" :aria-valuenow="clamped" aria-valuemin="0" aria-valuemax="100">
      <div class="fill" :style="{ width: `${clamped}%` }" />
    </div>
    <span class="pct">{{ clamped }} %</span>
    <span v-if="showLabel" class="lbl">{{ QUALITY_LEVEL_LABELS[level] }}</span>
  </div>
</template>

<style scoped>
.quality-score {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  min-width: 120px;
  font-size: 12px;
  font-variant-numeric: tabular-nums;
}

.dot {
  width: 8px;
  height: 8px;
  border-radius: 50%;
  flex-shrink: 0;
}

.bar {
  flex: 1;
  min-width: 50px;
  height: 6px;
  border-radius: 999px;
  background: var(--bg-hover);
  overflow: hidden;
}

.fill {
  height: 100%;
  border-radius: 999px;
  transition: width 0.25s ease;
}

.pct {
  font-weight: 600;
  color: var(--text-primary);
  min-width: 38px;
  text-align: right;
}

.lbl {
  color: var(--text-secondary);
}

.level-Good .dot,
.level-Good .fill {
  background: var(--success);
}

.level-NeedsAttention .dot,
.level-NeedsAttention .fill {
  background: var(--warning);
}

.level-Critical .dot,
.level-Critical .fill {
  background: var(--danger);
}
</style>
