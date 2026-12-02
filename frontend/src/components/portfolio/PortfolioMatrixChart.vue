<script setup lang="ts">
import { computed, ref } from 'vue'
import { matrixPointLabel, placeMatrixLabels } from '@/utils/portfolioMatrixLabels'
import {
  PORTFOLIO_CRITICALITY_LABELS,
  PORTFOLIO_LIFECYCLE_LABELS,
  type ApplicationPortfolioItemDto,
  type PortfolioColorProperty,
  type PortfolioConfigDto,
  type PortfolioCriticality,
  type PortfolioLifecycleStatus,
  type PortfolioSizeProperty,
} from '@/types/models'
import {
  formatPortfolioCurrency,
  formatPortfolioScore,
  getRecommendationStyle,
} from '@/utils/portfolioCalculator'

const props = defineProps<{
  config: PortfolioConfigDto
  items: ApplicationPortfolioItemDto[]
  selectedElementId: string | null
  /** Element highlighted from the short list (hover link, PF-12). */
  highlightedElementId?: string | null
  sizeBy: PortfolioSizeProperty
  colorBy: PortfolioColorProperty
}>()

const emit = defineEmits<{
  'select-element': [elementId: string]
  'open-assess': [elementId: string]
  'hover-element': [elementId: string | null]
}>()

const svgRef = ref<SVGSVGElement | null>(null)

defineExpose({
  getSvgElement: () => svgRef.value,
  getLegendItems: () => legendItems.value,
})

// Chart geometry
const VIEW_W = 600
const VIEW_H = 600
const PLOT_LEFT = 66
const PLOT_TOP = 32
const PLOT_W = 480
const PLOT_H = 500
const PLOT_RIGHT = PLOT_LEFT + PLOT_W
const PLOT_BOTTOM = PLOT_TOP + PLOT_H

function scoreToX(score: number): number {
  const clamped = Math.max(1, Math.min(5, score))
  return PLOT_LEFT + ((clamped - 1) / 4) * PLOT_W
}

function scoreToY(score: number): number {
  const clamped = Math.max(1, Math.min(5, score))
  return PLOT_BOTTOM - ((clamped - 1) / 4) * PLOT_H
}

const thresholdX = computed(() => scoreToX(props.config.technicalThreshold))
const thresholdY = computed(() => scoreToY(props.config.businessThreshold))

const classifiedItems = computed(() =>
  props.items.filter((i) => i.businessScore !== null && i.technicalScore !== null),
)

const maxCost = computed(() => {
  let max = 0
  for (const item of classifiedItems.value) {
    if (item.annualOperatingCost !== null && item.annualOperatingCost > max) {
      max = item.annualOperatingCost
    }
  }
  return max
})

const CRITICALITY_RADIUS: Record<PortfolioCriticality, number> = {
  VeryLow: 6,
  Low: 8,
  Medium: 10.5,
  High: 13.5,
  VeryHigh: 17,
}

const CRITICALITY_COLORS: Record<PortfolioCriticality, string> = {
  VeryLow: '#64748b',
  Low: '#0284c7',
  Medium: '#d97706',
  High: '#ea580c',
  VeryHigh: '#dc2626',
}

const LIFECYCLE_COLORS: Record<PortfolioLifecycleStatus, string> = {
  Planned: '#6366f1',
  Introduction: '#0284c7',
  Active: '#15803d',
  PhaseOut: '#d97706',
  Retired: '#64748b',
}

const CATEGORICAL_PALETTE = [
  '#2563eb',
  '#0f766e',
  '#d97706',
  '#7c3aed',
  '#db2777',
  '#0891b2',
  '#65a30d',
  '#b45309',
  '#4f46e5',
  '#be123c',
]

function computePointRadius(item: ApplicationPortfolioItemDto): number {
  if (props.sizeBy === 'BusinessCriticality') {
    return item.businessCriticality ? CRITICALITY_RADIUS[item.businessCriticality] : 7.5
  }
  if (props.sizeBy === 'AnnualOperatingCost') {
    if (item.annualOperatingCost === null || maxCost.value <= 0) return 7
    const ratio = Math.sqrt(Math.max(0, item.annualOperatingCost) / maxCost.value)
    return 7 + ratio * 13
  }
  return 8.5
}

const categoryColorMap = computed(() => {
  const map = new Map<string, string>()
  if (
    props.colorBy !== 'OrganizationalUnit' &&
    props.colorBy !== 'ApplicationCategory' &&
    props.colorBy !== 'Owner'
  ) {
    return map
  }
  const values = new Set<string>()
  for (const item of classifiedItems.value) {
    const raw =
      props.colorBy === 'OrganizationalUnit'
        ? item.organizationalUnit
        : props.colorBy === 'ApplicationCategory'
          ? item.applicationCategory
          : item.owner
    const label = raw.trim() || 'Nicht angegeben'
    values.add(label)
  }
  const sorted = [...values].sort((a, b) => a.localeCompare(b))
  let colorIdx = 0
  for (const v of sorted) {
    if (v === 'Nicht angegeben') {
      map.set(v, '#94a3b8')
    } else {
      map.set(v, CATEGORICAL_PALETTE[colorIdx % CATEGORICAL_PALETTE.length])
      colorIdx++
    }
  }
  return map
})

function computePointColor(item: ApplicationPortfolioItemDto): string {
  switch (props.colorBy) {
    case 'AutoRecommendation':
      return getRecommendationStyle(item.autoRecommendation, props.config).pointColor
    case 'EffectiveRecommendation':
      return getRecommendationStyle(item.effectiveRecommendation, props.config).pointColor
    case 'BusinessCriticality':
      return item.businessCriticality ? CRITICALITY_COLORS[item.businessCriticality] : '#94a3b8'
    case 'LifecycleStatus':
      return item.lifecycleStatus ? LIFECYCLE_COLORS[item.lifecycleStatus] : '#94a3b8'
    case 'OrganizationalUnit':
      return categoryColorMap.value.get(item.organizationalUnit.trim() || 'Nicht angegeben') ?? '#94a3b8'
    case 'ApplicationCategory':
      return categoryColorMap.value.get(item.applicationCategory.trim() || 'Nicht angegeben') ?? '#94a3b8'
    case 'Owner':
      return categoryColorMap.value.get(item.owner.trim() || 'Nicht angegeben') ?? '#94a3b8'
  }
}

const legendItems = computed<Array<{ label: string; color: string }>>(() => {
  if (props.colorBy === 'AutoRecommendation' || props.colorBy === 'EffectiveRecommendation') {
    return [
      { label: props.config.invest.label, color: props.config.invest.pointColor },
      { label: props.config.migrate.label, color: props.config.migrate.pointColor },
      { label: props.config.sustain.label, color: props.config.sustain.pointColor },
      { label: props.config.retire.label, color: props.config.retire.pointColor },
    ]
  }
  if (props.colorBy === 'BusinessCriticality') {
    return (['VeryLow', 'Low', 'Medium', 'High', 'VeryHigh'] as PortfolioCriticality[]).map((k) => ({
      label: PORTFOLIO_CRITICALITY_LABELS[k],
      color: CRITICALITY_COLORS[k],
    }))
  }
  if (props.colorBy === 'LifecycleStatus') {
    return (['Planned', 'Introduction', 'Active', 'PhaseOut', 'Retired'] as PortfolioLifecycleStatus[]).map(
      (k) => ({
        label: PORTFOLIO_LIFECYCLE_LABELS[k],
        color: LIFECYCLE_COLORS[k],
      }),
    )
  }
  return [...categoryColorMap.value.entries()].map(([label, color]) => ({ label, color }))
})

interface PlottedPoint {
  item: ApplicationPortfolioItemDto
  cx: number
  cy: number
  r: number
  color: string
  labelX: number
  labelY: number
  shortLabel: string
}

const plottedPoints = computed<PlottedPoint[]>(() => {
  const raw = classifiedItems.value.map((item) => {
    const cx = scoreToX(item.technicalScore!)
    const cy = scoreToY(item.businessScore!)
    const r = computePointRadius(item)
    const color = computePointColor(item)
    const shortLabel = matrixPointLabel(item.title, item.alias)
    return { item, cx, cy, r, color, labelX: cx, labelY: cy + r + 14, shortLabel }
  })

  const positions = placeMatrixLabels(
    raw.map((pt) => ({ cx: pt.cx, cy: pt.cy, r: pt.r, label: pt.shortLabel })),
    { left: PLOT_LEFT, right: PLOT_RIGHT, top: PLOT_TOP, bottom: PLOT_BOTTOM },
  )
  raw.forEach((pt, i) => {
    pt.labelX = positions[i].x
    pt.labelY = positions[i].y
  })

  return raw
})

// Hover tooltip state
const hoveredPoint = ref<PlottedPoint | null>(null)
const tooltipStyle = computed(() => {
  const pt = hoveredPoint.value
  if (!pt) return {}
  const leftPct = (pt.cx / VIEW_W) * 100
  const topPct = (pt.cy / VIEW_H) * 100
  const placeLeft = leftPct > 65
  return {
    left: `${leftPct}%`,
    top: `${topPct}%`,
    transform: placeLeft ? 'translate(-108%, -50%)' : 'translate(14px, -50%)',
  }
})

const gridTicks = [1, 2, 3, 4, 5]

/** The KPI tiles of the overview explain the recommendation colours; other colourings still need a legend (PF-10). */
const showColorLegend = computed(
  () => props.colorBy !== 'AutoRecommendation' && props.colorBy !== 'EffectiveRecommendation',
)

const activeId = computed(() => hoveredPoint.value?.item.elementId ?? props.highlightedElementId ?? null)

</script>

<template>
  <div class="matrix-shell">
    <div class="matrix-card">
      <div class="matrix-svg-wrap">
        <svg
          ref="svgRef"
          :viewBox="`0 0 ${VIEW_W} ${VIEW_H}`"
          role="img"
          aria-label="Applikationsportfoliomatrix"
          class="matrix-svg"
        >
          <!-- 4 Quadrant Backgrounds split dynamically by thresholds -->
          <!-- Top-Left: Migrate (Fachlich Hoch, Technisch Gering) -->
          <rect
            :x="PLOT_LEFT"
            :y="PLOT_TOP"
            :width="Math.max(0, thresholdX - PLOT_LEFT)"
            :height="Math.max(0, thresholdY - PLOT_TOP)"
            :fill="config.migrate.bgColor"
          />
          <!-- Top-Right: Invest (Fachlich Hoch, Technisch Hoch) -->
          <rect
            :x="thresholdX"
            :y="PLOT_TOP"
            :width="Math.max(0, PLOT_RIGHT - thresholdX)"
            :height="Math.max(0, thresholdY - PLOT_TOP)"
            :fill="config.invest.bgColor"
          />
          <!-- Bottom-Left: Retire (Fachlich Gering, Technisch Gering) -->
          <rect
            :x="PLOT_LEFT"
            :y="thresholdY"
            :width="Math.max(0, thresholdX - PLOT_LEFT)"
            :height="Math.max(0, PLOT_BOTTOM - thresholdY)"
            :fill="config.retire.bgColor"
          />
          <!-- Bottom-Right: Sustain (Fachlich Gering, Technisch Hoch) -->
          <rect
            :x="thresholdX"
            :y="thresholdY"
            :width="Math.max(0, PLOT_RIGHT - thresholdX)"
            :height="Math.max(0, PLOT_BOTTOM - thresholdY)"
            :fill="config.sustain.bgColor"
          />

          <!-- Gridlines -->
          <g stroke="#cbd5e1" stroke-width="1" stroke-opacity="0.75">
            <line
              v-for="t in gridTicks"
              :key="`gx-${t}`"
              :x1="scoreToX(t)"
              :y1="PLOT_TOP"
              :x2="scoreToX(t)"
              :y2="PLOT_BOTTOM"
            />
            <line
              v-for="t in gridTicks"
              :key="`gy-${t}`"
              :x1="PLOT_LEFT"
              :y1="scoreToY(t)"
              :x2="PLOT_RIGHT"
              :y2="scoreToY(t)"
            />
          </g>

          <!-- Dashed Threshold Lines -->
          <g stroke="#475569" stroke-dasharray="6 5" stroke-width="1.6">
            <line :x1="thresholdX" :y1="PLOT_TOP" :x2="thresholdX" :y2="PLOT_BOTTOM" />
            <line :x1="PLOT_LEFT" :y1="thresholdY" :x2="PLOT_RIGHT" :y2="thresholdY" />
          </g>

          <!-- Axes -->
          <path
            :d="`M${PLOT_LEFT} ${PLOT_TOP} V${PLOT_BOTTOM} H${PLOT_RIGHT}`"
            fill="none"
            stroke="#1e293b"
            stroke-width="1.7"
          />

          <!-- Quadrant Titles -->
          <g font-size="14" font-weight="700" text-anchor="middle" font-family="Inter, sans-serif">
            <text
              v-if="thresholdX - PLOT_LEFT > 70 && thresholdY - PLOT_TOP > 28"
              :x="(PLOT_LEFT + thresholdX) / 2"
              :y="PLOT_TOP + 24"
              :fill="config.migrate.pointColor"
            >
              {{ config.migrate.label }}
            </text>
            <text
              v-if="PLOT_RIGHT - thresholdX > 70 && thresholdY - PLOT_TOP > 28"
              :x="(thresholdX + PLOT_RIGHT) / 2"
              :y="PLOT_TOP + 24"
              :fill="config.invest.pointColor"
            >
              {{ config.invest.label }}
            </text>
            <text
              v-if="thresholdX - PLOT_LEFT > 70 && PLOT_BOTTOM - thresholdY > 28"
              :x="(PLOT_LEFT + thresholdX) / 2"
              :y="PLOT_BOTTOM - 16"
              :fill="config.retire.pointColor"
            >
              {{ config.retire.label }}
            </text>
            <text
              v-if="PLOT_RIGHT - thresholdX > 70 && PLOT_BOTTOM - thresholdY > 28"
              :x="(thresholdX + PLOT_RIGHT) / 2"
              :y="PLOT_BOTTOM - 16"
              :fill="config.sustain.pointColor"
            >
              {{ config.sustain.label }}
            </text>
          </g>

          <!-- Axis Tick Labels -->
          <g fill="#475569" font-size="12" text-anchor="middle" font-family="Inter, sans-serif">
            <text
              v-for="t in gridTicks"
              :key="`lx-${t}`"
              :x="scoreToX(t)"
              :y="PLOT_BOTTOM + 20"
            >
              {{ t }}
            </text>
            <text
              v-for="t in gridTicks"
              :key="`ly-${t}`"
              :x="PLOT_LEFT - 16"
              :y="scoreToY(t) + 4"
            >
              {{ t }}
            </text>
          </g>

          <!-- Threshold Value Callouts -->
          <g font-size="10.5" font-weight="600" fill="#334155" font-family="Inter, sans-serif">
            <rect
              :x="thresholdX - 20"
              :y="PLOT_TOP - 21"
              width="40"
              height="16"
              rx="4"
              fill="#f1f5f9"
              stroke="#94a3b8"
              stroke-width="0.8"
            />
            <text :x="thresholdX" :y="PLOT_TOP - 9.5" text-anchor="middle">
              {{ formatPortfolioScore(config.technicalThreshold, 1) }}
            </text>

            <rect
              :x="PLOT_RIGHT + 4"
              :y="thresholdY - 8"
              width="34"
              height="16"
              rx="4"
              fill="#f1f5f9"
              stroke="#94a3b8"
              stroke-width="0.8"
            />
            <text :x="PLOT_RIGHT + 21" :y="thresholdY + 3.5" text-anchor="middle">
              {{ formatPortfolioScore(config.businessThreshold, 1) }}
            </text>
          </g>

          <!-- Axis Titles -->
          <g fill="#0f172a" font-size="14" font-weight="600" text-anchor="middle" font-family="Inter, sans-serif">
            <text :x="(PLOT_LEFT + PLOT_RIGHT) / 2" :y="VIEW_H - 18">Technische Eignung</text>
            <text :transform="`translate(26 ${(PLOT_TOP + PLOT_BOTTOM) / 2}) rotate(-90)`">
              Fachliche Eignung
            </text>
          </g>

          <!-- Data Points -->
          <g class="matrix-points">
            <g
              v-for="pt in plottedPoints"
              :key="pt.item.elementId"
              class="matrix-point-group"
              :class="{
                selected: pt.item.elementId === selectedElementId,
                highlighted: pt.item.elementId === activeId,
              }"
              tabindex="0"
              role="button"
              :aria-label="`${pt.item.title}: Fachlich ${formatPortfolioScore(pt.item.businessScore, 2)}, Technisch ${formatPortfolioScore(pt.item.technicalScore, 2)}`"
              @click="emit('select-element', pt.item.elementId)"
              @dblclick="emit('open-assess', pt.item.elementId)"
              @keydown.enter.prevent="emit('open-assess', pt.item.elementId)"
              @keydown.space.prevent="emit('select-element', pt.item.elementId)"
              @focus="emit('hover-element', pt.item.elementId)"
              @blur="emit('hover-element', null)"
              @mouseenter="hoveredPoint = pt; emit('hover-element', pt.item.elementId)"
              @mouseleave="hoveredPoint = null; emit('hover-element', null)"
            >
              <!-- Highlight ring (hover from the short list) -->
              <circle
                v-if="pt.item.elementId === activeId && pt.item.elementId !== selectedElementId"
                :cx="pt.cx"
                :cy="pt.cy"
                :r="pt.r + 5"
                fill="none"
                stroke="#0284c7"
                stroke-width="1.6"
                stroke-opacity="0.7"
              />
              <!-- Selected Halo -->
              <circle
                v-if="pt.item.elementId === selectedElementId"
                :cx="pt.cx"
                :cy="pt.cy"
                :r="pt.r + 6"
                fill="none"
                stroke="#0284c7"
                stroke-width="2.2"
              />
              <!-- Manual Override Indicator Ring -->
              <circle
                v-if="pt.item.hasManualOverride"
                :cx="pt.cx"
                :cy="pt.cy"
                :r="pt.r + 3.2"
                fill="none"
                stroke="#0f172a"
                stroke-width="1.6"
                stroke-dasharray="3 2"
              />
              <!-- Main Bubble -->
              <circle
                :cx="pt.cx"
                :cy="pt.cy"
                :r="pt.r"
                :fill="pt.color"
                fill-opacity="0.9"
                stroke="#ffffff"
                stroke-width="1.8"
              />
            </g>
          </g>

          <!-- Labels: separate layer so no bubble can cover another point's label -->
          <g class="matrix-labels" pointer-events="none">
            <text
              v-for="pt in plottedPoints"
              :key="`label-${pt.item.elementId}`"
              :x="pt.labelX"
              :y="pt.labelY"
              text-anchor="middle"
              font-size="11.5"
              font-weight="600"
              fill="#0f172a"
              stroke="#ffffff"
              stroke-width="3"
              paint-order="stroke"
              font-family="Inter, sans-serif"
            >
              <title>{{ pt.item.alias ? `${pt.item.title} (${pt.item.alias})` : pt.item.title }}</title>
              {{ pt.shortLabel }}
            </text>
          </g>
        </svg>

        <!-- Hover Tooltip -->
        <div v-if="hoveredPoint" class="matrix-tooltip" :style="tooltipStyle">
          <div class="tooltip-head">
            <strong>{{ hoveredPoint.item.title }}</strong>
            <span v-if="hoveredPoint.item.alias" class="tooltip-alias">
              {{ hoveredPoint.item.alias }}
            </span>
          </div>
          <div class="tooltip-scores">
            <span>
              Fachlich:
              <strong>{{ formatPortfolioScore(hoveredPoint.item.businessScore, 2) }}</strong>
            </span>
            <span>
              Technisch:
              <strong>{{ formatPortfolioScore(hoveredPoint.item.technicalScore, 2) }}</strong>
            </span>
          </div>
          <div class="tooltip-rec">
            <span>
              Automatisch:
              <strong>{{
                getRecommendationStyle(hoveredPoint.item.autoRecommendation, config).label
              }}</strong>
            </span>
            <span v-if="hoveredPoint.item.hasManualOverride" class="tooltip-manual">
              Manuell:
              <strong>{{
                getRecommendationStyle(hoveredPoint.item.manualRecommendation!, config).label
              }}</strong>
            </span>
          </div>
          <div
            v-if="hoveredPoint.item.hasManualOverride && hoveredPoint.item.manualJustification"
            class="tooltip-just"
          >
            «{{ hoveredPoint.item.manualJustification }}»
          </div>
          <div class="tooltip-meta">
            <span v-if="hoveredPoint.item.annualOperatingCost !== null">
              Kosten:
              {{ formatPortfolioCurrency(hoveredPoint.item.annualOperatingCost, config.currencyCode) }}/J
            </span>
            <span v-if="hoveredPoint.item.businessCriticality">
              Kritikalität: {{ PORTFOLIO_CRITICALITY_LABELS[hoveredPoint.item.businessCriticality] }}
            </span>
            <span v-if="hoveredPoint.item.lifecycleStatus">
              Lebenszyklus: {{ PORTFOLIO_LIFECYCLE_LABELS[hoveredPoint.item.lifecycleStatus] }}
            </span>
            <span v-if="hoveredPoint.item.organizationalUnit">
              Org.-Einheit: {{ hoveredPoint.item.organizationalUnit }}
            </span>
            <span v-if="hoveredPoint.item.owner">
              Verantwortlich: {{ hoveredPoint.item.owner }}
            </span>
          </div>
          <div class="tooltip-hint">Klick: Auswählen · Doppelklick: Details öffnen</div>
        </div>
      </div>

      <!-- One line below the matrix: size legend and ring note (the KPI tiles are the colour legend, PF-10) -->
      <div class="matrix-legend">
        <div v-if="showColorLegend" class="legend-items">
          <span v-for="entry in legendItems" :key="entry.label" class="legend-chip">
            <span class="legend-dot" :style="{ background: entry.color }" />
            {{ entry.label }}
          </span>
        </div>
        <div class="legend-notes">
          <span class="legend-note-item">
            <span class="legend-ring-sample" /> Gestrichelter Ring = Manuelle Abweichung
          </span>
          <span v-if="sizeBy !== 'None'" class="legend-note-item">
            Punktgrösse =
            {{
              sizeBy === 'AnnualOperatingCost'
                ? `Betriebskosten (${config.currencyCode})`
                : 'Geschäftskritikalität'
            }}
          </span>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.matrix-shell {
  display: flex;
  flex-direction: column;
  gap: 14px;
  /* PF-11: square, as large as the height allows (at least 360 px, at most 720 px), left-aligned */
  width: clamp(360px, calc(100vh - 360px), 720px);
  max-width: 100%;
  flex: none;
}

.matrix-card {
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: 10px;
  padding: 14px 16px;
}

.matrix-svg-wrap {
  position: relative;
  width: 100%;
}

.matrix-svg {
  width: 100%;
  height: auto;
  display: block;
  user-select: none;
}

.matrix-point-group {
  cursor: pointer;
  transition: opacity 0.12s ease;
}

.matrix-point-group:hover circle {
  filter: brightness(0.95);
}

.matrix-point-group:focus {
  outline: none;
}

.matrix-point-group:focus-visible circle:last-of-type {
  stroke: var(--accent);
  stroke-width: 3;
}

.matrix-point-group.highlighted circle:last-of-type {
  filter: brightness(0.9);
}

.matrix-tooltip {
  position: absolute;
  z-index: 30;
  pointer-events: none;
  width: 260px;
  background: rgba(15, 23, 42, 0.96);
  color: #f8fafc;
  border-radius: 8px;
  padding: 10px 12px;
  font-size: 12px;
  box-shadow: 0 12px 28px rgba(15, 23, 42, 0.28);
  display: flex;
  flex-direction: column;
  gap: 5px;
}

.tooltip-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
  font-size: 12.5px;
}

.tooltip-alias {
  font-size: 10.5px;
  padding: 1px 6px;
  border-radius: 4px;
  background: rgba(255, 255, 255, 0.14);
}

.tooltip-scores,
.tooltip-rec {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
  color: #cbd5e1;
}

.tooltip-scores strong,
.tooltip-rec strong {
  color: #ffffff;
}

.tooltip-manual {
  color: #fcd34d;
}

.tooltip-just {
  font-style: italic;
  color: #fde68a;
  font-size: 11.5px;
  border-left: 2px solid #f59e0b;
  padding-left: 7px;
}

.tooltip-meta {
  display: flex;
  flex-direction: column;
  gap: 2px;
  font-size: 11px;
  color: #cbd5e1;
  border-top: 1px solid rgba(255, 255, 255, 0.12);
  padding-top: 5px;
}

.tooltip-hint {
  font-size: 10.5px;
  color: #94a3b8;
  margin-top: 2px;
}

.matrix-legend {
  margin-top: 10px;
  padding-top: 10px;
  border-top: 1px solid var(--border);
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  font-size: 12px;
}

.legend-items,
.legend-notes {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 12px;
}

.legend-chip {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  color: var(--text-secondary);
  font-weight: 500;
}

.legend-dot {
  width: 10px;
  height: 10px;
  border-radius: 999px;
  flex-shrink: 0;
}

.legend-note-item {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  color: var(--text-muted);
  font-size: 11.5px;
}

.legend-ring-sample {
  width: 11px;
  height: 11px;
  border-radius: 999px;
  border: 1.5px dashed #0f172a;
  display: inline-block;
}

</style>
