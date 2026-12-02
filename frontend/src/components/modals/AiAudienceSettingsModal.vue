<script setup lang="ts">
import { Check, Presentation, X } from 'lucide-vue-next'
import { useAuthStore } from '@/stores/auth'
import { AI_AUDIENCE_OPTIONS, DEFAULT_AI_AUDIENCE, type AiAudience } from '@/types/models'

/** Personal default audience of the AI. Chats and the briefing can override it temporarily via the icon menu. */
const emit = defineEmits<{ close: [] }>()
const auth = useAuthStore()

async function choose(key: AiAudience) {
  await auth.setAiAudience(key)
}
</script>

<template>
  <div class="modal-backdrop" @click.self="emit('close')">
    <div class="modal-card" role="dialog" aria-modal="true" aria-labelledby="ai-audience-title">
      <div class="modal-header">
        <div>
          <h3 id="ai-audience-title" class="modal-title"><Presentation :size="18" /> KI-Zielgruppe</h3>
          <p class="modal-subtitle">
            Für wen soll die KI standardmässig schreiben? Im Chat und im Lagebericht kannst du das über das Icon
            jederzeit für ein einzelnes Gespräch ändern.
          </p>
        </div>
        <button class="icon-btn" type="button" title="Schliessen" @click="emit('close')">
          <X :size="17" />
        </button>
      </div>
      <div class="modal-body audience-settings" role="radiogroup" aria-label="Standard-Zielgruppe">
        <button
          v-for="option in AI_AUDIENCE_OPTIONS"
          :key="option.key"
          type="button"
          role="radio"
          :aria-checked="(auth.user?.aiAudience ?? DEFAULT_AI_AUDIENCE) === option.key"
          class="audience-option"
          :class="{ active: (auth.user?.aiAudience ?? DEFAULT_AI_AUDIENCE) === option.key }"
          @click="choose(option.key)"
        >
          <span class="audience-option-text">
            <strong>{{ option.label }}</strong>
            <small>{{ option.description }}</small>
          </span>
          <Check v-if="(auth.user?.aiAudience ?? DEFAULT_AI_AUDIENCE) === option.key" :size="16" aria-hidden="true" />
        </button>
      </div>
    </div>
  </div>
</template>

<style scoped>
.audience-settings {
  display: flex;
  flex-direction: column;
  gap: 6px;
}
.audience-option {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 10px 12px;
  text-align: left;
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  background: var(--bg-surface);
  color: var(--text-primary);
  cursor: pointer;
}
.audience-option:hover {
  background: var(--bg-hover);
}
.audience-option.active {
  border-color: var(--accent);
  color: var(--accent);
}
.audience-option-text {
  display: flex;
  flex-direction: column;
}
.audience-option-text small {
  font-size: 0.75rem;
  color: var(--text-secondary);
}
</style>
