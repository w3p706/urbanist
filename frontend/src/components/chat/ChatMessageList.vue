<script setup lang="ts">
import { nextTick, ref } from 'vue'
import {
  AlertCircle,
  ArrowUpRight,
  Brain,
  CheckCircle2,
  ChevronDown,
  LayoutGrid,
  Loader2,
  MessageSquarePlus,
  Pencil,
  Search,
  Sparkles,
} from 'lucide-vue-next'
import { renderMarkdown } from '@/utils/markdown'
import type {
  AiChatJobStatusResponse,
  AiChatMessageDto,
  AiChatToolCallDto,
} from '@/types/models'

defineProps<{
  messages: AiChatMessageDto[] | null
  activeJob: AiChatJobStatusResponse | null
  isRunning: boolean
  stagingDiagram?: boolean
  loading: boolean
  emptyTitle: string
  starterPrompts: string[]
  starterDisabled?: boolean
  canJump: (call: AiChatToolCallDto) => boolean
}>()

const emit = defineEmits<{
  starter: [prompt: string]
  jump: [call: AiChatToolCallDto]
}>()

const scrollRef = ref<HTMLElement | null>(null)

async function scrollToBottom() {
  await nextTick()
  const el = scrollRef.value
  if (el) el.scrollTop = el.scrollHeight
}

defineExpose({ scrollToBottom })

function formatMessageTime(iso: string): string {
  const d = new Date(iso)
  if (Number.isNaN(d.getTime())) return ''
  return d.toLocaleTimeString('de-DE', { hour: '2-digit', minute: '2-digit' })
}

function formatElapsed(ms: number): string {
  const sec = Math.max(0, Math.floor(ms / 1000))
  return `${sec} s`
}
</script>

<template>
  <div ref="scrollRef" class="chat-messages">
    <div v-if="loading" class="chat-center-state">
      <Loader2 :size="18" class="spin" />
      <span>Verlauf wird geladen …</span>
    </div>

    <div v-else-if="!messages || (messages.length === 0 && !activeJob)" class="chat-empty-state">
      <div class="empty-hero-icon">
        <Sparkles :size="20" />
      </div>
      <h4>{{ emptyTitle }}</h4>
      <p><slot name="empty-text" /></p>

      <div class="starter-prompts">
        <button
          v-for="prompt in starterPrompts"
          :key="prompt"
          type="button"
          class="starter-chip"
          :disabled="starterDisabled"
          @click="emit('starter', prompt)"
        >
          {{ prompt }}
        </button>
      </div>
    </div>

    <template v-else>
      <div v-for="msg in messages" :key="msg.id" class="chat-bubble-wrap" :class="msg.role">
        <div class="chat-bubble" :class="msg.role">
          <details v-if="msg.role === 'assistant' && msg.thinkingContent" class="thinking-card saved">
            <summary class="thinking-summary">
              <Brain :size="12" class="thinking-ico" />
              <span>Gedankengang anzeigen</span>
              <ChevronDown :size="12" class="thinking-chevron" />
            </summary>
            <div class="thinking-body">{{ msg.thinkingContent }}</div>
          </details>

          <div v-if="msg.role === 'assistant' && msg.toolCalls.length > 0" class="tool-calls-box">
            <div
              v-for="(tc, idx) in msg.toolCalls"
              :key="`${msg.id}-tc-${idx}`"
              class="tool-call-chip"
              :class="[`kind-${tc.kind}`, { failed: !tc.success, clickable: canJump(tc) }]"
              :title="tc.error || tc.summary"
              @click="canJump(tc) ? emit('jump', tc) : undefined"
            >
              <LayoutGrid v-if="tc.kind === 'diagram'" :size="11" />
              <Search v-else-if="tc.kind === 'read'" :size="11" />
              <Pencil v-else-if="tc.kind === 'edit'" :size="11" />
              <MessageSquarePlus v-else :size="11" />
              <span class="tc-summary">{{ tc.summary }}</span>
              <ArrowUpRight v-if="canJump(tc)" :size="11" class="tc-jump" />
              <AlertCircle v-else-if="!tc.success" :size="11" />
            </div>
          </div>

          <div v-if="msg.role === 'assistant'" class="md-body" v-html="renderMarkdown(msg.content)" />
          <div v-else class="user-text">{{ msg.content }}</div>

          <!-- Entity cards (live data) below the assistant text -->
          <slot name="message-extra" :message="msg" />

          <div class="msg-meta">
            <span v-if="msg.role === 'assistant' && msg.modelLabel" class="msg-model-tag">
              {{ msg.modelLabel }}
            </span>
            <span>{{ formatMessageTime(msg.createdAt) }}</span>
          </div>
        </div>
      </div>

      <div v-if="activeJob && isRunning" class="chat-bubble-wrap assistant">
        <div class="chat-bubble assistant live">
          <div class="live-status-row">
            <Loader2 :size="13" class="spin accent" />
            <span class="live-status-text">
              {{
                stagingDiagram
                  ? 'Berechne Layout & projiziere View-Vorschau auf den Canvas …'
                  : activeJob.statusMessage
              }}
            </span>
            <span class="live-elapsed">{{ formatElapsed(activeJob.elapsedMs) }}</span>
          </div>

          <details
            v-if="activeJob.thinkingContent || activeJob.thinkingPreview"
            class="thinking-card live"
            :open="!activeJob.streamingAnswerPreview"
          >
            <summary class="thinking-summary">
              <Brain :size="12" class="thinking-ico pulse" />
              <span>{{ activeJob.streamingAnswerPreview ? 'Gedankengang' : 'KI denkt nach …' }}</span>
              <ChevronDown :size="12" class="thinking-chevron" />
            </summary>
            <div class="thinking-body">{{ activeJob.thinkingContent || activeJob.thinkingPreview }}</div>
          </details>

          <div v-if="activeJob.toolCalls.length > 0" class="tool-calls-box">
            <div
              v-for="(tc, idx) in activeJob.toolCalls"
              :key="`live-tc-${idx}`"
              class="tool-call-chip"
              :class="[`kind-${tc.kind}`, { failed: !tc.success, clickable: canJump(tc) }]"
              @click="canJump(tc) ? emit('jump', tc) : undefined"
            >
              <CheckCircle2 v-if="tc.success" :size="11" />
              <AlertCircle v-else :size="11" />
              <span class="tc-summary">{{ tc.summary }}</span>
              <ArrowUpRight v-if="canJump(tc)" :size="11" class="tc-jump" />
            </div>
          </div>

          <div
            v-if="activeJob.streamingAnswerPreview"
            class="md-body streaming"
            v-html="renderMarkdown(activeJob.streamingAnswerPreview)"
          />
        </div>
      </div>
    </template>
  </div>
</template>

<style scoped>
.chat-messages {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  padding: 10px;
  display: flex;
  flex-direction: column;
  gap: 10px;
  background: #f8fafc;
}

.chat-center-state {
  flex: 1;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 8px;
  color: var(--text-muted);
  font-size: 12.5px;
}

.chat-empty-state {
  margin: auto 0;
  padding: 14px 6px;
  display: flex;
  flex-direction: column;
  align-items: center;
  text-align: center;
  gap: 7px;
}

.empty-hero-icon {
  width: 38px;
  height: 38px;
  border-radius: 10px;
  background: var(--accent-soft);
  color: var(--accent);
  display: flex;
  align-items: center;
  justify-content: center;
}

.chat-empty-state h4 {
  margin: 2px 0 0;
  font-size: 14px;
  color: var(--text-primary);
}

.chat-empty-state p {
  margin: 0;
  font-size: 12px;
  color: var(--text-secondary);
  line-height: 1.45;
  max-width: 320px;
}

.starter-prompts {
  margin-top: 6px;
  width: 100%;
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.starter-chip {
  width: 100%;
  text-align: left;
  padding: 7px 10px;
  border-radius: 8px;
  border: 1px solid var(--border);
  background: var(--bg-surface);
  color: var(--text-primary);
  font-size: 11.5px;
  line-height: 1.35;
  cursor: pointer;
  transition: border-color 0.12s ease, background 0.12s ease;
}

.starter-chip:hover:not(:disabled) {
  border-color: var(--accent);
  background: #f0f9ff;
}

.starter-chip:disabled {
  opacity: 0.5;
  cursor: not-allowed;
}

.chat-bubble-wrap {
  display: flex;
}

.chat-bubble-wrap.user {
  justify-content: flex-end;
}

.chat-bubble-wrap.assistant {
  justify-content: flex-start;
}

.chat-bubble {
  max-width: 94%;
  border-radius: 10px;
  padding: 9px 10px;
  font-size: 12.5px;
  line-height: 1.48;
  word-break: break-word;
}

.chat-bubble.user {
  background: #2563eb;
  color: #ffffff;
  border-bottom-right-radius: 3px;
}

.chat-bubble.assistant {
  background: var(--bg-surface);
  color: var(--text-primary);
  border: 1px solid var(--border);
  border-bottom-left-radius: 3px;
  box-shadow: var(--shadow-xs);
  width: 100%;
  max-width: 100%;
}

.chat-bubble.assistant.live {
  border-color: var(--accent-soft);
  background: var(--bg-app);
}

.user-text {
  white-space: pre-wrap;
}

.msg-meta {
  margin-top: 5px;
  display: flex;
  align-items: center;
  justify-content: flex-end;
  gap: 8px;
  font-size: 10px;
  opacity: 0.68;
}

.msg-model-tag {
  font-weight: 600;
  color: var(--text-muted);
}

/* Enhanced Collapsible Thinking Visualization */
.thinking-card {
  border-radius: 7px;
  border: 1px solid var(--border);
  background: var(--bg-subtle);
  margin-bottom: 7px;
  overflow: hidden;
}

.thinking-card.saved {
  border-color: #e2e8f0;
  background: #f8fafc;
}

.thinking-summary {
  display: flex;
  align-items: center;
  gap: 5px;
  padding: 5px 8px;
  font-size: 11px;
  font-weight: 600;
  color: var(--text-secondary);
  cursor: pointer;
  user-select: none;
  list-style: none;
}

.thinking-summary::-webkit-details-marker {
  display: none;
}

.thinking-card.saved .thinking-summary {
  color: var(--text-secondary);
}

.thinking-ico {
  flex-shrink: 0;
}

.thinking-ico.pulse {
  animation: pulse 1.4s ease-in-out infinite;
}

.thinking-chevron {
  margin-left: auto;
  transition: transform 0.15s ease;
}

.thinking-card[open] .thinking-chevron {
  transform: rotate(180deg);
}

.thinking-body {
  padding: 6px 8px 8px;
  border-top: 1px dashed rgba(109, 40, 217, 0.2);
  font-size: 11px;
  line-height: 1.45;
  color: var(--text-secondary);
  white-space: pre-wrap;
  max-height: 180px;
  overflow-y: auto;
  font-family: ui-sans-serif, system-ui, sans-serif;
}

.thinking-card.saved .thinking-body {
  border-top-color: var(--border);
}

.tool-calls-box {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
  margin-bottom: 7px;
  padding-bottom: 7px;
  border-bottom: 1px dashed var(--border);
}

.tool-call-chip {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  padding: 2px 7px;
  border-radius: 999px;
  font-size: 10.5px;
  font-weight: 600;
  max-width: 100%;
}

.tool-call-chip.kind-read {
  background: #f1f5f9;
  color: #475569;
  border: 1px solid #e2e8f0;
}

.tool-call-chip.kind-edit {
  background: #ecfdf5;
  color: #047857;
  border: 1px solid #a7f3d0;
}

.tool-call-chip.kind-comment {
  background: #fef3c7;
  color: #b45309;
  border: 1px solid #fde68a;
}

.tool-call-chip.kind-diagram {
  background: var(--accent-soft);
  color: var(--accent);
  border: 1px solid var(--accent-ring);
}

.tool-call-chip.failed {
  background: #fef2f2;
  color: #b91c1c;
  border-color: #fecaca;
}

.tool-call-chip.clickable {
  cursor: pointer;
}

.tool-call-chip.clickable:hover {
  filter: brightness(0.95);
}

.tc-summary {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.tc-jump {
  flex-shrink: 0;
  opacity: 0.75;
}

.live-status-row {
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: 11.5px;
  font-weight: 600;
  color: var(--accent);
  margin-bottom: 6px;
}

.live-status-text {
  flex: 1;
  min-width: 0;
}

.live-elapsed {
  font-size: 10.5px;
  color: var(--text-muted);
  font-variant-numeric: tabular-nums;
}

.md-body :deep(p) {
  margin: 0 0 6px;
}

.md-body :deep(p:last-child) {
  margin-bottom: 0;
}

.md-body :deep(h1),
.md-body :deep(h2),
.md-body :deep(h3),
.md-body :deep(h4) {
  margin: 8px 0 4px;
  font-size: 13px;
  font-weight: 700;
}

.md-body :deep(ul),
.md-body :deep(ol) {
  margin: 4px 0 6px;
  padding-left: 18px;
}

.md-body :deep(li) {
  margin: 2px 0;
}

.md-body :deep(code) {
  background: #f1f5f9;
  padding: 1px 4px;
  border-radius: 4px;
  font-size: 11.5px;
}

.md-body :deep(pre) {
  background: #0f172a;
  color: #f8fafc;
  padding: 8px;
  border-radius: 6px;
  overflow-x: auto;
  margin: 6px 0;
}

.md-body :deep(pre code) {
  background: transparent;
  padding: 0;
  color: inherit;
}

.md-body :deep(table) {
  width: 100%;
  border-collapse: collapse;
  margin: 6px 0;
  font-size: 11.5px;
}

.md-body :deep(th),
.md-body :deep(td) {
  border: 1px solid var(--border);
  padding: 4px 6px;
  text-align: left;
}

.md-body :deep(th) {
  background: var(--bg-subtle);
  font-weight: 700;
}

.spin {
  animation: spin 1s linear infinite;
}

.spin.accent {
  color: var(--accent);
}

@keyframes spin {
  from {
    transform: rotate(0deg);
  }
  to {
    transform: rotate(360deg);
  }
}

@keyframes pulse {
  0%,
  100% {
    opacity: 1;
  }
  50% {
    opacity: 0.45;
  }
}
</style>
