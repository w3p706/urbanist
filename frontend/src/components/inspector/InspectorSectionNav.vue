<script setup lang="ts">
/**
 * Jump bar at the top of the properties tab (REQ-IA-02 MO-41): the names of the existing sections as small links.
 * A click opens the section and scrolls it to the top edge (done by the inspector).
 */
defineProps<{
  sections: { id: string; label: string }[]
}>()

const emit = defineEmits<{ jump: [id: string] }>()
</script>

<template>
  <nav v-if="sections.length > 1" class="inspector-section-nav" aria-label="Abschnitte">
    <button
      v-for="section in sections"
      :key="section.id"
      type="button"
      class="section-nav-link"
      @click="emit('jump', section.id)"
    >
      {{ section.label }}
    </button>
  </nav>
</template>

<style scoped>
.inspector-section-nav {
  position: sticky;
  top: 0;
  z-index: 3;
  display: flex;
  flex-wrap: wrap;
  gap: 2px 4px;
  padding: 6px 10px;
  background: var(--bg-surface);
  border-bottom: 1px solid var(--border);
}

.section-nav-link {
  padding: 2px 6px;
  border: none;
  border-radius: var(--radius-sm);
  background: transparent;
  color: var(--text-secondary);
  font: inherit;
  font-size: 11px;
  cursor: pointer;
}

.section-nav-link:hover {
  background: var(--accent-soft);
  color: var(--accent);
}

.section-nav-link:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 1px;
}
</style>
