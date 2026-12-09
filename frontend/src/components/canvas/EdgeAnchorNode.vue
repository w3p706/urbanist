<script setup lang="ts">
import { Handle, Position } from '@vue-flow/core'

defineProps<{ active?: boolean }>()
</script>

<template>
  <div class="edge-anchor" :class="{ active }">
    <Handle
      id="source"
      type="source"
      :position="Position.Right"
      :connectable="Boolean(active)"
      :connectable-end="false"
      aria-label="Verbindung von dieser Kante starten"
    />
    <Handle id="target" type="target" :position="Position.Left" :connectable="false" />
  </div>
</template>

<style scoped>
.edge-anchor {
  width: 1px;
  height: 1px;
  opacity: 0;
  pointer-events: none;
}

.edge-anchor :deep(.vue-flow__handle) {
  width: 1px;
  height: 1px;
  min-width: 1px;
  min-height: 1px;
  border: 0;
}

.edge-anchor.active {
  opacity: 1;
}

.edge-anchor.active :deep(.vue-flow__handle.source) {
  pointer-events: all;
  width: 12px;
  height: 12px;
  right: auto;
  left: 0;
  transform: translate(-50%, -50%);
  border: 2px solid var(--accent);
  background: var(--bg-surface);
  cursor: crosshair;
}
</style>
