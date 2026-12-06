<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { AlertTriangle, Building2, Compass, Eye, Layers, Sparkles } from 'lucide-vue-next'
import { capabilityExportSource } from '@/composables/portfolioExportBridge'
import { usePortfolioFilters } from '@/composables/usePortfolioFilters'
import { usePortfolioNavigation } from '@/composables/usePortfolioNavigation'
import { useWorkspaceStore } from '@/stores/workspace'
import {
  CAPABILITY_COVERAGE_LABELS,
  CAPABILITY_DECISION_LABELS,
  CAPABILITY_DIFFERENTIATION_LABELS,
  CAPABILITY_DOMAIN_ROLE_LABELS,
  CAPABILITY_PACE_LAYER_LABELS,
  CAPABILITY_SOURCING_LABELS,
  type CapabilityDomainRole,
  type CapabilityPortfolioItemDto,
} from '@/types/models'
import {
  capabilityCoverageForMode,
  capabilityDecisionInPlateau,
  formatCapabilityMissingField,
  resolveCapabilityHeatmapTone,
} from '@/utils/capabilityPortfolio'
import { exportCapabilityHeatmap } from '@/utils/capabilityPortfolioExport'
import type { CapabilityHeatmapOverlay } from '@/utils/portfolioFilters'

const emit = defineEmits<{
  'show-in-model': [elementId: string]
}>()

const workspace = useWorkspaceStore()
const filters = usePortfolioFilters()
const nav = usePortfolioNavigation()

const showL3 = ref(false)
const coverageMode = ref<'current' | 'target'>('current')
const selectedId = ref<string | null>(null)
const legendBucketFilter = ref<string | null>(null)

const OVERLAY_OPTIONS: Array<{ id: CapabilityHeatmapOverlay; label: string; hint: string }> = [
  { id: 'gap', label: 'Reifegrad-Lücke', hint: 'Strategische Wichtigkeit gegenüber aktuellem Reifegrad' },
  { id: 'coverage', label: 'IT-Abdeckung & Redundanz', hint: 'White Spots (0), Zielkonform (1), Prüfen (2), Redundant (3+)' },
  { id: 'cost', label: 'Kosten & Risiko', hint: 'Roll-up der jährlichen Betriebskosten und EoL-/Lebenszyklus-Risiken' },
  { id: 'sourcing', label: 'Klassifikation & Sourcing', hint: 'Differenzierend, Wettbewerbsfähig und Commodity' },
]

const overlay = computed(() => filters.state.value.heatmap)
const currencyCode = computed(() => workspace.portfolioConfig?.currencyCode ?? 'CHF')

const allCapabilities = computed(() => workspace.portfolioCapabilities)
const filteredCapabilities = computed(() => filters.filteredCapabilities.value)

const maxCost = computed(() =>
  allCapabilities.value.reduce((m, c) => Math.max(m, c.rollupAnnualCost ?? 0), 0),
)

const activeCoverageMode = computed<'current' | 'target'>(() =>
  overlay.value === 'coverage' && filters.plateauId.value ? coverageMode.value : 'current',
)

function toneFor(cap: CapabilityPortfolioItemDto) {
  return resolveCapabilityHeatmapTone(
    cap,
    overlay.value,
    filters.plateauId.value,
    activeCoverageMode.value,
    maxCost.value,
  )
}

function setOverlay(next: CapabilityHeatmapOverlay) {
  legendBucketFilter.value = null
  filters.update({ heatmap: next })
}

// Legend items dynamically computed per active overlay
const legendStats = computed(() => {
  const counts = new Map<string, { bucket: string; label: string; bg: string; border: string; text: string; count: number }>()
  for (const cap of filteredCapabilities.value) {
    const t = toneFor(cap)
    const entry = counts.get(t.bucket)
    if (entry) {
      entry.count++
    } else {
      counts.set(t.bucket, { ...t, count: 1 })
    }
  }
  return Array.from(counts.values())
})

// Quick KPI counts across all workspace capabilities
const kpiSummary = computed(() => {
  const caps = filteredCapabilities.value
  let whiteSpots = 0
  let redundant = 0
  let criticalGaps = 0
  for (const c of caps) {
    const cov = capabilityCoverageForMode(c, filters.plateauId.value, activeCoverageMode.value)
    if (cov === 'WhiteSpot') whiteSpots++
    if (cov === 'Redundant') redundant++
    if (c.strategicImportance != null && c.currentMaturity != null && c.strategicImportance >= 4 && c.strategicImportance - c.currentMaturity >= 1.5) {
      criticalGaps++
    }
  }
  return { total: caps.length, whiteSpots, redundant, criticalGaps }
})

const matchedSet = computed(() => {
  const base = filteredCapabilities.value
  if (!legendBucketFilter.value) return new Set(base.map((c) => c.elementId))
  return new Set(base.filter((c) => toneFor(c).bucket === legendBucketFilter.value).map((c) => c.elementId))
})

const byId = computed(() => {
  const map = new Map<string, CapabilityPortfolioItemDto>()
  for (const c of allCapabilities.value) map.set(c.elementId, c)
  return map
})

const childrenByParent = computed(() => {
  const map = new Map<string, CapabilityPortfolioItemDto[]>()
  for (const c of allCapabilities.value) {
    if (!c.parentCapabilityId) continue
    const list = map.get(c.parentCapabilityId) ?? []
    list.push(c)
    map.set(c.parentCapabilityId, list)
  }
  return map
})

interface L2Node {
  cap: CapabilityPortfolioItemDto
  l3Children: CapabilityPortfolioItemDto[]
}

interface L1Node {
  cap: CapabilityPortfolioItemDto
  isMatched: boolean
  l2Children: L2Node[]
}

interface DomainBand {
  role: CapabilityDomainRole | 'unassigned'
  label: string
  l1Nodes: L1Node[]
}

const domainBands = computed<DomainBand[]>(() => {
  const matched = matchedSet.value
  const visibleL1Ids = new Set<string>()
  const visibleL2ByL1 = new Map<string, Set<string>>()

  // Walk matched items and anchor each in its L1 root so hierarchy stays intuitive even when filtering L2/L3
  for (const id of matched) {
    const item = byId.value.get(id)
    if (!item) continue
    if (item.level === 1) {
      visibleL1Ids.add(item.elementId)
    } else if (item.level === 2 && item.parentCapabilityId) {
      visibleL1Ids.add(item.parentCapabilityId)
      const set = visibleL2ByL1.get(item.parentCapabilityId) ?? new Set<string>()
      set.add(item.elementId)
      visibleL2ByL1.set(item.parentCapabilityId, set)
    } else if (item.level >= 3 && item.parentCapabilityId) {
      const parentL2 = byId.value.get(item.parentCapabilityId)
      if (parentL2?.parentCapabilityId) {
        visibleL1Ids.add(parentL2.parentCapabilityId)
        const set = visibleL2ByL1.get(parentL2.parentCapabilityId) ?? new Set<string>()
        set.add(parentL2.elementId)
        visibleL2ByL1.set(parentL2.parentCapabilityId, set)
      } else {
        visibleL1Ids.add(item.parentCapabilityId)
      }
    }
  }

  const bandDefs: Array<{ role: CapabilityDomainRole | 'unassigned'; label: string }> = [
    { role: 'Strategic', label: CAPABILITY_DOMAIN_ROLE_LABELS.Strategic },
    { role: 'Core', label: CAPABILITY_DOMAIN_ROLE_LABELS.Core },
    { role: 'Supporting', label: CAPABILITY_DOMAIN_ROLE_LABELS.Supporting },
    { role: 'unassigned', label: 'Ohne Domänengruppe' },
  ]

  return bandDefs
    .map((def) => {
      const l1s = allCapabilities.value
        .filter((c) => {
          if (c.level !== 1 || !visibleL1Ids.has(c.elementId)) return false
          return def.role === 'unassigned' ? !c.effectiveDomainRole : c.effectiveDomainRole === def.role
        })
        .sort((a, b) => a.title.localeCompare(b.title, 'de'))

      const l1Nodes: L1Node[] = l1s.map((l1) => {
        const directChildren = (childrenByParent.value.get(l1.elementId) ?? []).slice().sort((a, b) =>
          a.title.localeCompare(b.title, 'de'),
        )
        const explicitL2Set = visibleL2ByL1.get(l1.elementId)
        const l2Items = directChildren.filter(
          (l2) => matched.has(l2.elementId) || (explicitL2Set?.has(l2.elementId) ?? false),
        )
        const l2Nodes: L2Node[] = l2Items.map((l2) => {
          const l3s = showL3.value
            ? (childrenByParent.value.get(l2.elementId) ?? [])
                .filter((l3) => matched.has(l3.elementId) || legendBucketFilter.value === null)
                .sort((a, b) => a.title.localeCompare(b.title, 'de'))
            : []
          return { cap: l2, l3Children: l3s }
        })
        return {
          cap: l1,
          isMatched: matched.has(l1.elementId),
          l2Children: l2Nodes,
        }
      })

      return { ...def, l1Nodes }
    })
    .filter((b) => b.l1Nodes.length > 0)
})

const selectedCapability = computed<CapabilityPortfolioItemDto | null>(() => {
  if (!selectedId.value) return null
  return byId.value.get(selectedId.value) ?? null
})

function formatCurrency(val: number | null | undefined): string {
  if (val == null || val <= 0) return '—'
  return `${Math.round(val).toLocaleString('de-CH')} ${currencyCode.value}`
}

function decisionLabel(cap: CapabilityPortfolioItemDto): string | null {
  const d = capabilityDecisionInPlateau(cap, filters.plateauId.value)
  return d ? CAPABILITY_DECISION_LABELS[d] : null
}

function decisionClass(cap: CapabilityPortfolioItemDto): string {
  const d = capabilityDecisionInPlateau(cap, filters.plateauId.value)
  return d ? `decision-${d.toLowerCase()}` : ''
}

function coverageBadgeText(cap: CapabilityPortfolioItemDto): string {
  const cov = capabilityCoverageForMode(cap, filters.plateauId.value, activeCoverageMode.value)
  if (overlay.value === 'gap') {
    if (cap.currentMaturity != null && cap.targetMaturity != null) {
      return `${cap.currentMaturity.toFixed(1)} → ${cap.targetMaturity.toFixed(1)}`
    }
    if (cap.strategicImportance != null) return `W${cap.strategicImportance}`
    return 'Unbewertet'
  }
  if (overlay.value === 'cost') {
    const c = cap.rollupAnnualCost
    return c && c > 0 ? `${Math.round(c / 1000)}k ${currencyCode.value}` : cap.riskApplicationCount > 0 ? `${cap.riskApplicationCount} Risiko` : '0 CHF'
  }
  if (overlay.value === 'sourcing') {
    return cap.differentiation ? CAPABILITY_DIFFERENTIATION_LABELS[cap.differentiation] : 'Ohne Klass.'
  }
  const apps = cap.activeApplicationCount
  return `${apps} ${apps === 1 ? 'App' : 'Apps'} · ${CAPABILITY_COVERAGE_LABELS[cov]}`
}

function toggleBucketFilter(bucket: string) {
  legendBucketFilter.value = legendBucketFilter.value === bucket ? null : bucket
}

function quickFilterCoverage(cov: 'WhiteSpot' | 'Redundant') {
  legendBucketFilter.value = null
  filters.update({
    capCov: filters.state.value.capCov === cov ? null : cov,
  })
}

onMounted(() => {
  capabilityExportSource.value = {
    kind: 'heatmap',
    exportImage: (format) => {
      const overlayMeta = OVERLAY_OPTIONS.find((o) => o.id === overlay.value) ?? OVERLAY_OPTIONS[0]
      return exportCapabilityHeatmap({
        format,
        projectName: workspace.project?.name || 'Workspace',
        overlayLabel: overlayMeta.label,
        overlay: overlay.value,
        plateauTitle: filters.plateauTitle.value,
        plateauId: filters.plateauId.value,
        coverageMode: activeCoverageMode.value,
        showL3: showL3.value,
        currencyCode: currencyCode.value,
        capabilities: filteredCapabilities.value,
      })
    },
  }
})

onBeforeUnmount(() => {
  if (capabilityExportSource.value?.kind === 'heatmap') {
    capabilityExportSource.value = null
  }
})
</script>

<template>
  <div class="cap-heatmap-root">
    <!-- Top Overlay & Legend Bar -->
    <div class="cap-heatmap-toolbar">
      <div class="cap-overlay-group" role="group" aria-label="Einfärbung wählen">
        <button
          v-for="opt in OVERLAY_OPTIONS"
          :key="opt.id"
          type="button"
          class="cap-overlay-btn"
          :class="{ active: overlay === opt.id }"
          :title="opt.hint"
          @click="setOverlay(opt.id)"
        >
          {{ opt.label }}
        </button>
      </div>

      <div class="cap-toolbar-right">
        <div v-if="overlay === 'coverage' && filters.plateauId.value" class="cap-seg-mini" role="group" aria-label="Abdeckungsstand">
          <button
            type="button"
            class="cap-seg-mini-btn"
            :class="{ active: coverageMode === 'current' }"
            @click="coverageMode = 'current'"
          >
            Ist-Stand
          </button>
          <button
            type="button"
            class="cap-seg-mini-btn"
            :class="{ active: coverageMode === 'target' }"
            @click="coverageMode = 'target'"
          >
            Zielbild
          </button>
        </div>

        <button
          type="button"
          class="cap-depth-btn"
          :class="{ active: showL3 }"
          title="L3 Detail-Capabilities ein- oder ausblenden"
          @click="showL3 = !showL3"
        >
          <Layers :size="14" />
          {{ showL3 ? 'Bis L3' : 'Bis L2' }}
        </button>
      </div>
    </div>

    <!-- Clickable KPI & Legend Strip -->
    <div class="cap-legend-strip">
      <div class="cap-kpi-pills">
        <span class="cap-kpi-chip">
          <strong>{{ kpiSummary.total }}</strong> Capabilities
        </span>
        <button
          type="button"
          class="cap-kpi-chip clickable"
          :class="{ active: filters.state.value.capCov === 'WhiteSpot' }"
          @click="quickFilterCoverage('WhiteSpot')"
        >
          <strong>{{ kpiSummary.whiteSpots }}</strong> White Spots
        </button>
        <button
          type="button"
          class="cap-kpi-chip clickable"
          :class="{ active: filters.state.value.capCov === 'Redundant' }"
          @click="quickFilterCoverage('Redundant')"
        >
          <strong>{{ kpiSummary.redundant }}</strong> Redundanzen (3+)
        </button>
        <span v-if="kpiSummary.criticalGaps > 0" class="cap-kpi-chip warn">
          <strong>{{ kpiSummary.criticalGaps }}</strong> kritische Lücken
        </span>
      </div>

      <div class="cap-legend-pills">
        <button
          v-for="item in legendStats"
          :key="item.bucket"
          type="button"
          class="cap-legend-pill"
          :class="{ active: legendBucketFilter === item.bucket }"
          :style="{ backgroundColor: item.bg, borderColor: item.border, color: item.text }"
          @click="toggleBucketFilter(item.bucket)"
        >
          <span>{{ item.label }}</span>
          <span class="cap-legend-count">{{ item.count }}</span>
        </button>
      </div>
    </div>

    <!-- Main Canvas + Context Sidebar -->
    <div class="cap-heatmap-workspace">
      <div class="cap-heatmap-bands">
        <div v-if="domainBands.length === 0" class="cap-empty-state">
          <Compass :size="28" />
          <p v-if="allCapabilities.length === 0">
            Noch keine ArchiMate Capabilities im Workspace vorhanden. Lege L1- und L2-Capabilities im Modell an oder übernimm sie aus dem Mandantenkatalog.
          </p>
          <p v-else>Keine Capabilities entsprechen den aktuellen Filtern.</p>
        </div>

        <section v-for="band in domainBands" :key="band.role" class="cap-domain-band">
          <header class="cap-band-header">
            <span class="cap-band-title">{{ band.label }}</span>
            <span class="cap-band-count">{{ band.l1Nodes.length }} L1-Domänen</span>
          </header>

          <div class="cap-l1-grid">
            <div
              v-for="l1 in band.l1Nodes"
              :key="l1.cap.elementId"
              class="cap-l1-container"
              :class="{ selected: selectedId === l1.cap.elementId, dimmed: !l1.isMatched }"
            >
              <!-- L1 Header Tile -->
              <div
                class="cap-l1-header"
                :style="{
                  backgroundColor: toneFor(l1.cap).bg,
                  borderColor: toneFor(l1.cap).border,
                  color: toneFor(l1.cap).text,
                }"
                role="button"
                tabindex="0"
                @click="selectedId = l1.cap.elementId"
                @dblclick="nav.openCapability(l1.cap.elementId)"
                @keydown.enter="selectedId = l1.cap.elementId"
              >
                <div class="cap-tile-top">
                  <span class="cap-level-tag">L1</span>
                  <span class="cap-tile-title">{{ l1.cap.title }}</span>
                  <span v-if="decisionLabel(l1.cap)" class="cap-decision-badge" :class="decisionClass(l1.cap)">
                    {{ decisionLabel(l1.cap) }}
                  </span>
                </div>
                <div class="cap-tile-meta">
                  <span>{{ coverageBadgeText(l1.cap) }}</span>
                  <span v-if="l1.cap.ownerDisplayName" class="cap-owner-chip" :title="`Owner: ${l1.cap.ownerDisplayName}`">
                    {{ l1.cap.ownerDisplayName }}
                  </span>
                  <span v-else class="cap-missing-dot" title="Owner fehlt">
                    <AlertTriangle :size="11" /> Ohne Owner
                  </span>
                </div>
              </div>

              <!-- L2 Children Grid -->
              <div v-if="l1.l2Children.length > 0" class="cap-l2-grid">
                <div
                  v-for="l2 in l1.l2Children"
                  :key="l2.cap.elementId"
                  class="cap-l2-card"
                  :class="{ selected: selectedId === l2.cap.elementId }"
                  :style="{
                    backgroundColor: toneFor(l2.cap).bg,
                    borderColor: toneFor(l2.cap).border,
                    color: toneFor(l2.cap).text,
                  }"
                  role="button"
                  tabindex="0"
                  @click.stop="selectedId = l2.cap.elementId"
                  @dblclick.stop="nav.openCapability(l2.cap.elementId)"
                  @keydown.enter.stop="selectedId = l2.cap.elementId"
                >
                  <div class="cap-l2-top">
                    <span class="cap-l2-title">{{ l2.cap.title }}</span>
                    <span v-if="decisionLabel(l2.cap)" class="cap-decision-mini" :class="decisionClass(l2.cap)">
                      {{ decisionLabel(l2.cap) }}
                    </span>
                  </div>
                  <div class="cap-l2-sub">
                    <span>{{ coverageBadgeText(l2.cap) }}</span>
                    <span v-if="l2.cap.isCatalogReference" class="cap-core-tag" title="Aus dem Mandantenkatalog (Shared Core)">
                      Katalog
                    </span>
                  </div>

                  <!-- Optional L3 Nested Pills -->
                  <div v-if="showL3 && l2.l3Children.length > 0" class="cap-l3-list">
                    <button
                      v-for="l3 in l2.l3Children"
                      :key="l3.elementId"
                      type="button"
                      class="cap-l3-pill"
                      :class="{ selected: selectedId === l3.elementId }"
                      :style="{
                        backgroundColor: toneFor(l3).bg,
                        borderColor: toneFor(l3).border,
                        color: toneFor(l3).text,
                      }"
                      @click.stop="selectedId = l3.elementId"
                      @dblclick.stop="nav.openCapability(l3.elementId)"
                    >
                      <span class="cap-l3-lvl">L3</span>
                      <span class="cap-l3-name">{{ l3.title }}</span>
                      <span class="cap-l3-metric">{{ l3.activeApplicationCount }}</span>
                    </button>
                  </div>
                </div>
              </div>
              <div v-else class="cap-l2-empty">
                Keine L2-Capabilities unterhalb von {{ l1.cap.title }}
              </div>
            </div>
          </div>
        </section>
      </div>

      <!-- Context Sidebar -->
      <aside v-if="selectedCapability" class="cap-context-drawer">
        <div class="cap-drawer-header">
          <div>
            <span class="cap-drawer-level">L{{ selectedCapability.level }} Capability</span>
            <h3 class="cap-drawer-title">{{ selectedCapability.title }}</h3>
            <p v-if="selectedCapability.parentCapabilityTitle" class="cap-drawer-parent">
              Unter {{ selectedCapability.parentCapabilityTitle }}
            </p>
          </div>
          <button type="button" class="cap-drawer-close" title="Schliessen" @click="selectedId = null">×</button>
        </div>

        <p v-if="selectedCapability.description" class="cap-drawer-desc">
          {{ selectedCapability.description }}
        </p>

        <div class="cap-drawer-stats">
          <div class="cap-stat-box">
            <span class="cap-stat-label">Domäne</span>
            <strong>{{ selectedCapability.effectiveDomainRole ? CAPABILITY_DOMAIN_ROLE_LABELS[selectedCapability.effectiveDomainRole] : '—' }}</strong>
          </div>
          <div class="cap-stat-box">
            <span class="cap-stat-label">Wichtigkeit</span>
            <strong>{{ selectedCapability.strategicImportance ? `${selectedCapability.strategicImportance} / 5` : '—' }}</strong>
          </div>
          <div class="cap-stat-box">
            <span class="cap-stat-label">Reifegrad (Ist / Soll)</span>
            <strong>
              {{ selectedCapability.currentMaturity != null ? selectedCapability.currentMaturity.toFixed(1) : '—' }}
              /
              {{ selectedCapability.targetMaturity != null ? selectedCapability.targetMaturity.toFixed(1) : '—' }}
            </strong>
          </div>
          <div class="cap-stat-box">
            <span class="cap-stat-label">IT-Abdeckung</span>
            <strong>{{ selectedCapability.activeApplicationCount }} Apps ({{ CAPABILITY_COVERAGE_LABELS[selectedCapability.coverageStatus] }})</strong>
          </div>
          <div class="cap-stat-box">
            <span class="cap-stat-label">Roll-up Kosten</span>
            <strong>{{ formatCurrency(selectedCapability.rollupAnnualCost) }}</strong>
          </div>
          <div class="cap-stat-box">
            <span class="cap-stat-label">Zielbild-Entscheid</span>
            <strong>{{ decisionLabel(selectedCapability) ?? 'Offen' }}</strong>
          </div>
        </div>

        <div class="cap-drawer-meta">
          <div v-if="selectedCapability.differentiation" class="cap-meta-line">
            <Sparkles :size="13" />
            <span>{{ CAPABILITY_DIFFERENTIATION_LABELS[selectedCapability.differentiation] }}</span>
            <span v-if="selectedCapability.paceLayer">· {{ CAPABILITY_PACE_LAYER_LABELS[selectedCapability.paceLayer] }}</span>
            <span v-if="selectedCapability.sourcingStrategy">· {{ CAPABILITY_SOURCING_LABELS[selectedCapability.sourcingStrategy] }}</span>
          </div>
          <div class="cap-meta-line">
            <Building2 :size="13" />
            <span>Owner: {{ selectedCapability.ownerDisplayName || 'Nicht zugewiesen' }}</span>
          </div>
        </div>

        <div v-if="selectedCapability.missingFields.length > 0 || selectedCapability.howNamingHint" class="cap-drawer-warnings">
          <div class="cap-warn-title">Pflegebedarf</div>
          <ul>
            <li v-for="m in selectedCapability.missingFields" :key="m">
              {{ formatCapabilityMissingField(m) }}
            </li>
            <li v-if="selectedCapability.howNamingHint">{{ selectedCapability.howNamingHint }}</li>
          </ul>
        </div>

        <div class="cap-drawer-actions">
          <button
            type="button"
            class="btn-primary cap-open-btn"
            @click="nav.openCapability(selectedCapability.elementId)"
          >
            <Eye :size="14" />
            Steckbrief & Bewertung öffnen
          </button>
          <button
            type="button"
            class="btn-secondary cap-open-btn"
            @click="emit('show-in-model', selectedCapability.elementId)"
          >
            Im Modell zeigen
          </button>
        </div>
      </aside>
    </div>
  </div>
</template>

<style scoped>
.cap-heatmap-root {
  display: flex;
  flex-direction: column;
  gap: 12px;
  padding: 16px 20px 24px;
}

.cap-heatmap-toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
}

.cap-overlay-group {
  display: inline-flex;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 2px;
  gap: 2px;
  flex-wrap: wrap;
}

.cap-overlay-btn {
  border: none;
  background: transparent;
  padding: 5px 11px;
  border-radius: 6px;
  font-size: 12px;
  font-weight: 500;
  color: var(--text-secondary);
  cursor: pointer;
  transition: background-color 0.15s, color 0.15s;
}

.cap-overlay-btn.active {
  background: var(--accent);
  color: #fff;
}

.cap-toolbar-right {
  display: flex;
  align-items: center;
  gap: 8px;
}

.cap-seg-mini {
  display: inline-flex;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: 7px;
  padding: 2px;
}

.cap-seg-mini-btn {
  border: none;
  background: transparent;
  padding: 4px 9px;
  font-size: 11.5px;
  font-weight: 500;
  color: var(--text-secondary);
  border-radius: 5px;
  cursor: pointer;
}

.cap-seg-mini-btn.active {
  background: var(--bg-elevated);
  color: var(--text-primary);
  box-shadow: var(--shadow-sm);
}

.cap-depth-btn {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  padding: 5px 10px;
  border-radius: 7px;
  border: 1px solid var(--border);
  background: var(--bg-elevated);
  font-size: 12px;
  font-weight: 500;
  color: var(--text-secondary);
  cursor: pointer;
}

.cap-depth-btn.active {
  border-color: var(--accent);
  color: var(--accent);
}

.cap-legend-strip {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  flex-wrap: wrap;
  padding: 8px 12px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: 8px;
}

.cap-kpi-pills,
.cap-legend-pills {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
}

.cap-kpi-chip {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  font-size: 11.5px;
  color: var(--text-secondary);
  background: var(--bg-elevated);
  border: 1px solid var(--border);
  border-radius: 999px;
  padding: 3px 9px;
}

.cap-kpi-chip.clickable {
  cursor: pointer;
}

.cap-kpi-chip.clickable.active {
  border-color: var(--accent);
  color: var(--accent);
  font-weight: 600;
}

.cap-kpi-chip.warn {
  background: #fff3db;
  border-color: #d89b32;
  color: #7d4c0c;
}

.cap-legend-pill {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  font-size: 11px;
  font-weight: 600;
  border: 1px solid;
  border-radius: 999px;
  padding: 2px 9px;
  cursor: pointer;
}

.cap-legend-pill.active {
  outline: 2px solid var(--accent);
  outline-offset: 1px;
}

.cap-legend-count {
  opacity: 0.85;
}

.cap-heatmap-workspace {
  display: flex;
  align-items: flex-start;
  gap: 16px;
}

.cap-heatmap-bands {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: 16px;
}

.cap-empty-state {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 8px;
  padding: 48px 24px;
  text-align: center;
  color: var(--text-secondary);
  background: var(--bg-surface);
  border: 1px dashed var(--border);
  border-radius: 10px;
}

.cap-domain-band {
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: 10px;
  padding: 12px 14px;
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.cap-band-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.cap-band-title {
  font-size: 12px;
  font-weight: 700;
  text-transform: uppercase;
  letter-spacing: 0.04em;
  color: var(--text-secondary);
}

.cap-band-count {
  font-size: 11px;
  color: var(--text-tertiary);
}

.cap-l1-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(290px, 1fr));
  gap: 12px;
}

.cap-l1-container {
  background: var(--bg-elevated);
  border: 1px solid var(--border);
  border-radius: 9px;
  padding: 10px;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.cap-l1-container.selected {
  outline: 2px solid var(--accent);
}

.cap-l1-container.dimmed > .cap-l1-header {
  opacity: 0.72;
}

.cap-l1-header {
  border: 1.5px solid;
  border-radius: 7px;
  padding: 8px 10px;
  cursor: pointer;
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.cap-tile-top {
  display: flex;
  align-items: center;
  gap: 6px;
}

.cap-level-tag {
  font-size: 10px;
  font-weight: 700;
  padding: 1px 5px;
  border-radius: 4px;
  background: rgba(0, 0, 0, 0.08);
}

.cap-tile-title {
  font-size: 13px;
  font-weight: 700;
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.cap-tile-meta {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
  font-size: 11px;
  opacity: 0.9;
}

.cap-owner-chip {
  max-width: 120px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.cap-missing-dot {
  display: inline-flex;
  align-items: center;
  gap: 3px;
  font-weight: 600;
}

.cap-l2-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(128px, 1fr));
  gap: 6px;
}

.cap-l2-card {
  border: 1px solid;
  border-radius: 6px;
  padding: 7px 8px;
  cursor: pointer;
  display: flex;
  flex-direction: column;
  gap: 4px;
  transition: transform 0.1s;
}

.cap-l2-card:hover {
  transform: translateY(-1px);
}

.cap-l2-card.selected {
  outline: 2px solid var(--accent);
}

.cap-l2-top {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 4px;
}

.cap-l2-title {
  font-size: 12px;
  font-weight: 600;
  line-height: 1.25;
}

.cap-l2-sub {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 4px;
  font-size: 10.5px;
  opacity: 0.88;
}

.cap-core-tag {
  font-size: 9.5px;
  font-weight: 600;
  padding: 0 4px;
  border-radius: 3px;
  background: rgba(0, 0, 0, 0.08);
}

.cap-decision-badge,
.cap-decision-mini {
  font-size: 9.5px;
  font-weight: 700;
  padding: 1px 5px;
  border-radius: 4px;
  flex-shrink: 0;
}

.decision-start {
  background: #dbeafe;
  color: #1e40af;
}
.decision-improve {
  background: #fef3c7;
  color: #92400e;
}
.decision-keep {
  background: #dcfce7;
  color: #166534;
}
.decision-stop {
  background: #fee2e2;
  color: #991b1b;
}

.cap-l3-list {
  display: flex;
  flex-direction: column;
  gap: 3px;
  margin-top: 4px;
  padding-top: 4px;
  border-top: 1px dashed rgba(0, 0, 0, 0.15);
}

.cap-l3-pill {
  display: flex;
  align-items: center;
  gap: 4px;
  border: 1px solid;
  border-radius: 4px;
  padding: 2px 5px;
  font-size: 10.5px;
  cursor: pointer;
  text-align: left;
}

.cap-l3-pill.selected {
  outline: 2px solid var(--accent);
}

.cap-l3-lvl {
  font-size: 9px;
  font-weight: 700;
  opacity: 0.75;
}

.cap-l3-name {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.cap-l3-metric {
  font-weight: 700;
}

.cap-l2-empty {
  font-size: 11px;
  color: var(--text-tertiary);
  padding: 6px;
}

.cap-context-drawer {
  width: 310px;
  flex-shrink: 0;
  position: sticky;
  top: 12px;
  background: var(--bg-elevated);
  border: 1px solid var(--border);
  border-radius: 10px;
  padding: 14px;
  display: flex;
  flex-direction: column;
  gap: 12px;
  box-shadow: var(--shadow-sm);
}

.cap-drawer-header {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 8px;
}

.cap-drawer-level {
  font-size: 10.5px;
  font-weight: 700;
  text-transform: uppercase;
  color: var(--accent);
}

.cap-drawer-title {
  margin: 2px 0 0;
  font-size: 15px;
  font-weight: 700;
}

.cap-drawer-parent {
  margin: 2px 0 0;
  font-size: 11.5px;
  color: var(--text-secondary);
}

.cap-drawer-close {
  border: none;
  background: transparent;
  color: var(--text-tertiary);
  font-size: 18px;
  line-height: 1;
  cursor: pointer;
}

.cap-drawer-desc {
  margin: 0;
  font-size: 12px;
  color: var(--text-secondary);
  line-height: 1.45;
  display: -webkit-box;
  -webkit-line-clamp: 4;
  -webkit-box-orient: vertical;
  overflow: hidden;
}

.cap-drawer-stats {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 8px;
}

.cap-stat-box {
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: 6px;
  padding: 6px 8px;
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.cap-stat-label {
  font-size: 10.5px;
  color: var(--text-tertiary);
}

.cap-stat-box strong {
  font-size: 12px;
}

.cap-drawer-meta {
  display: flex;
  flex-direction: column;
  gap: 5px;
  font-size: 12px;
  color: var(--text-secondary);
}

.cap-meta-line {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
}

.cap-drawer-warnings {
  background: #fff8eb;
  border: 1px solid #f0c36d;
  border-radius: 7px;
  padding: 8px 10px;
  font-size: 11.5px;
  color: #7d4c0c;
}

.cap-warn-title {
  font-weight: 700;
  margin-bottom: 4px;
}

.cap-drawer-warnings ul {
  margin: 0;
  padding-left: 16px;
}

.cap-drawer-actions {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.cap-open-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  width: 100%;
  padding: 7px 12px;
  font-size: 12.5px;
  border-radius: 7px;
  cursor: pointer;
}
</style>
