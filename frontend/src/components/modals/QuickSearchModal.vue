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
  MapPin,
  Command,
} from 'lucide-vue-next'
import { useRoute } from 'vue-router'
import ArchiMateIcon from '@/components/ArchiMateIcon.vue'
import { useWorkspaceNavigation } from '@/composables/useWorkspaceNavigation'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import { quickSearchAction, resolveArea } from '@/utils/workspaceAreas'
import {
  filterCommands,
  listAvailableCommands,
  loadRecentCommandIds,
  rememberCommandId,
  type CommandAction,
} from '@/composables/useCommandRegistry'
import {
  MODE_INFO,
  TYPE_FILTERS,
  chipLabelFor,
  dissolvedChipText,
  parseQuickSearchInput,
  placeholderFor,
  typeFilterForElementType,
  type QuickSearchMode,
  type TypeFilterDef,
} from '@/utils/quickSearchPrefixes'
import {
  ELEMENT_TYPE_META,
  getElementDisplayName,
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
  /** Letter of the type filter the element belongs to (shown on the badge to teach the shortcuts). */
  filterKey?: string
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
const toast = useToastStore()
const route = useRoute()
const searchableElements = computed(() => resolveArea(route.meta) === 'model'
  ? workspace.viewpointElements : workspace.elements)
const { openModel } = useWorkspaceNavigation()

const inputRef = ref<HTMLInputElement | null>(null)
const listRef = ref<HTMLElement | null>(null)
const query = ref('')
const manualScope = ref<SearchScope>('all')
const activeIndex = ref(0)

// The prefix (type filter or mode) sits as a chip left of the input; `query` is only the search text after it.
interface Chip {
  mode: Exclude<QuickSearchMode, 'search'>
  filter: TypeFilterDef | null
}
const chip = ref<Chip | null>(null)
// After taking the chip back with ⌫ the letter stays as plain text, so that «a team» can be searched literally.
let literalText = false

const mode = computed<QuickSearchMode>(() => chip.value?.mode ?? 'search')
const activeFilter = computed(() => chip.value?.filter ?? null)
const isObjectMode = computed(() => mode.value !== 'actions' && mode.value !== 'help')

/** Scope of the pills; the chip decides while it is set. */
const scope = computed<SearchScope>({
  get() {
    if (mode.value === 'type') return 'Element'
    if (mode.value === 'views') return 'View'
    if (mode.value === 'packages') return 'Package'
    return manualScope.value
  },
  set(value) {
    chip.value = null
    manualScope.value = value
  },
})

const placeholder = computed(() => placeholderFor(mode.value, activeFilter.value))
const chipLabel = computed(() => chipLabelFor(mode.value, activeFilter.value))
const typeFilterSet = computed(() => (activeFilter.value ? new Set<ElementType>(activeFilter.value.types) : null))

// Input is parsed as long as no chip is set, so pasted text («a crm») behaves like typed text
watch(query, (value) => {
  if (value === '') literalText = false
  if (chip.value || literalText) return
  const parsed = parseQuickSearchInput(value)
  if (parsed.mode === 'search') return
  chip.value = { mode: parsed.mode, filter: parsed.filter }
  query.value = parsed.text
})

function setChip(next: Chip | null, text = '') {
  literalText = false
  chip.value = next
  query.value = text
  void nextTick(() => inputRef.value?.focus())
}

function onInputBackspace(event: KeyboardEvent) {
  if (!chip.value || query.value !== '') return
  event.preventDefault()
  const left = dissolvedChipText(chip.value)
  literalText = left !== ''
  chip.value = null
  query.value = left
}

function removeChipKeepText() {
  chip.value = null
  literalText = true
  void nextTick(() => inputRef.value?.focus())
}

const recentCommandIds = ref<string[]>(loadRecentCommandIds())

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
    for (const el of searchableElements.value) {
      if (typeFilterSet.value && !typeFilterSet.value.has(el.elementType)) continue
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
        title: getElementDisplayName(el),
        alias: el.alias || undefined,
        subtitle: path,
        typeLabel: meta.label,
        filterKey: typeFilterForElementType(el.elementType)?.key,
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

const visibleResults = computed(() => (isObjectMode.value ? allResults.value.slice(0, 60) : []))

// --- Actions (`>`) ---
const actionRows = computed(() =>
  mode.value === 'actions' ? filterCommands(listAvailableCommands(), query.value, recentCommandIds.value) : [],
)

// --- Help (`?`): every prefix as a selectable row ---
interface HelpEntry {
  key: string
  label: string
  name: string
  count: number | null
  chip: Chip
}

const helpEntries = computed<HelpEntry[]>(() => {
  const counts = new Map<string, number>()
  for (const filter of TYPE_FILTERS) {
    const types = new Set<ElementType>(filter.types)
    counts.set(filter.key, searchableElements.value.filter((el) => types.has(el.elementType)).length)
  }
  const entries: HelpEntry[] = TYPE_FILTERS.map((filter) => ({
    key: `type:${filter.key}`,
    label: filter.alias ? `${filter.key} / ${filter.alias}` : filter.key,
    name: filter.name,
    count: counts.get(filter.key) ?? 0,
    chip: { mode: 'type', filter },
  }))
  const specials: HelpEntry[] = [
    { key: 'views', label: '#', name: 'Views', count: workspace.views.length, chip: { mode: 'views', filter: null } },
    {
      key: 'packages',
      label: '/',
      name: 'Packages',
      count: workspace.packages.length,
      chip: { mode: 'packages', filter: null },
    },
    { key: 'actions', label: '>', name: 'Aktionen', count: null, chip: { mode: 'actions', filter: null } },
  ]
  return [...entries, ...specials]
})

const helpRows = computed(() => {
  if (mode.value !== 'help') return []
  const tokens = query.value.toLowerCase().split(/\s+/).filter(Boolean)
  if (tokens.length === 0) return helpEntries.value
  return helpEntries.value.filter((entry) => {
    const haystack = `${entry.label} ${entry.name}`.toLowerCase()
    return tokens.every((token) => haystack.includes(token))
  })
})

const rowCount = computed(() => {
  if (mode.value === 'actions') return actionRows.value.length
  if (mode.value === 'help') return helpRows.value.length
  return visibleResults.value.length
})

// Hint row below an empty input: the most used prefixes, clickable (also helps on touch devices)
const HINT_FILTER_KEYS = ['a', 'c']
const hintFilters = computed(() =>
  HINT_FILTER_KEYS.map((key) => TYPE_FILTERS.find((f) => f.key === key)).filter((f): f is TypeFilterDef => Boolean(f)),
)

const enterLabel = computed(() => {
  if (mode.value === 'actions') return 'Aktion ausführen'
  if (mode.value === 'help') return 'Kürzel übernehmen'
  if (mode.value === 'views') return 'View öffnen'
  return 'Im Baum anzeigen'
})

const emptyTypeNoun = computed(() => (activeFilter.value?.placeholder ?? '').replace(/ suchen …$/, ''))
const noActionHint = computed(() =>
  query.value.trim() && (!workspace.activeView || resolveArea(route.meta) !== 'model')
    ? ' Öffne zuerst eine View.'
    : '',
)

// Placing only makes sense while the model area (with its canvas) is shown and the active view is editable.
const canPlaceInView = computed(
  () => resolveArea(route.meta) === 'model' && Boolean(workspace.activeViewId) && workspace.canEditActiveViewContent,
)

const placedElementIds = computed(
  () => new Set(workspace.activeView?.nodes.map((n) => n.elementId) ?? []),
)

watch([query, chip, manualScope], () => {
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
  const len = rowCount.value
  if (len === 0) return

  if (event.key === 'ArrowDown') {
    event.preventDefault()
    activeIndex.value = (activeIndex.value + 1) % len
  } else if (event.key === 'ArrowUp') {
    event.preventDefault()
    activeIndex.value = (activeIndex.value - 1 + len) % len
  } else if (event.key === 'Enter') {
    event.preventDefault()
    if (mode.value === 'actions') {
      const row = actionRows.value[activeIndex.value]
      if (row) void runAction(row.action)
      return
    }
    if (mode.value === 'help') {
      const entry = helpRows.value[activeIndex.value]
      if (entry) setChip(entry.chip)
      return
    }
    const item = visibleResults.value[activeIndex.value]
    if (!item) return
    if (event.shiftKey && item.type === 'Element' && canPlaceInView.value) {
      void placeInActiveView(item)
    } else {
      void selectItem(item)
    }
  }
}

async function runAction(action: CommandAction) {
  recentCommandIds.value = rememberCommandId(action.id)
  // Close first: dialogs take the focus, and the search must not stay behind exports and layouts
  emit('close')
  await nextTick()
  try {
    const message = await action.run()
    if (typeof message === 'string' && message) toast.success(message)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : `„${action.label}“ ist fehlgeschlagen.`)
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

async function placeInActiveView(item: SearchResultItem) {
  if (item.type !== 'Element' || !canPlaceInView.value) return
  try {
    const res = await workspace.placeExistingElementInActiveView(item.id)
    const edgeCount = res.addedEdges?.length ?? 0
    toast.success(
      edgeCount > 0
        ? `„${item.title}“ in aktueller View platziert (${edgeCount} ${edgeCount === 1 ? 'Beziehung' : 'Beziehungen'} ergänzt).`
        : `„${item.title}“ in aktueller View platziert.`,
    )
    emit('close')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Element konnte nicht platziert werden.')
  }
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
    aria-label="Schnellsuche"
    @click.self="emit('close')"
    @keydown="onKeydown"
  >
    <div class="spotlight-card">
      <div class="spotlight-input-row">
        <Search :size="18" class="spotlight-search-icon" />
        <span v-if="chip && chipLabel" class="spotlight-chip" :data-mode="chip.mode">
          <kbd v-if="activeFilter" class="spotlight-chip-key">{{ activeFilter.key }}</kbd>
          <kbd v-else-if="chip.mode !== 'type'" class="spotlight-chip-key">{{ MODE_INFO[chip.mode].prefix }}</kbd>
          {{ chipLabel }}
          <button
            type="button"
            class="spotlight-chip-remove"
            :aria-label="`Filter ${chipLabel} entfernen`"
            @click="setChip(null, query)"
          >
            <X :size="11" />
          </button>
        </span>
        <input
          ref="inputRef"
          v-model="query"
          type="text"
          class="spotlight-input"
          :placeholder="placeholder"
          autocomplete="off"
          spellcheck="false"
          @keydown.backspace="onInputBackspace"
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

      <div v-if="!chip && !query" class="spotlight-hints" aria-label="Kürzel">
        <button
          v-for="filter in hintFilters"
          :key="filter.key"
          type="button"
          class="hint-chip"
          @click="setChip({ mode: 'type', filter })"
        >
          <kbd>{{ filter.key }}</kbd> {{ filter.name }}
        </button>
        <button type="button" class="hint-chip" @click="setChip({ mode: 'views', filter: null })">
          <kbd>#</kbd> Views
        </button>
        <button type="button" class="hint-chip" @click="setChip({ mode: 'actions', filter: null })">
          <kbd>&gt;</kbd> Aktionen
        </button>
        <button type="button" class="hint-chip" @click="setChip({ mode: 'help', filter: null })">
          <kbd>?</kbd> alle Kürzel
        </button>
      </div>

      <div class="spotlight-filters">
        <template v-if="isObjectMode">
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
          Elemente ({{ searchableElements.length }})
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
        </template>
        <span class="result-counter">
          <template v-if="mode === 'actions'">{{ actionRows.length }} {{ actionRows.length === 1 ? 'Aktion' : 'Aktionen' }}</template>
          <template v-else-if="mode === 'help'">{{ helpRows.length }} Kürzel</template>
          <template v-else>{{ allResults.length }} Treffer</template>
        </span>
      </div>

      <div ref="listRef" class="spotlight-results">
        <div v-if="rowCount === 0" class="spotlight-empty">
          <template v-if="mode === 'actions'">Keine passende Aktion.{{ noActionHint }}</template>
          <template v-else-if="mode === 'help'">Kein Kürzel für „{{ query }}“ gefunden.</template>
          <template v-else-if="mode === 'type'">
            <template v-if="query.trim()">Keine {{ emptyTypeNoun }} für „{{ query }}“ gefunden.</template>
            <template v-else>Keine {{ emptyTypeNoun }} im Workspace.</template>
            <button v-if="query.trim()" type="button" class="spotlight-empty-link" @click="removeChipKeepText">
              In allen Elementen suchen
            </button>
          </template>
          <template v-else-if="query.trim()">Keine Treffer für „{{ query }}“ gefunden.</template>
          <template v-else>Keine Treffer.</template>
        </div>

        <!-- Actions (>) -->
        <template v-if="mode === 'actions'">
          <div
            v-for="(row, idx) in actionRows"
            :key="row.action.id"
            :data-result-idx="idx"
            class="spotlight-row"
            :class="{ active: idx === activeIndex }"
            @mouseenter="activeIndex = idx"
            @click="runAction(row.action)"
          >
            <span class="res-icon-box is-action"><Command :size="14" /></span>
            <div class="res-main">
              <div class="res-title-line">
                <span class="res-title">{{ row.action.label }}</span>
                <span v-if="row.recent" class="res-recent">Zuletzt</span>
              </div>
              <div class="res-path">{{ row.action.group }}</div>
            </div>
            <kbd v-if="row.action.shortcut" class="res-shortcut">{{ row.action.shortcut }}</kbd>
            <CornerDownLeft v-if="idx === activeIndex" :size="13" class="res-enter-icon" />
          </div>
        </template>

        <!-- Help (?) -->
        <template v-else-if="mode === 'help'">
          <div
            v-for="(entry, idx) in helpRows"
            :key="entry.key"
            :data-result-idx="idx"
            class="spotlight-row"
            :class="{ active: idx === activeIndex }"
            @mouseenter="activeIndex = idx"
            @click="setChip(entry.chip)"
          >
            <div class="res-main">
              <div class="res-title-line">
                <kbd class="res-help-key">{{ entry.label }}</kbd>
                <span class="res-title">{{ entry.name }}</span>
              </div>
            </div>
            <span v-if="entry.count !== null" class="res-type-badge">{{ entry.count }}</span>
            <CornerDownLeft v-if="idx === activeIndex" :size="13" class="res-enter-icon" />
          </div>
        </template>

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

          <!-- Place element on the active diagram -->
          <button
            v-if="item.type === 'Element' && canPlaceInView"
            type="button"
            class="res-jump-btn"
            :title="
              placedElementIds.has(item.id)
                ? 'Element erneut in aktueller View platzieren (⇧↵)'
                : 'Element in aktueller View platzieren (⇧↵)'
            "
            @click.stop="placeInActiveView(item)"
          >
            <MapPin :size="11" />
            {{ placedElementIds.has(item.id) ? 'Erneut' : 'Platzieren' }}
          </button>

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
          <span class="res-type-badge">
            <kbd v-if="item.filterKey" class="res-badge-key">{{ item.filterKey }}</kbd>
            {{ item.typeLabel }}
          </span>
          <CornerDownLeft v-if="idx === activeIndex" :size="13" class="res-enter-icon" />
        </div>
      </div>

      <div class="spotlight-footer">
        <span><kbd>↑</kbd><kbd>↓</kbd> Navigieren</span>
        <span><kbd>↵</kbd> {{ enterLabel }}</span>
        <span v-if="canPlaceInView && (mode === 'search' || mode === 'type')">
          <kbd>⇧</kbd><kbd>↵</kbd> In View platzieren
        </span>
        <span v-if="chip"><kbd>⌫</kbd> Filter lösen</span>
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

.spotlight-chip {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  padding: 2px 4px 2px 6px;
  border-radius: 999px;
  background: var(--accent-soft);
  border: 1px solid var(--accent);
  color: var(--accent);
  font-size: 12px;
  font-weight: 650;
  white-space: nowrap;
  flex-shrink: 0;
}

.spotlight-chip-key,
.hint-chip kbd,
.res-badge-key,
.res-help-key,
.res-shortcut {
  display: inline-block;
  padding: 0 5px;
  border-radius: 4px;
  border: 1px solid var(--border-strong);
  background: var(--bg-surface);
  font-family: var(--font-mono);
  font-size: 10.5px;
  font-weight: 600;
  color: var(--text-secondary);
}

.spotlight-chip-remove {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 16px;
  height: 16px;
  border: none;
  border-radius: 50%;
  background: transparent;
  color: inherit;
  cursor: pointer;
}

.spotlight-chip-remove:hover {
  background: rgba(15, 23, 42, 0.1);
}

.spotlight-hints {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  padding: 7px 14px;
  border-bottom: 1px solid var(--border);
  font-size: 11.5px;
  color: var(--text-muted);
}

.hint-chip {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  padding: 2px 8px 2px 4px;
  border: 1px solid transparent;
  border-radius: 999px;
  background: transparent;
  color: var(--text-secondary);
  font-size: 11.5px;
  cursor: pointer;
}

.hint-chip:hover {
  border-color: var(--accent);
  color: var(--text-primary);
}

.spotlight-empty-link {
  display: block;
  margin: 8px auto 0;
  border: none;
  background: transparent;
  color: var(--accent);
  font-size: 12.5px;
  font-weight: 600;
  cursor: pointer;
  text-decoration: underline;
}

.res-icon-box.is-action {
  background: var(--accent-soft);
  color: var(--accent);
  border-color: var(--accent);
}

.res-recent {
  font-size: 10px;
  color: var(--text-muted);
  background: rgba(15, 23, 42, 0.06);
  padding: 0 5px;
  border-radius: 4px;
  flex-shrink: 0;
}

.res-badge-key {
  margin-right: 3px;
  padding: 0 4px;
  font-size: 10px;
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
  color: var(--uml-border);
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
  flex-wrap: wrap;
  gap: 4px 16px;
  padding: 8px 14px;
  border-top: 1px solid var(--border);
  background: var(--bg-subtle);
  font-size: 11px;
  color: var(--text-muted);
}

.spotlight-footer span {
  white-space: nowrap;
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
