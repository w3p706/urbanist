<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import {
  MessageSquare,
  Send,
  Reply,
  CheckCircle2,
  RotateCcw,
  Pencil,
  Trash2,
  X,
  Check,
} from 'lucide-vue-next'
import { useAuthStore } from '@/stores/auth'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import { renderMarkdown } from '@/utils/markdown'
import MentionTextarea from '@/components/MentionTextarea.vue'
import type { CommentDto, CommentTargetType } from '@/types/models'

const props = defineProps<{
  targetType: CommentTargetType
  targetId: string
  targetLabel: string
}>()

const auth = useAuthStore()
const workspace = useWorkspaceStore()
const toast = useToastStore()

type StatusFilter = 'open' | 'resolved' | 'all'
const statusFilter = ref<StatusFilter>('open')

// New root thread composer
const newBody = ref('')
const submittingNew = ref(false)

// Inline reply state
const replyingToId = ref<string | null>(null)
const replyBody = ref('')
const submittingReply = ref(false)

// Inline edit state
const editingId = ref<string | null>(null)
const editBody = ref('')
const savingEdit = ref(false)

// Per-comment action busy tracking
const busyIds = ref<Record<string, boolean>>({})

watch(
  () => [props.targetType, props.targetId] as const,
  () => {
    newBody.value = ''
    replyingToId.value = null
    replyBody.value = ''
    editingId.value = null
    editBody.value = ''
  },
)

interface CommentThread {
  root: CommentDto
  replies: CommentDto[]
}

const allTargetComments = computed(() =>
  workspace.getCommentsForTarget(props.targetType, props.targetId),
)

const allThreads = computed<CommentThread[]>(() => {
  const roots: CommentDto[] = []
  const repliesByParent = new Map<string, CommentDto[]>()

  for (const c of allTargetComments.value) {
    if (c.parentCommentId === null) {
      roots.push(c)
    } else {
      const list = repliesByParent.get(c.parentCommentId)
      if (list) list.push(c)
      else repliesByParent.set(c.parentCommentId, [c])
    }
  }

  // Newest open threads first, or chronological — keep chronological with newest at bottom/top?
  // Newest threads first makes active discussions immediately visible in a scrollable inspector.
  return roots
    .map((root) => ({
      root,
      replies: repliesByParent.get(root.id) ?? [],
    }))
    .sort((a, b) => b.root.createdAt.localeCompare(a.root.createdAt))
})

const openCount = computed(() => allThreads.value.filter((t) => !t.root.isResolved).length)
const resolvedCount = computed(() => allThreads.value.filter((t) => t.root.isResolved).length)

const visibleThreads = computed(() => {
  if (statusFilter.value === 'open') return allThreads.value.filter((t) => !t.root.isResolved)
  if (statusFilter.value === 'resolved') return allThreads.value.filter((t) => t.root.isResolved)
  return allThreads.value
})

const targetTypeLabel = computed(() => {
  switch (props.targetType) {
    case 'View':
      return 'View'
    case 'Element':
      return 'Element'
    case 'Relationship':
      return 'Beziehung'
  }
})

const avatarColors = ['#0284c7', '#6366f1', '#0f766e', '#d97706', '#7c3aed', '#db2777']

function getUserColor(userId: string): string {
  let hash = 0
  for (let i = 0; i < userId.length; i++) {
    hash = (hash * 31 + userId.charCodeAt(i)) % 997
  }
  return avatarColors[Math.abs(hash) % avatarColors.length]
}

function getInitials(name: string): string {
  const parts = name.trim().split(/\s+/)
  if (parts.length >= 2) return (parts[0][0] + parts[1][0]).toUpperCase()
  return name.slice(0, 2).toUpperCase() || '?'
}

function formatDateFull(iso: string): string {
  try {
    return new Date(iso).toLocaleString('de-DE', {
      day: '2-digit',
      month: '2-digit',
      year: 'numeric',
      hour: '2-digit',
      minute: '2-digit',
    })
  } catch {
    return iso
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
  return formatDateFull(iso)
}

function canEditComment(comment: CommentDto): boolean {
  return Boolean(workspace.canComment && auth.user && comment.authorUserId === auth.user.id)
}

function canDeleteComment(comment: CommentDto): boolean {
  if (!workspace.canComment || !auth.user) return false
  return comment.authorUserId === auth.user.id || workspace.canEdit
}

function escapeRegExp(str: string): string {
  return str.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
}

function escapeHtml(text: string): string {
  return text
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&#39;')
}

function extractMentionedUserIdsFromText(text: string): string[] {
  if (!text.includes('@') || workspace.mentionableUsers.length === 0) return []
  const ids: string[] = []
  const myId = auth.user?.id
  const sorted = [...workspace.mentionableUsers].sort(
    (a, b) => b.displayName.length - a.displayName.length,
  )
  for (const user of sorted) {
    if (user.id === myId) continue
    const tokens = [user.displayName.trim(), user.email.trim()].filter(Boolean)
    const matched = tokens.some((token) => {
      const esc = escapeRegExp(token)
      const re = new RegExp(`(?:^|(?<=[^\\p{L}\\p{N}_]))@(?:\\[${esc}\\]|${esc})(?=$|[^\\p{L}\\p{N}_])`, 'iu')
      return re.test(text)
    })
    if (matched) ids.push(user.id)
  }
  return ids
}

function renderCommentHtml(body: string): string {
  const html = renderMarkdown(body)
  if (!html || !html.includes('@') || workspace.mentionableUsers.length === 0) {
    return html
  }

  const sorted = [...workspace.mentionableUsers].sort(
    (a, b) => b.displayName.length - a.displayName.length,
  )

  // Highlight mentions only in text nodes (skip HTML tags and <code>/<pre> blocks)
  const parts = html.split(/(<[^>]+>)/g)
  let insideCode = 0

  for (let i = 0; i < parts.length; i++) {
    const part = parts[i]
    if (!part) continue
    if (part.startsWith('<')) {
      if (/^<(?:code|pre)\b/i.test(part)) insideCode++
      else if (/^<\/(?:code|pre)>/i.test(part)) insideCode = Math.max(0, insideCode - 1)
      continue
    }
    if (insideCode > 0 || !part.includes('@')) continue

    let updated = part
    for (const user of sorted) {
      const safeDisplay = escapeHtml(user.displayName.trim())
      const safeEmail = escapeHtml(user.email.trim())
      const variants = [safeDisplay, safeEmail].filter(Boolean)
      for (const variant of variants) {
        const esc = escapeRegExp(variant)
        const re = new RegExp(
          `(^|[^\\p{L}\\p{N}_])@(?:\\[${esc}\\]|${esc})(?=$|[^\\p{L}\\p{N}_])`,
          'giu',
        )
        updated = updated.replace(
          re,
          `$1<span class="mention-pill" title="${escapeHtml(user.email)}">@${safeDisplay}</span>`,
        )
      }
    }
    parts[i] = updated
  }

  return parts.join('')
}

async function submitNewThread() {
  const trimmed = newBody.value.trim()
  if (!trimmed || submittingNew.value || !workspace.canComment) return
  submittingNew.value = true
  try {
    await workspace.createComment({
      targetType: props.targetType,
      targetId: props.targetId,
      body: trimmed,
      mentionedUserIds: extractMentionedUserIdsFromText(trimmed),
    })
    newBody.value = ''
    if (statusFilter.value === 'resolved') {
      statusFilter.value = 'open'
    }
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Kommentar konnte nicht erstellt werden.')
  } finally {
    submittingNew.value = false
  }
}

function startReply(rootId: string) {
  editingId.value = null
  replyingToId.value = replyingToId.value === rootId ? null : rootId
  replyBody.value = ''
}

async function submitReply(rootId: string) {
  const trimmed = replyBody.value.trim()
  if (!trimmed || submittingReply.value || !workspace.canComment) return
  submittingReply.value = true
  try {
    await workspace.createComment({
      targetType: props.targetType,
      targetId: props.targetId,
      body: trimmed,
      parentCommentId: rootId,
      mentionedUserIds: extractMentionedUserIdsFromText(trimmed),
    })
    replyBody.value = ''
    replyingToId.value = null
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Antwort konnte nicht gesendet werden.')
  } finally {
    submittingReply.value = false
  }
}

function startEdit(comment: CommentDto) {
  replyingToId.value = null
  editingId.value = comment.id
  editBody.value = comment.body
}

function cancelEdit() {
  editingId.value = null
  editBody.value = ''
}

async function saveEdit(commentId: string) {
  const trimmed = editBody.value.trim()
  if (!trimmed || savingEdit.value) return
  savingEdit.value = true
  try {
    await workspace.updateComment(commentId, trimmed, extractMentionedUserIdsFromText(trimmed))
    editingId.value = null
    editBody.value = ''
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Kommentar konnte nicht aktualisiert werden.')
  } finally {
    savingEdit.value = false
  }
}

async function toggleResolve(root: CommentDto) {
  if (busyIds.value[root.id]) return
  busyIds.value[root.id] = true
  try {
    const nextState = !root.isResolved
    await workspace.resolveComment(root.id, nextState)
    toast.info(nextState ? 'Thread als erledigt markiert.' : 'Thread wieder geöffnet.')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Status konnte nicht geändert werden.')
  } finally {
    delete busyIds.value[root.id]
  }
}

async function handleDelete(comment: CommentDto, isRoot: boolean, replyCount: number) {
  if (busyIds.value[comment.id]) return
  const msg =
    isRoot && replyCount > 0
      ? `Diesen Kommentar-Thread inklusive ${replyCount} Antwort${replyCount === 1 ? '' : 'en'} unwiderruflich löschen?`
      : 'Diesen Kommentar unwiderruflich löschen?'
  if (!window.confirm(msg)) return

  busyIds.value[comment.id] = true
  try {
    await workspace.deleteComment(comment.id)
    if (editingId.value === comment.id) cancelEdit()
    if (replyingToId.value === comment.id) replyingToId.value = null
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Kommentar konnte nicht gelöscht werden.')
  } finally {
    delete busyIds.value[comment.id]
  }
}
</script>

<template>
  <div class="comments-panel">
    <!-- Target Context Banner -->
    <div class="comments-context">
      <div class="context-row">
        <span class="badge badge-neutral">{{ targetTypeLabel }}</span>
        <span class="context-target-name" :title="targetLabel">{{ targetLabel }}</span>
      </div>

      <!-- Status Filter Pills -->
      <div class="filter-pills" role="tablist">
        <button
          type="button"
          class="filter-pill"
          :class="{ active: statusFilter === 'open' }"
          @click="statusFilter = 'open'"
        >
          Offen <span class="pill-count">{{ openCount }}</span>
        </button>
        <button
          type="button"
          class="filter-pill"
          :class="{ active: statusFilter === 'resolved' }"
          @click="statusFilter = 'resolved'"
        >
          Erledigt <span class="pill-count">{{ resolvedCount }}</span>
        </button>
        <button
          type="button"
          class="filter-pill"
          :class="{ active: statusFilter === 'all' }"
          @click="statusFilter = 'all'"
        >
          Alle <span class="pill-count">{{ allThreads.length }}</span>
        </button>
      </div>
    </div>

    <!-- New Comment Thread Composer -->
    <div v-if="workspace.canComment" class="composer-box">
      <MentionTextarea
        v-model="newBody"
        :rows="3"
        :maxlength="4000"
        placeholder="Neuen Kommentar schreiben … (@ zum Erwähnen · Strg/Cmd+Enter zum Senden)"
        @submit="submitNewThread"
      />
      <div class="composer-footer">
        <span class="composer-hint">Markdown &amp; @Erwähnungen (E-Mail-Bündelung nach 5 Min.)</span>
        <button
          type="button"
          class="btn btn-primary btn-xs"
          :disabled="!newBody.trim() || submittingNew"
          @click="submitNewThread"
        >
          <Send :size="12" />
          {{ submittingNew ? 'Sendet …' : 'Kommentieren' }}
        </button>
      </div>
    </div>

    <!-- Thread List -->
    <div class="threads-list">
      <div v-if="visibleThreads.length === 0" class="empty-threads">
        <MessageSquare :size="20" class="empty-icon" />
        <p v-if="allThreads.length === 0">
          Noch keine Kommentare für diese {{ targetTypeLabel }}.
        </p>
        <p v-else-if="statusFilter === 'open'">
          Alle Kommentare sind erledigt.
          <button type="button" class="inline-link" @click="statusFilter = 'resolved'">
            Erledigte anzeigen ({{ resolvedCount }})
          </button>
        </p>
        <p v-else>Keine erledigten Kommentare vorhanden.</p>
      </div>

      <article
        v-for="thread in visibleThreads"
        :key="thread.root.id"
        class="thread-card"
        :class="{ resolved: thread.root.isResolved }"
      >
        <!-- Resolved Banner -->
        <div v-if="thread.root.isResolved" class="resolved-banner">
          <CheckCircle2 :size="12" />
          <span>
            Erledigt
            <template v-if="thread.root.resolvedByDisplayName">
              von {{ thread.root.resolvedByDisplayName }}
            </template>
            <template v-if="thread.root.resolvedAt">
              · {{ formatDateRelative(thread.root.resolvedAt) }}
            </template>
          </span>
        </div>

        <!-- Root Comment -->
        <div class="comment-item">
          <div class="comment-head">
            <span
              class="comment-avatar"
              :style="{ background: getUserColor(thread.root.authorUserId) }"
            >
              {{ getInitials(thread.root.authorDisplayName) }}
            </span>
            <div class="comment-meta">
              <strong class="comment-author">{{ thread.root.authorDisplayName }}</strong>
              <span class="comment-time" :title="formatDateFull(thread.root.createdAt)">
                {{ formatDateRelative(thread.root.createdAt) }}
                <template v-if="thread.root.updatedAt"> · bearbeitet</template>
              </span>
            </div>

            <div class="comment-actions">
              <button
                v-if="workspace.canComment"
                type="button"
                class="icon-btn"
                :class="{ 'resolved-btn': thread.root.isResolved }"
                :disabled="Boolean(busyIds[thread.root.id])"
                :title="thread.root.isResolved ? 'Thread wieder öffnen' : 'Als erledigt markieren'"
                @click="toggleResolve(thread.root)"
              >
                <RotateCcw v-if="thread.root.isResolved" :size="13" />
                <CheckCircle2 v-else :size="13" />
              </button>
              <button
                v-if="canEditComment(thread.root)"
                type="button"
                class="icon-btn"
                title="Kommentar bearbeiten"
                @click="startEdit(thread.root)"
              >
                <Pencil :size="12" />
              </button>
              <button
                v-if="canDeleteComment(thread.root)"
                type="button"
                class="icon-btn danger"
                :disabled="Boolean(busyIds[thread.root.id])"
                title="Thread löschen"
                @click="handleDelete(thread.root, true, thread.replies.length)"
              >
                <Trash2 :size="12" />
              </button>
            </div>
          </div>

          <!-- Edit form or Markdown body -->
          <div v-if="editingId === thread.root.id" class="inline-edit-box">
            <MentionTextarea
              v-model="editBody"
              :rows="3"
              :maxlength="4000"
              @submit="saveEdit(thread.root.id)"
            />
            <div class="inline-edit-actions">
              <button
                type="button"
                class="btn btn-primary btn-xs"
                :disabled="!editBody.trim() || savingEdit"
                @click="saveEdit(thread.root.id)"
              >
                <Check :size="12" /> Speichern
              </button>
              <button type="button" class="btn btn-ghost btn-xs" @click="cancelEdit">
                <X :size="12" /> Abbrechen
              </button>
            </div>
          </div>
          <!-- Safe HTML produced exclusively by escape-first renderCommentHtml() -->
          <!-- eslint-disable-next-line vue/no-v-html -->
          <div v-else class="comment-body md-rendered" v-html="renderCommentHtml(thread.root.body)" />
        </div>

        <!-- Replies -->
        <div v-if="thread.replies.length > 0" class="replies-list">
          <div v-for="reply in thread.replies" :key="reply.id" class="reply-item">
            <div class="comment-head">
              <span
                class="comment-avatar sm"
                :style="{ background: getUserColor(reply.authorUserId) }"
              >
                {{ getInitials(reply.authorDisplayName) }}
              </span>
              <div class="comment-meta">
                <strong class="comment-author">{{ reply.authorDisplayName }}</strong>
                <span class="comment-time" :title="formatDateFull(reply.createdAt)">
                  {{ formatDateRelative(reply.createdAt) }}
                  <template v-if="reply.updatedAt"> · bearbeitet</template>
                </span>
              </div>
              <div class="comment-actions">
                <button
                  v-if="canEditComment(reply)"
                  type="button"
                  class="icon-btn"
                  title="Antwort bearbeiten"
                  @click="startEdit(reply)"
                >
                  <Pencil :size="11" />
                </button>
                <button
                  v-if="canDeleteComment(reply)"
                  type="button"
                  class="icon-btn danger"
                  :disabled="Boolean(busyIds[reply.id])"
                  title="Antwort löschen"
                  @click="handleDelete(reply, false, 0)"
                >
                  <Trash2 :size="11" />
                </button>
              </div>
            </div>

            <div v-if="editingId === reply.id" class="inline-edit-box">
              <MentionTextarea
                v-model="editBody"
                :rows="2"
                :maxlength="4000"
                @submit="saveEdit(reply.id)"
              />
              <div class="inline-edit-actions">
                <button
                  type="button"
                  class="btn btn-primary btn-xs"
                  :disabled="!editBody.trim() || savingEdit"
                  @click="saveEdit(reply.id)"
                >
                  <Check :size="12" /> Speichern
                </button>
                <button type="button" class="btn btn-ghost btn-xs" @click="cancelEdit">
                  <X :size="12" /> Abbrechen
                </button>
              </div>
            </div>
            <!-- eslint-disable-next-line vue/no-v-html -->
            <div v-else class="comment-body md-rendered" v-html="renderCommentHtml(reply.body)" />
          </div>
        </div>

        <!-- Reply Trigger / Inline Composer -->
        <div v-if="workspace.canComment" class="reply-footer">
          <div v-if="replyingToId === thread.root.id" class="reply-composer">
            <MentionTextarea
              v-model="replyBody"
              :rows="2"
              :maxlength="4000"
              placeholder="Antwort schreiben … (@ zum Erwähnen · Strg/Cmd+Enter)"
              @submit="submitReply(thread.root.id)"
            />
            <div class="inline-edit-actions">
              <button
                type="button"
                class="btn btn-primary btn-xs"
                :disabled="!replyBody.trim() || submittingReply"
                @click="submitReply(thread.root.id)"
              >
                <Send :size="11" /> {{ submittingReply ? 'Sendet …' : 'Antworten' }}
              </button>
              <button type="button" class="btn btn-ghost btn-xs" @click="replyingToId = null">
                Abbrechen
              </button>
            </div>
          </div>
          <button
            v-else
            type="button"
            class="reply-trigger-btn"
            @click="startReply(thread.root.id)"
          >
            <Reply :size="12" />
            Antworten
            <span v-if="thread.replies.length > 0" class="reply-count">
              ({{ thread.replies.length }})
            </span>
          </button>
        </div>
      </article>
    </div>
  </div>
</template>

<style scoped>
.comments-panel {
  display: flex;
  flex-direction: column;
  gap: 12px;
  padding: 12px 14px 18px;
}

.comments-context {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.context-row {
  display: flex;
  align-items: center;
  gap: 6px;
  min-width: 0;
}

.context-target-name {
  font-size: 12.5px;
  font-weight: 600;
  color: var(--text-primary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.filter-pills {
  display: flex;
  gap: 4px;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  border-radius: 6px;
  padding: 2px;
}

.filter-pill {
  flex: 1;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 4px;
  border: none;
  background: transparent;
  padding: 4px 6px;
  border-radius: 4px;
  font-size: 11.5px;
  font-weight: 600;
  color: var(--text-secondary);
  cursor: pointer;
  transition: background 0.12s ease, color 0.12s ease;
}

.filter-pill:hover {
  color: var(--text-primary);
}

.filter-pill.active {
  background: var(--bg-surface);
  color: var(--accent);
  box-shadow: var(--shadow-xs);
}

.pill-count {
  font-size: 10.5px;
  padding: 0 5px;
  border-radius: 999px;
  background: rgba(15, 23, 42, 0.07);
}

.filter-pill.active .pill-count {
  background: var(--accent-soft);
  color: var(--accent);
}

.composer-box {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: 8px;
  border: 1px solid var(--border-strong);
  border-radius: var(--radius-md);
  background: var(--bg-subtle);
}

.composer-textarea {
  width: 100%;
  resize: vertical;
  min-height: 60px;
  font-size: 12.5px;
  background: var(--bg-surface);
}

.composer-footer {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.composer-hint {
  font-size: 10.5px;
  color: var(--text-muted);
}

.threads-list {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.empty-threads {
  display: flex;
  flex-direction: column;
  align-items: center;
  text-align: center;
  gap: 6px;
  padding: 22px 12px;
  border: 1px dashed var(--border-strong);
  border-radius: var(--radius-md);
  background: var(--bg-subtle);
  color: var(--text-muted);
  font-size: 12px;
}

.empty-threads p {
  margin: 0;
}

.empty-icon {
  opacity: 0.55;
}

.inline-link {
  border: none;
  background: transparent;
  color: var(--accent);
  font-weight: 600;
  font-size: 12px;
  cursor: pointer;
  padding: 0;
  margin-left: 4px;
}

.inline-link:hover {
  text-decoration: underline;
}

.thread-card {
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  background: var(--bg-surface);
  overflow: hidden;
  box-shadow: var(--shadow-xs);
}

.thread-card.resolved {
  border-color: #bbf7d0;
  background: #f8fafc;
}

.resolved-banner {
  display: flex;
  align-items: center;
  gap: 5px;
  padding: 5px 10px;
  background: var(--success-soft);
  color: #166534;
  font-size: 11px;
  font-weight: 600;
  border-bottom: 1px solid #bbf7d0;
}

.comment-item {
  padding: 10px;
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.comment-head {
  display: flex;
  align-items: center;
  gap: 7px;
  min-width: 0;
}

.comment-avatar {
  width: 24px;
  height: 24px;
  border-radius: 999px;
  color: #ffffff;
  font-size: 10px;
  font-weight: 700;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  flex-shrink: 0;
}

.comment-avatar.sm {
  width: 20px;
  height: 20px;
  font-size: 9px;
}

.comment-meta {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
  line-height: 1.25;
}

.comment-author {
  font-size: 12px;
  font-weight: 700;
  color: var(--text-primary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.comment-time {
  font-size: 10.5px;
  color: var(--text-muted);
}

.comment-actions {
  display: inline-flex;
  align-items: center;
  gap: 2px;
  flex-shrink: 0;
}

.icon-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 24px;
  height: 24px;
  border: none;
  border-radius: 4px;
  background: transparent;
  color: var(--text-secondary);
  cursor: pointer;
}

.icon-btn:hover:not(:disabled) {
  background: var(--bg-hover);
  color: var(--text-primary);
}

.icon-btn.resolved-btn {
  color: var(--success);
}

.icon-btn.danger:hover:not(:disabled) {
  background: var(--danger-soft);
  color: var(--danger);
}

.comment-body {
  font-size: 12.5px;
  line-height: 1.48;
  color: var(--text-primary);
  word-break: break-word;
}

.md-rendered :deep(> *:first-child) {
  margin-top: 0;
}

.md-rendered :deep(> *:last-child) {
  margin-bottom: 0;
}

.md-rendered :deep(p) {
  margin: 0 0 6px;
}

.md-rendered :deep(ul),
.md-rendered :deep(ol) {
  margin: 0 0 6px;
  padding-left: 16px;
}

.md-rendered :deep(code) {
  font-family: var(--font-mono);
  font-size: 11px;
  padding: 1px 4px;
  border-radius: 3px;
  background: var(--bg-hover);
}

.md-rendered :deep(pre) {
  margin: 0 0 6px;
  padding: 6px 8px;
  border-radius: 4px;
  background: #0f172a;
  color: #e2e8f0;
  overflow-x: auto;
}

.md-rendered :deep(pre code) {
  background: transparent;
  color: inherit;
  padding: 0;
}

.md-rendered :deep(blockquote) {
  margin: 0 0 6px;
  padding: 3px 8px;
  border-left: 3px solid var(--accent);
  background: var(--bg-subtle);
  color: var(--text-secondary);
}

.md-rendered :deep(a) {
  color: var(--accent);
  text-decoration: underline;
}

.md-rendered :deep(.mention-pill) {
  display: inline-block;
  padding: 0 5px;
  border-radius: 4px;
  background: var(--accent-soft);
  color: var(--accent);
  font-weight: 600;
}

.replies-list {
  border-top: 1px solid var(--border);
  background: var(--bg-subtle);
  padding: 8px 10px 8px 18px;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.reply-item {
  display: flex;
  flex-direction: column;
  gap: 4px;
  padding-left: 8px;
  border-left: 2px solid var(--border-strong);
}

.inline-edit-box,
.reply-composer {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.inline-edit-actions {
  display: flex;
  align-items: center;
  gap: 6px;
}

.reply-footer {
  border-top: 1px solid var(--border);
  padding: 6px 10px;
  background: var(--bg-subtle);
}

.reply-trigger-btn {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  border: none;
  background: transparent;
  color: var(--text-secondary);
  font-size: 11.5px;
  font-weight: 600;
  padding: 2px 4px;
  border-radius: 4px;
  cursor: pointer;
}

.reply-trigger-btn:hover {
  color: var(--accent);
  background: var(--accent-soft);
}

.reply-count {
  color: var(--text-muted);
  font-weight: 500;
}
</style>
