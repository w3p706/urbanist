<script setup lang="ts">
import { computed, ref } from 'vue'
import { ExternalLink } from 'lucide-vue-next'
import { useTransformationState } from '@/composables/useTransformationState'
import { useTransformationData } from '@/composables/useTransformationData'
import { PORTFOLIO_TARGET_STATUS_LABELS, type PortfolioTargetStatus } from '@/types/models'
import { portfolioSubpageLocation } from '@/utils/portfolioRoutes'
import {
  TARGET_STATUS_SHORT,
  computeRange,
  describePlateauCounts,
  groupIntoLanes,
  matchesFocus,
  matchesSearch,
  plateauCounts,
  plateauStatusOf,
} from '@/utils/transformation'

/**
 * Matrix applications × plateaus (REQ-IA-06 TR-20): the target state of every application per plateau. The status is
 * changed on the portfolio detail page (TR-23), not here.
 */
const { state } = useTransformationState()
const data = useTransformationData()

const plateaus = computed(() => data.orderedPlateaus.value)
const range = computed(() => computeRange(state.value.horizon, state.value.offset, data.today.value))

const rows = computed(() =>
  data.items.value.filter((item) => matchesSearch(item, state.value.q) && matchesFocus(item, state.value.focus, range.value)),
)

const counts = computed(() => {
  const map = new Map<string, string>()
  for (const p of plateaus.value) map.set(p.elementId, describePlateauCounts(plateauCounts(data.items.value, p.elementId)))
  return map
})

const hasAnyStatus = computed(() => data.items.value.some((i) => (i.plateauStatuses?.length ?? 0) > 0))

const lanes = computed(() =>
  groupIntoLanes(
    rows.value,
    data.laneKeysFor(state.value.perspective),
    data.fallbackLane(state.value.perspective),
    (a, b) => a.title.localeCompare(b.title, 'de-CH'),
  ),
)

const collapsed = ref<Set<string>>(new Set())
function toggle(key: string) {
  const next = new Set(collapsed.value)
  if (next.has(key)) next.delete(key)
  else next.add(key)
  collapsed.value = next
}

function statusLabel(status: PortfolioTargetStatus): string {
  return PORTFOLIO_TARGET_STATUS_LABELS[status]
}

const emptyKind = computed<'loading' | 'noPlateaus' | 'noStatus' | 'filtered' | null>(() => {
  if (data.loading.value) return 'loading'
  if (plateaus.value.length === 0) return 'noPlateaus'
  if (!hasAnyStatus.value) return 'noStatus'
  if (rows.value.length === 0) return 'filtered'
  return null
})
</script>

<template>
  <div class="matrix-wrap">
    <p v-if="emptyKind === 'loading'" class="tg-empty">Zielbild wird geladen …</p>
    <div v-else-if="emptyKind === 'noPlateaus'" class="tg-empty">
      <p>
        Noch keine Plateaus im Modell. Lege im Bereich Modell ArchiMate-Plateaus an, um das Zielbild pro Plateau zu
        beschreiben.
      </p>
    </div>
    <div v-else-if="emptyKind === 'noStatus'" class="tg-empty">
      <p>
        Noch kein Zielbildstatus erfasst. Den Zielbildstatus pflegst du im Portfolio auf der Detailseite einer
        Applikation, Reiter <em>Zielbild &amp; Ausnahmen</em>.
      </p>
      <router-link class="btn btn-secondary btn-sm" :to="portfolioSubpageLocation(data.projectId.value, 'applications')">
        Zu den Applikationen
      </router-link>
    </div>
    <p v-else-if="emptyKind === 'filtered'" class="tg-empty">Keine Applikation entspricht dem Filter.</p>

    <div v-else class="matrix-scroll">
      <table class="matrix">
        <caption class="sr-only">Zielbildstatus der Applikationen pro Plateau</caption>
        <thead>
          <tr>
            <th scope="col" class="col-app">Applikation</th>
            <th
              v-for="p in plateaus"
              :key="p.elementId"
              scope="col"
              class="col-plateau"
              :class="{ active: p.elementId === data.activePlateauId.value }"
            >
              <button type="button" class="plateau-name" :title="p.packagePath" @click="data.selectElement(p.elementId)">
                {{ p.title }}
              </button>
              <span v-if="p.elementId === data.activePlateauId.value" class="active-tag">Aktiv</span>
              <span class="plateau-counts">{{ counts.get(p.elementId) }}</span>
            </th>
          </tr>
        </thead>
        <tbody>
          <template v-for="lane in lanes" :key="lane.key">
            <tr class="lane-row">
              <th :colspan="plateaus.length + 1" scope="colgroup">
                <button
                  type="button"
                  class="lane-toggle"
                  :aria-expanded="!collapsed.has(lane.key)"
                  @click="toggle(lane.key)"
                >
                  <span aria-hidden="true">{{ collapsed.has(lane.key) ? '▸' : '▾' }}</span>
                  {{ lane.label }} ({{ lane.entries.length }})
                </button>
              </th>
            </tr>
            <template v-if="!collapsed.has(lane.key)">
              <tr
                v-for="entry in lane.entries"
                :key="`${lane.key}:${entry.row.elementId}`"
                class="app-row"
                :class="{ selected: data.workspace.selectedElementId === entry.row.elementId }"
                @click="data.selectElement(entry.row.elementId)"
              >
                <th scope="row" class="col-app">
                  <span class="app-cell">
                    <button type="button" class="app-name" @click.stop="data.selectElement(entry.row.elementId)">
                      {{ entry.row.title }}
                    </button>
                    <span v-if="entry.alsoIn.length > 0" class="also" :title="`auch in: ${entry.alsoIn.join(', ')}`">
                      +{{ entry.alsoIn.length }}
                    </span>
                    <router-link
                      class="open-link"
                      :to="data.detailLocation(entry.row.elementId, 'target')"
                      :aria-label="`${entry.row.title}: Zielbild und Ausnahmen im Portfolio öffnen`"
                      title="Zielbild &amp; Ausnahmen im Portfolio öffnen"
                      @click.stop
                    >
                      <ExternalLink :size="12" />
                    </router-link>
                  </span>
                </th>
                <td
                  v-for="p in plateaus"
                  :key="p.elementId"
                  class="cell"
                  :class="{ active: p.elementId === data.activePlateauId.value }"
                >
                  <template v-for="status in [plateauStatusOf(entry.row, p.elementId)]" :key="status">
                    <span
                      v-if="status"
                      class="chip"
                      :class="`st-${status}`"
                      :title="`${p.title}: ${statusLabel(status)}`"
                      role="img"
                      :aria-label="`${entry.row.title}, ${p.title}: ${statusLabel(status)}`"
                    >
                      {{ TARGET_STATUS_SHORT[status] }}
                    </span>
                  </template>
                </td>
              </tr>
            </template>
          </template>
        </tbody>
      </table>
      <p class="matrix-legend">
        <span class="chip st-InTarget">Z</span> Im Zielbild
        <span class="chip st-Transition">Ü</span> Übergang
        <span class="chip st-OutOfTarget">A</span> Ausserhalb
      </p>
    </div>
  </div>
</template>

<style scoped>
.matrix-wrap {
  flex: 1;
  min-height: 0;
  min-width: 0;
  display: flex;
  flex-direction: column;
}

.tg-empty {
  flex: 1;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 10px;
  padding: 24px;
  text-align: center;
  color: var(--text-secondary);
  font-size: 13.5px;
}

.tg-empty p {
  max-width: 460px;
  margin: 0;
}

.matrix-scroll {
  flex: 1;
  min-height: 0;
  overflow: auto;
  padding: 0 20px 20px;
}

.matrix {
  border-collapse: separate;
  border-spacing: 0;
  width: 100%;
  font-size: 12.5px;
}

.matrix thead th {
  position: sticky;
  top: 0;
  z-index: 2;
  background: var(--bg-surface);
  border-bottom: 1px solid var(--border-strong);
  padding: 8px 10px;
  text-align: left;
  vertical-align: bottom;
}

.col-app {
  position: sticky;
  left: 0;
  min-width: 220px;
  background: var(--bg-surface);
  text-align: left;
  font-weight: 500;
}

.matrix thead .col-app {
  z-index: 3;
}

.col-plateau {
  min-width: 150px;
  text-align: center !important;
}

.col-plateau.active,
.cell.active {
  background: var(--accent-soft);
}

.plateau-name,
.app-name,
.lane-toggle {
  border: none;
  background: none;
  padding: 0;
  font: inherit;
  font-weight: 700;
  color: var(--text-primary);
  cursor: pointer;
  text-align: left;
}

.app-name {
  font-weight: 500;
}

.plateau-name:hover,
.app-name:hover {
  color: var(--accent);
  text-decoration: underline;
}

.active-tag {
  display: inline-block;
  margin-left: 6px;
  padding: 0 6px;
  border-radius: 999px;
  background: var(--accent);
  color: #fff;
  font-size: 10px;
  font-weight: 700;
}

.plateau-counts {
  display: block;
  margin-top: 3px;
  font-size: 10.5px;
  font-weight: 500;
  color: var(--text-muted);
}

.lane-row th {
  background: var(--bg-subtle);
  padding: 6px 10px;
  text-align: left;
  position: sticky;
  left: 0;
}

.app-row {
  cursor: pointer;
}

.app-row th,
.app-row td {
  border-bottom: 1px solid var(--border);
  padding: 5px 10px;
}

.app-row:hover th,
.app-row:hover td {
  background: var(--bg-hover);
}

.app-row.selected th,
.app-row.selected td {
  background: var(--accent-soft);
}

.app-cell {
  display: flex;
  align-items: center;
  gap: 6px;
}

.also {
  font-size: 10px;
  font-weight: 700;
  color: var(--text-secondary);
  background: var(--bg-subtle);
  border: 1px solid var(--border-strong);
  border-radius: 999px;
  padding: 0 5px;
}

.open-link {
  margin-left: auto;
  color: var(--text-muted);
  display: inline-flex;
}

.open-link:hover,
.open-link:focus-visible {
  color: var(--accent);
}

.cell {
  text-align: center;
}

.chip {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-width: 26px;
  height: 20px;
  padding: 0 6px;
  border-radius: 999px;
  font-size: 11px;
  font-weight: 700;
}

.chip.st-InTarget {
  background: var(--success-soft);
  color: var(--success);
}

.chip.st-Transition {
  background: var(--warning-soft);
  color: var(--warning);
}

.chip.st-OutOfTarget {
  background: var(--danger-soft);
  color: var(--danger);
}

.matrix-legend {
  display: flex;
  align-items: center;
  gap: 8px;
  margin: 12px 0 0;
  font-size: 11.5px;
  color: var(--text-secondary);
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
