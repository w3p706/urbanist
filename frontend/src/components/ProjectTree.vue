<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref, watch } from 'vue'
import {
  ChevronDown,
  ChevronRight,
  ChevronsDownUp,
  ChevronsUpDown,
  Layers,
  FolderPlus,
  Plus,
  Search,
  Trash2,
  FileJson,
  Sparkles,
} from 'lucide-vue-next'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import PackageTreeNode from '@/components/PackageTreeNode.vue'
import ShellMenu from '@/components/shell/ShellMenu.vue'
import { useResizablePanel } from '@/composables/useResizablePanel'
import { newMenuEntries, type MenuEntryId } from '@/utils/modelMenus'
import { ALL_VIEW_STATUSES, VIEW_STATUS_LABELS, type ViewStatus } from '@/types/models'

const emit = defineEmits<{
  'create-model-root': []
  'create-package': [payload: { modelRootId: string; parentPackageId?: string | null }]
  'create-view': [packageId?: string | null]
  'import-view': [packageId?: string | null]
  'create-element': [packageId?: string | null]
  'open-catalog': []
  'open-import': []
  'open-ai-chat': [prefill?: string]
  'open-quick-search': []
}>()

const workspace = useWorkspaceStore()
const toast = useToastStore()

const searchQuery = ref('')
const treeScrollRef = ref<HTMLElement | null>(null)
const highlightedKey = ref<string | null>(null)
const dragOverRootId = ref<string | null>(null)
let highlightTimer: number | null = null

onBeforeUnmount(() => {
  if (highlightTimer !== null) {
    window.clearTimeout(highlightTimer)
  }
})

watch(
  () => workspace.revealedTreeItem,
  async (item) => {
    if (!item) return
    const key = `${item.type}:${item.id}`
    highlightedKey.value = key
    if (highlightTimer !== null) {
      window.clearTimeout(highlightTimer)
    }
    highlightTimer = window.setTimeout(() => {
      if (highlightedKey.value === key) {
        highlightedKey.value = null
      }
    }, 2200)

    await nextTick()
    await nextTick()
    const target = treeScrollRef.value?.querySelector(`[data-tree-item="${key}"]`)
    if (target instanceof HTMLElement) {
      target.scrollIntoView({ behavior: 'smooth', block: 'center' })
    }
  },
)

function toggleRoot(id: string) {
  workspace.setExplorerAnchor({ type: 'Root', id })
  workspace.toggleModelRootCollapsed(id)
}

// ---------------------------------------------------------------- "+ Neu ▾" (MO-02)
/** Model or package the dialogs are pre-filled with: the marked tree row, else the package of the open view. */
const newTarget = computed<{ modelRootId: string | null; packageId: string | null }>(() => {
  const anchor = workspace.explorerAnchor
  if (anchor?.type === 'Root' && workspace.modelRootById.has(anchor.id)) {
    return { modelRootId: anchor.id, packageId: null }
  }
  const packageId =
    anchor?.type === 'Package' && workspace.packageById.has(anchor.id)
      ? anchor.id
      : (workspace.activeView?.packageId ?? null)
  const pkg = packageId ? workspace.packageById.get(packageId) : undefined
  if (pkg) return { modelRootId: pkg.modelRootId, packageId: pkg.id }
  return { modelRootId: workspace.modelRoots[0]?.id ?? null, packageId: null }
})

const hasEditablePackage = computed(() =>
  workspace.modelRoots.some((r) =>
    workspace.packages.some((p) => p.modelRootId === r.id && workspace.canEditPackage(p.id)),
  ),
)

const newMenu = computed(() =>
  newMenuEntries({
    canEdit: workspace.canEdit,
    canManageProject: workspace.canManageProject,
    hasModelRoot: workspace.modelRoots.length > 0,
    canCreatePackage: newTarget.value.packageId
      ? workspace.canEditPackage(newTarget.value.packageId)
      : workspace.canManageProject,
    hasEditablePackage: hasEditablePackage.value,
  }),
)

function runNewEntry(id: MenuEntryId, close: (returnFocus?: boolean) => void) {
  close()
  const { modelRootId, packageId } = newTarget.value
  if (id === 'model') emit('create-model-root')
  else if (id === 'package' && modelRootId) {
    emit('create-package', { modelRootId, parentPackageId: packageId })
  } else if (id === 'view') emit('create-view', packageId)
  else if (id === 'import-view') {
    emit('import-view', packageId && workspace.canEditPackage(packageId) ? packageId : null)
  } else if (id === 'element') emit('create-element', packageId)
  else if (id === 'catalog') emit('open-catalog')
}

// ---------------------------------------------------------------- expand / collapse by level (MO-05)
const isSearching = computed(() => searchQuery.value.trim().length > 0)
const SEARCH_REASON = 'Während der Suche nicht verfügbar'
const expandDisabled = computed(() => isSearching.value || !workspace.canExpandTreeLevel)
const collapseDisabled = computed(() => isSearching.value || !workspace.canCollapseTreeLevel)
const expandTitle = computed(() => (isSearching.value ? SEARCH_REASON : 'Eine Ebene aufklappen'))
const collapseTitle = computed(() => (isSearching.value ? SEARCH_REASON : 'Eine Ebene zuklappen'))

function topLevelPackages(modelRootId: string) {
  return workspace.packages
    .filter((p) => p.modelRootId === modelRootId && p.parentPackageId === null)
    .sort((a, b) => a.sortOrder - b.sortOrder || a.name.localeCompare(b.name))
}

function onRootDragOver(event: DragEvent, modelRootId: string) {
  if (!workspace.canManageProject) return
  const dragged = workspace.draggingTreeItem
  if (!dragged || dragged.type !== 'Package') return
  event.preventDefault()
  if (event.dataTransfer) {
    event.dataTransfer.dropEffect = 'move'
  }
  dragOverRootId.value = modelRootId
}

function onRootDragLeave(modelRootId: string) {
  if (dragOverRootId.value === modelRootId) {
    dragOverRootId.value = null
  }
}

async function onRootDrop(event: DragEvent, modelRootId: string) {
  dragOverRootId.value = null
  if (!workspace.canManageProject) return
  const dragged = workspace.draggingTreeItem
  if (!dragged || dragged.type !== 'Package') return
  event.preventDefault()

  const existingIds = topLevelPackages(modelRootId)
    .map((p) => p.id)
    .filter((id) => id !== dragged.id)
  const orderedIds = [...existingIds, dragged.id]

  workspace.setDraggingTreeItem(null)
  workspace.collapsedModelRootIds[modelRootId] = false

  try {
    await workspace.reorderTreeItems({
      itemType: 'Package',
      targetModelRootId: modelRootId,
      targetPackageId: null,
      orderedIds,
    })
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Package konnte nicht verschoben werden.')
  }
}

async function handleDeleteModelRoot(id: string, name: string) {
  if (
    !window.confirm(
      `Modell „${name}“ inklusive aller Packages, Elemente und Views unwiderruflich löschen?`,
    )
  ) {
    return
  }
  try {
    await workspace.deleteModelRoot(id)
    toast.info(`Modell „${name}“ gelöscht.`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Modell konnte nicht gelöscht werden.')
  }
}

const explorerPanel = useResizablePanel({
  storageKey: 'ea_explorer_panel_width',
  defaultWidth: 295,
  minWidth: 260,
  maxWidth: 560,
  maxViewportShare: 0.4,
  handleSide: 'right',
})

const totalStats = computed(
  () =>
    `${workspace.elements.length} Elemente · ${workspace.views.length} Views · ${workspace.relationships.length} Bez.`,
)
</script>

<template>
  <aside
    class="explorer-panel"
    :class="{ resizing: explorerPanel.isResizing.value }"
    :style="{ width: `${explorerPanel.width.value}px` }"
  >
    <div
      class="explorer-resize-handle"
      role="separator"
      aria-orientation="vertical"
      aria-label="Breite des Explorers anpassen"
      :aria-valuemin="explorerPanel.minWidth"
      :aria-valuemax="explorerPanel.maxWidth()"
      :aria-valuenow="explorerPanel.width.value"
      tabindex="0"
      title="Ziehen zum Ändern der Breite (Doppelklick zum Zurücksetzen)"
      @pointerdown="explorerPanel.onPointerDown"
      @dblclick="explorerPanel.reset"
      @keydown="explorerPanel.onKeyDown"
    >
      <span class="explorer-resize-grip" />
    </div>
    <div class="explorer-head">
      <div class="head-row">
        <div v-if="!workspace.isEmpty" class="search-wrap">
          <Search :size="13" class="search-icon" />
          <input
            v-model="searchQuery"
            type="text"
            class="search-input"
            placeholder="Elemente oder Views filtern …"
            aria-label="Elemente oder Views filtern"
          />
          <button
            type="button"
            class="quick-search-kbd"
            title="Schnellsuche öffnen (⌘K / Strg+K)"
            aria-label="Schnellsuche öffnen"
            @click="emit('open-quick-search')"
          >
            ⌘K
          </button>
        </div>

        <ShellMenu
          v-if="newMenu.length > 0"
          label="Neu anlegen"
          align="right"
          trigger-class="btn btn-xs btn-primary new-menu-trigger"
          class="new-menu"
        >
          <template #trigger><Plus :size="13" /> Neu <ChevronDown :size="12" /></template>
          <template #default="{ close }">
            <template v-for="entry in newMenu" :key="entry.id">
              <div v-if="entry.separatorBefore" class="shell-menu-sep" role="separator" />
              <button
                type="button"
                role="menuitem"
                class="shell-menu-item"
                :disabled="entry.disabled"
                :title="entry.reason"
                @click="runNewEntry(entry.id, close)"
              >
                {{ entry.label }}
              </button>
            </template>
          </template>
        </ShellMenu>
      </div>

      <div v-if="!workspace.isEmpty" class="head-row explorer-filters">
        <select
          v-if="workspace.participatingTeams.length > 1 || workspace.packages.some((p) => Boolean(p.ownerTeamId))"
          v-model="workspace.departmentFilter"
          class="filter-select"
          aria-label="Nach Abteilung filtern"
          title="Nach zuständiger Abteilung filtern"
        >
          <option value="all">Alle Abteilungen</option>
          <option v-if="workspace.canEdit" value="mine">Meine Abteilung(en)</option>
          <option v-for="team in workspace.participatingTeams" :key="team.id" :value="team.id">
            {{ team.name }}
          </option>
        </select>
        <select
          v-model="workspace.viewStatusFilter"
          class="filter-select"
          aria-label="Views nach Status filtern"
          title="Views nach Status filtern"
        >
          <option value="all">Alle Status</option>
          <option v-for="st in ALL_VIEW_STATUSES" :key="st" :value="st as ViewStatus">
            {{ VIEW_STATUS_LABELS[st] }}
          </option>
        </select>
        <label class="owned-filter" title="Nur Elemente und Views anzeigen, für die ich als Owner eingetragen bin">
          <input v-model="workspace.ownedByMeFilter" type="checkbox" />
          <span>Nur meine Entitäten</span>
        </label>
        <div class="level-buttons">
          <button
            type="button"
            class="level-btn"
            :disabled="expandDisabled"
            :title="expandTitle"
            aria-label="Eine Ebene aufklappen"
            @click="workspace.expandTreeOneLevel()"
          >
            <ChevronsUpDown :size="14" />
          </button>
          <button
            type="button"
            class="level-btn"
            :disabled="collapseDisabled"
            :title="collapseTitle"
            aria-label="Eine Ebene zuklappen"
            @click="workspace.collapseTreeOneLevel()"
          >
            <ChevronsDownUp :size="14" />
          </button>
        </div>
      </div>
    </div>

    <div ref="treeScrollRef" class="tree-scroll">
      <!-- Empty Project Onboarding -->
      <div v-if="workspace.isEmpty" class="empty-project-box">
        <div class="empty-icon">
          <Sparkles :size="22" />
        </div>
        <h4>Start bei null</h4>
        <p>
          Dieser Workspace ist noch leer. Lege dein erstes Modell (ArchiMate / UML / BPMN) an oder
          importiere einen vorhandenen Modellbestand per JSON oder ArchiMate-XML.
        </p>
        <div v-if="workspace.canEdit" class="empty-actions">
          <button
            class="btn btn-ai-tree btn-sm"
            type="button"
            @click="emit('open-ai-chat', 'Erstelle eine neue ArchiMate-View für: ')"
          >
            <Sparkles :size="14" /> View im KI-Chat erstellen
          </button>
          <button class="btn btn-primary btn-sm" type="button" @click="emit('create-model-root')">
            <Plus :size="14" /> Erstes Modell anlegen
          </button>
          <button class="btn btn-secondary btn-sm" type="button" @click="emit('open-import')">
            <FileJson :size="14" /> Daten importieren
          </button>
        </div>
      </div>

      <!-- Model Roots & Packages -->
      <div v-else class="roots-list">
        <div v-for="root in workspace.modelRoots" :key="root.id" class="root-section">
          <div
            class="root-row"
            :class="{
              'drop-into': dragOverRootId === root.id,
              'is-anchor': workspace.explorerAnchor?.type === 'Root' && workspace.explorerAnchor.id === root.id,
            }"
            @click="toggleRoot(root.id)"
            @dragover="onRootDragOver($event, root.id)"
            @dragleave="onRootDragLeave(root.id)"
            @drop="onRootDrop($event, root.id)"
          >
            <span class="chevron">
              <ChevronRight v-if="workspace.collapsedModelRootIds[root.id]" :size="14" />
              <ChevronDown v-else :size="14" />
            </span>
            <Layers :size="14" class="root-icon" />
            <span class="root-name" :title="root.name">{{ root.name }}</span>
            <span
              class="badge"
              :class="
                root.notation === 'ArchiMate'
                  ? 'badge-archi'
                  : root.notation === 'UML'
                    ? 'badge-uml'
                    : root.notation === 'BPMN'
                      ? 'badge-bpmn'
                      : 'badge-mixed'
              "
            >
              {{ root.notation }}
            </span>

            <div v-if="workspace.canManageProject" class="root-actions" @click.stop>
              <button
                class="mini-action"
                type="button"
                title="Package in diesem Modell anlegen"
                @click="emit('create-package', { modelRootId: root.id, parentPackageId: null })"
              >
                <FolderPlus :size="13" />
              </button>
              <button
                class="mini-action danger"
                type="button"
                title="Modell löschen"
                @click="handleDeleteModelRoot(root.id, root.name)"
              >
                <Trash2 :size="13" />
              </button>
            </div>
          </div>

          <div v-if="!workspace.collapsedModelRootIds[root.id]" class="root-children">
            <div v-if="topLevelPackages(root.id).length === 0" class="no-pkg-hint">
              <span>Noch kein Package</span>
              <button
                v-if="workspace.canManageProject"
                class="link-btn"
                type="button"
                @click="emit('create-package', { modelRootId: root.id, parentPackageId: null })"
              >
                + Package
              </button>
            </div>

            <PackageTreeNode
              v-for="pkg in topLevelPackages(root.id)"
              :key="pkg.id"
              :pkg="pkg"
              :depth="0"
              :search-query="searchQuery"
              :highlighted-key="highlightedKey"
              @create-package="emit('create-package', $event)"
              @create-view="emit('create-view', $event)"
              @import-view="emit('import-view', $event)"
              @create-element="emit('create-element', $event)"
            />
          </div>
        </div>
      </div>
    </div>

    <div v-if="workspace.activeViewpoint" class="explorer-stats" role="status">
      Viewpoint {{ workspace.activeViewpoint.name }} · {{ workspace.elements.length - workspace.viewpointElements.length }} Elemente ausgeblendet
    </div>
    <div v-if="!workspace.isEmpty" class="explorer-stats">{{ totalStats }}</div>
  </aside>
</template>

<style scoped>
.explorer-panel {
  position: relative;
  flex-shrink: 0;
  width: 295px;
  min-width: 260px;
  max-width: 40vw;
  background: var(--bg-surface);
  border-right: 1px solid var(--border);
  display: flex;
  flex-direction: column;
  height: 100%;
  overflow: hidden;
}

.explorer-resize-handle {
  position: absolute;
  top: 0;
  bottom: 0;
  right: 0;
  width: 8px;
  cursor: col-resize;
  z-index: 25;
  display: flex;
  align-items: center;
  justify-content: flex-end;
  padding-right: 2px;
  touch-action: none;
}

.explorer-resize-handle::before {
  content: '';
  position: absolute;
  top: 0;
  bottom: 0;
  right: 0;
  width: 2px;
  background: transparent;
  transition: background 0.14s ease;
}

.explorer-resize-handle:hover::before,
.explorer-resize-handle:focus-visible::before,
.explorer-panel.resizing .explorer-resize-handle::before {
  background: var(--accent);
}

.explorer-resize-handle:focus-visible {
  outline: none;
}

.explorer-resize-grip {
  width: 3px;
  height: 32px;
  border-radius: 999px;
  background: var(--border-strong);
  opacity: 0.65;
  transition: background 0.14s ease, opacity 0.14s ease, height 0.14s ease;
}

.explorer-resize-handle:hover .explorer-resize-grip,
.explorer-resize-handle:focus-visible .explorer-resize-grip,
.explorer-panel.resizing .explorer-resize-grip {
  background: var(--accent);
  opacity: 1;
  height: 44px;
}

.explorer-head {
  position: sticky;
  top: 0;
  z-index: 2;
  flex-shrink: 0;
  background: var(--bg-surface);
  border-bottom: 1px solid var(--border);
}

.head-row {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 8px 10px;
}

.explorer-filters {
  flex-wrap: wrap;
  padding-top: 0;
}

.new-menu {
  margin-left: auto;
  flex-shrink: 0;
}

.new-menu :deep(.new-menu-trigger) {
  gap: 4px;
  padding: 5px 8px;
  border: 1px solid transparent;
}

.level-buttons {
  display: inline-flex;
  gap: 2px;
  margin-left: auto;
}

.level-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 24px;
  height: 24px;
  border: 1px solid transparent;
  border-radius: var(--radius-sm);
  background: transparent;
  color: var(--text-secondary);
  cursor: pointer;
}

.level-btn:hover:not(:disabled) {
  background: var(--bg-hover);
  color: var(--text-primary);
}

.level-btn:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 1px;
}

.level-btn:disabled {
  opacity: 0.4;
  cursor: not-allowed;
}

.explorer-stats {
  flex-shrink: 0;
  padding: 5px 12px;
  border-top: 1px solid var(--border);
  font-size: 11px;
  color: var(--text-muted);
}

.owned-filter {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  flex: 1 1 auto;
  font-size: 0.72rem;
  color: var(--text-secondary);
  cursor: pointer;
  user-select: none;
}

.filter-select {
  flex: 1;
  min-width: 0;
  height: 26px;
  padding: 0 6px;
  font-size: 0.72rem;
  border: 1px solid var(--border);
  border-radius: var(--radius-sm);
  background: var(--bg-subtle);
  color: var(--text-primary);
}

.search-wrap {
  position: relative;
  flex: 1;
  min-width: 0;
}

.search-icon {
  position: absolute;
  left: 9px;
  top: 50%;
  transform: translateY(-50%);
  color: var(--text-muted);
  pointer-events: none;
}

.search-input {
  width: 100%;
  padding: 6px 40px 6px 28px;
  border: 1px solid var(--border);
  border-radius: 5px;
  background: var(--bg-surface);
  font-size: 12px;
}

.quick-search-kbd {
  position: absolute;
  right: 6px;
  top: 50%;
  transform: translateY(-50%);
  padding: 2px 5px;
  border-radius: 4px;
  border: 1px solid var(--border-strong);
  background: var(--bg-subtle);
  color: var(--text-muted);
  font-family: var(--font-mono);
  font-size: 10px;
  font-weight: 600;
  cursor: pointer;
  line-height: 1.2;
}

.quick-search-kbd:hover {
  border-color: var(--accent);
  color: var(--accent);
  background: var(--accent-soft);
}

.search-input:focus {
  outline: none;
  border-color: var(--accent);
}

.tree-scroll {
  flex: 1;
  overflow-y: auto;
  padding: 8px 6px 16px;
}

.empty-project-box {
  margin: 12px 8px;
  padding: 18px 14px;
  border-radius: var(--radius-md);
  border: 1px dashed var(--border-strong);
  background: var(--bg-subtle);
  text-align: center;
}

.empty-icon {
  width: 40px;
  height: 40px;
  margin: 0 auto 10px;
  border-radius: 10px;
  background: var(--accent-soft);
  color: var(--accent);
  display: flex;
  align-items: center;
  justify-content: center;
}

.empty-project-box h4 {
  margin: 0 0 6px;
  font-size: 14px;
  font-weight: 700;
}

.empty-project-box p {
  margin: 0 0 14px;
  font-size: 12px;
  color: var(--text-secondary);
}

.empty-actions {
  display: flex;
  flex-direction: column;
  gap: 7px;
}

.root-section {
  margin-bottom: 8px;
}

.root-row {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 6px 8px;
  border-radius: 6px;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  cursor: pointer;
  user-select: none;
}

.root-row:hover {
  background: var(--bg-hover);
}

.root-row.is-anchor {
  box-shadow: inset 2px 0 0 var(--accent);
}

.root-row.drop-into {
  border-color: var(--accent);
  background: var(--accent-soft);
  box-shadow: inset 0 0 0 1px var(--accent);
}

.root-row:hover .root-actions {
  opacity: 1;
}

.chevron {
  display: inline-flex;
  color: var(--text-muted);
}

.root-icon {
  color: var(--text-secondary);
  flex-shrink: 0;
}

.root-name {
  flex: 1;
  min-width: 0;
  font-size: 12.5px;
  font-weight: 700;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.root-actions {
  display: inline-flex;
  align-items: center;
  gap: 2px;
  opacity: 0;
  transition: opacity 0.12s ease;
}

.mini-action {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 22px;
  height: 22px;
  border: none;
  border-radius: 4px;
  background: transparent;
  color: var(--text-secondary);
  cursor: pointer;
}

.mini-action:hover {
  background: rgba(15, 23, 42, 0.08);
  color: var(--text-primary);
}

.mini-action.danger:hover {
  background: var(--danger-soft);
  color: var(--danger);
}

.root-children {
  margin-top: 3px;
}

.no-pkg-hint {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 6px 14px 6px 26px;
  font-size: 11.5px;
  color: var(--text-muted);
}

.link-btn {
  border: none;
  background: transparent;
  color: var(--accent);
  font-size: 11.5px;
  font-weight: 600;
  cursor: pointer;
}

.link-btn:hover {
  text-decoration: underline;
}
.btn-ai-tree {
  background: var(--accent-soft);
  color: var(--accent);
  border: 1px solid var(--accent-ring);
  font-weight: 600;
}

.btn-ai-tree:hover {
  background: var(--accent-soft);
  border-color: var(--accent);
  color: var(--accent-hover);
}
</style>
