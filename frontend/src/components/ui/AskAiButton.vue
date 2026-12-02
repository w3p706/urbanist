<script setup lang="ts">
import { Sparkles } from 'lucide-vue-next'
import { useHomeChatSeed } from '@/composables/useHomeChatSeed'
import type { AiChatFocusDto } from '@/types/models'

const props = defineProps<{
  /** Short label shown as reference chip in the chat. */
  label: string
  /** Question prefilled in the chat input (sent only after Enter). */
  prompt: string
  focus: AiChatFocusDto
}>()

const seed = useHomeChatSeed()

function ask(event: Event) {
  event.stopPropagation()
  seed.request({ label: props.label, prompt: props.prompt, focus: props.focus })
}
</script>

<template>
  <button
    type="button"
    class="ask-ai-btn"
    title="Im KI-Chat fragen"
    aria-label="Im KI-Chat fragen"
    @click="ask"
  >
    <Sparkles :size="13" />
  </button>
</template>

<style scoped>
.ask-ai-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 24px;
  height: 24px;
  border-radius: 6px;
  border: 1px solid transparent;
  background: transparent;
  color: var(--accent);
  cursor: pointer;
  flex-shrink: 0;
  transition: background 0.14s ease, border-color 0.14s ease;
}

.ask-ai-btn:hover {
  background: var(--accent-soft);
  border-color: var(--accent);
}
</style>
