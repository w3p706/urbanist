<script setup lang="ts">
import { ChevronDown, ChevronRight } from 'lucide-vue-next'

/**
 * Collapsible section of the properties tab (REQ-IA-02 MO-41). The body is only hidden, not removed, so that inputs
 * keep their state while a section is collapsed (MO-44, NF-03).
 */
withDefaults(
  defineProps<{
    id: string
    title: string
    open: boolean
    /** Prefix of the DOM ids; set it when several inspectors can be mounted at the same time. */
    idPrefix?: string
    /** Plain heading without toggle; the body is always shown (flat views such as the element detail tabs). */
    static?: boolean
  }>(),
  { idPrefix: 'inspector-section', static: false },
)

const emit = defineEmits<{ toggle: [] }>()
</script>

<template>
  <section
    :id="`${idPrefix}-${id}`"
    :data-section-id="id"
    class="inspector-section"
    :class="{ 'is-open': open || static, 'is-static': static }"
  >
    <header class="inspector-section-head">
      <h4 v-if="static" class="inspector-section-static-title">{{ title }}</h4>
      <button
        v-else
        type="button"
        class="inspector-section-toggle"
        :aria-expanded="open"
        :aria-controls="`${idPrefix}-body-${id}`"
        @click="emit('toggle')"
      >
        <ChevronDown v-if="open" :size="14" />
        <ChevronRight v-else :size="14" />
        <span class="inspector-section-title">{{ title }}</span>
      </button>
      <div class="inspector-section-actions">
        <slot name="actions" />
      </div>
    </header>
    <div v-show="open || static" :id="`${idPrefix}-body-${id}`" class="inspector-section-body">
      <slot />
    </div>
  </section>
</template>

<style scoped>
.inspector-section {
  border-bottom: 1px solid var(--border);
}

.inspector-section-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  padding: 6px 14px 6px 8px;
}

.inspector-section-static-title {
  flex: 1;
  min-width: 0;
  margin: 0;
  padding: 4px 6px;
  font-size: 12px;
  font-weight: 700;
  color: var(--text-primary);
}

.inspector-section-toggle {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  flex: 1;
  min-width: 0;
  padding: 4px 6px;
  border: none;
  border-radius: var(--radius-sm);
  background: transparent;
  color: var(--text-primary);
  font: inherit;
  font-size: 12px;
  font-weight: 700;
  text-align: left;
  cursor: pointer;
}

.inspector-section-toggle:hover {
  background: var(--bg-hover);
}

.inspector-section-toggle:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 1px;
}

.inspector-section-title {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.inspector-section-actions {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  flex-shrink: 0;
}

.inspector-section-body {
  padding: 2px 14px 14px;
}
</style>
