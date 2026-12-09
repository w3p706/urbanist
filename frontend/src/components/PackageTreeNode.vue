<script setup lang="ts">
import { computed, ref } from 'vue'
import {
  ChevronDown,
  ChevronRight,
  Folder,
  FolderOpen,
  FolderPlus,
  LayoutGrid,
  Plus,
  Trash2,
  MapPin,
  Link2,
  GripVertical,
  MessageSquare,
  Star,
  Copy,
  FileJson,
  Lock,
  Loader2,
} from 'lucide-vue-next'
import ArchiMateIcon from '@/components/ArchiMateIcon.vue'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import { buildViewShareUrl, copyTextToClipboard } from '@/utils/viewShare'
import { exportViewAsJson } from '@/utils/projectJsonExport'
import { viewMatchesExplorerFilters } from '@/utils/explorerTree'
import {
  ELEMENT_TYPE_META,
  getElementDisplayName,
  VIEW_STATUS_LABELS,
  getElementPalette,
  isArchiMateViewType,
  type DiagramViewDto,
  type ModelElementDto,
  type PackageDto,
  type ViewStatus,
} from '@/types/models'

defineOptions({ name: 'PackageTreeNode' })

const props = defineProps<{
  pkg: PackageDto
  depth: number
  searchQuery: string
  highlightedKey?: string | null
}>()

const emit = defineEmits<{
  'create-package': [payload: { modelRootId: string; parentPackageId: string }]
  'create-view': [packageId: string]
  'import-view': [packageId: string]
  'create-element': [packageId: string]
}>()

const workspace = useWorkspaceStore()
const toast = useToastStore()

type DropZone = 'before' | 'after' | 'into'
const pkgDropZone = ref<DropZone | null>(null)
const viewDropTarget = ref<{ id: string; zone: 'before' | 'after' } | null>(null)
const elDropTarget = ref<{ id: string; zone: 'before' | 'after' } | null>(null)

const canEditThisPackage = computed(() => workspace.canEditPackage(props.pkg.id))
const effectiveOwner = computed(() => workspace.getEffectivePackageOwner(props.pkg.id))
const explicitOwnerName = computed(() =>
  props.pkg.ownerTeamId
    ? (workspace.participatingTeamById.get(props.pkg.ownerTeamId)?.name ?? null)
    : null,
)

function viewMatchesStatusFilter(view: DiagramViewDto): boolean {
  return viewMatchesExplorerFilters(view, workspace.explorerFilters, workspace.explorerFilterEnv)
}

const isVisibleByFilter = computed(() => workspace.visibleExplorerPackageIds.has(props.pkg.id))

const childPackages = computed(() =>
  workspace.packages
    .filter((p) => p.parentPackageId === props.pkg.id)
    .sort((a, b) => a.sortOrder - b.sortOrder || a.name.localeCompare(b.name)),
)

function packageTreeHasMatch(packageId: string, q: string): boolean {
  const hasViewMatch = workspace.views.some(
    (v) => v.packageId === packageId && v.name.toLowerCase().includes(q),
  )
  if (hasViewMatch) return true

  const hasElMatch = workspace.viewpointElements.some(
    (e) =>
      e.packageId === packageId &&
      (e.title.toLowerCase().includes(q) || Boolean(e.alias && e.alias.toLowerCase().includes(q))),
  )
  if (hasElMatch) return true

  return workspace.packages
    .filter((p) => p.parentPackageId === packageId)
    .some((child) => packageTreeHasMatch(child.id, q))
}

const isExpanded = computed(() => {
  if (workspace.expandedPackageIds[props.pkg.id]) return true
  const q = props.searchQuery.trim().toLowerCase()
  if (!q) return false
  return packageTreeHasMatch(props.pkg.id, q)
})

function toggleExpanded() {
  workspace.setExplorerAnchor({ type: 'Package', id: props.pkg.id })
  workspace.togglePackageExpanded(props.pkg.id)
}

function isDefaultView(viewId: string): boolean {
  return workspace.project?.defaultViewId === viewId
}

async function handleToggleDefaultView(view: DiagramViewDto) {
  if (!workspace.canEdit) return
  const nextDefaultId = isDefaultView(view.id) ? null : view.id
  try {
    await workspace.setDefaultView(nextDefaultId)
    if (nextDefaultId) {
      toast.success(`„${view.name}“ als Standard-View für den Workspace festgelegt.`)
    } else {
      toast.info('Standard-View für den Workspace zurückgesetzt.')
    }
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Standard-View konnte nicht gespeichert werden.')
  }
}

async function handleDuplicateView(view: DiagramViewDto) {
  if (!workspace.canEdit) return
  try {
    const copy = await workspace.duplicateView(view.id)
    toast.success(`View „${copy.name}“ als Kopie angelegt.`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'View konnte nicht dupliziert werden.')
  }
}

async function handleExportViewJson(view: DiagramViewDto) {
  if (!workspace.project) return
  try {
    const filename = await exportViewAsJson(workspace.project.id, view.id, view.name)
    toast.success(`View als „${filename}“ exportiert.`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'JSON-Export der View fehlgeschlagen.')
  }
}

const allPackageViews = computed(() =>
  workspace.views
    .filter((v) => v.packageId === props.pkg.id)
    .sort((a, b) => (a.sortOrder ?? 0) - (b.sortOrder ?? 0) || a.name.localeCompare(b.name)),
)

const packageViews = computed(() => {
  const q = props.searchQuery.trim().toLowerCase()
  return allPackageViews.value.filter((v) => {
    if (!viewMatchesStatusFilter(v)) return false
    if (q && !v.name.toLowerCase().includes(q)) return false
    return true
  })
})

function viewStatusLabel(status?: ViewStatus): string {
  return VIEW_STATUS_LABELS[status ?? 'Draft']
}

function viewStatusClass(status?: ViewStatus): string {
  const st = status ?? 'Draft'
  if (st === 'Approved') return 'status-approved'
  if (st === 'InReview') return 'status-review'
  if (st === 'Deprecated') return 'status-deprecated'
  return 'status-draft'
}

const allPackageElements = computed(() =>
  workspace.viewpointElements
    .filter((e) => e.packageId === props.pkg.id)
    .sort((a, b) => (a.sortOrder ?? 0) - (b.sortOrder ?? 0) || a.title.localeCompare(b.title)),
)

const packageElements = computed(() => {
  const q = props.searchQuery.trim().toLowerCase()
  const base = workspace.ownedByMeFilter
    ? allPackageElements.value.filter((e) => workspace.isEntityOwnedByMe(e.ownerUserId))
    : allPackageElements.value
  if (!q) return base
  return base.filter(
    (e) =>
      e.title.toLowerCase().includes(q) ||
      Boolean(e.alias && e.alias.toLowerCase().includes(q)),
  )
})

async function handleDeletePackage() {
  if (!window.confirm(`Package „${props.pkg.name}“ inklusive Unter-Packages, Elemente und Views löschen?`)) {
    return
  }
  try {
    await workspace.deletePackage(props.pkg.id)
    toast.info(`Package „${props.pkg.name}“ gelöscht.`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Package konnte nicht gelöscht werden.')
  }
}

async function handleCopyViewLink(view: DiagramViewDto) {
  if (!view.shortCode) return
  const url = buildViewShareUrl(view.shortCode)
  const ok = await copyTextToClipboard(url)
  if (ok) {
    toast.success(`Link zu „${view.name}“ kopiert: ${url}`)
  } else {
    toast.error('Link konnte nicht in die Zwischenablage kopiert werden.')
  }
}

async function handleDeleteView(viewId: string, viewName: string) {
  if (!window.confirm(`View „${viewName}“ löschen? Die semantischen Elemente bleiben im Modell erhalten.`)) {
    return
  }
  try {
    await workspace.deleteView(viewId)
    toast.info(`View „${viewName}“ gelöscht.`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'View konnte nicht gelöscht werden.')
  }
}

async function handlePlaceInActiveView(el: ModelElementDto) {
  if (!workspace.activeViewId) return
  try {
    const res = await workspace.placeExistingElementInActiveView(el.id)
    const edgeCount = res.addedEdges?.length ?? 0
    toast.success(
      edgeCount > 0
        ? `„${getElementDisplayName(el)}“ in aktiver View platziert (${edgeCount} ${edgeCount === 1 ? 'Beziehung' : 'Beziehungen'} ergänzt).`
        : `„${getElementDisplayName(el)}“ in aktiver View platziert.`,
    )
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Element konnte nicht platziert werden.')
  }
}

function isPlacedInActiveView(elementId: string): boolean {
  return Boolean(workspace.activeView?.nodes.some((n) => n.elementId === elementId))
}

function buildReorderedIds(
  currentIds: string[],
  draggedId: string,
  targetId: string,
  position: 'before' | 'after',
): string[] {
  const withoutDragged = currentIds.filter((id) => id !== draggedId)
  const targetIdx = withoutDragged.indexOf(targetId)
  if (targetIdx < 0) return [...withoutDragged, draggedId]
  const insertAt = position === 'before' ? targetIdx : targetIdx + 1
  const next = [...withoutDragged]
  next.splice(insertAt, 0, draggedId)
  return next
}

// --- Drag start / end handlers ---
function onPackageDragStart(event: DragEvent) {
  if (!workspace.canEdit || !event.dataTransfer) {
    event.preventDefault()
    return
  }
  event.stopPropagation()
  event.dataTransfer.effectAllowed = 'move'
  event.dataTransfer.setData('application/x-eatool-tree-item', JSON.stringify({ type: 'Package', id: props.pkg.id }))
  event.dataTransfer.setData('text/plain', props.pkg.name)
  workspace.setDraggingTreeItem({
    type: 'Package',
    id: props.pkg.id,
    sourcePackageId: props.pkg.parentPackageId,
    sourceModelRootId: props.pkg.modelRootId,
  })
}

function onViewDragStart(event: DragEvent, view: DiagramViewDto) {
  if (!workspace.canEdit || !event.dataTransfer) {
    event.preventDefault()
    return
  }
  event.stopPropagation()
  event.dataTransfer.effectAllowed = 'move'
  event.dataTransfer.setData('application/x-eatool-tree-item', JSON.stringify({ type: 'View', id: view.id }))
  event.dataTransfer.setData('text/plain', view.name)
  workspace.setDraggingTreeItem({
    type: 'View',
    id: view.id,
    sourcePackageId: view.packageId,
  })
}

function onElementDragStart(event: DragEvent, el: ModelElementDto) {
  if (!workspace.canEdit || !event.dataTransfer) {
    event.preventDefault()
    return
  }
  event.stopPropagation()
  event.dataTransfer.effectAllowed = 'copyMove'
  event.dataTransfer.setData('application/x-eatool-element', el.id)
  event.dataTransfer.setData('application/x-eatool-tree-item', JSON.stringify({ type: 'Element', id: el.id }))
  event.dataTransfer.setData('text/plain', el.title)
  workspace.setDraggingTreeItem({
    type: 'Element',
    id: el.id,
    sourcePackageId: el.packageId,
  })
}

function onAnyDragEnd() {
  pkgDropZone.value = null
  viewDropTarget.value = null
  elDropTarget.value = null
  workspace.setDraggingTreeItem(null)
}

// --- Drop handlers on Package row ---
function onPackageDragOver(event: DragEvent) {
  if (!workspace.canEdit) return
  const dragged = workspace.draggingTreeItem
  if (!dragged) return

  if (dragged.type === 'Package') {
    if (dragged.id === props.pkg.id || workspace.isPackageDescendantOf(props.pkg.id, dragged.id)) {
      pkgDropZone.value = null
      return
    }
    const el = event.currentTarget as HTMLElement | null
    const rect = el?.getBoundingClientRect()
    const relY = rect && rect.height > 0 ? (event.clientY - rect.top) / rect.height : 0.5
    pkgDropZone.value = relY < 0.25 ? 'before' : relY > 0.75 ? 'after' : 'into'
  } else {
    // View or Element dragged onto a folder -> drop into folder
    pkgDropZone.value = 'into'
  }

  event.preventDefault()
  event.stopPropagation()
  if (event.dataTransfer) {
    event.dataTransfer.dropEffect = 'move'
  }
}

function onPackageDragLeave() {
  pkgDropZone.value = null
}

async function onPackageDrop(event: DragEvent) {
  const zone = pkgDropZone.value
  pkgDropZone.value = null
  if (!workspace.canEdit || !zone) return
  const dragged = workspace.draggingTreeItem
  if (!dragged) return

  event.preventDefault()
  event.stopPropagation()
  workspace.setDraggingTreeItem(null)

  try {
    if (dragged.type === 'Package') {
      if (dragged.id === props.pkg.id || workspace.isPackageDescendantOf(props.pkg.id, dragged.id)) {
        return
      }
      if (zone === 'into') {
        const orderedIds = [
          ...childPackages.value.map((p) => p.id).filter((id) => id !== dragged.id),
          dragged.id,
        ]
        workspace.setPackageExpanded(props.pkg.id, true)
        await workspace.reorderTreeItems({
          itemType: 'Package',
          targetPackageId: props.pkg.id,
          targetModelRootId: props.pkg.modelRootId,
          orderedIds,
        })
      } else {
        const siblings = workspace.packages
          .filter(
            (p) =>
              p.modelRootId === props.pkg.modelRootId &&
              p.parentPackageId === props.pkg.parentPackageId,
          )
          .sort((a, b) => a.sortOrder - b.sortOrder || a.name.localeCompare(b.name))
          .map((p) => p.id)
        const orderedIds = buildReorderedIds(siblings, dragged.id, props.pkg.id, zone)
        await workspace.reorderTreeItems({
          itemType: 'Package',
          targetPackageId: props.pkg.parentPackageId,
          targetModelRootId: props.pkg.modelRootId,
          orderedIds,
        })
      }
    } else if (dragged.type === 'View') {
      const orderedIds = [
        ...allPackageViews.value.map((v) => v.id).filter((id) => id !== dragged.id),
        dragged.id,
      ]
      workspace.setPackageExpanded(props.pkg.id, true)
      await workspace.reorderTreeItems({
        itemType: 'View',
        targetPackageId: props.pkg.id,
        orderedIds,
      })
    } else if (dragged.type === 'Element') {
      const orderedIds = [
        ...allPackageElements.value.map((e) => e.id).filter((id) => id !== dragged.id),
        dragged.id,
      ]
      workspace.setPackageExpanded(props.pkg.id, true)
      await workspace.reorderTreeItems({
        itemType: 'Element',
        targetPackageId: props.pkg.id,
        orderedIds,
      })
    }
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Verschieben fehlgeschlagen.')
  }
}

// --- Drop handlers on View row ---
function onViewDragOver(event: DragEvent, targetView: DiagramViewDto) {
  if (!workspace.canEdit) return
  const dragged = workspace.draggingTreeItem
  if (!dragged || dragged.type !== 'View' || dragged.id === targetView.id) return
  event.preventDefault()
  event.stopPropagation()
  if (event.dataTransfer) {
    event.dataTransfer.dropEffect = 'move'
  }
  const el = event.currentTarget as HTMLElement | null
  const rect = el?.getBoundingClientRect()
  const relY = rect && rect.height > 0 ? (event.clientY - rect.top) / rect.height : 0.5
  viewDropTarget.value = { id: targetView.id, zone: relY < 0.5 ? 'before' : 'after' }
}

function onViewDragLeave(viewId: string) {
  if (viewDropTarget.value?.id === viewId) {
    viewDropTarget.value = null
  }
}

async function onViewDrop(event: DragEvent, targetView: DiagramViewDto) {
  const drop = viewDropTarget.value
  viewDropTarget.value = null
  if (!workspace.canEdit || !drop || drop.id !== targetView.id) return
  const dragged = workspace.draggingTreeItem
  if (!dragged || dragged.type !== 'View' || dragged.id === targetView.id) return

  event.preventDefault()
  event.stopPropagation()
  workspace.setDraggingTreeItem(null)

  const currentIds = allPackageViews.value.map((v) => v.id)
  const orderedIds = buildReorderedIds(currentIds, dragged.id, targetView.id, drop.zone)

  try {
    await workspace.reorderTreeItems({
      itemType: 'View',
      targetPackageId: props.pkg.id,
      orderedIds,
    })
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'View konnte nicht neu sortiert werden.')
  }
}

// --- Drop handlers on Element row ---
function onElementDragOver(event: DragEvent, targetEl: ModelElementDto) {
  if (!workspace.canEdit) return
  const dragged = workspace.draggingTreeItem
  if (!dragged || dragged.type !== 'Element' || dragged.id === targetEl.id) return
  event.preventDefault()
  event.stopPropagation()
  if (event.dataTransfer) {
    event.dataTransfer.dropEffect = 'move'
  }
  const el = event.currentTarget as HTMLElement | null
  const rect = el?.getBoundingClientRect()
  const relY = rect && rect.height > 0 ? (event.clientY - rect.top) / rect.height : 0.5
  elDropTarget.value = { id: targetEl.id, zone: relY < 0.5 ? 'before' : 'after' }
}

function onElementDragLeave(elId: string) {
  if (elDropTarget.value?.id === elId) {
    elDropTarget.value = null
  }
}

async function onElementDrop(event: DragEvent, targetEl: ModelElementDto) {
  const drop = elDropTarget.value
  elDropTarget.value = null
  if (!workspace.canEdit || !drop || drop.id !== targetEl.id) return
  const dragged = workspace.draggingTreeItem
  if (!dragged || dragged.type !== 'Element' || dragged.id === targetEl.id) return

  event.preventDefault()
  event.stopPropagation()
  workspace.setDraggingTreeItem(null)

  const currentIds = allPackageElements.value.map((e) => e.id)
  const orderedIds = buildReorderedIds(currentIds, dragged.id, targetEl.id, drop.zone)

  try {
    await workspace.reorderTreeItems({
      itemType: 'Element',
      targetPackageId: props.pkg.id,
      orderedIds,
    })
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Element konnte nicht verschoben werden.')
  }
}
</script>

<template>
  <div v-if="isVisibleByFilter" class="pkg-branch">
    <div
      class="tree-row pkg-row"
      :class="{
        'is-draggable': canEditThisPackage,
        'is-dragging': workspace.draggingTreeItem?.type === 'Package' && workspace.draggingTreeItem.id === pkg.id,
        'drop-before': pkgDropZone === 'before',
        'drop-after': pkgDropZone === 'after',
        'drop-into': pkgDropZone === 'into',
        'is-revealed': highlightedKey === `Package:${pkg.id}`,
        'is-anchor': workspace.explorerAnchor?.type === 'Package' && workspace.explorerAnchor.id === pkg.id,
      }"
      :data-tree-item="`Package:${pkg.id}`"
      :draggable="canEditThisPackage"
      :style="{ paddingLeft: `${10 + depth * 14}px` }"
      @click="toggleExpanded"
      @dragstart="onPackageDragStart"
      @dragend="onAnyDragEnd"
      @dragover="onPackageDragOver"
      @dragleave="onPackageDragLeave"
      @drop="onPackageDrop"
    >
      <span class="chevron">
        <ChevronDown v-if="isExpanded" :size="13" />
        <ChevronRight v-else :size="13" />
      </span>
      <FolderOpen v-if="isExpanded" :size="14" class="folder-icon" />
      <Folder v-else :size="14" class="folder-icon" />
      <span
        class="row-label"
        :title="
          effectiveOwner.teamName
            ? `${pkg.name} · Pflegehoheit: ${effectiveOwner.teamName}${effectiveOwner.isInherited ? ' (vererbt)' : ''}`
            : pkg.name
        "
      >
        {{ pkg.name }}
      </span>
      <span
        v-if="explicitOwnerName"
        class="pkg-owner-pill"
        :title="`Pflegehoheit: ${explicitOwnerName}`"
      >
        {{ explicitOwnerName }}
      </span>

      <div v-if="canEditThisPackage" class="row-actions" @click.stop>
        <button
          class="mini-action"
          type="button"
          title="Unter-Package anlegen"
          @click="
            workspace.setPackageExpanded(pkg.id, true);
            emit('create-package', { modelRootId: pkg.modelRootId, parentPackageId: pkg.id })
          "
        >
          <FolderPlus :size="12" />
        </button>
        <button
          class="mini-action"
          type="button"
          title="View anlegen"
          @click="
            workspace.setPackageExpanded(pkg.id, true);
            emit('create-view', pkg.id)
          "
        >
          <LayoutGrid :size="12" />
        </button>
        <button
          class="mini-action"
          type="button"
          title="View aus JSON importieren"
          @click="
            workspace.setPackageExpanded(pkg.id, true);
            emit('import-view', pkg.id)
          "
        >
          <FileJson :size="12" />
        </button>
        <button
          class="mini-action"
          type="button"
          title="Element anlegen"
          @click="
            workspace.setPackageExpanded(pkg.id, true);
            emit('create-element', pkg.id)
          "
        >
          <Plus :size="12" />
        </button>
        <button
          class="mini-action danger"
          type="button"
          title="Package löschen"
          @click="handleDeletePackage"
        >
          <Trash2 :size="12" />
        </button>
      </div>
    </div>

    <div v-if="isExpanded" class="pkg-children">
      <!-- Views in this package -->
      <div
        v-for="view in packageViews"
        :key="view.id"
        class="tree-row view-row"
        :class="{
          active: workspace.viewSwitchingToId
            ? workspace.viewSwitchingToId === view.id
            : workspace.activeViewId === view.id,
          'is-loading': workspace.viewSwitchingToId === view.id,
          'is-draggable': workspace.canEdit,
          'is-dragging': workspace.draggingTreeItem?.type === 'View' && workspace.draggingTreeItem.id === view.id,
          'drop-before': viewDropTarget?.id === view.id && viewDropTarget.zone === 'before',
          'drop-after': viewDropTarget?.id === view.id && viewDropTarget.zone === 'after',
          'is-revealed': highlightedKey === `View:${view.id}`,
        }"
        :aria-busy="workspace.viewSwitchingToId === view.id ? 'true' : undefined"
        :data-tree-item="`View:${view.id}`"
        :draggable="workspace.canEdit"
        :style="{ paddingLeft: `${26 + depth * 14}px` }"
        @click="workspace.setActiveView(view.id)"
        @dragstart="onViewDragStart($event, view)"
        @dragend="onAnyDragEnd"
        @dragover="onViewDragOver($event, view)"
        @dragleave="onViewDragLeave(view.id)"
        @drop="onViewDrop($event, view)"
      >
        <GripVertical
          v-if="workspace.canEdit"
          :size="11"
          class="drag-grip"
          aria-hidden="true"
        />
        <span class="view-icon-slot">
          <LayoutGrid
            :size="13"
            class="view-icon"
            :class="[
              isArchiMateViewType(view.viewType) ? 'is-archi' : 'is-uml',
              { 'is-loading-fade-out': workspace.viewSwitchingToId === view.id },
            ]"
          />
          <Loader2
            v-if="workspace.viewSwitchingToId === view.id"
            :size="13"
            class="view-icon view-loading-spinner"
            aria-hidden="true"
          />
        </span>
        <span class="row-label" :title="`${view.name} · Status: ${viewStatusLabel(view.status)}`">
          {{ view.name }}
        </span>
        <span
          class="view-status-dot"
          :class="viewStatusClass(view.status)"
          :title="`Status: ${viewStatusLabel(view.status)}`"
        />
        <span
          v-if="view.isLocked"
          class="view-lock-icon"
          title="Schreibgeschützt"
        >
          <Lock :size="10" />
        </span>
        <span
          v-if="isDefaultView(view.id)"
          class="default-view-star"
          title="Standard-View dieses Workspaces"
        >
          <Star :size="11" fill="currentColor" />
        </span>
        <button
          v-if="workspace.canComment && workspace.getOpenCommentCount('View', view.id) > 0"
          type="button"
          class="tree-comment-badge"
          :title="`${workspace.getOpenCommentCount('View', view.id)} offene Kommentare auf dieser View`"
          @click.stop="workspace.openCommentsForTarget('View', view.id)"
        >
          <MessageSquare :size="9" />
          {{ workspace.getOpenCommentCount('View', view.id) }}
        </button>
        <span class="mini-count">{{ view.nodes.length }}</span>
        <div class="row-actions" @click.stop>
          <button
            v-if="workspace.canManageProject"
            class="mini-action star-action"
            :class="{ active: isDefaultView(view.id) }"
            type="button"
            :title="
              isDefaultView(view.id)
                ? 'Standard-View für den Workspace aufheben'
                : 'Als Standard-View für den Workspace festlegen'
            "
            @click="handleToggleDefaultView(view)"
          >
            <Star :size="12" :fill="isDefaultView(view.id) ? 'currentColor' : 'none'" />
          </button>
          <button
            v-if="canEditThisPackage"
            class="mini-action"
            type="button"
            title="View duplizieren"
            @click="handleDuplicateView(view)"
          >
            <Copy :size="12" />
          </button>
          <button
            class="mini-action"
            type="button"
            title="Als JSON exportieren"
            aria-label="Als JSON exportieren"
            @click="handleExportViewJson(view)"
          >
            <FileJson :size="12" />
          </button>
          <button
            v-if="view.shortCode"
            class="mini-action"
            type="button"
            title="Kurzlink zur View kopieren (Zugriff ab Rolle Lesen)"
            @click="handleCopyViewLink(view)"
          >
            <Link2 :size="12" />
          </button>
          <button
            v-if="workspace.canEdit"
            class="mini-action danger"
            type="button"
            title="View löschen"
            @click="handleDeleteView(view.id, view.name)"
          >
            <Trash2 :size="12" />
          </button>
        </div>
      </div>

      <!-- Elements in this package -->
      <div
        v-for="el in packageElements"
        :key="el.id"
        class="tree-row element-row"
        :class="{
          selected: workspace.selectedElementId === el.id,
          'in-view': isPlacedInActiveView(el.id),
          'is-draggable': workspace.canEdit,
          'is-dragging': workspace.draggingTreeItem?.type === 'Element' && workspace.draggingTreeItem.id === el.id,
          'drop-before': elDropTarget?.id === el.id && elDropTarget.zone === 'before',
          'drop-after': elDropTarget?.id === el.id && elDropTarget.zone === 'after',
          'is-revealed': highlightedKey === `Element:${el.id}`,
        }"
        :data-tree-item="`Element:${el.id}`"
        :draggable="workspace.canEdit"
        :title="
          workspace.canEdit
            ? `${getElementDisplayName(el)}${el.alias ? ` (${el.alias})` : ''} · Ziehen zum Sortieren, in Package verschieben oder auf der View platzieren`
            : `${getElementDisplayName(el)}${el.alias ? ` (${el.alias})` : ''}`
        "
        :style="{ paddingLeft: `${26 + depth * 14}px` }"
        @click="workspace.selectElement(el.id)"
        @dragstart="onElementDragStart($event, el)"
        @dragend="onAnyDragEnd"
        @dragover="onElementDragOver($event, el)"
        @dragleave="onElementDragLeave(el.id)"
        @drop="onElementDrop($event, el)"
      >
        <GripVertical
          v-if="workspace.canEdit"
          :size="11"
          class="drag-grip"
          aria-hidden="true"
        />
        <span
          class="el-icon-chip"
          :title="ELEMENT_TYPE_META[el.elementType].label"
          :style="{
            background: getElementPalette(el.elementType).header,
            color: getElementPalette(el.elementType).text,
            borderColor: getElementPalette(el.elementType).border,
          }"
        >
          <ArchiMateIcon :type="el.elementType" :size="12" />
        </span>
        <span class="row-label" :title="`${getElementDisplayName(el)}${el.alias ? ` (${el.alias})` : ''}`">
          {{ getElementDisplayName(el) }}
          <span v-if="el.alias" class="alias-tag">{{ el.alias }}</span>
        </span>
        <Link2
          v-if="workspace.hasCrossNotationLinks(el.id)"
          :size="11"
          class="cross-link-dot"
          title="Modellübergreifende Verknüpfung (ArchiMate ↔ UML)"
        />
        <button
          v-if="workspace.canComment && workspace.getOpenCommentCount('Element', el.id) > 0"
          type="button"
          class="tree-comment-badge"
          :title="`${workspace.getOpenCommentCount('Element', el.id)} offene Kommentare`"
          @click.stop="workspace.openCommentsForTarget('Element', el.id)"
        >
          <MessageSquare :size="9" />
          {{ workspace.getOpenCommentCount('Element', el.id) }}
        </button>
        <div v-if="workspace.canEdit" class="row-actions" @click.stop>
          <button
            v-if="workspace.activeViewId"
            class="mini-action place"
            type="button"
            title="In aktive View platzieren"
            @click="handlePlaceInActiveView(el)"
          >
            <MapPin :size="12" />
          </button>
        </div>
      </div>

      <!-- Nested child packages -->
      <PackageTreeNode
        v-for="child in childPackages"
        :key="child.id"
        :pkg="child"
        :depth="depth + 1"
        :search-query="searchQuery"
        :highlighted-key="highlightedKey"
        @create-package="emit('create-package', $event)"
        @create-view="emit('create-view', $event)"
        @import-view="emit('import-view', $event)"
        @create-element="emit('create-element', $event)"
      />
    </div>
  </div>
</template>

<style scoped>
.pkg-owner-pill {
  font-size: 0.62rem;
  font-weight: 600;
  padding: 1px 5px;
  border-radius: 999px;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  color: var(--text-muted);
  max-width: 78px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  flex-shrink: 0;
}

.view-status-dot {
  width: 7px;
  height: 7px;
  border-radius: 50%;
  flex-shrink: 0;
}

.view-status-dot.status-draft {
  background: #94a3b8;
}

.view-status-dot.status-review {
  background: #f59e0b;
}

.view-status-dot.status-approved {
  background: #10b981;
}

.view-status-dot.status-deprecated {
  background: #ef4444;
}

.view-lock-icon {
  display: inline-flex;
  align-items: center;
  color: var(--text-muted);
  flex-shrink: 0;
}
.tree-row {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 5px 8px;
  border-radius: 5px;
  cursor: pointer;
  user-select: none;
  font-size: 12.5px;
  color: var(--text-primary);
  position: relative;
}

.tree-row {
  --row-bg: var(--bg-hover);
}

.tree-row:hover {
  background: var(--bg-hover);
}

.tree-row:hover .row-actions,
.tree-row:focus-within .row-actions {
  opacity: 1;
  pointer-events: auto;
}

.tree-row.is-draggable {
  cursor: grab;
}

.tree-row.is-dragging {
  opacity: 0.45;
  cursor: grabbing;
}

.tree-row.drop-into {
  background: var(--accent-soft);
  box-shadow: inset 0 0 0 1.5px var(--accent);
}

.tree-row.drop-before::after,
.tree-row.drop-after::after {
  content: '';
  position: absolute;
  left: 8px;
  right: 8px;
  height: 2px;
  background: var(--accent);
  border-radius: 2px;
  pointer-events: none;
  z-index: 5;
}

.tree-row.drop-before::after {
  top: -1px;
}

.tree-row.drop-after::after {
  bottom: -1px;
}

.tree-row.is-anchor {
  --row-bg: var(--accent-soft);
  box-shadow: inset 2px 0 0 var(--accent);
  background: var(--accent-soft);
}

.tree-row.is-revealed {
  animation: tree-reveal-pulse 2s ease;
}

@keyframes tree-reveal-pulse {
  0% {
    background: #fde68a;
    box-shadow: inset 0 0 0 1.5px #f59e0b;
  }
  70% {
    background: #fef3c7;
    box-shadow: inset 0 0 0 1.5px #f59e0b;
  }
  100% {
    box-shadow: none;
  }
}

.chevron {
  display: inline-flex;
  color: var(--text-muted);
  flex-shrink: 0;
}

.folder-icon {
  color: #d97706;
  flex-shrink: 0;
}

.view-icon-slot {
  position: relative;
  width: 13px;
  height: 13px;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  flex-shrink: 0;
}

.view-icon.is-archi {
  color: #0284c7;
  flex-shrink: 0;
}

.view-icon.is-uml {
  color: var(--uml-border);
  flex-shrink: 0;
}

.view-icon-slot .view-icon.is-loading-fade-out {
  will-change: opacity;
  animation: tree-icon-hide-delayed 1.16s linear 0ms 1 both;
}

.view-icon-slot .view-loading-spinner {
  position: absolute;
  inset: 0;
  color: var(--accent);
  will-change: opacity, transform;
  transform: translateZ(0);
  animation:
    tree-spinner-reveal-delayed 1.16s linear 0ms 1 both,
    tree-spinner-spin 0.85s linear infinite;
}

@keyframes tree-icon-hide-delayed {
  0%,
  86% {
    opacity: 1;
  }
  100% {
    opacity: 0.001;
  }
}

@keyframes tree-spinner-reveal-delayed {
  0%,
  86% {
    opacity: 0.001;
  }
  100% {
    opacity: 1;
  }
}

@keyframes tree-spinner-spin {
  from {
    transform: rotate(0deg);
  }
  to {
    transform: rotate(360deg);
  }
}

@media (prefers-reduced-motion: reduce) {
  .view-icon-slot .view-loading-spinner {
    animation: tree-spinner-reveal-delayed 1.16s linear 0ms 1 both;
  }
}

.el-icon-chip {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 18px;
  height: 18px;
  border-radius: 4px;
  border: 1px solid transparent;
  flex-shrink: 0;
}

.row-label {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.alias-tag {
  font-family: var(--font-mono);
  font-size: 10.5px;
  color: var(--text-muted);
  margin-left: 4px;
}

.view-row.active {
  --row-bg: var(--accent-soft);
  background: var(--accent-soft);
  color: var(--archi-text);
  font-weight: 600;
}

.element-row.selected {
  --row-bg: #e2e8f0;
  background: #e2e8f0;
  font-weight: 600;
}

.element-row.in-view::before {
  content: '';
  width: 5px;
  height: 5px;
  border-radius: 999px;
  background: var(--success);
  position: absolute;
  left: 6px;
}

.drag-grip {
  color: var(--text-muted);
  opacity: 0;
  margin-left: -12px;
  margin-right: -3px;
  flex-shrink: 0;
  transition: opacity 0.12s ease;
}

.tree-row.is-draggable:hover .drag-grip {
  opacity: 0.7;
}

.mini-count {
  font-size: 10.5px;
  color: var(--text-muted);
  background: rgba(15, 23, 42, 0.06);
  padding: 0 5px;
  border-radius: 999px;
}

.tree-comment-badge {
  display: inline-flex;
  align-items: center;
  gap: 2.5px;
  border: none;
  border-radius: 999px;
  background: var(--warning-soft);
  color: #b45309;
  font-size: 10px;
  font-weight: 700;
  padding: 1px 5px;
  cursor: pointer;
  flex-shrink: 0;
}

.tree-comment-badge:hover {
  background: #fde68a;
}

.cross-link-dot {
  color: var(--purple);
  flex-shrink: 0;
}

/* Overlay: takes no layout space, fades in over the row end on hover */
.row-actions {
  position: absolute;
  top: 0;
  right: 0;
  bottom: 0;
  display: inline-flex;
  align-items: center;
  gap: 2px;
  padding: 0 4px 0 18px;
  border-radius: 0 5px 5px 0;
  background: linear-gradient(to right, transparent, var(--row-bg) 16px);
  opacity: 0;
  pointer-events: none;
  transition: opacity 0.12s ease;
}

.mini-action {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 21px;
  height: 21px;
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

.mini-action.place:hover {
  background: var(--accent-soft);
  color: var(--accent);
}

.mini-action.danger:hover {
  background: var(--danger-soft);
  color: var(--danger);
}

.default-view-star {
  display: inline-flex;
  align-items: center;
  color: #d97706;
  flex-shrink: 0;
}

.mini-action.star-action.active,
.mini-action.star-action:hover {
  color: #d97706;
  background: #fef3c7;
}
</style>
