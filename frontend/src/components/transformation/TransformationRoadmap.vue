<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { CalendarPlus, ChevronDown, ChevronLeft, ChevronRight, Download } from 'lucide-vue-next'
import ShellMenu from '@/components/shell/ShellMenu.vue'
import TransformationFilterControls from '@/components/transformation/TransformationFilterControls.vue'
import { useTransformationState } from '@/composables/useTransformationState'
import { useTransformationData } from '@/composables/useTransformationData'
import { useToastStore } from '@/stores/toast'
import { CAPABILITY_DECISION_LABELS } from '@/types/models'
import { portfolioSubpageLocation } from '@/utils/portfolioRoutes'
import {
  ALL_PHASES,
  FOCUS_LABELS,
  HORIZON_LABELS,
  PERSPECTIVE_LABELS,
  PHASE_LABELS,
  PHASE_TOKENS,
  axisCells,
  buildBarAriaLabel,
  buildBarTooltip,
  buildRoadmapRow,
  buildSuccessionLinks,
  clipSegment,
  compareRowsByVisibleStart,
  computeRange,
  describeBar,
  describeDates,
  describeRange,
  formatDay,
  groupIntoLanes,
  hasAnyDates,
  matchesFocus,
  matchesSearch,
  syncPointStatus,
  syncProgress,
  toDay,
  type Horizon,
  type RoadmapRow,
  type SyncStatus,
} from '@/utils/transformation'
import {
  exportRoadmapAsPdf,
  exportRoadmapAsPng,
  type RoadmapExportInput,
} from '@/utils/transformationExport'

/**
 * Tab "Roadmap" (REQ-IA-06 TR-10 … TR-19): time line of all applications with their phases, fixed dates, synchronization
 * points and replacements. Drawn as SVG without a chart library (NF-05); only the rows inside the visible area are
 * rendered (NF-03).
 */
const router = useRouter()
const toast = useToastStore()
const { state, update } = useTransformationState()
const data = useTransformationData()
const { workspace, today } = data

// ---------------------------------------------------------------------------
// Geometry
// ---------------------------------------------------------------------------
const LABEL_W = 236
const ROW_H = 28
const LANE_H = 28
const AXIS_H = 28
const SYNC_H = 34
const HEAD_H = AXIS_H + SYNC_H
const RIGHT_PAD = 14
const OVERSCAN = 160

const scroller = ref<HTMLElement | null>(null)
const containerWidth = ref(1000)
const viewportHeight = ref(600)
const scrollTop = ref(0)

const svgWidth = computed(() => Math.max(680, containerWidth.value))
const timelineWidth = computed(() => svgWidth.value - LABEL_W - RIGHT_PAD)

let resizeObserver: ResizeObserver | null = null
let frame = 0

function measure() {
  const el = scroller.value
  if (!el) return
  containerWidth.value = el.clientWidth
  viewportHeight.value = el.clientHeight
}

function onScroll() {
  if (frame) return
  frame = window.requestAnimationFrame(() => {
    frame = 0
    scrollTop.value = scroller.value?.scrollTop ?? 0
  })
}

onMounted(() => {
  measure()
  if (typeof ResizeObserver !== 'undefined' && scroller.value) {
    resizeObserver = new ResizeObserver(measure)
    resizeObserver.observe(scroller.value)
  }
})
onBeforeUnmount(() => {
  resizeObserver?.disconnect()
  if (frame) window.cancelAnimationFrame(frame)
})
// The scroller only exists once data is there
watch(scroller, () => void nextTick(measure))

// ---------------------------------------------------------------------------
// Data
// ---------------------------------------------------------------------------
const range = computed(() => computeRange(state.value.horizon, state.value.offset, today.value))
const cells = computed(() => axisCells(range.value))

function xOf(day: number): number {
  return LABEL_W + ((day - range.value.start) / (range.value.end - range.value.start)) * timelineWidth.value
}

function clampedX(day: number): number {
  return xOf(Math.max(range.value.start, Math.min(range.value.end, day)))
}

const allRows = computed(() => data.items.value.map(buildRoadmapRow))

const filteredRows = computed(() =>
  allRows.value.filter(
    (row) => matchesSearch(row.item, state.value.q) && matchesFocus(row.item, state.value.focus, range.value),
  ),
)

const datedRows = computed(() => filteredRows.value.filter((row) => hasAnyDates(row.boundaries)))
const undatedRows = computed(() =>
  filteredRows.value.filter((row) => !hasAnyDates(row.boundaries)).sort((a, b) => a.title.localeCompare(b.title, 'de-CH')),
)

const lanes = computed(() =>
  groupIntoLanes(
    datedRows.value,
    (row) => data.laneKeysFor(state.value.perspective)(row.item),
    data.fallbackLane(state.value.perspective),
    compareRowsByVisibleStart(range.value),
  ),
)

const collapsedLanes = ref<Set<string>>(new Set())

function toggleLane(key: string) {
  const next = new Set(collapsedLanes.value)
  if (next.has(key)) next.delete(key)
  else next.add(key)
  collapsedLanes.value = next
}

interface DisplayLane {
  type: 'lane'
  key: string
  laneKey: string
  label: string
  count: number
  collapsed: boolean
  y: number
  h: number
}
interface DisplayApp {
  type: 'app'
  key: string
  laneKey: string
  row: RoadmapRow
  alsoIn: string[]
  y: number
  h: number
}
type DisplayRow = DisplayLane | DisplayApp

const layout = computed(() => {
  const rows: DisplayRow[] = []
  let y = 0
  for (const lane of lanes.value) {
    const collapsed = collapsedLanes.value.has(lane.key)
    rows.push({
      type: 'lane',
      key: `lane:${lane.key}`,
      laneKey: lane.key,
      label: lane.label,
      count: lane.entries.length,
      collapsed,
      y,
      h: LANE_H,
    })
    y += LANE_H
    if (collapsed) continue
    for (const entry of lane.entries) {
      rows.push({
        type: 'app',
        key: `app:${lane.key}:${entry.row.elementId}`,
        laneKey: lane.key,
        row: entry.row,
        alsoIn: entry.alsoIn,
        y,
        h: ROW_H,
      })
      y += ROW_H
    }
  }
  return { rows, height: y }
})

/** NF-03: only the rows in (and slightly around) the visible area are drawn. */
const visibleRows = computed(() => {
  const top = scrollTop.value - HEAD_H - OVERSCAN
  const bottom = scrollTop.value + viewportHeight.value + OVERSCAN
  return layout.value.rows.filter((r) => r.y + r.h >= top && r.y <= bottom)
})

const rowYById = computed(() => {
  const map = new Map<string, number>()
  for (const r of layout.value.rows) {
    if (r.type === 'app' && !map.has(r.row.elementId)) map.set(r.row.elementId, r.y + r.h / 2)
  }
  return map
})

const successionLinks = computed(() => {
  if (!state.value.showSuccessions) return []
  const range_ = range.value
  return buildSuccessionLinks(data.items.value).filter((link) => {
    if (!rowYById.value.has(link.predecessorId) || !rowYById.value.has(link.successorId)) return false
    const outside =
      (link.fromDay < range_.start && link.toDay < range_.start) || (link.fromDay >= range_.end && link.toDay >= range_.end)
    return !outside
  })
})

const visibleLinks = computed(() => {
  const top = scrollTop.value - HEAD_H - OVERSCAN
  const bottom = scrollTop.value + viewportHeight.value + OVERSCAN
  return successionLinks.value
    .map((link) => ({
      key: `${link.predecessorId}>${link.successorId}`,
      fromX: clampedX(link.fromDay),
      toX: clampedX(link.toDay),
      fromY: rowYById.value.get(link.predecessorId)!,
      toY: rowYById.value.get(link.successorId)!,
    }))
    .filter((l) => Math.max(l.fromY, l.toY) >= top && Math.min(l.fromY, l.toY) <= bottom)
})

function linkPath(l: { fromX: number; toX: number; fromY: number; toY: number }): string {
  const mid = (l.fromX + l.toX) / 2
  return `M ${l.fromX} ${l.fromY} C ${mid} ${l.fromY}, ${mid} ${l.toY}, ${l.toX} ${l.toY}`
}

// ---------------------------------------------------------------------------
// Drawing helpers
// ---------------------------------------------------------------------------
interface BarShape {
  key: string
  phase: (typeof ALL_PHASES)[number]
  x: number
  w: number
  openLeft: boolean
  openRight: boolean
}

function barShapes(row: RoadmapRow): BarShape[] {
  const shapes: BarShape[] = []
  row.bar.segments.forEach((segment, index) => {
    const span = clipSegment(segment, range.value)
    if (!span) return
    const x = xOf(span.start)
    shapes.push({
      key: `${segment.phase}-${index}`,
      phase: segment.phase,
      x,
      w: Math.max(2, xOf(span.end) - x),
      openLeft: span.openLeft,
      openRight: span.openRight,
    })
  })
  return shapes
}

function diamondPath(x: number, y: number, r: number): string {
  return `M ${x} ${y - r} L ${x + r} ${y} L ${x} ${y + r} L ${x - r} ${y} Z`
}

function visibleDeviations(row: RoadmapRow) {
  return row.bar.deviations.filter((d) => d.planned >= range.value.start && d.planned < range.value.end)
}

function visibleMarkers(row: RoadmapRow) {
  return row.markers.filter((m) => m.day >= range.value.start && m.day < range.value.end)
}

function truncateLabel(text: string, max: number): string {
  return text.length > max ? `${text.slice(0, max - 1)}…` : text
}

function capabilityLaneMeta(laneKey: string): string | null {
  if (state.value.perspective !== 'capability' || laneKey === '__none__') return null
  const cap = workspace.getCapabilityItemForElement(laneKey)
  if (!cap) return null
  const parts: string[] = []
  if (cap.activePlateauDecision) {
    parts.push(CAPABILITY_DECISION_LABELS[cap.activePlateauDecision])
  }
  if (cap.maturityGap != null && cap.maturityGap >= 1.5) {
    parts.push(`Lücke +${cap.maturityGap.toFixed(1)}`)
  }
  return parts.length > 0 ? parts.join(' · ') : null
}

const recommendationLabels = computed(() => {
  const cfg = workspace.portfolioConfig
  if (!cfg) return {} as Record<string, string>
  return {
    Invest: cfg.invest.label,
    Migrate: cfg.migrate.label,
    Sustain: cfg.sustain.label,
    Retire: cfg.retire.label,
  } as Record<string, string>
})

function tooltipOf(row: RoadmapRow): string {
  return buildBarTooltip(row, recommendationLabels.value[row.item.effectiveRecommendation] ?? null)
}

const todayInRange = computed(() => today.value >= range.value.start && today.value < range.value.end)
const todayX = computed(() => xOf(today.value))

// ---------------------------------------------------------------------------
// Synchronization points (TR-13)
// ---------------------------------------------------------------------------
const syncMarks = computed(() => {
  const marks = workspace.synchronizationPoints
    .map((sp) => ({ sp, day: toDay(sp.targetDate) }))
    .filter((m): m is { sp: typeof m.sp; day: number } => m.day !== null && m.day >= range.value.start && m.day < range.value.end)
    .sort((a, b) => a.day - b.day)
  return marks.map((m, index) => {
    const x = xOf(m.day)
    const next = marks[index + 1]
    const status: SyncStatus = syncPointStatus(m.sp, today.value)
    const progress = syncProgress(m.sp)
    const approver = m.sp.approverUserDisplayName || m.sp.approverName || 'keine Person zugeordnet'
    return {
      key: m.sp.id,
      id: m.sp.id,
      day: m.day,
      x,
      status,
      showLabel: !next || xOf(next.day) - x > 96,
      title: m.sp.elementTitle,
      tooltip: [
        m.sp.elementTitle,
        `${m.sp.sourcePlateauTitle} → ${m.sp.targetPlateauTitle}`,
        `Solltermin ${formatDay(m.day)}`,
        `Abnahme: ${approver}`,
        `${progress.done} / ${progress.total} erfüllt`,
      ].join('\n'),
    }
  })
})

function openSyncPoint(id: string) {
  void router.push({
    name: 'project-transformation',
    params: { projectId: data.projectId.value, tab: 'transitions' },
    query: { syncPointId: id },
  })
}

// ---------------------------------------------------------------------------
// Controls
// ---------------------------------------------------------------------------
const horizons: Horizon[] = ['12m', '3y']

function shift(direction: -1 | 1) {
  update({ offset: state.value.offset + direction })
}

const selectedId = computed(() => workspace.selectedElementId)

function select(row: RoadmapRow) {
  data.selectElement(row.elementId)
}

const noDatesOpen = ref(false)
const portfolioListLocation = computed(() =>
  portfolioSubpageLocation(data.projectId.value, 'applications', { missing: '1' }),
)

const emptyKind = computed<'none' | 'noApps' | 'noDates' | 'filtered' | null>(() => {
  if (data.loading.value) return 'none'
  if (allRows.value.length === 0) return 'noApps'
  if (filteredRows.value.length === 0) return 'filtered'
  if (datedRows.value.length === 0) return 'noDates'
  return null
})

// ---------------------------------------------------------------------------
// Screen reader table (NF-04)
// ---------------------------------------------------------------------------
const tableRows = computed(() =>
  lanes.value.flatMap((lane) =>
    lane.entries.map((entry) => ({
      key: `${lane.key}:${entry.row.elementId}`,
      lane: lane.label,
      title: entry.row.title,
      phases: describeBar(entry.row.bar),
      dates: describeDates(entry.row.boundaries).join('; '),
      deviations: entry.row.bar.deviations.length,
    })),
  ),
)

// ---------------------------------------------------------------------------
// Export (TR-19)
// ---------------------------------------------------------------------------
const exporting = ref(false)

function filterText(): string {
  const s = state.value
  const parts = [
    `Horizont ${HORIZON_LABELS[s.horizon]}`,
    `Fokus ${FOCUS_LABELS[s.focus]}`,
    `Perspektive ${PERSPECTIVE_LABELS[s.perspective]}`,
  ]
  if (s.q.trim()) parts.push(`Suche „${s.q.trim()}“`)
  if (!s.showSuccessions) parts.push('ohne Ablösungen')
  return parts.join(' · ')
}

function buildExportInput(): RoadmapExportInput {
  return {
    projectName: workspace.project?.name ?? 'Workspace',
    range: range.value,
    lanes: lanes.value.map((l) => ({ label: l.label, entries: l.entries })),
    noDates: undatedRows.value.map((r) => r.title),
    syncPoints: syncMarks.value.map((m) => ({ title: m.title, day: m.day, status: m.status })),
    links: successionLinks.value,
    filterText: filterText(),
    exportedAt: new Date(),
    today: today.value,
  }
}

async function runExport(kind: 'png' | 'pdf') {
  if (exporting.value) return
  exporting.value = true
  try {
    const input = buildExportInput()
    const filename = kind === 'png' ? await exportRoadmapAsPng(input) : await exportRoadmapAsPdf(input)
    toast.success(`Roadmap exportiert: ${filename}`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Export fehlgeschlagen.')
  } finally {
    exporting.value = false
  }
}
</script>

<template>
  <section class="roadmap" aria-label="Roadmap der Applikationen">
    <div class="rm-toolbar">
      <div class="seg" role="group" aria-label="Horizont">
        <button
          v-for="h in horizons"
          :key="h"
          type="button"
          class="seg-btn"
          :class="{ active: state.horizon === h }"
          :aria-pressed="state.horizon === h"
          @click="update({ horizon: h, offset: 0 })"
        >
          {{ HORIZON_LABELS[h] }}
        </button>
      </div>

      <div class="rm-nav" role="group" aria-label="Zeitraum verschieben">
        <button type="button" class="btn btn-secondary btn-sm icon" aria-label="Zeitraum zurück" @click="shift(-1)">
          <ChevronLeft :size="14" />
        </button>
        <button type="button" class="btn btn-secondary btn-sm" :disabled="state.offset === 0" @click="update({ offset: 0 })">
          Heute
        </button>
        <button type="button" class="btn btn-secondary btn-sm icon" aria-label="Zeitraum vor" @click="shift(1)">
          <ChevronRight :size="14" />
        </button>
        <span class="rm-range" aria-live="polite">{{ describeRange(range) }}</span>
      </div>

      <TransformationFilterControls :show="['focus', 'perspective', 'search']" />

      <label class="rm-check">
        <input
          type="checkbox"
          :checked="state.showSuccessions"
          @change="update({ showSuccessions: ($event.target as HTMLInputElement).checked })"
        />
        Ablösungen zeigen
      </label>

      <ShellMenu label="Exportieren" trigger-class="btn btn-secondary btn-sm" align="right" class="rm-export">
        <template #trigger>
          <Download :size="13" />
          <span>Exportieren</span>
          <ChevronDown :size="12" />
        </template>
        <template #default="{ close }">
          <button type="button" role="menuitem" class="shell-menu-item" :disabled="exporting || datedRows.length === 0" @click="close(); runExport('png')">
            Als PNG exportieren
          </button>
          <button type="button" role="menuitem" class="shell-menu-item" :disabled="exporting || datedRows.length === 0" @click="close(); runExport('pdf')">
            Als PDF exportieren
            <span class="shell-menu-item-end">A4 / A3 quer</span>
          </button>
        </template>
      </ShellMenu>
    </div>

    <div v-if="emptyKind === 'none'" class="rm-empty">Roadmap wird geladen …</div>

    <div v-else-if="emptyKind" class="rm-empty">
      <template v-if="emptyKind === 'noApps'">
        <p>Noch keine Applikationen im Workspace.</p>
        <router-link class="btn btn-secondary btn-sm" :to="portfolioSubpageLocation(data.projectId.value, 'applications')">
          Zum Portfolio
        </router-link>
      </template>
      <template v-else-if="emptyKind === 'noDates'">
        <p>
          Noch keine Plantermine erfasst. Plantermine pflegst du im Portfolio auf der Detailseite einer Applikation,
          Reiter <em>Daten &amp; Lebenszyklus</em>.
        </p>
        <router-link class="btn btn-secondary btn-sm" :to="portfolioSubpageLocation(data.projectId.value, 'applications')">
          Zu den Applikationen
        </router-link>
      </template>
      <template v-else>
        <p>Keine Applikation entspricht dem Filter.</p>
        <button type="button" class="btn btn-secondary btn-sm" @click="update({ focus: 'all', q: '' })">
          Filter zurücksetzen
        </button>
      </template>
    </div>

    <div v-else ref="scroller" class="rm-scroll" @scroll.passive="onScroll">
      <!-- Axis and row "Übergänge" stay visible while the lanes scroll -->
      <svg class="rm-head" :width="svgWidth" :height="HEAD_H" role="group" aria-label="Zeitachse und Synchronisationspunkte">
        <rect class="rm-axis-bg" :x="LABEL_W" y="0" :width="timelineWidth" :height="AXIS_H" />
        <g v-for="cell in cells" :key="cell.start">
          <line class="rm-grid" :x1="xOf(cell.start)" :x2="xOf(cell.start)" y1="0" :y2="HEAD_H" />
          <text class="rm-axis-label" :x="xOf(cell.start) + 5" :y="AXIS_H / 2 + 4">{{ cell.label }}</text>
        </g>
        <text class="rm-lane-title" x="12" :y="AXIS_H + SYNC_H / 2 + 4">Übergänge</text>
        <line class="rm-hline" x1="0" :x2="svgWidth" :y1="HEAD_H - 0.5" :y2="HEAD_H - 0.5" />
        <g v-if="todayInRange">
          <line class="rm-today" :x1="todayX" :x2="todayX" :y1="AXIS_H" :y2="HEAD_H" />
          <text class="rm-today-label" :x="todayX + 4" :y="HEAD_H - 4">heute</text>
        </g>
        <g
          v-for="m in syncMarks"
          :key="m.key"
          class="rm-sync"
          :class="`st-${m.status}`"
          tabindex="0"
          role="button"
          :aria-label="`${m.title}, ${m.tooltip.split('\n').slice(1).join(', ')}. Übergänge öffnen`"
          @click="openSyncPoint(m.id)"
          @keydown.enter.prevent="openSyncPoint(m.id)"
          @keydown.space.prevent="openSyncPoint(m.id)"
        >
          <title>{{ m.tooltip }}</title>
          <path :d="diamondPath(m.x, AXIS_H + SYNC_H / 2, 7)" />
          <text v-if="m.showLabel" class="rm-sync-label" :x="m.x + 11" :y="AXIS_H + SYNC_H / 2 + 4">
            {{ truncateLabel(m.title, 16) }}
          </text>
        </g>
      </svg>

      <svg
        class="rm-body"
        :width="svgWidth"
        :height="Math.max(layout.height, 1)"
        role="group"
        aria-label="Applikationen nach Bahnen"
      >
        <defs>
          <pattern id="rm-pat-planned" width="8" height="8" patternUnits="userSpaceOnUse" patternTransform="rotate(45)">
            <line class="pat-hatch" x1="0" y1="0" x2="0" y2="8" />
          </pattern>
          <pattern id="rm-pat-phaseOut" width="6" height="6" patternUnits="userSpaceOnUse">
            <circle class="pat-dot" cx="3" cy="3" r="1.1" />
          </pattern>
          <linearGradient id="rm-fade-left" x1="0" x2="1" y1="0" y2="0">
            <stop offset="0" class="fade-solid" />
            <stop offset="1" class="fade-clear" />
          </linearGradient>
          <linearGradient id="rm-fade-right" x1="0" x2="1" y1="0" y2="0">
            <stop offset="0" class="fade-clear" />
            <stop offset="1" class="fade-solid" />
          </linearGradient>
          <marker id="rm-arrow" viewBox="0 0 8 8" refX="7" refY="4" markerWidth="7" markerHeight="7" orient="auto">
            <path class="rm-arrow" d="M 0 0 L 8 4 L 0 8 Z" />
          </marker>
        </defs>

        <line v-for="cell in cells" :key="cell.start" class="rm-grid" :x1="xOf(cell.start)" :x2="xOf(cell.start)" y1="0" :y2="layout.height" />

        <template v-for="r in visibleRows" :key="r.key">
          <!-- Lane header -->
          <g
            v-if="r.type === 'lane'"
            class="rm-lane"
            :transform="`translate(0 ${r.y})`"
            tabindex="0"
            role="button"
            :aria-expanded="!r.collapsed"
            :aria-label="`${r.label}, ${r.count} Applikationen, ${r.collapsed ? 'eingeklappt' : 'aufgeklappt'}`"
            @click="toggleLane(r.laneKey)"
            @keydown.enter.prevent="toggleLane(r.laneKey)"
            @keydown.space.prevent="toggleLane(r.laneKey)"
          >
            <rect class="rm-lane-bg" x="0" y="0" :width="svgWidth" :height="r.h" />
            <text class="rm-chevron" x="12" :y="r.h / 2 + 4">{{ r.collapsed ? '▸' : '▾' }}</text>
            <text class="rm-lane-title" x="28" :y="r.h / 2 + 4">{{ truncateLabel(r.label, 30) }} ({{ r.count }})</text>
            <text
              v-if="capabilityLaneMeta(r.laneKey)"
              class="rm-axis-label"
              x="244"
              :y="r.h / 2 + 4"
            >
              {{ capabilityLaneMeta(r.laneKey) }}
            </text>
          </g>

          <!-- Application row -->
          <g v-else class="rm-row" :class="{ selected: selectedId === r.row.elementId }" :transform="`translate(0 ${r.y})`" @click="select(r.row)">
            <rect
              class="rm-row-bg"
              x="0"
              y="0"
              :width="svgWidth"
              :height="r.h"
              tabindex="0"
              role="button"
              :aria-label="`${r.row.title} auswählen`"
              :aria-pressed="selectedId === r.row.elementId"
              @keydown.enter.prevent="select(r.row)"
              @keydown.space.prevent="select(r.row)"
            />
            <text class="rm-label" x="14" :y="r.h / 2 + 4">
              <title>{{ r.row.title }}</title>
              {{ truncateLabel(r.row.title, r.alsoIn.length > 0 ? 24 : 30) }}
            </text>
            <g v-if="r.alsoIn.length > 0" class="rm-also" :transform="`translate(${LABEL_W - 56} ${r.h / 2 - 7})`">
              <title>auch in: {{ r.alsoIn.join(', ') }}</title>
              <rect width="24" height="14" rx="7" />
              <text x="12" y="10.5" text-anchor="middle">+{{ r.alsoIn.length }}</text>
            </g>
            <g
              class="rm-open"
              :transform="`translate(${LABEL_W - 26} ${r.h / 2 - 9})`"
              tabindex="0"
              role="link"
              :aria-label="`${r.row.title}: Daten und Lebenszyklus im Portfolio öffnen`"
              @click.stop="data.openDetail(r.row.elementId, 'operations')"
              @keydown.enter.stop.prevent="data.openDetail(r.row.elementId, 'operations')"
            >
              <title>Daten &amp; Lebenszyklus im Portfolio öffnen</title>
              <rect width="18" height="18" rx="4" />
              <text x="9" y="13" text-anchor="middle">↗</text>
            </g>

            <!-- Phases -->
            <g class="rm-bar" role="img" :aria-label="buildBarAriaLabel(r.row)">
              <title>{{ tooltipOf(r.row) }}</title>
              <template v-for="shape in barShapes(r.row)" :key="shape.key">
                <rect
                  :class="['ph', `ph-${shape.phase}`, { light: r.row.bar.light }]"
                  :x="shape.x"
                  y="7"
                  :width="shape.w"
                  :height="r.h - 14"
                  rx="2"
                />
                <rect
                  v-if="PHASE_TOKENS[shape.phase].pattern"
                  :x="shape.x"
                  y="7"
                  :width="shape.w"
                  :height="r.h - 14"
                  rx="2"
                  :fill="`url(#rm-pat-${shape.phase})`"
                  pointer-events="none"
                />
                <rect
                  v-if="shape.openLeft"
                  :x="shape.x"
                  y="7"
                  :width="Math.min(36, shape.w)"
                  :height="r.h - 14"
                  fill="url(#rm-fade-left)"
                  pointer-events="none"
                />
                <rect
                  v-if="shape.openRight"
                  :x="shape.x + shape.w - Math.min(36, shape.w)"
                  y="7"
                  :width="Math.min(36, shape.w)"
                  :height="r.h - 14"
                  fill="url(#rm-fade-right)"
                  pointer-events="none"
                />
              </template>
            </g>

            <!-- Planned dates that differ from the actual ones -->
            <g v-for="dev in visibleDeviations(r.row)" :key="dev.boundary" class="rm-plan-mark">
              <title>{{ dev.boundary === 'goLive' ? 'Produktivstart' : 'Stilllegung' }} geplant {{ formatDay(dev.planned) }}, erfolgt {{ formatDay(dev.actual) }}</title>
              <line :x1="xOf(dev.planned)" :x2="xOf(dev.planned)" y1="3" :y2="r.h - 3" />
            </g>

            <!-- EoL and vendor support end -->
            <g
              v-for="marker in visibleMarkers(r.row)"
              :key="`${marker.kind}-${marker.day}`"
              class="rm-marker"
              :class="[`mk-${marker.kind}`, { highlighted: marker.highlighted }]"
              role="img"
              :aria-label="marker.lines.join('; ') + (marker.highlighted ? ' (vor dem geplanten Ende der Applikation)' : '')"
            >
              <title>{{ marker.lines.join('\n') }}{{ marker.highlighted ? '\nVor dem geplanten Ende der Applikation' : '' }}</title>
              <path :d="diamondPath(xOf(marker.day), r.h / 2, marker.highlighted ? 7.5 : 5.5)" />
            </g>
          </g>
        </template>

        <!-- Replacements (TR-14) -->
        <g class="rm-links" pointer-events="none">
          <path v-for="l in visibleLinks" :key="l.key" :d="linkPath(l)" marker-end="url(#rm-arrow)" />
        </g>

        <line v-if="todayInRange" class="rm-today" :x1="todayX" :x2="todayX" y1="0" :y2="layout.height" />
      </svg>

      <details v-if="undatedRows.length > 0" class="rm-nodates" :open="noDatesOpen" @toggle="noDatesOpen = ($event.target as HTMLDetailsElement).open">
        <summary>Ohne Termine ({{ undatedRows.length }})</summary>
        <p class="rm-nodates-hint">
          Für diese Applikationen sind weder Plan-, Ist- noch EoL-Termine erfasst.
          <router-link :to="portfolioListLocation">Liste im Portfolio öffnen</router-link>
        </p>
        <ul>
          <li v-for="row in undatedRows" :key="row.elementId">
            <button type="button" class="link-btn" @click="select(row)">{{ row.title }}</button>
            <router-link
              class="rm-nodates-open"
              :to="data.detailLocation(row.elementId, 'operations')"
              :aria-label="`Termine erfassen für ${row.title}`"
              title="Termine erfassen"
            >
              <CalendarPlus :size="14" aria-hidden="true" />
              <span>Erfassen</span>
            </router-link>
          </li>
        </ul>
      </details>

      <!-- The same data as a table for screen readers (NF-04) -->
      <div class="sr-only">
      <table>
        <caption>Roadmap der Applikationen, {{ describeRange(range) }}</caption>
        <thead>
          <tr>
            <th scope="col">Applikation</th>
            <th scope="col">Bahn</th>
            <th scope="col">Phasen</th>
            <th scope="col">Termine</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="t in tableRows" :key="t.key">
            <th scope="row">{{ t.title }}</th>
            <td>{{ t.lane }}</td>
            <td>{{ t.phases }}</td>
            <td>{{ t.dates }}</td>
          </tr>
        </tbody>
      </table>
      </div>
    </div>

    <footer v-if="!emptyKind" class="rm-legend" aria-label="Legende">
      <span v-for="phase in ALL_PHASES" :key="phase" class="lg-item">
        <svg width="26" height="14" aria-hidden="true">
          <rect :class="['ph', `ph-${phase}`]" x="0" y="1" width="26" height="12" rx="2" />
          <rect v-if="PHASE_TOKENS[phase].pattern" x="0" y="1" width="26" height="12" rx="2" :fill="`url(#rm-pat-${phase})`" />
        </svg>
        {{ PHASE_LABELS[phase] }}
      </span>
      <span class="lg-item"><svg width="14" height="14" aria-hidden="true"><path class="lg-eol" d="M 7 1 L 13 7 L 7 13 L 1 7 Z" /></svg>End of Life</span>
      <span class="lg-item"><svg width="14" height="14" aria-hidden="true"><path class="lg-support" d="M 7 1 L 13 7 L 7 13 L 1 7 Z" /></svg>Hersteller-Supportende</span>
      <span class="lg-item"><svg width="14" height="14" aria-hidden="true"><path class="lg-sync" d="M 7 1 L 13 7 L 7 13 L 1 7 Z" /></svg>Synchronisationspunkt</span>
      <span class="lg-item"><svg width="14" height="14" aria-hidden="true"><line class="lg-plan" x1="7" x2="7" y1="1" y2="13" /></svg>Plantermin (weicht ab)</span>
      <span v-if="state.showSuccessions" class="lg-item">
        <svg width="30" height="14" aria-hidden="true">
          <path class="lg-link" d="M 1 11 C 10 11 10 3 22 3" />
          <path class="lg-link-head" d="M 29 3 L 22 0 L 22 6 Z" />
        </svg>
        Ablösung (Vorgänger → Nachfolger)
      </span>
    </footer>
  </section>
</template>

<style scoped>
.roadmap {
  flex: 1;
  min-height: 0;
  min-width: 0;
  display: flex;
  flex-direction: column;
}

.rm-toolbar {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 8px 14px;
  padding: 10px 20px;
  background: var(--bg-surface);
  border-bottom: 1px solid var(--border);
  flex-shrink: 0;
}

.seg {
  display: inline-flex;
  border: 1px solid var(--border-strong);
  border-radius: var(--radius-sm);
  overflow: hidden;
}

.seg-btn {
  border: none;
  background: var(--bg-surface);
  color: var(--text-secondary);
  font: inherit;
  font-size: 12px;
  font-weight: 600;
  padding: 5px 10px;
  cursor: pointer;
}

.seg-btn + .seg-btn {
  border-left: 1px solid var(--border-strong);
}

.seg-btn.active {
  background: var(--accent-soft);
  color: var(--accent);
}

.seg-btn:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: -2px;
}

.rm-nav {
  display: inline-flex;
  align-items: center;
  gap: 4px;
}

.rm-nav .icon {
  padding: 5px 6px;
}

.rm-range {
  margin-left: 6px;
  font-size: 12px;
  color: var(--text-secondary);
  font-variant-numeric: tabular-nums;
}

.rm-check {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  font-size: 12px;
  color: var(--text-secondary);
}

.rm-export {
  margin-left: auto;
}

.rm-empty {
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

.rm-empty p {
  max-width: 460px;
  margin: 0;
}

.rm-scroll {
  flex: 1;
  min-height: 0;
  overflow: auto;
  background: var(--bg-surface);
  position: relative;
}

.rm-head {
  position: sticky;
  top: 0;
  z-index: 2;
  display: block;
  background: var(--bg-surface);
}

.rm-body {
  display: block;
}

.rm-axis-bg {
  fill: var(--bg-subtle);
}

.rm-grid {
  stroke: var(--border);
  stroke-width: 1;
}

.rm-hline {
  stroke: var(--border-strong);
}

.rm-axis-label {
  font-size: 11px;
  font-weight: 600;
  fill: var(--text-secondary);
}

.rm-lane-title {
  font-size: 12px;
  font-weight: 700;
  fill: var(--text-primary);
}

.rm-lane-bg {
  fill: var(--bg-subtle);
}

.rm-lane {
  cursor: pointer;
}

.rm-lane:hover .rm-lane-bg {
  fill: var(--bg-hover);
}

.rm-lane:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: -2px;
}

.rm-chevron {
  font-size: 11px;
  fill: var(--text-secondary);
}

.rm-row {
  cursor: pointer;
}

.rm-row-bg {
  fill: transparent;
  stroke: var(--border);
  stroke-width: 0.5;
}

.rm-row:hover .rm-row-bg {
  fill: var(--bg-hover);
}

.rm-row.selected .rm-row-bg {
  fill: var(--accent-soft);
}

.rm-row-bg:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: -2px;
}

.rm-label {
  font-size: 12.5px;
  fill: var(--text-primary);
  pointer-events: none;
}

.rm-also rect {
  fill: var(--bg-subtle);
  stroke: var(--border-strong);
}

.rm-also text {
  font-size: 9.5px;
  font-weight: 700;
  fill: var(--text-secondary);
}

.rm-open {
  opacity: 0.45;
  cursor: pointer;
}

.rm-open rect {
  fill: transparent;
}

.rm-open text {
  font-size: 12px;
  fill: var(--accent);
}

.rm-row:hover .rm-open,
.rm-row.selected .rm-open,
.rm-open:focus-visible {
  opacity: 1;
}

.rm-open:focus-visible rect {
  stroke: var(--accent);
  stroke-width: 2;
}

.ph-planned {
  fill: var(--purple);
  fill-opacity: 0.2;
}

.ph-introduction {
  fill: var(--accent);
  fill-opacity: 0.6;
}

.ph-active {
  fill: var(--success);
}

.ph-phaseOut {
  fill: var(--warning);
  fill-opacity: 0.8;
}

.ph.light {
  fill-opacity: 0.3;
}

.pat-hatch {
  stroke: var(--purple);
  stroke-width: 2;
}

.pat-dot {
  fill: var(--bg-surface);
}

.fade-solid {
  stop-color: var(--bg-surface);
  stop-opacity: 0.95;
}

.fade-clear {
  stop-color: var(--bg-surface);
  stop-opacity: 0;
}

.rm-plan-mark line {
  stroke: var(--text-primary);
  stroke-width: 1.6;
  stroke-dasharray: 2 2;
}

.rm-marker path {
  stroke-width: 1.5;
}

.mk-eol path {
  fill: var(--danger);
  stroke: var(--bg-surface);
}

.mk-support path {
  fill: var(--bg-surface);
  stroke: var(--text-primary);
}

.rm-marker.highlighted path {
  stroke: var(--danger);
  stroke-width: 2.5;
}

.mk-eol.highlighted path {
  fill: var(--danger);
  stroke: var(--text-primary);
}

.rm-today {
  stroke: var(--danger);
  stroke-width: 1.5;
  stroke-dasharray: 5 4;
  pointer-events: none;
}

.rm-today-label {
  font-size: 10px;
  font-weight: 600;
  fill: var(--danger);
}

.rm-sync {
  cursor: pointer;
}

.rm-sync path {
  stroke: var(--bg-surface);
  stroke-width: 1.5;
}

.rm-sync.st-fulfilled path {
  fill: var(--success);
}

.rm-sync.st-open path {
  fill: var(--accent);
}

.rm-sync.st-overdue path {
  fill: var(--danger);
}

.rm-sync:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 2px;
}

.rm-sync-label {
  font-size: 11px;
  fill: var(--text-primary);
}

.rm-links path {
  fill: none;
  stroke: var(--text-secondary);
  stroke-width: 1.3;
  stroke-dasharray: 4 3;
}

.rm-arrow {
  fill: var(--text-secondary);
}

.rm-nodates {
  margin: 14px 20px 20px;
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  background: var(--bg-surface);
  font-size: 13px;
}

.rm-nodates summary {
  cursor: pointer;
  padding: 8px 12px;
  font-weight: 700;
}

.rm-nodates-hint {
  margin: 0;
  padding: 0 12px 8px;
  font-size: 12px;
  color: var(--text-secondary);
}

.rm-nodates ul {
  list-style: none;
  margin: 0;
  padding: 0 12px 10px;
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(340px, 1fr));
  gap: 6px 12px;
}

.rm-nodates li {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  min-width: 0;
  padding: 4px 6px 4px 10px;
  border: 1px solid var(--border);
  border-radius: var(--radius-sm, 6px);
  background: var(--bg-app, transparent);
}

.rm-nodates li:hover {
  background: var(--bg-hover, var(--bg-surface));
}

.link-btn {
  border: none;
  background: none;
  padding: 0;
  font: inherit;
  color: var(--accent);
  cursor: pointer;
  text-align: left;
  min-width: 0;
  overflow-wrap: anywhere;
}

.link-btn:hover {
  text-decoration: underline;
}

.rm-nodates-open {
  flex-shrink: 0;
  display: inline-flex;
  align-items: center;
  gap: 4px;
  padding: 2px 6px;
  border-radius: var(--radius-sm, 6px);
  font-size: 11.5px;
  color: var(--text-secondary);
  text-decoration: none;
  white-space: nowrap;
}

.rm-nodates-open:hover,
.rm-nodates-open:focus-visible {
  color: var(--accent);
  background: var(--bg-surface);
}

.rm-legend {
  display: flex;
  flex-wrap: wrap;
  gap: 6px 18px;
  padding: 8px 20px;
  border-top: 1px solid var(--border);
  background: var(--bg-surface);
  font-size: 11.5px;
  color: var(--text-secondary);
  flex-shrink: 0;
}

.lg-item {
  display: inline-flex;
  align-items: center;
  gap: 6px;
}

.lg-eol {
  fill: var(--danger);
}

.lg-link {
  fill: none;
  stroke: var(--text-secondary);
  stroke-width: 1.3;
  stroke-dasharray: 4 3;
}

.lg-link-head {
  fill: var(--text-secondary);
}

.lg-support {
  fill: var(--bg-surface);
  stroke: var(--text-primary);
  stroke-width: 1.4;
}

.lg-sync {
  fill: var(--accent);
}

.lg-plan {
  stroke: var(--text-primary);
  stroke-width: 1.6;
  stroke-dasharray: 2 2;
}

.sr-only {
  position: absolute;
  width: 1px;
  height: 1px;
  margin: -1px;
  padding: 0;
  overflow: hidden;
  clip: rect(0, 0, 0, 0);
  white-space: nowrap;
  border: 0;
}
</style>
