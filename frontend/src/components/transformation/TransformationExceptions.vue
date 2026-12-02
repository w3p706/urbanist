<script setup lang="ts">
import { computed } from 'vue'
import { ExternalLink } from 'lucide-vue-next'
import { useTransformationState } from '@/composables/useTransformationState'
import { useTransformationData } from '@/composables/useTransformationData'
import type { ApplicationExceptionDto, ApplicationPortfolioItemDto } from '@/types/models'
import {
  EXCEPTION_GROUP_LABELS,
  EXCEPTION_GROUP_ORDER,
  formatIsoDate,
  groupExceptions,
  groupIntoLanes,
  toDay,
  compareExceptionsByExpiry,
  type ExceptionGroupKey,
} from '@/utils/transformation'

/**
 * Tab "Ausnahmen" (REQ-IA-06 TR-50, TR-51): architecture exceptions of all applications in one list, grouped by expiry.
 * Exceptions are maintained on the portfolio detail page (Zielbild & Ausnahmen).
 */
const { state, update } = useTransformationState()
const data = useTransformationData()
const { workspace } = data

interface ExceptionRow {
  key: string
  item: ApplicationPortfolioItemDto
  exception: ApplicationExceptionDto
  title: string
  isOpen: boolean
  expiresAt: string | null | undefined
}

const rows = computed<ExceptionRow[]>(() =>
  data.items.value.flatMap((item) =>
    (item.exceptions ?? []).map((exception) => ({
      key: exception.id,
      item,
      exception,
      title: exception.title,
      isOpen: exception.isOpen,
      expiresAt: exception.expiresAt,
    })),
  ),
)

function groupsOf(list: readonly ExceptionRow[]): Record<ExceptionGroupKey, ExceptionRow[]> {
  return groupExceptions(list, data.today.value)
}

const flatGroups = computed(() => groupsOf(rows.value))

const departmentLanes = computed(() =>
  groupIntoLanes(
    rows.value,
    (row) => data.laneKeysFor('department')(row.item),
    data.fallbackLane('department'),
    compareExceptionsByExpiry,
  ).map((lane) => ({ key: lane.key, label: lane.label, groups: groupsOf(lane.entries.map((e) => e.row)) })),
)

const sections = computed(() =>
  state.value.exceptionsByDepartment
    ? departmentLanes.value
    : [{ key: 'all', label: '', groups: flatGroups.value }],
)

function expiryLabel(row: ExceptionRow): string {
  return toDay(row.expiresAt) === null ? 'ohne Ablaufdatum' : formatIsoDate(row.expiresAt)
}

function truncate(text: string, max = 90): string {
  return text.length > max ? `${text.slice(0, max - 1)}…` : text
}

function linkedTypeLabel(type: string | null | undefined): string {
  return type === 'ArchiMate_Constraint' ? 'Constraint' : type === 'ArchiMate_Assessment' ? 'Assessment' : 'Element'
}
</script>

<template>
  <div class="exc">
    <div class="ex-toolbar">
      <label class="ex-check">
        <input
          type="checkbox"
          :checked="state.exceptionsByDepartment"
          @change="update({ exceptionsByDepartment: ($event.target as HTMLInputElement).checked })"
        />
        Nach Abteilung gruppieren
      </label>
    </div>

    <p v-if="data.loading.value" class="ex-empty">Ausnahmen werden geladen …</p>

    <div v-else-if="rows.length === 0" class="ex-empty">
      <p>
        Noch keine Architektur-Ausnahmen erfasst. Ausnahmen pflegst du im Portfolio auf der Detailseite einer Applikation,
        Reiter <em>Zielbild &amp; Ausnahmen</em>.
      </p>
    </div>

    <div v-else class="ex-body">
      <section v-for="section in sections" :key="section.key" class="ex-section">
        <h2 v-if="section.label" class="ex-lane">{{ section.label }}</h2>
        <template v-for="key in EXCEPTION_GROUP_ORDER" :key="key">
          <component
            :is="key === 'closed' ? 'details' : 'div'"
            v-if="section.groups[key].length > 0"
            class="ex-group"
            :class="`g-${key}`"
          >
            <component :is="key === 'closed' ? 'summary' : 'h3'" class="ex-title">
              {{ EXCEPTION_GROUP_LABELS[key] }}
              <span class="ex-count">{{ section.groups[key].length }}</span>
            </component>
            <table class="ex-table">
              <thead>
                <tr>
                  <th scope="col">Applikation</th>
                  <th scope="col">Titel</th>
                  <th scope="col">Begründung</th>
                  <th scope="col">Läuft ab</th>
                  <th scope="col">Verknüpft mit</th>
                  <th scope="col">Zuletzt geändert von</th>
                  <th scope="col"><span class="sr-only">Öffnen</span></th>
                </tr>
              </thead>
              <tbody>
                <tr
                  v-for="row in section.groups[key]"
                  :key="row.key"
                  :class="{ selected: workspace.selectedElementId === row.item.elementId }"
                  @click="data.selectElement(row.item.elementId)"
                >
                  <th scope="row">
                    <button type="button" class="ex-name" @click.stop="data.selectElement(row.item.elementId)">
                      {{ row.item.title }}
                    </button>
                  </th>
                  <td>{{ row.exception.title }}</td>
                  <td :title="row.exception.rationale">{{ truncate(row.exception.rationale) }}</td>
                  <td class="ex-date" :class="{ expired: key === 'expired' }">{{ expiryLabel(row) }}</td>
                  <td>
                    <button
                      v-if="row.exception.linkedElementId"
                      type="button"
                      class="ex-link"
                      :title="`${linkedTypeLabel(row.exception.linkedElementType)} im Kontextpanel anzeigen`"
                      @click.stop="data.selectElement(row.exception.linkedElementId)"
                    >
                      {{ row.exception.linkedElementTitle ?? linkedTypeLabel(row.exception.linkedElementType) }}
                    </button>
                    <span v-else class="ex-none">–</span>
                  </td>
                  <td>{{ row.exception.updatedByDisplayName ?? '–' }}</td>
                  <td>
                    <router-link
                      class="ex-open"
                      :to="data.detailLocation(row.item.elementId, 'target')"
                      title="Ausnahmen im Portfolio öffnen"
                      :aria-label="`${row.item.title}: Ausnahmen im Portfolio öffnen`"
                      @click.stop
                    >
                      <ExternalLink :size="12" />
                    </router-link>
                  </td>
                </tr>
              </tbody>
            </table>
          </component>
        </template>
      </section>
    </div>
  </div>
</template>

<style scoped>
.exc {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

.ex-toolbar {
  padding: 10px 20px;
  background: var(--bg-surface);
  border-bottom: 1px solid var(--border);
  flex-shrink: 0;
}

.ex-check {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  font-size: 12px;
  color: var(--text-secondary);
}

.ex-empty {
  margin: auto;
  max-width: 480px;
  text-align: center;
  color: var(--text-secondary);
  font-size: 13.5px;
}

.ex-empty p {
  margin: 0;
}

.ex-body {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  padding: 16px 20px 28px;
  display: flex;
  flex-direction: column;
  gap: 18px;
}

.ex-lane {
  margin: 0 0 8px;
  font-size: 14px;
  font-weight: 700;
}

.ex-section {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.ex-group {
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  background: var(--bg-surface);
  padding: 10px 12px;
}

.g-expired {
  border-left: 3px solid var(--danger);
}

.g-expiring {
  border-left: 3px solid var(--warning);
}

.ex-title {
  margin: 0 0 6px;
  font-size: 13px;
  font-weight: 700;
}

summary.ex-title {
  cursor: pointer;
}

.ex-count {
  margin-left: 6px;
  font-size: 11px;
  font-weight: 600;
  color: var(--text-muted);
}

.ex-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 12.5px;
}

.ex-table th,
.ex-table td {
  padding: 5px 8px;
  text-align: left;
  vertical-align: top;
  border-top: 1px solid var(--border);
}

.ex-table thead th {
  border-top: none;
  font-size: 11px;
  color: var(--text-muted);
  font-weight: 600;
}

.ex-table tbody tr {
  cursor: pointer;
}

.ex-table tbody tr:hover {
  background: var(--bg-hover);
}

.ex-table tbody tr.selected {
  background: var(--accent-soft);
}

.ex-name,
.ex-link {
  border: none;
  background: none;
  padding: 0;
  font: inherit;
  color: var(--accent);
  cursor: pointer;
  text-align: left;
}

.ex-name {
  font-weight: 600;
  color: var(--text-primary);
}

.ex-name:hover,
.ex-link:hover {
  text-decoration: underline;
}

.ex-date {
  white-space: nowrap;
  font-variant-numeric: tabular-nums;
}

.ex-date.expired {
  color: var(--danger);
  font-weight: 700;
}

.ex-none {
  color: var(--text-muted);
}

.ex-open {
  color: var(--text-muted);
  display: inline-flex;
}

.ex-open:hover,
.ex-open:focus-visible {
  color: var(--accent);
}

.sr-only {
  position: absolute;
  width: 1px;
  height: 1px;
  margin: -1px;
  overflow: hidden;
  clip: rect(0, 0, 0, 0);
  white-space: nowrap;
}
</style>
