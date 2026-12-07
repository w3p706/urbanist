<script setup lang="ts">
import { computed, ref } from 'vue'
import { AlertTriangle, ArrowLeft, PanelLeftClose } from 'lucide-vue-next'
import { usePortfolioPreferences } from '@/composables/usePortfolioPreferences'

/**
 * Short list on the left of the portfolio detail pages (REQ-IA-08 PF-41): the elements of the current filtering to
 * switch between them without going back to the list. Collapsing is a personal preference (`detailListCollapsed`).
 */
export interface PortfolioShortListItem {
  elementId: string
  title: string
  alias?: string | null
  /** Small label in front of the title (e.g. the capability level). */
  prefix?: string | null
  /** Small label behind the title (e.g. the number of applications). */
  suffix?: string | number | null
  warn?: boolean
}

const props = defineProps<{
  items: readonly PortfolioShortListItem[]
  activeId: string
  /** Name of the elements in the aria labels, e.g. "Applikationen". */
  label: string
  /** Hidden regardless of the preference (narrow work area). */
  forceCollapsed?: boolean
}>()

const emit = defineEmits<{
  select: [elementId: string]
  back: []
}>()

const prefs = usePortfolioPreferences()
const search = ref('')

const visible = computed(() => {
  const q = search.value.trim().toLowerCase()
  return q ? props.items.filter((i) => `${i.title} ${i.alias ?? ''}`.toLowerCase().includes(q)) : props.items
})
</script>

<template>
  <aside v-if="!prefs.detailListCollapsed && !forceCollapsed" class="short-list" :aria-label="`${label} der aktuellen Filterung`">
    <div class="short-head">
      <button type="button" class="back-link" @click="emit('back')"><ArrowLeft :size="13" /> Liste</button>
      <button
        type="button"
        class="icon-btn"
        title="Kurzliste einklappen"
        aria-label="Kurzliste einklappen"
        @click="prefs.detailListCollapsed = true"
      >
        <PanelLeftClose :size="15" />
      </button>
    </div>
    <input v-model="search" type="search" class="form-input short-search" placeholder="Suchen …" aria-label="Kurzliste durchsuchen" />
    <ul class="short-items" role="listbox" :aria-label="label">
      <li v-for="i in visible" :key="i.elementId" role="option" :aria-selected="i.elementId === activeId">
        <button
          type="button"
          class="short-item"
          :class="{ active: i.elementId === activeId }"
          :title="i.title"
          @click="emit('select', i.elementId)"
        >
          <span v-if="i.prefix" class="short-prefix">{{ i.prefix }}</span>
          <span class="short-title">{{ i.title }}</span>
          <AlertTriangle v-if="i.warn" :size="12" class="short-warn" />
          <span v-if="i.suffix !== null && i.suffix !== undefined" class="short-suffix">{{ i.suffix }}</span>
        </button>
      </li>
      <li v-if="visible.length === 0" class="short-empty">Keine Treffer.</li>
    </ul>
  </aside>
</template>

<style scoped>
.short-list {
  flex: 0 0 240px;
  width: 240px;
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 10px;
  border-right: 1px solid var(--border);
  background: var(--bg-surface);
}

.short-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.back-link {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  padding: 2px 4px;
  border: 0;
  border-radius: var(--radius-sm);
  background: transparent;
  color: var(--text-secondary);
  font: inherit;
  font-size: 12.5px;
  font-weight: 600;
  white-space: nowrap;
  cursor: pointer;
}

.back-link:hover {
  background: var(--bg-hover);
  color: var(--text-primary);
}

.short-search {
  width: 100%;
}

.short-items {
  flex: 1;
  min-height: 0;
  margin: 0;
  padding: 0;
  list-style: none;
  overflow-y: auto;
}

.short-item {
  display: flex;
  align-items: center;
  gap: 6px;
  width: 100%;
  padding: 6px 8px;
  border: 0;
  border-left: 3px solid transparent;
  border-radius: var(--radius-sm);
  background: transparent;
  font: inherit;
  font-size: 12.5px;
  text-align: left;
  cursor: pointer;
}

.short-item:hover {
  background: var(--bg-hover);
}

.short-item.active {
  border-left-color: var(--accent);
  background: var(--accent-soft);
  font-weight: 700;
}

.short-title {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.short-prefix,
.short-suffix {
  flex: none;
  font-size: 10.5px;
  font-variant-numeric: tabular-nums;
  color: var(--text-muted);
}

.short-warn {
  flex: none;
  color: var(--warning);
}

.short-empty {
  padding: 8px;
  font-size: 12px;
  color: var(--text-muted);
}
</style>
