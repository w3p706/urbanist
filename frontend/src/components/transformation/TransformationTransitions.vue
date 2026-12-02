<script setup lang="ts">
import { computed, nextTick, ref, watch } from 'vue'
import { useRoute } from 'vue-router'
import { ArrowRight, CalendarClock, ChevronDown, ChevronRight, ExternalLink, UserCheck } from 'lucide-vue-next'
import SynchronizationCriterionRow from '@/components/SynchronizationCriterionRow.vue'
import { useTransformationState } from '@/composables/useTransformationState'
import { useTransformationData } from '@/composables/useTransformationData'
import { useAuthStore } from '@/stores/auth'
import { useToastStore } from '@/stores/toast'
import type { SynchronizationPointCriterionDto, SynchronizationPointDto } from '@/types/models'
import {
  SYNC_STATUS_LABELS,
  TRANSITION_FILTER_LABELS,
  canConfirmCriteria,
  filterSyncPoints,
  formatIsoDate,
  syncPointStatus,
  syncProgress,
  type TransitionFilter,
} from '@/utils/transformation'

/**
 * Tab "Übergänge" (REQ-IA-06 TR-40 … TR-43): all synchronization points with progress, overdue marker and acceptance
 * criteria. Editors confirm criteria here with the same endpoint as in the inspector; everything else is maintained on the
 * implementation event in the model.
 */
const emit = defineEmits<{ 'open-in-model': [payload: { elementId: string; section: boolean }] }>()

const route = useRoute()
const auth = useAuthStore()
const toast = useToastStore()
const { state, update } = useTransformationState()
const data = useTransformationData()
const { workspace } = data

const canConfirm = computed(() => canConfirmCriteria(workspace.project?.currentUserRole))
const teamIds = computed(() => new Set(auth.memberships.map((m) => m.teamId)))

const points = computed(() =>
  filterSyncPoints(
    workspace.synchronizationPoints,
    state.value.transitionFilter,
    data.today.value,
    auth.user?.id ?? null,
    teamIds.value,
  ),
)

const filters = Object.keys(TRANSITION_FILTER_LABELS) as TransitionFilter[]

const expanded = ref<Set<string>>(new Set())
const busyCriterionId = ref<string | null>(null)

function toggle(id: string) {
  const next = new Set(expanded.value)
  if (next.has(id)) next.delete(id)
  else next.add(id)
  expanded.value = next
}

function approverOf(sp: SynchronizationPointDto): string | null {
  return sp.approverUserDisplayName || sp.approverName || null
}

function percent(sp: SynchronizationPointDto): number {
  const { done, total } = syncProgress(sp)
  return total === 0 ? 0 : Math.round((done / total) * 100)
}

function statusOf(sp: SynchronizationPointDto) {
  return syncPointStatus(sp, data.today.value)
}

function titleOfPlateau(id: string, fallback: string): string {
  return workspace.elementById.get(id)?.title ?? fallback
}

async function toggleFulfilled(sp: SynchronizationPointDto, criterion: SynchronizationPointCriterionDto) {
  if (busyCriterionId.value) return
  busyCriterionId.value = criterion.id
  try {
    await workspace.setSynchronizationPointCriterionFulfilled(sp.elementId, criterion.id, !criterion.isFulfilled)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Status konnte nicht gespeichert werden.')
  } finally {
    busyCriterionId.value = null
  }
}

// TR-43: `?syncPointId=…` (id of the synchronization point or of its implementation event) opens it and scrolls to it
const deepLinkId = computed(() => (typeof route.query.syncPointId === 'string' ? route.query.syncPointId : null))
const handledDeepLink = ref<string | null>(null)

watch(
  [deepLinkId, () => workspace.synchronizationPoints],
  async ([id]) => {
    if (!id || handledDeepLink.value === id) return
    const target = workspace.synchronizationPoints.find((sp) => sp.id === id || sp.elementId === id)
    if (!target) return
    handledDeepLink.value = id
    // A filter must not hide the point the link leads to
    if (!points.value.some((p) => p.id === target.id)) update({ transitionFilter: 'all' })
    expanded.value = new Set([...expanded.value, target.id])
    await nextTick()
    document.getElementById(`sp-${target.id}`)?.scrollIntoView({ block: 'center', behavior: 'smooth' })
  },
  { immediate: true, deep: false },
)
</script>

<template>
  <div class="trans">
    <div class="tr-toolbar" role="group" aria-label="Filter">
      <button
        v-for="f in filters"
        :key="f"
        type="button"
        class="tr-chip"
        :class="{ active: state.transitionFilter === f }"
        :aria-pressed="state.transitionFilter === f"
        @click="update({ transitionFilter: f })"
      >
        {{ TRANSITION_FILTER_LABELS[f] }}
      </button>
    </div>

    <div v-if="workspace.synchronizationPoints.length === 0" class="tr-empty">
      <p>
        Noch keine Synchronisationspunkte erfasst. Du kennzeichnest sie im Bereich Modell an einem
        <em>Implementation Event</em>, im Inspector im Abschnitt <em>Synchronisationspunkt</em>.
      </p>
    </div>
    <p v-else-if="points.length === 0" class="tr-empty">
      Kein Synchronisationspunkt entspricht dem Filter „{{ TRANSITION_FILTER_LABELS[state.transitionFilter] }}“.
    </p>

    <ul v-else class="tr-list">
      <li
        v-for="sp in points"
        :id="`sp-${sp.id}`"
        :key="sp.id"
        class="tr-item"
        :class="[`st-${statusOf(sp)}`, { selected: workspace.selectedElementId === sp.elementId }]"
      >
        <div class="tr-head">
          <button
            type="button"
            class="tr-toggle"
            :aria-expanded="expanded.has(sp.id)"
            :aria-controls="`sp-body-${sp.id}`"
            :aria-label="`${sp.elementTitle}: Abnahmekriterien ${expanded.has(sp.id) ? 'zuklappen' : 'aufklappen'}`"
            @click="toggle(sp.id)"
          >
            <ChevronDown v-if="expanded.has(sp.id)" :size="16" />
            <ChevronRight v-else :size="16" />
          </button>

          <div class="tr-main">
            <button type="button" class="tr-name" @click="data.selectElement(sp.elementId)">{{ sp.elementTitle }}</button>
            <span class="tr-plateaus">
              {{ titleOfPlateau(sp.sourcePlateauElementId, sp.sourcePlateauTitle) }}
              <ArrowRight :size="12" aria-hidden="true" />
              {{ titleOfPlateau(sp.targetPlateauElementId, sp.targetPlateauTitle) }}
            </span>
          </div>

          <span class="tr-meta">
            <CalendarClock :size="12" aria-hidden="true" />
            {{ sp.targetDate ? formatIsoDate(sp.targetDate) : 'ohne Solltermin' }}
          </span>
          <span class="tr-meta">
            <UserCheck :size="12" aria-hidden="true" />
            {{ approverOf(sp) ?? 'keine Person zugeordnet' }}
          </span>

          <div class="tr-progress">
            <div
              class="tr-bar"
              role="progressbar"
              aria-valuemin="0"
              :aria-valuemax="syncProgress(sp).total"
              :aria-valuenow="syncProgress(sp).done"
              :aria-label="`${syncProgress(sp).done} von ${syncProgress(sp).total} Kriterien erfüllt`"
            >
              <div class="tr-bar-fill" :style="{ width: `${percent(sp)}%` }" />
            </div>
            <span class="tr-count">{{ syncProgress(sp).done }} / {{ syncProgress(sp).total }} erfüllt</span>
          </div>

          <span v-if="statusOf(sp) === 'overdue'" class="tr-badge overdue">{{ SYNC_STATUS_LABELS.overdue }}</span>
          <span v-else-if="statusOf(sp) === 'fulfilled'" class="tr-badge fulfilled">{{ SYNC_STATUS_LABELS.fulfilled }}</span>

          <button
            type="button"
            class="tr-open"
            title="Im Modell öffnen"
            :aria-label="`${sp.elementTitle}: im Modell öffnen`"
            @click="emit('open-in-model', { elementId: sp.elementId, section: true })"
          >
            <ExternalLink :size="13" />
          </button>
        </div>

        <div v-if="expanded.has(sp.id)" :id="`sp-body-${sp.id}`" class="tr-body">
          <p v-if="sp.criteria.length === 0" class="tr-none">
            Noch keine Abnahmekriterien erfasst. Kriterien legst du im Modell am Implementation Event an.
          </p>
          <ul v-else class="tr-criteria">
            <SynchronizationCriterionRow
              v-for="c in sp.criteria"
              :key="c.id"
              :criterion="c"
              :can-confirm="canConfirm"
              :busy="busyCriterionId === c.id"
              @toggle="toggleFulfilled(sp, $event)"
              @open-deliverable="emit('open-in-model', { elementId: $event, section: false })"
            />
          </ul>
          <p v-if="!canConfirm && sp.criteria.length > 0" class="tr-hint">
            Abnahmekriterien bestätigen können nur Personen mit Bearbeitungsrechten.
          </p>
        </div>
      </li>
    </ul>
  </div>
</template>

<style scoped>
.trans {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

.tr-toolbar {
  display: flex;
  gap: 6px;
  padding: 10px 20px;
  background: var(--bg-surface);
  border-bottom: 1px solid var(--border);
  flex-shrink: 0;
}

.tr-chip {
  border: 1px solid var(--border-strong);
  background: var(--bg-surface);
  color: var(--text-secondary);
  font: inherit;
  font-size: 12px;
  font-weight: 600;
  padding: 4px 12px;
  border-radius: 999px;
  cursor: pointer;
}

.tr-chip.active {
  background: var(--accent-soft);
  border-color: var(--accent);
  color: var(--accent);
}

.tr-chip:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 1px;
}

.tr-empty {
  margin: auto;
  max-width: 480px;
  text-align: center;
  color: var(--text-secondary);
  font-size: 13.5px;
}

.tr-empty p {
  margin: 0;
}

.tr-list {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  list-style: none;
  margin: 0;
  padding: 16px 20px 28px;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.tr-item {
  border: 1px solid var(--border);
  border-left-width: 3px;
  border-radius: var(--radius-md);
  background: var(--bg-surface);
}

.tr-item.st-overdue {
  border-left-color: var(--danger);
}

.tr-item.st-fulfilled {
  border-left-color: var(--success);
}

.tr-item.st-open {
  border-left-color: var(--accent);
}

.tr-item.selected {
  background: var(--accent-soft);
}

.tr-head {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px 16px;
  padding: 8px 10px;
}

.tr-toggle,
.tr-open {
  border: none;
  background: none;
  padding: 2px;
  color: var(--text-secondary);
  cursor: pointer;
  display: inline-flex;
  border-radius: var(--radius-sm);
}

.tr-toggle:hover,
.tr-open:hover {
  color: var(--accent);
}

.tr-toggle:focus-visible,
.tr-open:focus-visible {
  outline: 2px solid var(--accent);
}

.tr-open {
  margin-left: auto;
}

.tr-main {
  display: flex;
  flex-direction: column;
  gap: 1px;
  min-width: 200px;
  flex: 1;
}

.tr-name {
  border: none;
  background: none;
  padding: 0;
  font: inherit;
  font-size: 13px;
  font-weight: 700;
  color: var(--text-primary);
  cursor: pointer;
  text-align: left;
}

.tr-name:hover {
  color: var(--accent);
  text-decoration: underline;
}

.tr-plateaus {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  font-size: 11.5px;
  color: var(--text-secondary);
}

.tr-meta {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  font-size: 12px;
  color: var(--text-secondary);
}

.tr-progress {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 190px;
}

.tr-bar {
  flex: 1;
  height: 6px;
  min-width: 80px;
  border-radius: 999px;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  overflow: hidden;
}

.tr-bar-fill {
  height: 100%;
  background: var(--success);
}

.tr-count {
  font-size: 11.5px;
  font-weight: 600;
  color: var(--text-secondary);
  white-space: nowrap;
}

.tr-badge {
  padding: 1px 8px;
  border-radius: 999px;
  font-size: 11px;
  font-weight: 700;
}

.tr-badge.overdue {
  background: var(--danger-soft);
  color: var(--danger);
}

.tr-badge.fulfilled {
  background: var(--success-soft);
  color: var(--success);
}

.tr-body {
  border-top: 1px solid var(--border);
  padding: 10px 12px 12px 38px;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.tr-criteria {
  list-style: none;
  margin: 0;
  padding: 0;
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.tr-none,
.tr-hint {
  margin: 0;
  font-size: 12px;
  color: var(--text-muted);
}
</style>
