<script setup lang="ts">
import { relationshipEndLabel } from '@/utils/relationshipEndpoints'
import { computed, toRef } from 'vue'
import {
  MessageSquare,
  Search,
  LayoutGrid,
  Box,
  GitBranch,
  CheckCircle2,
  ArrowUpRight,
} from 'lucide-vue-next'
import { useWorkspaceStore } from '@/stores/workspace'
import type { CommentDto, CommentTargetType } from '@/types/models'

/**
 * Comment overview as a page of the area "Kommentare" (REQ-IA-03 BN-41). Replaces the former drawer; jumping to a
 * thread switches to the area "Modell" and opens the thread there.
 */
const emit = defineEmits<{
  'show-in-model': []
}>()

const workspace = useWorkspaceStore()

type ScopeFilter = 'activeView' | 'project'

// BN-13: filter and search text survive switching areas.
const commentsState = workspace.areaState.comments
const scopeFilter = computed<ScopeFilter>({
  get: () => commentsState.scope ?? (workspace.activeView ? 'activeView' : 'project'),
  set: (value) => {
    commentsState.scope = value
  },
})
const typeFilter = toRef(commentsState, 'type')
const statusFilter = toRef(commentsState, 'status')
const searchQuery = toRef(commentsState, 'searchQuery')

interface OverviewThreadItem {
  root: CommentDto
  replyCount: number
  lastActivityAt: string
  targetLabel: string
  targetSubLabel: string
  inActiveView: boolean
}

const activeViewTargetSets = computed(() => {
  const view = workspace.activeView
  if (!view) {
    return {
      viewId: null as string | null,
      elementIds: new Set<string>(),
      relationshipIds: new Set<string>(),
    }
  }
  return {
    viewId: view.id,
    elementIds: new Set(view.nodes.map((n) => n.elementId)),
    relationshipIds: new Set(view.edges.map((e) => e.relationshipId)),
  }
})

function resolveTargetInfo(
  targetType: CommentTargetType,
  targetId: string,
): { label: string; subLabel: string } {
  if (targetType === 'View') {
    const v = workspace.viewById.get(targetId)
    return {
      label: v?.name ?? 'Gelöschte View',
      subLabel: v ? workspace.getPackagePathLabel(v.packageId) : '',
    }
  }
  if (targetType === 'Element') {
    const el = workspace.elementById.get(targetId)
    return {
      label: el ? `${el.title}${el.alias ? ` (${el.alias})` : ''}` : 'Gelöschtes Element',
      subLabel: el ? workspace.getPackagePathLabel(el.packageId) : '',
    }
  }
  const rel = workspace.relationshipById.get(targetId)
  if (!rel) {
    return { label: 'Gelöschte Beziehung', subLabel: '' }
  }
  const src = relationshipEndLabel(rel.sourceElementId, rel.sourceRelationshipId, workspace.elementById, workspace.relationshipById)
  const tgt = relationshipEndLabel(rel.targetElementId, rel.targetRelationshipId, workspace.elementById, workspace.relationshipById)
  return {
    label: `${src} → ${tgt}`,
    subLabel: rel.name ? `${rel.relationshipType} · „${rel.name}“` : rel.relationshipType,
  }
}

const allThreadItems = computed<OverviewThreadItem[]>(() => {
  const roots: CommentDto[] = []
  const replyCounts = new Map<string, number>()
  const latestActivity = new Map<string, string>()

  for (const c of workspace.comments) {
    if (c.parentCommentId === null) {
      roots.push(c)
      const prev = latestActivity.get(c.id)
      if (!prev || c.createdAt > prev) {
        latestActivity.set(c.id, c.createdAt)
      }
    } else {
      replyCounts.set(c.parentCommentId, (replyCounts.get(c.parentCommentId) ?? 0) + 1)
      const prev = latestActivity.get(c.parentCommentId)
      if (!prev || c.createdAt > prev) {
        latestActivity.set(c.parentCommentId, c.createdAt)
      }
    }
  }

  const av = activeViewTargetSets.value

  return roots
    .map((root) => {
      const info = resolveTargetInfo(root.targetType, root.targetId)
      const inActiveView =
        (root.targetType === 'View' && root.targetId === av.viewId) ||
        (root.targetType === 'Element' && av.elementIds.has(root.targetId)) ||
        (root.targetType === 'Relationship' && av.relationshipIds.has(root.targetId))
      return {
        root,
        replyCount: replyCounts.get(root.id) ?? 0,
        lastActivityAt: latestActivity.get(root.id) ?? root.createdAt,
        targetLabel: info.label,
        targetSubLabel: info.subLabel,
        inActiveView,
      }
    })
    .sort((a, b) => b.lastActivityAt.localeCompare(a.lastActivityAt))
})

const filteredItems = computed(() => {
  const q = searchQuery.value.trim().toLowerCase()
  return allThreadItems.value.filter((item) => {
    if (scopeFilter.value === 'activeView' && !item.inActiveView) return false
    if (typeFilter.value !== 'all' && item.root.targetType !== typeFilter.value) return false
    if (statusFilter.value === 'open' && item.root.isResolved) return false
    if (statusFilter.value === 'resolved' && !item.root.isResolved) return false
    if (q) {
      const hay = `${item.root.body} ${item.root.authorDisplayName} ${item.targetLabel} ${item.targetSubLabel}`.toLowerCase()
      if (!hay.includes(q)) return false
    }
    return true
  })
})

const openInActiveViewCount = computed(
  () => allThreadItems.value.filter((i) => i.inActiveView && !i.root.isResolved).length,
)
const openInProjectCount = computed(
  () => allThreadItems.value.filter((i) => !i.root.isResolved).length,
)

function targetTypeLabel(t: CommentTargetType): string {
  switch (t) {
    case 'View':
      return 'View'
    case 'Element':
      return 'Element'
    case 'Relationship':
      return 'Beziehung'
  }
}

function formatDateRelative(iso: string): string {
  const ts = new Date(iso).getTime()
  if (!Number.isFinite(ts)) return iso
  const diffSec = Math.floor((Date.now() - ts) / 1000)
  if (diffSec < 60) return 'gerade eben'
  const diffMin = Math.floor(diffSec / 60)
  if (diffMin < 60) return `vor ${diffMin} Min.`
  const diffHours = Math.floor(diffMin / 60)
  if (diffHours < 24) return `vor ${diffHours} Std.`
  const diffDays = Math.floor(diffHours / 24)
  if (diffDays < 7) return `vor ${diffDays} T.`
  return new Date(iso).toLocaleDateString('de-DE')
}

async function handleSelectThread(item: OverviewThreadItem) {
  emit('show-in-model')
  await workspace.openCommentsForTarget(item.root.targetType, item.root.targetId)
}
</script>

<template>
  <section class="comments-area" aria-label="Kommentar-Übersicht">
    <div class="drawer-header">
      <div class="drawer-title-group">
        <MessageSquare :size="16" class="drawer-icon" />
        <h2>Kommentare</h2>
        <span class="badge badge-neutral">{{ openInProjectCount }} offen</span>
      </div>
    </div>

      <!-- Scope Switcher -->
      <div class="drawer-controls">
        <div class="scope-tabs">
          <button
            type="button"
            class="scope-tab"
            :class="{ active: scopeFilter === 'activeView' }"
            :disabled="!workspace.activeView"
            @click="scopeFilter = 'activeView'"
          >
            Aktuelle View
            <span class="tab-count">{{ openInActiveViewCount }}</span>
          </button>
          <button
            type="button"
            class="scope-tab"
            :class="{ active: scopeFilter === 'project' }"
            @click="scopeFilter = 'project'"
          >
            Gesamter Workspace
            <span class="tab-count">{{ openInProjectCount }}</span>
          </button>
        </div>

        <!-- Search -->
        <div class="search-wrap">
          <Search :size="13" class="search-icon" />
          <input
            v-model="searchQuery"
            type="text"
            class="search-input"
            placeholder="Kommentare, Autoren oder Ziele durchsuchen …"
          />
        </div>

        <!-- Type & Status filters -->
        <div class="filter-row">
          <div class="chip-group">
            <button
              type="button"
              class="filter-chip"
              :class="{ active: typeFilter === 'all' }"
              @click="typeFilter = 'all'"
            >
              Alle
            </button>
            <button
              type="button"
              class="filter-chip"
              :class="{ active: typeFilter === 'View' }"
              @click="typeFilter = 'View'"
            >
              Views
            </button>
            <button
              type="button"
              class="filter-chip"
              :class="{ active: typeFilter === 'Element' }"
              @click="typeFilter = 'Element'"
            >
              Elemente
            </button>
            <button
              type="button"
              class="filter-chip"
              :class="{ active: typeFilter === 'Relationship' }"
              @click="typeFilter = 'Relationship'"
            >
              Beziehungen
            </button>
          </div>

          <select v-model="statusFilter" class="status-select" aria-label="Statusfilter">
            <option value="open">Offen</option>
            <option value="resolved">Erledigt</option>
            <option value="all">Alle Status</option>
          </select>
        </div>
      </div>

      <!-- Thread List -->
      <div class="drawer-body">
        <div v-if="filteredItems.length === 0" class="drawer-empty">
          <MessageSquare :size="24" class="empty-ico" />
          <p>Keine passenden Kommentare gefunden.</p>
        </div>

        <button
          v-for="item in filteredItems"
          :key="item.root.id"
          type="button"
          class="overview-card"
          :class="{ resolved: item.root.isResolved }"
          @click="handleSelectThread(item)"
        >
          <div class="card-top">
            <span class="target-type-pill" :class="`type-${item.root.targetType.toLowerCase()}`">
              <LayoutGrid v-if="item.root.targetType === 'View'" :size="11" />
              <Box v-else-if="item.root.targetType === 'Element'" :size="11" />
              <GitBranch v-else :size="11" />
              {{ targetTypeLabel(item.root.targetType) }}
            </span>

            <span v-if="item.root.isResolved" class="resolved-pill">
              <CheckCircle2 :size="11" /> Erledigt
            </span>
            <span v-else class="jump-hint">
              Öffnen <ArrowUpRight :size="12" />
            </span>
          </div>

          <div class="card-target-name">{{ item.targetLabel }}</div>
          <div v-if="item.targetSubLabel" class="card-target-sub">{{ item.targetSubLabel }}</div>

          <p class="card-excerpt">{{ item.root.body }}</p>

          <div class="card-meta">
            <strong>{{ item.root.authorDisplayName }}</strong>
            <span>· {{ formatDateRelative(item.lastActivityAt) }}</span>
            <span v-if="item.replyCount > 0" class="reply-badge">
              · {{ item.replyCount }} Antwort{{ item.replyCount === 1 ? '' : 'en' }}
            </span>
          </div>
        </button>
      </div>
  </section>
</template>

<style scoped>
.comments-area {
  flex: 1;
  min-width: 0;
  max-width: 960px;
  margin: 0 auto;
  border-left: 1px solid var(--border);
  border-right: 1px solid var(--border);
  height: 100%;
  background: var(--bg-surface);
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.drawer-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 13px 16px;
  border-bottom: 1px solid var(--border);
}

.drawer-title-group {
  display: flex;
  align-items: center;
  gap: 8px;
}

.drawer-title-group h2 {
  margin: 0;
  font-size: 14.5px;
  font-weight: 700;
}

.drawer-icon {
  color: var(--accent);
}

.drawer-controls {
  padding: 10px 14px;
  border-bottom: 1px solid var(--border);
  background: var(--bg-subtle);
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.scope-tabs {
  display: flex;
  gap: 4px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: 6px;
  padding: 2px;
}

.scope-tab {
  flex: 1;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  border: none;
  background: transparent;
  padding: 5px 8px;
  border-radius: 4px;
  font-size: 12px;
  font-weight: 600;
  color: var(--text-secondary);
  cursor: pointer;
}

.scope-tab:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}

.scope-tab.active {
  background: var(--accent-soft);
  color: var(--accent);
}

.tab-count {
  font-size: 10.5px;
  padding: 0 6px;
  border-radius: 999px;
  background: rgba(15, 23, 42, 0.08);
}

.scope-tab.active .tab-count {
  background: var(--accent);
  color: #ffffff;
}

.search-wrap {
  position: relative;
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
  padding: 6px 8px 6px 28px;
  border: 1px solid var(--border-strong);
  border-radius: 5px;
  background: var(--bg-surface);
  font-size: 12px;
}

.search-input:focus {
  outline: none;
  border-color: var(--accent);
}

.filter-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
  flex-wrap: wrap;
}

.chip-group {
  display: flex;
  gap: 4px;
  flex-wrap: wrap;
}

.filter-chip {
  border: 1px solid var(--border);
  background: var(--bg-surface);
  color: var(--text-secondary);
  border-radius: 999px;
  padding: 2px 8px;
  font-size: 11px;
  font-weight: 600;
  cursor: pointer;
}

.filter-chip:hover {
  border-color: var(--border-strong);
  color: var(--text-primary);
}

.filter-chip.active {
  background: var(--accent);
  border-color: var(--accent);
  color: #ffffff;
}

.status-select {
  border: 1px solid var(--border-strong);
  border-radius: 5px;
  background: var(--bg-surface);
  padding: 2px 6px;
  font-size: 11.5px;
  color: var(--text-primary);
}

.drawer-body {
  flex: 1;
  overflow-y: auto;
  padding: 12px 14px;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.drawer-empty {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  text-align: center;
  gap: 8px;
  padding: 36px 16px;
  color: var(--text-muted);
  font-size: 12.5px;
}

.empty-ico {
  opacity: 0.45;
}

.overview-card {
  width: 100%;
  text-align: left;
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  background: var(--bg-surface);
  padding: 10px 12px;
  display: flex;
  flex-direction: column;
  gap: 4px;
  cursor: pointer;
  transition: border-color 0.12s ease, box-shadow 0.12s ease, background 0.12s ease;
}

.overview-card:hover {
  border-color: var(--accent);
  background: #f8fbff;
  box-shadow: var(--shadow-xs);
}

.overview-card.resolved {
  opacity: 0.85;
  background: var(--bg-subtle);
}

.card-top {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
}

.target-type-pill {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  padding: 1px 7px;
  border-radius: 999px;
  font-size: 10.5px;
  font-weight: 700;
}

.type-view {
  background: var(--accent-soft);
  color: var(--accent);
}

.type-element {
  background: #f3e8ff;
  color: #6d28d9;
}

.type-relationship {
  background: #fef3c7;
  color: #b45309;
}

.resolved-pill {
  display: inline-flex;
  align-items: center;
  gap: 3px;
  font-size: 10.5px;
  font-weight: 600;
  color: #166534;
}

.jump-hint {
  display: inline-flex;
  align-items: center;
  gap: 2px;
  font-size: 11px;
  font-weight: 600;
  color: var(--accent);
}

.card-target-name {
  font-size: 12.5px;
  font-weight: 700;
  color: var(--text-primary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.card-target-sub {
  font-size: 11px;
  color: var(--text-muted);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.card-excerpt {
  margin: 3px 0;
  font-size: 12px;
  color: var(--text-secondary);
  display: -webkit-box;
  -webkit-line-clamp: 3;
  -webkit-box-orient: vertical;
  overflow: hidden;
  white-space: pre-wrap;
}

.card-meta {
  display: flex;
  align-items: center;
  gap: 4px;
  flex-wrap: wrap;
  font-size: 11px;
  color: var(--text-muted);
}

.card-meta strong {
  color: var(--text-secondary);
}

.reply-badge {
  color: var(--accent);
  font-weight: 600;
}
</style>
