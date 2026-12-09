<script setup lang="ts">
import { computed, nextTick, onMounted, ref, watch } from 'vue'
import { AlertCircle, Brain, Eye, Lock, MessageSquarePlus, Pencil, Send, Square } from 'lucide-vue-next'
import AiAudienceMenu from '@/components/chat/AiAudienceMenu.vue'
import { makeModelKey } from '@/composables/useAiChatSession'
import type { AiStatusResponse, AvailableAiModelDto } from '@/types/models'

const props = defineProps<{
  modelValue: string
  allowMutations: boolean
  canUseMutations: boolean
  /** 'edit' = Bearbeiten, 'comment' = Kommentieren; drives icon only. */
  writeKind: 'edit' | 'comment'
  mutationLabel: string
  mutationTitleOn: string
  mutationTitleOff: string
  readonlyTitle: string
  placeholder: string
  isRunning: boolean
  sending: boolean
  aiStatus: AiStatusResponse | null
  groupedModels: { provider: string; label: string; models: AvailableAiModelDto[] }[]
  modelCount: number
  supportsThinking: boolean
  selectedModelKey: string
  reasoningEffort: string
  /** Audience override of the open thread; '' = personal default. */
  audience: string
}>()

const emit = defineEmits<{
  'update:modelValue': [value: string]
  'update:allowMutations': [value: boolean]
  'update:selectedModelKey': [value: string]
  'update:reasoningEffort': [value: string]
  'update:audience': [value: string]
  send: []
  cancel: []
  'model-change': []
  'reasoning-change': []
  'audience-change': []
}>()

const textareaRef = ref<HTMLTextAreaElement | null>(null)
const MAX_TEXTAREA_HEIGHT = 180

const input = computed({
  get: () => props.modelValue,
  set: (v: string) => emit('update:modelValue', v),
})
const modelKey = computed({
  get: () => props.selectedModelKey,
  set: (v: string) => emit('update:selectedModelKey', v),
})
const effort = computed({
  get: () => props.reasoningEffort,
  set: (v: string) => emit('update:reasoningEffort', v),
})

const unconfigured = computed(() => props.aiStatus !== null && !props.aiStatus.configured)

function adjustTextareaHeight() {
  const el = textareaRef.value
  if (!el) return
  el.style.height = 'auto'
  const nextHeight = Math.min(el.scrollHeight, MAX_TEXTAREA_HEIGHT)
  el.style.height = `${nextHeight}px`
  el.style.overflowY = el.scrollHeight > MAX_TEXTAREA_HEIGHT ? 'auto' : 'hidden'
}

function focus() {
  void nextTick(() => {
    adjustTextareaHeight()
    textareaRef.value?.focus()
  })
}

function handleKeyDown(e: KeyboardEvent) {
  if (e.key === 'Enter' && !e.shiftKey) {
    e.preventDefault()
    emit('send')
  }
}

watch(
  () => props.modelValue,
  () => void nextTick(adjustTextareaHeight),
)
onMounted(() => void nextTick(adjustTextareaHeight))

defineExpose({ focus, adjustTextareaHeight })
</script>

<template>
  <div class="chat-composer">
    <div class="composer-controls-row">
      <button
        v-if="canUseMutations"
        type="button"
        class="mode-toggle"
        :class="{ writable: allowMutations }"
        :disabled="isRunning"
        :title="allowMutations ? mutationTitleOn : mutationTitleOff"
        @click="emit('update:allowMutations', !allowMutations)"
      >
        <Pencil v-if="allowMutations && writeKind === 'edit'" :size="12" />
        <MessageSquarePlus v-else-if="allowMutations" :size="12" />
        <Lock v-else :size="12" />
        <span>{{ mutationLabel }}</span>
      </button>

      <span v-else class="mode-readonly-badge" :title="readonlyTitle">
        <Eye :size="12" /> Nur lesen
      </span>

      <span v-if="supportsThinking" class="thinking-capable-tag"><Brain :size="11" /> Thinking</span>

      <slot name="controls" />
    </div>

    <slot name="above-input" />

    <div class="composer-box">
      <textarea
        ref="textareaRef"
        v-model="input"
        class="composer-textarea"
        rows="2"
        :disabled="isRunning || unconfigured"
        :placeholder="placeholder"
        @input="adjustTextareaHeight"
        @keydown="handleKeyDown"
      />

      <button
        v-if="isRunning"
        type="button"
        class="composer-send-btn cancel"
        title="Anfrage abbrechen"
        @click="emit('cancel')"
      >
        <Square :size="14" />
      </button>
      <button
        v-else
        type="button"
        class="composer-send-btn"
        title="Senden"
        :disabled="!modelValue.trim() || sending || unconfigured"
        @click="emit('send')"
      >
        <Send :size="14" />
      </button>
    </div>

    <div v-if="modelCount > 0" class="model-controls-row">
      <select
        v-model="modelKey"
        class="model-select"
        title="KI-Modell wählen"
        :disabled="isRunning"
        @change="emit('model-change')"
      >
        <optgroup v-for="grp in groupedModels" :key="grp.provider" :label="grp.label">
          <option v-for="m in grp.models" :key="makeModelKey(m.provider, m.modelId)" :value="makeModelKey(m.provider, m.modelId)">
            {{ m.displayName }}
          </option>
        </optgroup>
      </select>

      <select
        v-model="effort"
        class="effort-select"
        title="Thinking-Level / Denktiefe wählen"
        :disabled="isRunning"
        @change="emit('reasoning-change')"
      >
        <option value="">Thinking: Standard</option>
        <option value="none">Aus</option>
        <option value="low">Niedrig</option>
        <option value="medium">Mittel</option>
        <option value="high">Hoch</option>
        <option value="xhigh">Maximal</option>
      </select>

      <AiAudienceMenu :model-value="audience" @update:model-value="emit('update:audience', $event); emit('audience-change')" />
    </div>

    <div v-if="aiStatus && !aiStatus.configured" class="chat-warning-banner">
      <AlertCircle :size="14" class="warn-ico" />
      <span>
        Kein KI-Modell aktiviert. Bitte in der <strong>Administration → KI-Anbieter &amp; Modelle</strong>
        mindestens einen API-Key (OpenAI, Anthropic oder Google Gemini) hinterlegen und Modelle freischalten.
      </span>
    </div>
  </div>
</template>

<style scoped>
.model-controls-row {
  display: grid;
  grid-template-columns: 1fr auto auto;
  align-items: center;
  gap: 5px;
}

.model-select,
.effort-select {
  border: 1px solid var(--border-strong);
  border-radius: 6px;
  background: var(--bg-surface);
  padding: 4px 6px;
  font-size: 11px;
  color: var(--text-primary);
  min-width: 0;
}

.model-select {
  font-weight: 600;
}

.effort-select {
  color: var(--text-secondary);
}

.composer-controls-row {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 5px;
}

.mode-toggle {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  padding: 3px 9px;
  border-radius: 999px;
  border: 1px solid var(--border-strong);
  background: var(--bg-surface);
  color: var(--text-secondary);
  font-size: 11px;
  font-weight: 600;
  cursor: pointer;
  transition: all 0.15s ease;
}

.mode-toggle.writable {
  border-color: var(--accent);
  background: var(--accent-soft);
  color: var(--accent);
}

.mode-toggle:disabled {
  opacity: 0.55;
  cursor: not-allowed;
}

.mode-readonly-badge {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  padding: 3px 9px;
  border-radius: 999px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  font-size: 11px;
  font-weight: 600;
  color: var(--text-secondary);
}

.thinking-capable-tag {
  display: inline-flex;
  align-items: center;
  gap: 3px;
  padding: 2px 7px;
  border-radius: 999px;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  color: var(--text-secondary);
  font-size: 10px;
  font-weight: 600;
}

.chat-warning-banner {
  display: flex;
  align-items: flex-start;
  gap: 7px;
  padding: 8px 10px;
  background: #fffbeb;
  border: 1px solid #fde68a;
  border-radius: 8px;
  color: #92400e;
  font-size: 11.5px;
  line-height: 1.4;
}

.warn-ico {
  flex-shrink: 0;
  margin-top: 1px;
}

.chat-composer {
  padding: 8px 10px 10px;
  border-top: 1px solid var(--border);
  background: var(--bg-surface);
  display: flex;
  flex-direction: column;
  gap: 6px;
  flex-shrink: 0;
}

.composer-box {
  display: flex;
  align-items: flex-end;
  gap: 6px;
  border: 1px solid var(--border-strong);
  border-radius: 8px;
  padding: 6px 6px 6px 9px;
  background: var(--bg-surface);
}

.composer-box:focus-within {
  border-color: var(--accent);
  box-shadow: 0 0 0 2px rgba(37, 99, 235, 0.12);
}

.composer-textarea {
  flex: 1;
  border: none;
  outline: none;
  resize: none;
  font-family: inherit;
  font-size: 12.5px;
  line-height: 1.4;
  background: transparent;
  color: var(--text-primary);
  min-height: 36px;
  max-height: 180px;
  overflow-y: hidden;
}

.composer-send-btn {
  width: 32px;
  height: 32px;
  border-radius: 7px;
  border: none;
  background: var(--accent);
  color: #ffffff;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  cursor: pointer;
  flex-shrink: 0;
}

.composer-send-btn:hover:not(:disabled) {
  filter: brightness(0.92);
}

.composer-send-btn:disabled {
  opacity: 0.4;
  cursor: not-allowed;
}

.composer-send-btn.cancel {
  background: #dc2626;
}

</style>
