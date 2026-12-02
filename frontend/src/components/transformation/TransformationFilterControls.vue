<script setup lang="ts">
import { Search } from 'lucide-vue-next'
import { useTransformationState } from '@/composables/useTransformationState'
import {
  FOCUS_LABELS,
  PERSPECTIVE_LABELS,
  type Perspective,
  type RoadmapFocus,
} from '@/utils/transformation'

/**
 * Focus, perspective (lanes) and search shared by the tabs "Roadmap" and "Zielbild" (REQ-IA-06 TR-15, TR-16, TR-20).
 * The state lives in the URL.
 */
defineProps<{ show: Array<'focus' | 'perspective' | 'search'> }>()

const { state, update } = useTransformationState()

const focusOptions = Object.keys(FOCUS_LABELS) as RoadmapFocus[]
const perspectiveOptions = Object.keys(PERSPECTIVE_LABELS) as Perspective[]
</script>

<template>
  <div class="tf-controls">
    <label v-if="show.includes('focus')" class="tf-field">
      <span>Fokus</span>
      <select
        class="form-select tf-select"
        :value="state.focus"
        @change="update({ focus: ($event.target as HTMLSelectElement).value as RoadmapFocus })"
      >
        <option v-for="f in focusOptions" :key="f" :value="f">{{ FOCUS_LABELS[f] }}</option>
      </select>
    </label>

    <label v-if="show.includes('perspective')" class="tf-field">
      <span>Perspektive</span>
      <select
        class="form-select tf-select"
        :value="state.perspective"
        @change="update({ perspective: ($event.target as HTMLSelectElement).value as Perspective })"
      >
        <option v-for="p in perspectiveOptions" :key="p" :value="p">{{ PERSPECTIVE_LABELS[p] }}</option>
      </select>
    </label>

    <label v-if="show.includes('search')" class="tf-search">
      <Search :size="13" aria-hidden="true" />
      <input
        class="form-input tf-input"
        type="search"
        placeholder="Name oder Alias …"
        aria-label="Applikationen suchen"
        :value="state.q"
        @input="update({ q: ($event.target as HTMLInputElement).value })"
      />
    </label>
  </div>
</template>

<style scoped>
.tf-controls {
  display: inline-flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 8px 14px;
}

.tf-field {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  font-size: 12px;
  color: var(--text-secondary);
}

.tf-select {
  width: auto;
  padding: 4px 24px 4px 8px;
  font-size: 12px;
}

.tf-search {
  position: relative;
  display: inline-flex;
  align-items: center;
  color: var(--text-muted);
}

.tf-search svg {
  position: absolute;
  left: 8px;
  pointer-events: none;
}

.tf-input {
  width: 190px;
  padding: 4px 8px 4px 26px;
  font-size: 12px;
}
</style>
