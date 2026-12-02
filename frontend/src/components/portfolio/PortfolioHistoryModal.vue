<script setup lang="ts">
import { onMounted, ref, watch } from 'vue'
import { X, History } from 'lucide-vue-next'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import {
  PORTFOLIO_HISTORY_TYPE_LABELS,
  type PortfolioHistoryChangeType,
  type PortfolioHistoryEntryDto,
} from '@/types/models'

const props = defineProps<{
  initialElementId?: string | null
}>()

const emit = defineEmits<{
  close: []
}>()

const workspace = useWorkspaceStore()
const toast = useToastStore()

const selectedElementFilter = ref<string>(props.initialElementId ?? '')
const selectedTypeFilter = ref<PortfolioHistoryChangeType | ''>('')
const entries = ref<PortfolioHistoryEntryDto[]>([])
const loading = ref(false)
const expandedIds = ref<Record<string, boolean>>({})

const changeTypeOptions = Object.entries(PORTFOLIO_HISTORY_TYPE_LABELS) as Array<
  [PortfolioHistoryChangeType, string]
>

async function loadEntries() {
  loading.value = true
  try {
    entries.value = await workspace.loadPortfolioHistory({
      elementId: selectedElementFilter.value || undefined,
      changeType: selectedTypeFilter.value || undefined,
      limit: 200,
    })
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Historie konnte nicht geladen werden.')
  } finally {
    loading.value = false
  }
}

watch([selectedElementFilter, selectedTypeFilter], () => {
  void loadEntries()
})

onMounted(() => {
  void loadEntries()
})

function formatDateTime(iso: string): string {
  const d = new Date(iso)
  if (Number.isNaN(d.getTime())) return iso
  return d.toLocaleString('de-CH', {
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
  })
}

function prettyJson(raw: string): string {
  try {
    return JSON.stringify(JSON.parse(raw), null, 2)
  } catch {
    return raw
  }
}
</script>

<template>
  <div class="modal-backdrop" @click.self="emit('close')">
    <div class="modal-card history-modal" role="dialog" aria-modal="true">
      <div class="modal-header">
        <div class="header-title-wrap">
          <History :size="18" />
          <div>
            <h3 class="modal-title">Änderungshistorie – Applikationsportfolio</h3>
            <p class="modal-sub">
              Nachvollziehbarkeit sämtlicher Bewertungen, manueller Empfehlungen und Konfigurationsänderungen
            </p>
          </div>
        </div>
        <button class="icon-btn" type="button" title="Schliessen" @click="emit('close')">
          <X :size="16" />
        </button>
      </div>

      <div class="filter-bar">
        <select v-model="selectedElementFilter" class="form-select filter-select">
          <option value="">Alle Applikationen &amp; Konfiguration</option>
          <option
            v-for="app in workspace.applicationComponents"
            :key="app.id"
            :value="app.id"
          >
            {{ app.title }}
          </option>
        </select>

        <select v-model="selectedTypeFilter" class="form-select filter-select">
          <option value="">Alle Änderungstypen</option>
          <option v-for="[val, label] in changeTypeOptions" :key="val" :value="val">
            {{ label }}
          </option>
        </select>
      </div>

      <div class="modal-body">
        <div v-if="loading" class="empty-box">Historie wird geladen …</div>
        <div v-else-if="entries.length === 0" class="empty-box">
          Keine Historieneinträge für die gewählten Filter gefunden.
        </div>
        <div v-else class="timeline">
          <div v-for="entry in entries" :key="entry.id" class="timeline-card">
            <div class="card-top">
              <div class="card-badges">
                <span class="badge badge-neutral">
                  {{ PORTFOLIO_HISTORY_TYPE_LABELS[entry.changeType] || entry.changeType }}
                </span>
                <strong class="target-title">{{ entry.elementTitleSnapshot }}</strong>
              </div>
              <span class="card-time">
                {{ formatDateTime(entry.changedAt) }} · <strong>{{ entry.changedByDisplayName }}</strong>
              </span>
            </div>
            <div class="card-summary">{{ entry.summary }}</div>
            <div v-if="entry.justification" class="card-just">
              Begründung: {{ entry.justification }}
            </div>
            <button
              type="button"
              class="diff-toggle"
              @click="expandedIds[entry.id] = !expandedIds[entry.id]"
            >
              {{ expandedIds[entry.id] ? 'Bisheriger / neuer Wert ausblenden' : 'Bisheriger / neuer Wert anzeigen' }}
            </button>
            <div v-if="expandedIds[entry.id]" class="diff-grid">
              <div>
                <div class="diff-head">Bisheriger Wert</div>
                <pre class="diff-pre">{{ prettyJson(entry.previousValueJson) }}</pre>
              </div>
              <div>
                <div class="diff-head">Neuer Wert</div>
                <pre class="diff-pre">{{ prettyJson(entry.newValueJson) }}</pre>
              </div>
            </div>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.history-modal {
  width: min(880px, 95vw);
  max-width: none;
  max-height: 90vh;
  background: var(--bg-surface);
  display: flex;
  flex-direction: column;
  padding: 0;
  overflow: hidden;
}

.modal-header {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  padding: 16px 20px 12px;
  border-bottom: 1px solid var(--border);
}

.header-title-wrap {
  display: flex;
  align-items: center;
  gap: 10px;
}

.modal-title {
  margin: 0;
  font-size: 16px;
  font-weight: 700;
}

.modal-sub {
  margin: 2px 0 0;
  font-size: 12px;
  color: var(--text-muted);
}

.filter-bar {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  padding: 10px 20px;
  background: var(--bg-subtle);
  border-bottom: 1px solid var(--border);
}

.filter-select {
  max-width: 280px;
}

.modal-body {
  padding: 16px 20px;
  overflow-y: auto;
  flex: 1;
}

.empty-box {
  padding: 28px;
  text-align: center;
  color: var(--text-muted);
  font-size: 13px;
}

.timeline {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.timeline-card {
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 11px 13px;
  background: var(--bg-subtle);
  display: flex;
  flex-direction: column;
  gap: 5px;
}

.card-top {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.card-badges {
  display: inline-flex;
  align-items: center;
  gap: 8px;
}

.target-title {
  font-size: 13px;
}

.card-time {
  font-size: 11.5px;
  color: var(--text-muted);
}

.card-summary {
  font-size: 12.5px;
  color: var(--text-primary);
}

.card-just {
  font-size: 12px;
  color: var(--text-secondary);
  background: var(--bg-surface);
  border-left: 3px solid var(--accent);
  padding: 5px 9px;
  border-radius: 4px;
}

.diff-toggle {
  align-self: flex-start;
  border: 0;
  background: none;
  color: var(--accent);
  font-size: 11.5px;
  font-weight: 600;
  cursor: pointer;
  padding: 0;
}

.diff-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 8px;
  margin-top: 4px;
}

.diff-head {
  font-size: 11px;
  font-weight: 600;
  color: var(--text-muted);
  margin-bottom: 3px;
}

.diff-pre {
  margin: 0;
  padding: 8px;
  border-radius: 6px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  font-family: var(--font-mono);
  font-size: 10.5px;
  max-height: 180px;
  overflow: auto;
  white-space: pre-wrap;
  word-break: break-word;
}
</style>
