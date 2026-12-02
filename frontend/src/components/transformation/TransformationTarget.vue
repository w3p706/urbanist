<script setup lang="ts">
import { defineAsyncComponent } from 'vue'
import TransformationFilterControls from '@/components/transformation/TransformationFilterControls.vue'
import { useTransformationState } from '@/composables/useTransformationState'
import type { TargetMode } from '@/utils/transformation'

/** Tab "Zielbild" (REQ-IA-06 TR-20 … TR-23): matrix of applications × plateaus and comparison of two plateaus. */
const TransformationTargetMatrix = defineAsyncComponent(() => import('@/components/transformation/TransformationTargetMatrix.vue'))
const TransformationPlateauCompare = defineAsyncComponent(() => import('@/components/transformation/TransformationPlateauCompare.vue'))

const { state, update } = useTransformationState()

const modes: Array<{ key: TargetMode; label: string }> = [
  { key: 'matrix', label: 'Matrix' },
  { key: 'compare', label: 'Vergleich' },
]
</script>

<template>
  <section class="target" aria-label="Zielbild">
    <div class="tg-toolbar">
      <div class="seg" role="group" aria-label="Darstellung">
        <button
          v-for="m in modes"
          :key="m.key"
          type="button"
          class="seg-btn"
          :class="{ active: state.mode === m.key }"
          :aria-pressed="state.mode === m.key"
          @click="update({ mode: m.key })"
        >
          {{ m.label }}
        </button>
      </div>
      <TransformationFilterControls v-if="state.mode === 'matrix'" :show="['focus', 'perspective', 'search']" />
    </div>
    <TransformationTargetMatrix v-if="state.mode === 'matrix'" />
    <TransformationPlateauCompare v-else />
  </section>
</template>

<style scoped>
.target {
  flex: 1;
  min-height: 0;
  min-width: 0;
  display: flex;
  flex-direction: column;
}

.tg-toolbar {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 8px 16px;
  padding: 10px 20px;
  background: var(--bg-surface);
  border-bottom: 1px solid var(--border);
  flex-shrink: 0;
}

.seg {
  display: inline-flex;
  border: 1px solid var(--border-strong);
  border-radius: var(--radius-sm);
  overflow: hidden;
}

.seg-btn {
  border: none;
  background: var(--bg-surface);
  color: var(--text-secondary);
  font: inherit;
  font-size: 12px;
  font-weight: 600;
  padding: 5px 12px;
  cursor: pointer;
}

.seg-btn + .seg-btn {
  border-left: 1px solid var(--border-strong);
}

.seg-btn.active {
  background: var(--accent-soft);
  color: var(--accent);
}

.seg-btn:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: -2px;
}
</style>
