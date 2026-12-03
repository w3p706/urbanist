<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref } from 'vue'
import { useRoute } from 'vue-router'
import { Download, FileText, Image as ImageIcon, Maximize2 } from 'lucide-vue-next'
import { api } from '@/services/api'
import { useWorkspaceStore } from '@/stores/workspace'
import { consumeLocationToken } from '@/utils/urlToken'
import DiagramCanvas from '@/components/DiagramCanvas.vue'
import { VIEW_TYPE_LABELS, getViewBadgeClass, type McpViewExportSnapshotDto } from '@/types/models'

const props = defineProps<{
  token?: string
}>()

const route = useRoute()
const workspace = useWorkspaceStore()

const canvasRef = ref<InstanceType<typeof DiagramCanvas> | null>(null)
const snapshot = ref<McpViewExportSnapshotDto | null>(null)
const exportStatus = ref<'loading' | 'ready' | 'exporting' | 'done' | 'error'>('loading')
const statusMessage = ref('View wird geladen …')
const errorMsg = ref('')

const autoExportFormat = computed<'png' | 'pdf' | null>(() => {
  const raw = typeof route.query.autoExport === 'string' ? route.query.autoExport.trim().toLowerCase() : ''
  return raw === 'png' || raw === 'pdf' ? raw : null
})

async function triggerExport(format: 'png' | 'pdf') {
  if (!canvasRef.value || exportStatus.value === 'exporting') return
  exportStatus.value = 'exporting'
  statusMessage.value = format === 'png' ? 'Erzeuge PNG-Grafik …' : 'Erzeuge PDF-Dokument …'
  try {
    const filename = await canvasRef.value.exportDiagram(format)
    if (filename) {
      exportStatus.value = 'done'
      statusMessage.value = `Download gestartet: ${filename}`
    } else {
      exportStatus.value = 'error'
      statusMessage.value = 'Export konnte nicht erzeugt werden.'
    }
  } catch (err) {
    exportStatus.value = 'error'
    statusMessage.value = err instanceof Error ? err.message : 'Export fehlgeschlagen.'
  }
}

async function waitForCanvasReady() {
  if (typeof document !== 'undefined' && 'fonts' in document) {
    try {
      await document.fonts.ready
    } catch {
      // ignore font loading failures
    }
  }
  await nextTick()
  await new Promise((resolve) => window.requestAnimationFrame(() => resolve(undefined)))
  canvasRef.value?.fitDiagramView()
  await new Promise((resolve) => window.setTimeout(resolve, 350))
}

onMounted(async () => {
  exportStatus.value = 'loading'
  errorMsg.value = ''
  const resolvedToken = consumeLocationToken({ legacyPathToken: props.token })
  if (!resolvedToken) {
    exportStatus.value = 'error'
    errorMsg.value = 'Kein Export-Token im Link gefunden.'
    statusMessage.value = errorMsg.value
    return
  }
  try {
    const data = await api.getMcpViewExportSnapshot(resolvedToken)
    snapshot.value = data
    workspace.loadReadOnlyExportSnapshot(data)
    await waitForCanvasReady()
    exportStatus.value = 'ready'
    statusMessage.value = 'Bereit zum Export'

    if (autoExportFormat.value && data.view.nodes.length > 0) {
      await triggerExport(autoExportFormat.value)
    }
  } catch (err) {
    exportStatus.value = 'error'
    errorMsg.value =
      err instanceof Error ? err.message : 'Export-Link ist ungültig oder abgelaufen.'
    statusMessage.value = errorMsg.value
  }
})

onBeforeUnmount(() => {
  void workspace.unloadProject()
})

function formatExpiry(iso: string): string {
  try {
    return new Intl.DateTimeFormat('de-DE', {
      hour: '2-digit',
      minute: '2-digit',
      second: '2-digit',
    }).format(new Date(iso))
  } catch {
    return iso
  }
}
</script>

<template>
  <div class="export-shell" :data-export-status="exportStatus">
    <header class="export-header">
      <div class="export-brand">
        <span class="brand-badge">
          <img src="/logo.svg" alt="Urbanist" class="brand-logo-img" />
        </span>
        <div class="export-titles">
          <strong v-if="snapshot">
            {{ snapshot.projectName }} · {{ snapshot.view.name }}
          </strong>
          <strong v-else>Urbanist View-Export</strong>
          <div v-if="snapshot" class="export-meta">
            <span class="badge" :class="getViewBadgeClass(snapshot.view.viewType)">
              {{ VIEW_TYPE_LABELS[snapshot.view.viewType] }}
            </span>
            <span class="meta-hint">
              Schreibgeschützte Export-Ansicht · gültig bis {{ formatExpiry(snapshot.expiresAtUtc) }}
            </span>
          </div>
        </div>
      </div>

      <div class="export-actions">
        <span class="status-pill" :class="`status-${exportStatus}`" data-testid="export-status">
          {{ statusMessage }}
        </span>

        <button
          v-if="snapshot"
          class="btn btn-secondary btn-sm"
          type="button"
          title="Ansicht einpassen"
          @click="canvasRef?.fitDiagramView()"
        >
          <Maximize2 :size="14" /> Einpassen
        </button>

        <button
          v-if="snapshot"
          class="btn btn-primary btn-sm"
          type="button"
          data-testid="export-png-btn"
          :disabled="exportStatus === 'exporting' || snapshot.view.nodes.length === 0"
          @click="triggerExport('png')"
        >
          <ImageIcon :size="14" />
          Als PNG herunterladen
        </button>

        <button
          v-if="snapshot"
          class="btn btn-secondary btn-sm"
          type="button"
          data-testid="export-pdf-btn"
          :disabled="exportStatus === 'exporting' || snapshot.view.nodes.length === 0"
          @click="triggerExport('pdf')"
        >
          <FileText :size="14" />
          Als PDF herunterladen
        </button>
      </div>
    </header>

    <main class="export-stage">
      <div v-if="exportStatus === 'loading'" class="export-state-box">
        <Download :size="20" />
        <p>Export-Ansicht wird geladen …</p>
      </div>

      <div v-else-if="errorMsg" class="export-state-box export-error-box">
        <strong>Export-Link nicht verfügbar</strong>
        <p>{{ errorMsg }}</p>
      </div>

      <DiagramCanvas v-else-if="snapshot" ref="canvasRef" :export-only="true" />
    </main>
  </div>
</template>

<style scoped>
.export-shell {
  height: 100vh;
  width: 100vw;
  display: flex;
  flex-direction: column;
  background: var(--bg-app);
  overflow: hidden;
}

.export-header {
  min-height: 54px;
  padding: 8px 16px;
  background: var(--bg-surface);
  border-bottom: 1px solid var(--border);
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 14px;
  flex-wrap: wrap;
}

.export-brand {
  display: flex;
  align-items: center;
  gap: 10px;
  min-width: 0;
}

.brand-badge {
  width: 30px;
  height: 30px;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  flex-shrink: 0;
}

.brand-logo-img {
  width: 28px;
  height: auto;
  display: block;
}

.export-titles {
  display: flex;
  flex-direction: column;
  gap: 3px;
  min-width: 0;
}

.export-titles strong {
  font-size: 14px;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.export-meta {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.meta-hint {
  font-size: 11.5px;
  color: var(--text-muted);
}

.export-actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.status-pill {
  font-size: 12px;
  padding: 4px 10px;
  border-radius: 999px;
  border: 1px solid var(--border);
  background: var(--bg-app);
  color: var(--text-secondary);
}

.status-pill.status-done {
  background: rgba(16, 185, 129, 0.12);
  border-color: rgba(16, 185, 129, 0.35);
  color: #047857;
  font-weight: 600;
}

.status-pill.status-error {
  background: rgba(239, 68, 68, 0.1);
  border-color: rgba(239, 68, 68, 0.35);
  color: #b91c1c;
  font-weight: 600;
}

.export-stage {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

.export-state-box {
  margin: auto;
  padding: 28px 36px;
  border-radius: 12px;
  border: 1px solid var(--border);
  background: var(--bg-surface);
  text-align: center;
  color: var(--text-secondary);
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 8px;
}

.export-error-box strong {
  color: #b91c1c;
}
</style>
