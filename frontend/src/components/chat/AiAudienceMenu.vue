<script setup lang="ts">
import { computed } from 'vue'
import { Check, Presentation } from 'lucide-vue-next'
import ShellMenu from '@/components/shell/ShellMenu.vue'
import { useAuthStore } from '@/stores/auth'
import { AI_AUDIENCE_OPTIONS, DEFAULT_AI_AUDIENCE, type AiAudience } from '@/types/models'

/**
 * Compact picker for the audience the AI writes for, but only for the current conversation (or the current briefing).
 * The personal default lives in the user menu; picking "Standard" here goes back to it.
 * `modelValue` is the override ('' = personal default).
 */
const props = defineProps<{ modelValue: AiAudience | '' | string }>()
const emit = defineEmits<{ 'update:modelValue': [value: AiAudience | ''] }>()

const auth = useAuthStore()

// Sessions stored before the setting existed have no value yet.
const personalDefault = computed<AiAudience>(() => auth.user?.aiAudience ?? DEFAULT_AI_AUDIENCE)
const override = computed<AiAudience | ''>(() => (props.modelValue || '') as AiAudience | '')
const effective = computed<AiAudience>(() => override.value || personalDefault.value)

function labelOf(key: AiAudience): string {
  return AI_AUDIENCE_OPTIONS.find((o) => o.key === key)?.label ?? ''
}

const defaultLabel = computed(() => labelOf(personalDefault.value))
// The dot only marks a deviation from the own default.
const deviates = computed(() => override.value !== '' && override.value !== personalDefault.value)
const title = computed(() => `Antworten für: ${labelOf(effective.value)}${deviates.value ? ' (nur hier)' : ''}`)

function choose(close: (returnFocus?: boolean) => void, value: AiAudience | '') {
  close()
  emit('update:modelValue', value)
}
</script>

<template>
  <ShellMenu :label="title" align="left" floating trigger-class="audience-trigger">
    <template #trigger>
      <span class="audience-icon" :title="title">
        <Presentation :size="14" aria-hidden="true" />
        <span v-if="deviates" class="audience-dot" aria-hidden="true" />
      </span>
    </template>
    <template #default="{ close }">
      <div class="audience-head">Antworten für (nur dieses Gespräch)</div>
      <button
        type="button"
        role="menuitemradio"
        :aria-checked="override === ''"
        class="shell-menu-item audience-item"
        @click="choose(close, '')"
      >
        <Check :size="14" class="audience-check" :class="{ on: override === '' }" aria-hidden="true" />
        <span class="audience-text">
          <strong>Standard</strong>
          <small>{{ defaultLabel }} (aus deinen Einstellungen)</small>
        </span>
      </button>
      <div class="shell-menu-sep" role="separator" />
      <button
        v-for="option in AI_AUDIENCE_OPTIONS"
        :key="option.key"
        type="button"
        role="menuitemradio"
        :aria-checked="option.key === override"
        class="shell-menu-item audience-item"
        @click="choose(close, option.key)"
      >
        <Check :size="14" class="audience-check" :class="{ on: option.key === override }" aria-hidden="true" />
        <span class="audience-text">
          <strong>{{ option.label }}</strong>
          <small>{{ option.description }}</small>
        </span>
      </button>
    </template>
  </ShellMenu>
</template>

<style>
.audience-trigger {
  padding: 2px 4px !important;
  color: var(--text-secondary);
}
.audience-icon {
  position: relative;
  display: inline-flex;
}
.audience-dot {
  position: absolute;
  top: -2px;
  right: -3px;
  width: 6px;
  height: 6px;
  border-radius: 50%;
  background: var(--accent);
}
.audience-head {
  padding: 4px 10px 6px;
  font-size: 0.6875rem;
  font-weight: 600;
  text-transform: uppercase;
  letter-spacing: 0.04em;
  color: var(--text-secondary);
}
.audience-item {
  align-items: flex-start;
  min-width: 15rem;
}
.audience-check {
  flex: none;
  margin-top: 2px;
  visibility: hidden;
}
.audience-check.on {
  visibility: visible;
  color: var(--accent);
}
.audience-text {
  display: flex;
  flex-direction: column;
  text-align: left;
}
.audience-text small {
  font-size: 0.6875rem;
  color: var(--text-secondary);
}
</style>
