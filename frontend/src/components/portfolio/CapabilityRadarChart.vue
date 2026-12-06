<script setup lang="ts">
import { computed } from 'vue'

export interface RadarDimension {
  key: string
  label: string
  current: number | null
  target: number | null
}

const props = defineProps<{
  dimensions: RadarDimension[]
  size?: number
}>()

const svgSize = computed(() => props.size ?? 310)
const cx = computed(() => svgSize.value / 2)
const cy = computed(() => svgSize.value / 2)
const radius = computed(() => svgSize.value * 0.31)
const rings = [1, 2, 3, 4, 5]

function pointFor(index: number, value: number): { x: number; y: number } {
  const count = Math.max(1, props.dimensions.length)
  const angle = -Math.PI / 2 + (index * 2 * Math.PI) / count
  const r = (Math.max(0, Math.min(5, value)) / 5) * radius.value
  return {
    x: cx.value + r * Math.cos(angle),
    y: cy.value + r * Math.sin(angle),
  }
}

function polygonPoints(values: Array<number | null>): string {
  return values
    .map((val, idx) => {
      const pt = pointFor(idx, val ?? 0)
      return `${pt.x.toFixed(1)},${pt.y.toFixed(1)}`
    })
    .join(' ')
}

const hasCurrent = computed(() => props.dimensions.some((d) => d.current !== null && d.current > 0))
const hasTarget = computed(() => props.dimensions.some((d) => d.target !== null && d.target > 0))

const currentPolygon = computed(() => polygonPoints(props.dimensions.map((d) => d.current)))
const targetPolygon = computed(() => polygonPoints(props.dimensions.map((d) => d.target)))

const axisItems = computed(() =>
  props.dimensions.map((d, idx) => {
    const end = pointFor(idx, 5)
    const labelPt = pointFor(idx, 6.2)
    const anchor =
      Math.abs(labelPt.x - cx.value) < 12 ? 'middle' : labelPt.x > cx.value ? 'start' : 'end'
    return {
      ...d,
      end,
      labelPt,
      anchor,
      curPt: d.current !== null ? pointFor(idx, d.current) : null,
      tgtPt: d.target !== null ? pointFor(idx, d.target) : null,
    }
  }),
)
</script>

<template>
  <div class="radar-wrap">
    <svg
      :viewBox="`0 0 ${svgSize} ${svgSize}`"
      class="radar-svg"
      role="img"
      aria-label="Reifegrad-Radar (Ist vs. Soll)"
    >
      <!-- Concentric grid pentagons/hexagons -->
      <polygon
        v-for="ring in rings"
        :key="ring"
        :points="polygonPoints(dimensions.map(() => ring))"
        class="radar-grid-ring"
      />

      <!-- Axis spokes -->
      <line
        v-for="axis in axisItems"
        :key="`spoke-${axis.key}`"
        :x1="cx"
        :y1="cy"
        :x2="axis.end.x"
        :y2="axis.end.y"
        class="radar-spoke"
      />

      <!-- Ring numeric scale (1..5 along top spoke) -->
      <text
        v-for="ring in rings"
        :key="`scale-${ring}`"
        :x="cx + 4"
        :y="cy - (ring / 5) * radius + 3"
        class="radar-scale-label"
      >
        {{ ring }}
      </text>

      <!-- Target polygon (dashed) -->
      <polygon v-if="hasTarget" :points="targetPolygon" class="radar-target-poly" />

      <!-- Current polygon (filled) -->
      <polygon v-if="hasCurrent" :points="currentPolygon" class="radar-current-poly" />

      <!-- Data dots -->
      <circle
        v-for="axis in axisItems"
        v-show="axis.tgtPt"
        :key="`tpt-${axis.key}`"
        :cx="axis.tgtPt?.x"
        :cy="axis.tgtPt?.y"
        r="3.2"
        class="radar-target-dot"
      />
      <circle
        v-for="axis in axisItems"
        v-show="axis.curPt"
        :key="`cpt-${axis.key}`"
        :cx="axis.curPt?.x"
        :cy="axis.curPt?.y"
        r="4"
        class="radar-current-dot"
      />

      <!-- Axis labels -->
      <text
        v-for="axis in axisItems"
        :key="`lbl-${axis.key}`"
        :x="axis.labelPt.x"
        :y="axis.labelPt.y"
        :text-anchor="axis.anchor"
        class="radar-axis-label"
      >
        {{ axis.label }}
      </text>
    </svg>

    <div class="radar-legend">
      <span class="legend-item">
        <span class="legend-swatch current" />
        Ist-Reifegrad
      </span>
      <span class="legend-item">
        <span class="legend-swatch target" />
        Soll-Zielwert
      </span>
    </div>

    <table class="sr-only">
      <caption>Reifegrad-Dimensionen der Capability</caption>
      <thead>
        <tr>
          <th>Dimension</th>
          <th>Ist</th>
          <th>Soll</th>
        </tr>
      </thead>
      <tbody>
        <tr v-for="dim in dimensions" :key="dim.key">
          <td>{{ dim.label }}</td>
          <td>{{ dim.current !== null ? dim.current.toFixed(1) : '–' }}</td>
          <td>{{ dim.target !== null ? dim.target.toFixed(1) : '–' }}</td>
        </tr>
      </tbody>
    </table>
  </div>
</template>

<style scoped>
.radar-wrap {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 8px;
}

.radar-svg {
  width: 100%;
  max-width: 340px;
  height: auto;
  overflow: visible;
}

.radar-grid-ring {
  fill: none;
  stroke: var(--border);
  stroke-width: 1;
}

.radar-spoke {
  stroke: var(--border);
  stroke-width: 1;
}

.radar-scale-label {
  font-size: 9px;
  fill: var(--text-muted);
}

.radar-target-poly {
  fill: rgba(14, 165, 233, 0.08);
  stroke: #0284c7;
  stroke-width: 1.8;
  stroke-dasharray: 4 3;
}

.radar-current-poly {
  fill: rgba(59, 130, 246, 0.24);
  stroke: var(--accent);
  stroke-width: 2.2;
}

.radar-target-dot {
  fill: #0284c7;
}

.radar-current-dot {
  fill: var(--accent);
  stroke: #ffffff;
  stroke-width: 1.2;
}

.radar-axis-label {
  font-size: 10.5px;
  font-weight: 600;
  fill: var(--text-primary);
}

.radar-legend {
  display: flex;
  align-items: center;
  gap: 16px;
  font-size: 12px;
  color: var(--text-secondary);
}

.legend-item {
  display: inline-flex;
  align-items: center;
  gap: 6px;
}

.legend-swatch {
  width: 14px;
  height: 10px;
  border-radius: 2px;
}

.legend-swatch.current {
  background: rgba(59, 130, 246, 0.3);
  border: 2px solid var(--accent);
}

.legend-swatch.target {
  background: rgba(14, 165, 233, 0.08);
  border: 1.5px dashed #0284c7;
}

.sr-only {
  position: absolute;
  width: 1px;
  height: 1px;
  padding: 0;
  margin: -1px;
  overflow: hidden;
  clip: rect(0, 0, 0, 0);
  white-space: nowrap;
  border: 0;
}
</style>
