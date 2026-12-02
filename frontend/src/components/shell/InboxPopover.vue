<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRouter } from 'vue-router'
import { AtSign, Bell, CalendarClock, CheckCheck, ClipboardCheck, Reply } from 'lucide-vue-next'
import ShellMenu from '@/components/shell/ShellMenu.vue'
import { useInboxStore } from '@/stores/inbox'
import { inboxItemRoute, inboxItemTitle } from '@/utils/inboxLinks'
import { formatDueDate, formatRelativeTime } from '@/utils/relativeTime'
import type { InboxItemDto } from '@/types/models'

const router = useRouter()
const inbox = useInboxStore()
const menu = ref<InstanceType<typeof ShellMenu> | null>(null)
const tab = ref<'notifications' | 'tasks'>('notifications')

const badgeText = computed(() => (inbox.badgeCount > 99 ? '99+' : String(inbox.badgeCount)))
/** The counter is part of the button name for screen readers (NF-02). */
const triggerLabel = computed(() => (inbox.badgeCount > 0 ? `Eingang, ${inbox.badgeCount} neu` : 'Eingang'))

const items = computed(() => (tab.value === 'notifications' ? inbox.notifications : inbox.tasks))
const loading = computed(() => (tab.value === 'notifications' ? inbox.loadingNotifications : inbox.loadingTasks))
const hasMore = computed(() =>
  tab.value === 'notifications' ? Boolean(inbox.notificationsCursor) : Boolean(inbox.tasksCursor),
)
const loaded = computed(() => (tab.value === 'notifications' ? inbox.notificationsLoaded : inbox.tasksLoaded))

function onOpen() {
  void inbox.openInbox()
}

function iconFor(item: InboxItemDto) {
  switch (item.type) {
    case 'Mention':
      return AtSign
    case 'ThreadReply':
      return Reply
    case 'AcceptanceCriterion':
      return ClipboardCheck
    default:
      return CalendarClock
  }
}

function targetLine(item: InboxItemDto): string {
  return item.targetLabel ? `${item.projectName} · ${item.targetLabel}` : item.projectName
}

function due(item: InboxItemDto) {
  return formatDueDate(item.dueDate)
}

async function select(item: InboxItemDto) {
  menu.value?.close(false)
  if (item.kind === 'notification') void inbox.markRead(item.id)
  await router.push(inboxItemRoute(item))
}

function loadMore() {
  if (tab.value === 'notifications') void inbox.loadNotifications(false)
  else void inbox.loadTasks(false)
}
</script>

<template>
  <ShellMenu
    ref="menu"
    :label="triggerLabel"
    role="dialog"
    align="right"
    trigger-class="inbox-trigger"
    panel-class="inbox-panel"
    @open="onOpen"
  >
    <template #trigger>
      <Bell :size="18" />
      <span v-if="inbox.badgeCount > 0" class="inbox-count" aria-hidden="true">{{ badgeText }}</span>
    </template>

    <template #default>
      <div class="inbox-head">
        <div class="inbox-tabs" role="tablist" aria-label="Eingang">
          <button
            type="button"
            role="tab"
            class="inbox-tab"
            :class="{ active: tab === 'notifications' }"
            :aria-selected="tab === 'notifications'"
            @click="tab = 'notifications'"
          >
            Mitteilungen
            <span v-if="inbox.unreadCount > 0" class="inbox-tab-count">{{ inbox.unreadCount }}</span>
          </button>
          <button
            type="button"
            role="tab"
            class="inbox-tab"
            :class="{ active: tab === 'tasks' }"
            :aria-selected="tab === 'tasks'"
            @click="tab = 'tasks'"
          >
            Aufgaben
            <span v-if="inbox.taskCount > 0" class="inbox-tab-count">{{ inbox.taskCount }}</span>
          </button>
        </div>
        <button
          v-if="tab === 'notifications' && inbox.unreadCount > 0"
          type="button"
          class="btn btn-ghost btn-xs"
          @click="inbox.markAllRead()"
        >
          <CheckCheck :size="13" /> Alle als gelesen markieren
        </button>
      </div>

      <div class="inbox-body" role="tabpanel">
        <p v-if="!inbox.activeTenantId" class="inbox-empty">Bitte zuerst einen Mandanten wählen.</p>
        <p v-else-if="inbox.error && items.length === 0" class="inbox-empty is-error">{{ inbox.error }}</p>
        <p v-else-if="loading && !loaded" class="inbox-empty">Wird geladen …</p>
        <template v-else-if="items.length === 0">
          <p v-if="tab === 'notifications'" class="inbox-empty">
            <strong>Keine neuen Mitteilungen</strong>
            Hier erscheinen Erwähnungen und Antworten in Kommentar-Threads, an denen du beteiligt bist.
          </p>
          <p v-else class="inbox-empty">
            <strong>Keine offenen Aufgaben</strong>
            Hier erscheinen Abnahmekriterien, für die du zuständig bist, und überfällige Reviews deiner Entitäten.
          </p>
        </template>

        <ul v-else class="inbox-list">
          <li v-for="item in items" :key="item.id">
            <button type="button" class="inbox-item" :class="{ unread: !item.isRead }" @click="select(item)">
              <component :is="iconFor(item)" :size="16" class="inbox-item-icon" aria-hidden="true" />
              <span class="inbox-item-main">
                <span class="inbox-item-title">{{ inboxItemTitle(item) }}</span>
                <span class="inbox-item-target">{{ targetLine(item) }}</span>
                <!-- Plain text only (NF-07): interpolation escapes, no v-html -->
                <span v-if="item.excerpt" class="inbox-item-excerpt">{{ item.excerpt }}</span>
                <span class="inbox-item-meta">
                  <template v-if="item.kind === 'task' && due(item)">
                    <span :class="{ 'is-overdue': due(item)?.overdue }">
                      Solltermin {{ due(item)?.label }}{{ due(item)?.overdue ? ' (überfällig)' : '' }}
                    </span>
                  </template>
                  <template v-else-if="item.kind === 'notification'">{{ formatRelativeTime(item.createdAt) }}</template>
                </span>
              </span>
              <span v-if="!item.isRead && item.kind === 'notification'" class="inbox-unread-dot" aria-label="ungelesen" />
            </button>
          </li>
        </ul>

        <button
          v-if="hasMore"
          type="button"
          class="btn btn-ghost btn-sm inbox-more"
          :disabled="loading"
          @click="loadMore"
        >
          Mehr laden
        </button>
      </div>
    </template>
  </ShellMenu>
</template>

<style>
.inbox-trigger {
  position: relative;
  padding: 6px 8px !important;
  color: var(--text-secondary);
}

.inbox-count {
  min-width: 17px;
  height: 17px;
  padding: 0 5px;
  border-radius: 999px;
  background: var(--primary);
  color: #fff;
  font-size: 10.5px;
  font-weight: 700;
  line-height: 17px;
  text-align: center;
}

.inbox-panel {
  width: 400px;
  max-width: calc(100vw - 16px);
  padding: 0 !important;
}

.inbox-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  padding: 8px 10px 0;
  border-bottom: 1px solid var(--border);
}

.inbox-tabs {
  display: flex;
  gap: 2px;
}

.inbox-tab {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  padding: 7px 10px;
  border: none;
  border-bottom: 2px solid transparent;
  background: transparent;
  color: var(--text-secondary);
  font: inherit;
  font-size: 13px;
  font-weight: 600;
  cursor: pointer;
}

.inbox-tab.active {
  color: var(--text-primary);
  border-bottom-color: var(--primary);
}

.inbox-tab-count {
  min-width: 18px;
  padding: 0 5px;
  border-radius: 999px;
  background: var(--primary-soft);
  color: var(--primary);
  font-size: 11px;
  line-height: 18px;
  text-align: center;
}

.inbox-body {
  max-height: min(70vh, 520px);
  overflow-y: auto;
}

.inbox-empty {
  display: flex;
  flex-direction: column;
  gap: 4px;
  margin: 0;
  padding: 22px 18px;
  color: var(--text-muted);
  font-size: 12.5px;
  text-align: center;
}

.inbox-empty strong {
  color: var(--text-primary);
  font-size: 13px;
}

.inbox-empty.is-error {
  color: var(--danger);
}

.inbox-list {
  margin: 0;
  padding: 0;
  list-style: none;
}

.inbox-item {
  display: flex;
  align-items: flex-start;
  gap: 10px;
  width: 100%;
  padding: 10px 12px;
  border: none;
  border-bottom: 1px solid var(--border);
  background: transparent;
  color: var(--text-primary);
  font: inherit;
  text-align: left;
  cursor: pointer;
}

.inbox-item:hover,
.inbox-item:focus-visible {
  background: var(--bg-hover);
}

.inbox-item.unread {
  background: var(--accent-soft);
}

.inbox-item.unread:hover {
  background: var(--bg-active);
}

.inbox-item-icon {
  margin-top: 2px;
  color: var(--accent);
  flex-shrink: 0;
}

.inbox-item-main {
  display: flex;
  flex-direction: column;
  gap: 2px;
  min-width: 0;
  flex: 1;
}

.inbox-item-title {
  font-size: 13px;
  font-weight: 600;
}

.inbox-item-target {
  overflow: hidden;
  color: var(--text-secondary);
  font-size: 12px;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.inbox-item-excerpt {
  display: -webkit-box;
  overflow: hidden;
  color: var(--text-primary);
  font-size: 12.5px;
  -webkit-line-clamp: 2;
  -webkit-box-orient: vertical;
  overflow-wrap: anywhere;
}

.inbox-item-meta {
  color: var(--text-muted);
  font-size: 11.5px;
}

.inbox-item-meta .is-overdue {
  color: var(--danger);
  font-weight: 600;
}

.inbox-unread-dot {
  width: 8px;
  height: 8px;
  margin-top: 6px;
  border-radius: 50%;
  background: var(--primary-vivid);
  flex-shrink: 0;
}

.inbox-more {
  display: block;
  margin: 6px auto;
}
</style>
