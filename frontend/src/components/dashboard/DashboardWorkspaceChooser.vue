<script setup lang="ts">
import { onBeforeUnmount, onMounted } from 'vue'
import { X } from 'lucide-vue-next'
import type { KpiWorkspace } from '@/utils/dashboardLinks'
import { drilldownLocation } from '@/utils/dashboardLinks'

/**
 * A number that spans several workspaces cannot lead into one workspace by itself. This dialog lists the (few)
 * workspaces that have something behind the number, so the click never ends in a dead end.
 */
defineProps<{ title: string; workspaces: KpiWorkspace[]; drilldown: string }>()
const emit = defineEmits<{ close: [] }>()

function onKey(event: KeyboardEvent) {
  if (event.key === 'Escape') emit('close')
}
onMounted(() => document.addEventListener('keydown', onKey))
onBeforeUnmount(() => document.removeEventListener('keydown', onKey))
</script>

<template>
  <div class="chooser-backdrop no-print" @click.self="emit('close')">
    <div class="chooser" role="dialog" aria-modal="true" :aria-label="`Workspace wählen: ${title}`">
      <header class="chooser-head">
        <h2>{{ title }}</h2>
        <button type="button" class="btn btn-ghost" aria-label="Schliessen" @click="emit('close')"><X :size="16" /></button>
      </header>
      <p class="chooser-hint">In welchem Workspace möchtest du das öffnen?</p>
      <ul class="chooser-list">
        <li v-for="ws in workspaces" :key="ws.projectId">
          <router-link :to="drilldownLocation(ws.projectId, drilldown)" class="chooser-row" @click="emit('close')">
            <span>{{ ws.name }}</span>
            <span class="chooser-count">{{ ws.count }}</span>
          </router-link>
        </li>
      </ul>
    </div>
  </div>
</template>

<style scoped>
.chooser-backdrop {
  position: fixed;
  inset: 0;
  z-index: 60;
  display: flex;
  align-items: center;
  justify-content: center;
  background: rgba(24, 28, 32, 0.4);
}
.chooser {
  width: min(26rem, calc(100vw - 2rem));
  max-height: 80vh;
  overflow: auto;
  background: var(--bg-surface);
  border-radius: var(--radius-lg);
  box-shadow: var(--shadow-lg);
  padding: 1rem;
}
.chooser-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
}
.chooser-head h2 {
  margin: 0;
  font-size: 1rem;
}
.chooser-hint {
  margin: 0.25rem 0 0.75rem;
  font-size: 0.8125rem;
  color: var(--text-secondary);
}
.chooser-list {
  list-style: none;
  margin: 0;
  padding: 0;
  display: flex;
  flex-direction: column;
  gap: 0.25rem;
}
.chooser-row {
  display: flex;
  justify-content: space-between;
  gap: 0.75rem;
  padding: 0.5rem 0.75rem;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  color: var(--text-primary);
  text-decoration: none;
  font-size: 0.875rem;
}
.chooser-row:hover {
  background: var(--accent-soft);
  border-color: var(--accent);
}
.chooser-count {
  font-weight: 700;
  font-variant-numeric: tabular-nums;
}
</style>
