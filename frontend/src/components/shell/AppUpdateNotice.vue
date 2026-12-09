<script setup lang="ts">
import { RefreshCw, X } from 'lucide-vue-next'
import { useAppUpdateStore } from '@/stores/appUpdate'
import { useWorkspaceStore } from '@/stores/workspace'

/**
 * "Neue Version verfügbar" (REQ-SYS-01 §3.1): non-modal, never auto-hides, never reloads on its own. Closing it leaves
 * the compact "Aktualisieren" button next to the connection status.
 */
const appUpdate = useAppUpdateStore()
const workspace = useWorkspaceStore()

function reload() {
  void appUpdate.reload(() => workspace.flushInspector())
}
</script>

<template>
  <Teleport to="body">
    <div v-if="appUpdate.noticeVisible" class="update-notice" role="status" aria-live="polite">
      <div class="update-notice-head">
        <strong class="update-notice-title">Neue Version verfügbar</strong>
        <button
          type="button"
          class="update-notice-close"
          aria-label="Hinweis schliessen"
          title="Hinweis schliessen"
          @click="appUpdate.dismiss()"
        >
          <X :size="14" />
        </button>
      </div>
      <p class="update-notice-text">
        Urbanist wurde aktualisiert. Lade die Seite neu, um die neue Version zu verwenden. Du kannst zuerst deine
        aktuelle Arbeit abschliessen.
      </p>
      <div class="update-notice-actions">
        <button type="button" class="btn btn-secondary btn-sm" @click="appUpdate.dismiss()">Später</button>
        <button type="button" class="btn btn-primary btn-sm update-notice-reload" @click="reload">
          <RefreshCw :size="13" />
          Jetzt aktualisieren
        </button>
      </div>
    </div>
  </Teleport>
</template>

<style scoped>
.update-notice {
  position: fixed;
  right: 18px;
  bottom: 18px;
  z-index: 2000;
  width: min(380px, calc(100vw - 36px));
  padding: 12px 14px;
  border: 1px solid var(--border);
  border-left: 4px solid var(--accent);
  border-radius: var(--radius-md);
  background: var(--bg-surface);
  box-shadow: var(--shadow-md);
  font-size: 13px;
  color: var(--text-primary);
}

.update-notice-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.update-notice-title {
  font-size: 13.5px;
}

.update-notice-text {
  margin: 6px 0 10px;
  color: var(--text-secondary);
  line-height: 1.45;
}

.update-notice-actions {
  display: flex;
  justify-content: flex-end;
  gap: 8px;
}

.update-notice-reload {
  display: inline-flex;
  align-items: center;
  gap: 5px;
}

.update-notice-close {
  display: inline-flex;
  padding: 2px;
  border: none;
  border-radius: 4px;
  background: transparent;
  color: var(--text-muted);
  cursor: pointer;
}

.update-notice-close:hover {
  background: var(--bg-hover);
  color: var(--text-primary);
}
</style>
