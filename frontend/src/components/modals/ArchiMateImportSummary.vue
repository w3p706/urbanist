<script setup lang="ts">
import { computed } from 'vue'
import type { ArchiMateImportMode, ArchiMateImportResultDto } from '@/types/models'

const props = defineProps<{
  result: ArchiMateImportResultDto
  mode: ArchiMateImportMode
  isPreview?: boolean
  compact?: boolean
}>()

interface CounterCard {
  label: string
  value: number
}

const cards = computed<CounterCard[]>(() => {
  const r = props.result
  if (props.mode === 'merge') {
    return [
      { label: 'Elemente neu', value: r.elementsImported },
      { label: 'Elemente übernommen', value: r.elementsMatched },
      { label: 'Elemente aktualisiert', value: r.elementsUpdated },
      { label: 'Beziehungen neu', value: r.relationshipsImported },
      { label: 'Beziehungen übernommen', value: r.relationshipsMatched },
      { label: 'Views neu', value: r.viewsImported },
      { label: 'Views aktualisiert', value: r.viewsUpdated },
      { label: 'Packages neu', value: r.packagesImported },
      { label: 'Packages wiederverwendet', value: r.packagesReused },
      { label: 'Darstellungen', value: r.nodesImported },
      { label: 'Beziehungsdarstellungen', value: r.edgesImported },
    ]
  }
  return [
    { label: 'Modelle', value: r.modelRootsImported },
    { label: 'Packages', value: r.packagesImported },
    { label: 'Elemente', value: r.elementsImported },
    { label: 'Beziehungen', value: r.relationshipsImported },
    { label: 'Views', value: r.viewsImported },
    { label: 'Darstellungen', value: r.nodesImported },
    { label: 'Beziehungsdarstellungen', value: r.edgesImported },
  ]
})

const skippedSummary = computed(() => {
  const r = props.result
  const parts: string[] = []
  if (r.skippedElements > 0) {
    parts.push(`${r.skippedElements} ${r.skippedElements === 1 ? 'Element' : 'Elemente'}`)
  }
  if (r.skippedRelationships > 0) {
    parts.push(`${r.skippedRelationships} ${r.skippedRelationships === 1 ? 'Beziehung' : 'Beziehungen'}`)
  }
  if (r.skippedViews > 0) {
    parts.push(`${r.skippedViews} ${r.skippedViews === 1 ? 'View' : 'Views'}`)
  }
  if (r.skippedNodes > 0) {
    parts.push(`${r.skippedNodes} ${r.skippedNodes === 1 ? 'Darstellung' : 'Darstellungen'}`)
  }
  if (r.skippedEdges > 0) {
    parts.push(`${r.skippedEdges} ${r.skippedEdges === 1 ? 'Beziehungsdarstellung' : 'Beziehungsdarstellungen'}`)
  }
  return parts
})
</script>

<template>
  <div class="summary-wrap" :class="{ 'is-preview': isPreview, 'is-compact': compact }">
    <div class="counts-grid">
      <div v-for="card in cards" :key="card.label" class="count-card">
        <span class="count-num">{{ card.value }}</span>
        <span class="count-lbl">{{ card.label }}</span>
      </div>
    </div>
    <p v-if="skippedSummary.length > 0" class="skipped-hint">
      Übersprungen: {{ skippedSummary.join(' · ') }}
    </p>
  </div>
</template>

<style scoped>
.counts-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(105px, 1fr));
  gap: 8px;
}

.summary-wrap.is-compact .counts-grid {
  grid-template-columns: repeat(auto-fit, minmax(88px, 1fr));
  gap: 6px;
}

.count-card {
  background: #ffffff;
  border: 1px solid #bbf7d0;
  border-radius: var(--radius-sm);
  padding: 10px 8px;
  text-align: center;
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.summary-wrap.is-preview .count-card {
  border-color: var(--border);
}

.summary-wrap.is-compact .count-card {
  padding: 7px 6px;
}

.count-num {
  font-size: 20px;
  font-weight: 700;
  color: #15803d;
}

.summary-wrap.is-preview .count-num {
  color: var(--text-primary);
}

.summary-wrap.is-compact .count-num {
  font-size: 16px;
}

.count-lbl {
  font-size: 11px;
  color: var(--text-secondary);
}

.skipped-hint {
  margin: 8px 0 0;
  font-size: 12px;
  color: #92400e;
}
</style>
