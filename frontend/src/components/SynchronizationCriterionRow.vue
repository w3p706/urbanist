<script setup lang="ts">
import { CheckCircle2, Circle, FileBox, Pencil, RotateCcw, Trash2 } from 'lucide-vue-next'
import { useWorkspaceStore } from '@/stores/workspace'
import type { SynchronizationPointCriterionDto } from '@/types/models'

/**
 * One acceptance criterion of a synchronization point: condition, responsible team or person, deliverable, note and
 * status. Used by the inspector (`SynchronizationPointSection`) and the tab "Übergänge" of the area "Transformation"
 * (REQ-IA-06 TR-41), so that both show the same row.
 *
 * - `canConfirm` shows "Als erfüllt markieren" / "Wieder öffnen" (all workspace editors).
 * - `canManage` additionally shows edit and remove (inspector only).
 * - While `editing` the default slot (the edit form of the inspector) replaces the read-only view.
 */
const props = withDefaults(
  defineProps<{
    criterion: SynchronizationPointCriterionDto
    canConfirm?: boolean
    canManage?: boolean
    busy?: boolean
    editing?: boolean
  }>(),
  { canConfirm: false, canManage: false, busy: false, editing: false },
)

const emit = defineEmits<{
  toggle: [criterion: SynchronizationPointCriterionDto]
  edit: [criterion: SynchronizationPointCriterionDto]
  remove: [criterion: SynchronizationPointCriterionDto]
  'open-deliverable': [elementId: string]
}>()

const workspace = useWorkspaceStore()

function deliverableTitle(): string {
  const id = props.criterion.deliverableElementId
  if (!id) return ''
  return workspace.elementById.get(id)?.title ?? props.criterion.deliverableTitle ?? '–'
}

function responsibleLabel(): string | null {
  const c = props.criterion
  return c.responsibleTeamName || c.responsibleUserDisplayName || c.responsibleName || null
}

function formatDateTime(iso: string | null): string {
  if (!iso) return ''
  const date = new Date(iso)
  if (Number.isNaN(date.getTime())) return ''
  return date.toLocaleString('de-CH', {
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
  })
}
</script>

<template>
  <li class="criterion" :class="{ fulfilled: criterion.isFulfilled }">
    <slot v-if="editing" />
    <template v-else>
      <div class="criterion-row">
        <CheckCircle2 v-if="criterion.isFulfilled" :size="15" class="status-icon ok" />
        <Circle v-else :size="15" class="status-icon" />
        <span class="criterion-condition">{{ criterion.condition }}</span>
      </div>
      <div class="criterion-details">
        <span v-if="responsibleLabel()">Zuständig: {{ responsibleLabel() }}</span>
        <button
          v-if="criterion.deliverableElementId"
          type="button"
          class="deliverable-link"
          @click="emit('open-deliverable', criterion.deliverableElementId)"
        >
          <FileBox :size="11" /> {{ deliverableTitle() }}
        </button>
      </div>
      <div v-if="criterion.acceptanceNote" class="criterion-note">{{ criterion.acceptanceNote }}</div>
      <div class="criterion-status">
        <template v-if="criterion.isFulfilled">
          Erfüllt · Bestätigt von {{ criterion.confirmedByDisplayName ?? 'Unbekannt' }} am
          {{ formatDateTime(criterion.confirmedAt) }}
        </template>
        <template v-else>Offen</template>
      </div>
      <div v-if="canConfirm || canManage" class="criterion-actions">
        <button
          v-if="canConfirm"
          type="button"
          class="btn btn-xs"
          :class="criterion.isFulfilled ? 'btn-ghost' : 'btn-secondary'"
          :disabled="busy"
          @click="emit('toggle', criterion)"
        >
          <template v-if="criterion.isFulfilled"><RotateCcw :size="12" /> Wieder öffnen</template>
          <template v-else><CheckCircle2 :size="12" /> Als erfüllt markieren</template>
        </button>
        <template v-if="canManage">
          <button type="button" class="btn btn-xs btn-ghost" title="Kriterium bearbeiten" @click="emit('edit', criterion)">
            <Pencil :size="12" />
          </button>
          <button
            type="button"
            class="btn btn-xs btn-ghost danger-text"
            title="Kriterium entfernen"
            :disabled="busy"
            @click="emit('remove', criterion)"
          >
            <Trash2 :size="12" />
          </button>
        </template>
      </div>
    </template>
  </li>
</template>

<style scoped>
.criterion {
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 8px;
  display: flex;
  flex-direction: column;
  gap: 4px;
  background: var(--bg-surface);
  list-style: none;
}

.criterion.fulfilled {
  border-color: var(--success);
  background: var(--success-soft);
}

.criterion-row {
  display: flex;
  gap: 6px;
  align-items: flex-start;
}

.status-icon {
  flex-shrink: 0;
  margin-top: 1px;
  color: var(--text-muted);
}

.status-icon.ok {
  color: var(--success);
}

.criterion-condition {
  font-size: 12px;
  font-weight: 600;
  color: var(--text-primary);
  word-break: break-word;
}

.criterion-details {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
  font-size: 11px;
  color: var(--text-secondary);
  padding-left: 21px;
}

.deliverable-link {
  border: none;
  background: none;
  padding: 0;
  font: inherit;
  font-weight: 600;
  color: var(--accent);
  cursor: pointer;
  display: inline-flex;
  align-items: center;
  gap: 3px;
}

.deliverable-link:hover {
  text-decoration: underline;
}

.criterion-note {
  font-size: 11px;
  color: var(--text-secondary);
  padding-left: 21px;
  white-space: pre-wrap;
}

.criterion-status {
  font-size: 11px;
  color: var(--text-muted);
  padding-left: 21px;
}

.criterion.fulfilled .criterion-status {
  color: var(--success);
}

.criterion-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  align-items: center;
  padding-left: 21px;
}

.danger-text {
  color: var(--danger);
}
</style>
