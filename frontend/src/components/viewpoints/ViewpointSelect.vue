<script setup lang="ts">
import { computed } from 'vue'
import { Eye } from 'lucide-vue-next'
import { VIEWPOINT_CATEGORIES } from './viewpointLabels'
import type { ViewpointDto } from '@/types/models'

const props = defineProps<{
  id: string
  viewpoints: ViewpointDto[]
  modelValue: string
  disabled?: boolean
  /** Shows the deviation switch below the selection when given (only where the canvas is visible). */
  highlight?: boolean
}>()
const emit = defineEmits<{ 'update:modelValue': [id: string]; 'update:highlight': [value: boolean]; browse: [] }>()
const groups = computed(() => Object.entries(VIEWPOINT_CATEGORIES)
  .map(([key, label]) => ({ label, items: props.viewpoints.filter((item) => item.category === key) }))
  .filter((group) => group.items.length))
const selected = computed(() => props.viewpoints.find((item) => item.id === props.modelValue))
</script>

<template>
  <div class="form-group">
    <label class="form-label" :for="id">Viewpoint</label>
    <div class="viewpoint-row">
      <select :id="id" class="form-select" :value="modelValue" :disabled="disabled"
        @change="emit('update:modelValue', ($event.target as HTMLSelectElement).value)">
        <option value="">Ohne Viewpoint</option>
        <optgroup v-for="group in groups" :key="group.label" :label="group.label">
          <option v-for="item in group.items" :key="item.id" :value="item.id">
            {{ item.name }}
          </option>
        </optgroup>
      </select>
      <button type="button" class="icon-btn viewpoint-browse" title="Viewpoints ansehen" aria-label="Viewpoints ansehen"
        @click="emit('browse')">
        <Eye :size="15" />
      </button>
    </div>
    <div v-if="selected" class="viewpoint-info">
      <div v-if="selected.stakeholders">Zielgruppe: {{ selected.stakeholders }}</div>
      <div v-if="selected.concerns">Anliegen: {{ selected.concerns }}</div>
    </div>
    <label v-if="selected && highlight !== undefined" class="viewpoint-highlight">
      <input type="checkbox" :checked="highlight" @change="emit('update:highlight', ($event.target as HTMLInputElement).checked)" />
      <span>
        Abweichungen hervorheben
        <small>Elemente, die der Viewpoint nicht vorsieht, werden auf der Zeichenfläche orange markiert.</small>
      </span>
    </label>
  </div>
</template>

<style scoped>
.viewpoint-info { color: var(--text-secondary); font-size: 0.85rem; margin: 5px 0; }
.viewpoint-highlight { display: flex; align-items: flex-start; gap: 8px; margin-top: 8px; font-size: 0.9rem; color: var(--text-primary); cursor: pointer; }
.viewpoint-highlight input { margin-top: 3px; flex-shrink: 0; accent-color: var(--accent); }
.viewpoint-highlight small { display: block; margin-top: 1px; color: var(--text-secondary); font-size: 0.8rem; }
.viewpoint-row { display: flex; align-items: center; gap: 6px; }
.viewpoint-row .form-select { flex: 1; min-width: 0; }
.viewpoint-browse { flex-shrink: 0; width: 36px; height: 36px; border-color: var(--border-strong); background: var(--bg-surface); }
</style>
