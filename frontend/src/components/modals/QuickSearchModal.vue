<script setup lang="ts">
import { computed, nextTick, onMounted, ref, watch } from 'vue'
import {
  Search,
  X,
  Folder,
  LayoutGrid,
  Star,
  CornerDownLeft,
  ExternalLink,
} from 'lucide-vue-next'
import { useRoute } from 'vue-router'
import ArchiMateIcon from '@/components/ArchiMateIcon.vue'
import { useWorkspaceNavigation } from '@/composables/useWorkspaceNavigation'
import { useWorkspaceStore } from '@/stores/workspace'
import { quickSearchAction, resolveArea } from '@/utils/workspaceAreas'
import {
  ELEMENT_TYPE_META,
  VIEW_TYPE_LABELS,
  getElementPalette,
  isArchiMateViewType,
  type ElementType,
  type ViewType,
} from '@/types/models'

type SearchScope = 'all' | 'Element' | 'View' | 'Package'

interface SearchResultItem {
  key: string
  type: 'Element' | 'View' | 'Package'
  id: string
  title: string
  alias?: string
  subtitle: string
  typeLabel: string
  elementType?: ElementType
  viewType?: ViewType
  isDefaultView?: boolean
  firstViewId?: string | null
  viewCount?: number
  score: number
}

const emit = defineEmits<{
  close: []
}>()

const workspace = useWorkspaceStore()
const route = useRoute()
const { openModel } = useWorkspaceNavigation()

const inputRef = ref<HTMLInputElement | null>(null)
const listRef = ref<HTMLElement | null>(null)
const query = ref('')
const scope = ref<SearchScope>('all')
const activeIndex = ref(0)

onMounted(async () => {
  await nextTick()
  inputRef.value?.focus()
})

function scoreTextMatch(text: string, q: string, exactScore: number, prefixScore: number, containsScore: number): number {
  const lower = text.toLowerCase()
  if (lower === q) return exactScore
  if (lower.startsWith(q)) return prefixScore
  if (lower.includes(q)) return containsScore
  return 0
}

const allResults = computed<SearchResultItem[]>(() => {
  const q = query.value.trim().toLowerCase()
  const tokens = q ? q.split(/\s+/).filter(Boolean) : []
  const items: SearchResultItem[] = []

  if (scope.value === 'all' || scope.value === 'Element') {
    for (const el of workspace.elements) {
      const path = workspace.getPackagePathLabel(el.packageId)
      const meta = ELEMENT_TYPE_META[el.elementType]
      const tagText = (el.tags || []).map((t) => `${t.key} ${t.value}`).join(' ')
      const haystack = `${el.title} ${el.alias || ''} ${meta.label} ${path} ${el.description || ''} ${tagText}`.toLowerCase()

      let score = 20
      if (tokens.length > 0) {
        if (!tokens.every((tok) => haystack.includes(tok))) continue
        score =
          Math.max(
            scoreTextMatch(el.title, q, 120, 95, 70),
            el.alias ? scoreTextMatch(el.alias, q, 115, 90, 65) : 0,
            scoreTextMatch(meta.label, q, 55, 45, 35),
            scoreTextMatch(path, q, 40, 35, 25),
          ) || 20
      }

      const viewsWithEl = workspace.getViewsForElement(el.id)
      items.push({
        key: `Element:${el.id}`,
        type: 'Element',
        id: el.id,
        title: el.title,
        alias: el.alias || undefined,
        subtitle: path,
        typeLabel: meta.label,
        elementType: el.elementType,
        firstViewId: viewsWithEl[0]?.id ?? null,
        viewCount: viewsWithEl.length,
        score,
      })
    }
  }

  if (scope.value === 'all' || scope.value === 'View') {
    for (const view of workspace.views) {
      const path = workspace.getPackagePathLabel(view.packageId)
      const typeLabel = VIEW_TYPE_LABELS[view.viewType]
      const haystack = `${view.name} ${typeLabel} ${path} ${view.description || ''}`.toLowerCase()

      let score = 25
      if (tokens.length > 0) {
        if (!tokens.every((tok) => haystack.includes(tok))) continue
        score =
          Math.max(
            scoreTextMatch(view.name, q, 125, 100, 75),
            scoreTextMatch(typeLabel, q, 55, 45, 35),
            scoreTextMatch(path, q, 40, 35, 25),
          ) || 20
      }

      items.push({
        key: `View:${view.id}`,
        type: 'View',
        id: view.id,
        title: view.name,
        subtitle: path,
        typeLabel,
        viewType: view.viewType,
        isDefaultView: workspace.project?.defaultViewId === view.id,
        score,
      })
    }
  }

  if (scope.value === 'all' || scope.value === 'Package') {
    for (const pkg of workspace.packages) {
      const path = workspace.getPackagePathLabel(pkg.id)
      const haystack = `${pkg.name} ${path} ${pkg.description || ''}`.toLowerCase()

      let score = 15
      if (tokens.length > 0) {
        if (!tokens.every((tok) => haystack.includes(tok))) continue
        score =
          Math.max(
            scoreTextMatch(pkg.name, q, 110, 88, 62),
            scoreTextMatch(path, q, 45, 35, 25),
          ) || 15
      }

      items.push({
        key: `Package:${pkg.id}`,
        type: 'Package',
        id: pkg.id,
        title: pkg.name,
        subtitle: path,
        typeLabel: 'Package',
        score,
      })
    }
  }

  return items.sort((a, b) => b.score - a.score || a.title.localeCompare(b.title))
})

const visibleResults = computed(() => allResults.value.slice(0, 60))

watch([query, scope], () => {
  activeIndex.value = 0
})

watch(activeIndex, async (idx) => {
  await nextTick()
  const el = listRef.value?.querySelector(`[data-result-idx="${idx}"]`)
  if (el instanceof HTMLElement) {
    el.scrollIntoView({ block: 'nearest' })
  }
})

function onKeydown(event: KeyboardEvent) {
  if (event.key === 'Escape') {
    event.preventDefault()
    emit('close')
    return
  }
  const len = visibleResults.value.length
  if (len === 0) return

  if (event.key === 'ArrowDown') {
    event.preventDefault()
    activeIndex.value = (activeIndex.value + 1) % len
  } else if (event.key === 'ArrowUp') {
    event.preventDefault()
    activeIndex.value = (activeIndex.value - 1 + len) % len
  } else if (event.key === 'Enter') {
    event.preventDefault()
    const item = visibleResults.value[activeIndex.value]
    if (item) {
      void selectItem(item)
    }
  }
}

async function selectItem(item: SearchResultItem) {
  // BN-32: outside the model an element is only selected (context panel); views and packages open the model.
  const action = quickSearchAction(item.type, resolveArea(route.meta))
  if (item.type === 'Element') {
    workspace.selectElement(item.id)
    if (action.revealInTree) workspace.revealInTree('Element', item.id)
  } else if (item.type === 'View') {
    await workspace.setActiveView(item.id)
    workspace.clearSelection()
    workspace.revealInTree('View', item.id)
  } else if (item.type === 'Package') {
    workspace.revealInTree('Package', item.id)
  }
  if (action.switchToModel) openModel()
  emit('close')
}

async function jumpToElementView(item: SearchResultItem) {
  if (item.type !== 'Element' || !item.firstViewId) return
  const action = quickSearchAction('Element', resolveArea(route.meta), { showInView: true })
  await workspace.jumpToElementInView(item.firstViewId, item.id)
  workspace.revealInTree('Element', item.id)
  if (action.switchToModel) openModel()
  emit('close')
}
</script>

<template>
  <div
    class="spotlight-backdrop"
    role="dialog"
    aria-modal="true"
    aria-label="Schnellsuche im Modell-Baum"
    @click.self="emit('close')"
    @keydown="onKeydown"
  >
    <div class="spotlight-card">
      <div class="spotlight-input-row">
        <Search :size="18" class="spotlight-search-icon" />
        <input
          ref="inputRef"
          v-model="query"
          type="text"
          class="spotlight-input"
          placeholder="Elemente, Views oder Packages im Baum suchen …"
          autocomplete="off"
          spellcheck="false"
        />
        <button
          v-if="query"
          type="button"
          class="spotlight-clear-btn"
          title="Suche leeren"
          @click="
            query = '';
            inputRef?.focus()
          "
        >
          <X :size="15" />
        </button>
        <kbd class="spotlight-esc">ESC</kbd>
      </div>

      <div class="spotlight-filters">
        <button
          type="button"
          class="filter-pill"
          :class="{ active: scope === 'all' }"
          @click="scope = 'all'"
        >
          Alle
        </button>
        <button
          type="button"
          class="filter-pill"
          :class="{ active: scope === 'Element' }"
          @click="scope = 'Element'"
        >
          Elemente ({{ workspace.elements.length }})
        </button>
        <button
          type="button"
          class="filter-pill"
          :class="{ active: scope === 'View' }"
          @click="scope = 'View'"
        >
          Views ({{ workspace.views.length }})
        </button>
        <button
          type="button"
          class="filter-pill"
          :class="{ active: scope === 'Package' }"
          @click="scope = 'Package'"
        >
          Packages ({{ workspace.packages.length }})
        </button>
        <span class="result-counter">
          {{ allResults.length }} Treffer
        </span>
      </div>

      <div ref="listRef" class="spotlight-results">
        <div v-if="visibleResults.length === 0" class="spotlight-empty">
          Keine Treffer für „{{ query }}“ gefunden.
        </div>

        <div
          v-for="(item, idx) in visibleResults"
          :key="item.key"
          :data-result-idx="idx"
          class="spotlight-row"
          :class="{ active: idx === activeIndex }"
          @mouseenter="activeIndex = idx"
          @click="selectItem(item)"
        >
          <!-- Icon -->
          <span
            v-if="item.type === 'Element' && item.elementType"
            class="res-el-chip"
            :style="{
              background: getElementPalette(item.elementType).header,
              color: getElementPalette(item.elementType).text,
              borderColor: getElementPalette(item.elementType).border,
            }"
          >
            <ArchiMateIcon :type="item.elementType" :size="14" />
          </span>
          <span
            v-else-if="item.type === 'View'"
            class="res-icon-box"
            :class="item.viewType && isArchiMateViewType(item.viewType) ? 'is-archi' : 'is-uml'"
          >
            <LayoutGrid :size="14" />
          </span>
          <span v-else class="res-icon-box is-folder">
            <Folder :size="14" />
          </span>

          <!-- Label & Path -->
          <div class="res-main">
            <div class="res-title-line">
              <span class="res-title">{{ item.title }}</span>
              <span v-if="item.alias" class="res-alias">{{ item.alias }}</span>
              <Star
                v-if="item.isDefaultView"
                :size="11"
                fill="currentColor"
                class="res-default-star"
                title="Standard-View"
              />
            </div>
            <div class="res-path">{{ item.subtitle }}</div>
          </div>

          <!-- Quick Jump to View for Elements -->
          <button
            v-if="item.type === 'Element' && item.firstViewId"
            type="button"
            class="res-jump-btn"
            title="Element in View öffnen und im Baum anzeigen"
            @click.stop="jumpToElementView(item)"
          >
            <ExternalLink :size="11" />
            View
          </button>

          <!-- Type pill -->
          <span class="res-type-badge">{{ item.typeLabel }}</span>
          <CornerDownLeft v-if="idx === activeIndex" :size="13" class="res-enter-icon" />
        </div>
      </div>

      <div class="spotlight-footer">
        <span><kbd>↑</kbd><kbd>↓</kbd> Navigieren</span>
        <span><kbd>↵</kbd> Im Baum anzeigen</span>
        <span><kbd>⌘K</kbd> / <kbd>⌘Space</kbd> Schnellsuche</span>
      </div>
    </div>
  </div>
</template>

<style scoped>
.spotlight-backdrop {
  position: fixed;
  inset: 0;
  z-index: 1200;
  background: rgba(15, 23, 42, 0.36);
  backdrop-filter: blur(4px);
  display: flex;
  justify-content: center;
  align-items: flex-start;
  padding: 12vh 16px 24px;
}

.spotlight-card {
  width: 100%;
  max-width: 620px;
  background: var(--bg-surface, #ffffff);
  border: 1px solid rgba(15, 23, 42, 0.14);
  border-radius: 14px;
  box-shadow: 0 24px 64px rgba(15, 23, 42, 0.24), 0 4px 16px rgba(15, 23, 42, 0.1);
  overflow: hidden;
  display: flex;
  flex-direction: column;
  max-height: 70vh;
}

.spotlight-input-row {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 14px 16px;
  border-bottom: 1px solid var(--border);
}

.spotlight-search-icon {
  color: var(--accent);
  flex-shrink: 0;
}

.spotlight-input {
  flex: 1;
  border: none;
  background: transparent;
  font-size: 15.5px;
  font-weight: 500;
  color: var(--text-primary);
  outline: none;
  min-width: 0;
}

.spotlight-input::placeholder {
  color: var(--text-muted);
  font-weight: 400;
}

.spotlight-clear-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 24px;
  height: 24px;
  border: none;
  border-radius: 6px;
  background: transparent;
  color: var(--text-muted);
  cursor: pointer;
}

.spotlight-clear-btn:hover {
  background: var(--bg-hover);
  color: var(--text-primary);
}

.spotlight-esc {
  padding: 2px 6px;
  border-radius: 5px;
  border: 1px solid var(--border-strong);
  background: var(--bg-subtle);
  font-family: var(--font-mono);
  font-size: 10.5px;
  color: var(--text-muted);
}

.spotlight-filters {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 8px 14px;
  border-bottom: 1px solid var(--border);
  background: var(--bg-subtle);
  flex-wrap: wrap;
}

.filter-pill {
  border: 1px solid var(--border);
  background: var(--bg-surface);
  color: var(--text-secondary);
  font-size: 11.5px;
  font-weight: 600;
  padding: 3px 9px;
  border-radius: 999px;
  cursor: pointer;
  transition: all 0.12s ease;
}

.filter-pill:hover {
  border-color: var(--accent);
  color: var(--text-primary);
}

.filter-pill.active {
  background: var(--accent-soft);
  border-color: var(--accent);
  color: var(--accent);
}

.result-counter {
  margin-left: auto;
  font-size: 11px;
  color: var(--text-muted);
}

.spotlight-results {
  flex: 1;
  overflow-y: auto;
  padding: 6px;
  min-height: 120px;
}

.spotlight-empty {
  padding: 32px 16px;
  text-align: center;
  font-size: 13px;
  color: var(--text-muted);
}

.spotlight-row {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 8px 10px;
  border-radius: 8px;
  cursor: pointer;
  transition: background 0.08s ease;
}

.spotlight-row.active {
  background: var(--accent-soft);
}

.res-el-chip,
.res-icon-box {
  width: 26px;
  height: 26px;
  border-radius: 6px;
  border: 1px solid transparent;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  flex-shrink: 0;
}

.res-icon-box.is-archi {
  background: #e0f2fe;
  color: #0284c7;
  border-color: #bae6fd;
}

.res-icon-box.is-uml {
  background: #eef2ff;
  color: #6366f1;
  border-color: #c7d2fe;
}

.res-icon-box.is-folder {
  background: #fef3c7;
  color: #d97706;
  border-color: #fde68a;
}

.res-main {
  flex: 1;
  min-width: 0;
}

.res-title-line {
  display: flex;
  align-items: center;
  gap: 6px;
  min-width: 0;
}

.res-title {
  font-size: 13px;
  font-weight: 600;
  color: var(--text-primary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.res-alias {
  font-family: var(--font-mono);
  font-size: 10.5px;
  color: var(--text-muted);
  background: rgba(15, 23, 42, 0.06);
  padding: 0 5px;
  border-radius: 4px;
  flex-shrink: 0;
}

.res-default-star {
  color: #d97706;
  flex-shrink: 0;
}

.res-path {
  font-size: 11px;
  color: var(--text-muted);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.res-jump-btn {
  display: inline-flex;
  align-items: center;
  gap: 3px;
  padding: 2px 7px;
  border-radius: 5px;
  border: 1px solid var(--border);
  background: var(--bg-surface);
  color: var(--text-secondary);
  font-size: 10.5px;
  font-weight: 600;
  cursor: pointer;
  flex-shrink: 0;
}

.res-jump-btn:hover {
  border-color: var(--accent);
  color: var(--accent);
}

.res-type-badge {
  font-size: 10.5px;
  color: var(--text-secondary);
  background: rgba(15, 23, 42, 0.05);
  padding: 2px 7px;
  border-radius: 999px;
  white-space: nowrap;
  flex-shrink: 0;
}

.res-enter-icon {
  color: var(--accent);
  flex-shrink: 0;
}

.spotlight-footer {
  display: flex;
  align-items: center;
  gap: 16px;
  padding: 8px 14px;
  border-top: 1px solid var(--border);
  background: var(--bg-subtle);
  font-size: 11px;
  color: var(--text-muted);
}

.spotlight-footer kbd {
  display: inline-block;
  padding: 1px 5px;
  margin-right: 3px;
  border-radius: 4px;
  border: 1px solid var(--border-strong);
  background: var(--bg-surface);
  font-family: var(--font-mono);
  font-size: 10px;
  color: var(--text-secondary);
}
</style>
