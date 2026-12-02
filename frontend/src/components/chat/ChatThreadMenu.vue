<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref } from 'vue'
import { Check, ChevronDown, Edit3, Plus, Trash2 } from 'lucide-vue-next'
import type { AiChatThreadSummaryDto } from '@/types/models'

defineProps<{
  threads: AiChatThreadSummaryDto[]
  activeThreadId: string | null
  activeTitle: string | null
  loading: boolean
  busy: boolean
}>()

const emit = defineEmits<{
  select: [threadId: string]
  create: []
  rename: [threadId: string, title: string]
  delete: [threadId: string]
}>()

const showMenu = ref(false)
const renamingThreadId = ref<string | null>(null)
const renameDraft = ref('')
const rootRef = ref<HTMLElement | null>(null)

function startRename(t: AiChatThreadSummaryDto) {
  renamingThreadId.value = t.id
  renameDraft.value = t.title
}

function commitRename(threadId: string) {
  const trimmed = renameDraft.value.trim()
  renamingThreadId.value = null
  if (trimmed) emit('rename', threadId, trimmed)
}

function pick(threadId: string) {
  showMenu.value = false
  emit('select', threadId)
}

function create() {
  showMenu.value = false
  emit('create')
}

function onDocumentClick(e: MouseEvent) {
  if (showMenu.value && rootRef.value && !rootRef.value.contains(e.target as Node)) {
    showMenu.value = false
  }
}

onMounted(() => document.addEventListener('click', onDocumentClick))
onBeforeUnmount(() => document.removeEventListener('click', onDocumentClick))
</script>

<template>
  <div ref="rootRef" class="chat-toolbar">
    <div class="thread-top-row">
      <div class="thread-dropdown-wrap">
        <button
          type="button"
          class="thread-selector-btn"
          :disabled="loading"
          @click="showMenu = !showMenu"
        >
          <span class="thread-selector-title">
            {{ activeTitle || 'Chat wird geladen …' }}
          </span>
          <ChevronDown :size="14" class="thread-chevron" :class="{ open: showMenu }" />
        </button>

        <div v-if="showMenu" class="thread-menu">
          <div class="thread-menu-header">
            <span>Gespeicherte Chats ({{ threads.length }})</span>
            <button type="button" class="link-btn" @click="create"><Plus :size="12" /> Neu</button>
          </div>
          <div class="thread-menu-list">
            <div
              v-for="t in threads"
              :key="t.id"
              class="thread-menu-item"
              :class="{ active: t.id === activeThreadId }"
            >
              <template v-if="renamingThreadId === t.id">
                <input
                  v-model="renameDraft"
                  class="rename-input"
                  type="text"
                  maxlength="200"
                  @keyup.enter="commitRename(t.id)"
                  @keyup.esc="renamingThreadId = null"
                />
                <button type="button" class="mini-icon-btn" title="Speichern" @click="commitRename(t.id)">
                  <Check :size="13" />
                </button>
              </template>
              <template v-else>
                <button type="button" class="thread-item-main" @click="pick(t.id)">
                  <span class="thread-item-title">{{ t.title }}</span>
                  <span class="thread-item-meta">{{ t.messageCount }} Nachr.</span>
                </button>
                <div class="thread-item-actions">
                  <button type="button" class="mini-icon-btn" title="Umbenennen" @click.stop="startRename(t)">
                    <Edit3 :size="12" />
                  </button>
                  <button
                    type="button"
                    class="mini-icon-btn danger"
                    title="Löschen"
                    @click.stop="emit('delete', t.id)"
                  >
                    <Trash2 :size="12" />
                  </button>
                </div>
              </template>
            </div>
          </div>
        </div>
      </div>

      <button
        type="button"
        class="new-thread-btn"
        title="Neuen Chat-Thread starten"
        :disabled="busy"
        @click="create"
      >
        <Plus :size="15" />
      </button>

      <slot name="actions" />
    </div>
  </div>
</template>

<style scoped>
.chat-toolbar {
  padding: 8px 10px;
  border-bottom: 1px solid var(--border);
  background: var(--bg-subtle);
  display: flex;
  flex-direction: column;
  gap: 6px;
  flex-shrink: 0;
}

.thread-top-row {
  display: flex;
  align-items: center;
  gap: 5px;
}

.thread-dropdown-wrap {
  position: relative;
  flex: 1;
  min-width: 0;
}

.thread-selector-btn {
  width: 100%;
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
  padding: 5px 8px;
  border: 1px solid var(--border-strong);
  border-radius: 6px;
  background: var(--bg-surface);
  font-size: 12px;
  font-weight: 600;
  color: var(--text-primary);
  cursor: pointer;
  text-align: left;
}

.thread-selector-btn:hover {
  border-color: var(--accent);
}

.thread-selector-title {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.thread-chevron {
  flex-shrink: 0;
  color: var(--text-muted);
  transition: transform 0.15s ease;
}

.thread-chevron.open {
  transform: rotate(180deg);
}

.new-thread-btn {
  width: 28px;
  height: 28px;
  border-radius: 6px;
  border: 1px solid var(--border-strong);
  background: var(--bg-surface);
  color: var(--text-secondary);
  display: inline-flex;
  align-items: center;
  justify-content: center;
  cursor: pointer;
  flex-shrink: 0;
}

.new-thread-btn:hover:not(:disabled) {
  border-color: var(--accent);
  color: var(--accent);
  background: var(--accent-soft);
}

.new-thread-btn:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}

.thread-menu {
  position: absolute;
  top: calc(100% + 4px);
  left: 0;
  right: 0;
  z-index: 30;
  background: var(--bg-surface);
  border: 1px solid var(--border-strong);
  border-radius: 8px;
  box-shadow: var(--shadow-lg);
  overflow: hidden;
}

.thread-menu-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 7px 10px;
  border-bottom: 1px solid var(--border);
  font-size: 11px;
  font-weight: 700;
  color: var(--text-muted);
  background: var(--bg-subtle);
}

.link-btn {
  display: inline-flex;
  align-items: center;
  gap: 3px;
  border: none;
  background: transparent;
  color: var(--accent);
  font-size: 11.5px;
  font-weight: 600;
  cursor: pointer;
}

.thread-menu-list {
  max-height: 240px;
  overflow-y: auto;
}

.thread-menu-item {
  display: flex;
  align-items: center;
  gap: 4px;
  padding: 4px 6px;
  border-bottom: 1px solid var(--border);
}

.thread-menu-item:last-child {
  border-bottom: none;
}

.thread-menu-item.active {
  background: var(--accent-soft);
}

.thread-item-main {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  border: none;
  background: transparent;
  padding: 3px 4px;
  text-align: left;
  cursor: pointer;
}

.thread-item-title {
  width: 100%;
  font-size: 12px;
  font-weight: 600;
  color: var(--text-primary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.thread-item-meta {
  font-size: 10.5px;
  color: var(--text-muted);
}

.thread-item-actions {
  display: flex;
  align-items: center;
  gap: 2px;
}

.mini-icon-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 24px;
  height: 24px;
  border: none;
  border-radius: 5px;
  background: transparent;
  color: var(--text-muted);
  cursor: pointer;
}

.mini-icon-btn:hover {
  background: rgba(15, 23, 42, 0.08);
  color: var(--text-primary);
}

.mini-icon-btn.danger:hover {
  background: #fee2e2;
  color: #b91c1c;
}

.rename-input {
  flex: 1;
  padding: 3px 6px;
  font-size: 12px;
  border: 1px solid var(--accent);
  border-radius: 4px;
}

</style>
