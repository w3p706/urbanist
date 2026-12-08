<script setup lang="ts">
import { saveShortcutLabel } from '@/utils/inspectorDraftRecovery'

/** Marker in the inspector save bar while the form holds unsaved input. */
const shortcut = saveShortcutLabel()
</script>

<template>
  <span
    class="unsaved-hint"
    role="status"
    :title="`Ungespeicherte Änderungen – ${shortcut} speichert. Beim Wechsel der Auswahl wird automatisch gespeichert.`"
  >
    <span class="unsaved-hint-dot" aria-hidden="true" />
    Ungespeichert · {{ shortcut }}
  </span>
</template>

<style scoped>
.unsaved-hint {
  margin-left: auto;
  display: inline-flex;
  align-items: center;
  gap: 6px;
  font-size: 11px;
  font-weight: 500;
  color: var(--warning);
  white-space: nowrap;
}

.unsaved-hint-dot {
  width: 7px;
  height: 7px;
  border-radius: 50%;
  background: var(--warning);
  flex-shrink: 0;
}
</style>
