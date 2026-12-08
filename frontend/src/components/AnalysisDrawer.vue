<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import {
  X,
  Activity,
  Search,
  ArrowUpRight,
  ArrowDownLeft,
  ArrowLeftRight,
  GitBranch,
  Layers,
  Clock,
  ExternalLink,
  Loader2,
  Route,
  Network,
  Sparkles,
} from 'lucide-vue-next'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import {
  ELEMENT_TYPE_META,
  PORTFOLIO_CRITICALITY_LABELS,
  TECHNOLOGY_STANDARD_STATUS_LABELS,
  type ImpactAnalysisDirection,
  type ImpactChainHopDto,
  type ImpactedElementDto,
} from '@/types/models'
import { formatPortfolioCurrency } from '@/utils/portfolioCalculator'

const props = defineProps<{
  initialTab?: 'impact'
  initialElementId?: string | null
  embedded?: boolean
}>()

const emit = defineEmits<{
  close: []
  'switch-to-diagrams': []
}>()

const workspace = useWorkspaceStore()
const toast = useToastStore()


// Impact Analysis form state
const elementFilter = ref('')
const selectedRootId = ref<string>(
  props.initialElementId ??
    workspace.impactAnalysis?.rootElement.elementId ??
    workspace.selectedElementId ??
    '',
)
const direction = ref<ImpactAnalysisDirection>(
  workspace.impactAnalysis?.direction ?? 'downstream',
)
const includeLinkedWorkspaces = ref(workspace.impactAnalysis?.linkedWorkspacePaths != null)
const includeInfluence = ref<boolean>(workspace.impactAnalysis?.parameters.includeInfluence ?? false)
const includeAssociations = ref<boolean>(
  workspace.impactAnalysis?.parameters.includeAssociations ?? false,
)
const onlyActiveLifecycle = ref<boolean>(
  workspace.impactAnalysis?.parameters.onlyActiveLifecycle ?? false,
)
const impactError = ref<string | null>(null)


const filteredElementOptions = computed(() => {
  const q = elementFilter.value.trim().toLowerCase()
  return workspace.elements
    .filter((el) => {
      if (!q) return true
      const typeLabel = ELEMENT_TYPE_META[el.elementType]?.label ?? el.elementType
      return (
        el.title.toLowerCase().includes(q) ||
        el.alias.toLowerCase().includes(q) ||
        typeLabel.toLowerCase().includes(q)
      )
    })
    .slice()
    .sort((a, b) => a.title.localeCompare(b.title))
})

const analysis = computed(() => workspace.impactAnalysis)

const activeFocusMode = computed<'blastRadius' | 'pathFocus'>(() =>
  workspace.impactFocusTargetId ? 'pathFocus' : 'blastRadius',
)

const focusedElement = computed<ImpactedElementDto | null>(() => {
  const a = analysis.value
  const tid = workspace.impactFocusTargetId
  if (!a || !tid) return null
  return a.impactedElements.find((e) => e.elementId === tid) ?? null
})

// Reconstruct hop chain dynamically for whichever target is focused (or use server-provided highlightedChain)
const displayedChain = computed<ImpactChainHopDto[]>(() => {
  const a = analysis.value
  if (!a) return []
  const focused = focusedElement.value
  if (!focused) {
    return a.highlightedChain
  }
  if (a.highlightedTargetElementId === focused.elementId && a.highlightedChain.length > 0) {
    return a.highlightedChain
  }

  // Build chain locally from pathElementIds + pathRelationshipIds so switching path focus is instant
  const hops: ImpactChainHopDto[] = []
  for (let i = 0; i < focused.pathRelationshipIds.length; i++) {
    const srcId = focused.pathElementIds[i]
    const tgtId = focused.pathElementIds[i + 1]
    const relId = focused.pathRelationshipIds[i]
    const srcEl = workspace.elementById.get(srcId)
    const tgtEl = workspace.elementById.get(tgtId)
    const rel = workspace.relationshipById.get(relId)
    const tgtImp = a.impactedElements.find((x) => x.elementId === tgtId)
    if (!srcEl || !tgtEl || !rel) continue
    hops.push({
      hop: i + 1,
      sourceElementId: srcEl.id,
      sourceTitle: srcEl.title,
      sourceAlias: srcEl.alias,
      sourceElementType: srcEl.elementType,
      sourceLayer: '',
      relationshipId: rel.id,
      relationshipType: rel.relationshipType,
      relationshipName: rel.name,
      targetElementId: tgtEl.id,
      targetTitle: tgtEl.title,
      targetAlias: tgtEl.alias,
      targetElementType: tgtEl.elementType,
      targetLayer: tgtImp?.layer ?? '',
      derivedWeakestLink: tgtImp?.derivedRelationship ?? rel.relationshipType,
      derivedWeakestLinkLabel: tgtImp?.derivedRelationshipLabel ?? rel.relationshipType,
      explanation: rel.name
        ? `${rel.relationshipType} („${rel.name}“)`
        : rel.relationshipType,
    })
  }
  return hops
})

const visibleImpactedInActiveView = computed(() => {
  const view = workspace.activeView
  const overlay = workspace.impactOverlayByElementId
  if (!view || overlay.size === 0) return 0
  const ids = new Set(view.nodes.map((n) => n.elementId))
  let count = 0
  for (const [elId, st] of overlay.entries()) {
    if (st.role === 'impacted' && ids.has(elId)) count++
  }
  return count
})

watch(
  () => props.initialElementId,
  (elId) => {
    if (elId) {
      selectedRootId.value = elId
    }
  },
)

watch(
  () => workspace.analysisTabRequest,
  (req) => {
    if (!req) return
    if (req.elementId) {
      selectedRootId.value = req.elementId
    }
  },
)

// Root and direction of the analysis this drawer requested last. Its response must not overwrite
// the form: the user may already have picked another start element while the request was in flight.
let lastOwnRequest: { elementId: string; direction: ImpactAnalysisDirection } | null = null

// Keep the form in sync when an analysis is started elsewhere (e.g. radial node menu on the canvas).
watch(
  () => workspace.impactAnalysis,
  (analysis) => {
    if (!analysis) return
    if (
      lastOwnRequest &&
      lastOwnRequest.elementId === analysis.rootElement.elementId &&
      lastOwnRequest.direction === analysis.direction
    ) {
      return
    }
    direction.value = analysis.direction
    selectedRootId.value = analysis.rootElement.elementId
  },
)

async function executeImpactAnalysis() {
  if (!selectedRootId.value) {
    impactError.value = 'Bitte zuerst ein Start-Element auswählen.'
    return
  }
  impactError.value = null
  lastOwnRequest = { elementId: selectedRootId.value, direction: direction.value }
  try {
    await workspace.runImpactAnalysis({
      elementId: selectedRootId.value,
      direction: direction.value,
      includeInfluence: includeInfluence.value,
      includeAssociations: includeAssociations.value,
      includeLinkedWorkspaces: includeLinkedWorkspaces.value,
      onlyActiveLifecycle: onlyActiveLifecycle.value,
    })
  } catch (err) {
    impactError.value =
      err instanceof Error ? err.message : 'Auswirkung konnte nicht berechnet werden.'
  }
}

function useCurrentSelection() {
  if (workspace.selectedElementId) {
    selectedRootId.value = workspace.selectedElementId
    void executeImpactAnalysis()
  }
}

function setFocusMode(mode: 'blastRadius' | 'pathFocus') {
  if (mode === 'blastRadius') {
    workspace.setImpactFocusTarget(null)
    return
  }
  const a = analysis.value
  if (!a) return
  const defaultTarget =
    a.highlightedTargetElementId ?? a.impactedElements[a.impactedElements.length - 1]?.elementId ?? null
  workspace.setImpactFocusTarget(defaultTarget)
}

function toggleFocusOnElement(elementId: string) {
  if (workspace.impactFocusTargetId === elementId) {
    workspace.setImpactFocusTarget(null)
  } else {
    workspace.setImpactFocusTarget(elementId)
  }
}

async function jumpToElement(elementId: string, viewId?: string) {
  emit('switch-to-diagrams')
  if (viewId) {
    await workspace.jumpToElementInView(viewId, elementId)
    return
  }
  const elViews = workspace.getViewsForElement(elementId)
  if (elViews.length > 0) {
    const activeMatch = workspace.activeViewId
      ? elViews.find((v) => v.id === workspace.activeViewId)
      : undefined
    await workspace.jumpToElementInView((activeMatch ?? elViews[0]).id, elementId)
  } else {
    workspace.selectElement(elementId, null)
    workspace.revealInTree('Element', elementId)
  }
}

function formatTypeLabel(elementType: string | null | undefined): string {
  if (!elementType) return ''
  return ELEMENT_TYPE_META[elementType as keyof typeof ELEMENT_TYPE_META]?.label ?? elementType
}

function onKeydown(event: KeyboardEvent) {
  if (!props.embedded && event.key === 'Escape') {
    emit('close')
  }
}

onMounted(() => {
  window.addEventListener('keydown', onKeydown)
  if (selectedRootId.value && !workspace.impactAnalysis) {
    void executeImpactAnalysis()
  }
})

onBeforeUnmount(() => {
  window.removeEventListener('keydown', onKeydown)
})

function handleClearOverlay() {
  workspace.clearImpactAnalysis()
  toast.info('Hervorhebung auf der Zeichenfläche beendet.')
}
</script>

<template>
  <component
    :is="embedded ? 'div' : 'aside'"
    :class="embedded ? 'analysis-embedded' : 'analysis-drawer'"
    :role="embedded ? undefined : 'dialog'"
    aria-label="Auswirkung"
  >
    <div v-if="!embedded" class="drawer-header">
      <div class="drawer-title-group">
        <Activity :size="16" class="drawer-icon" />
        <div>
          <h3>Auswirkung</h3>
          <p class="drawer-sub">Ableitung nach ArchiMate (Weakest Link)</p>
        </div>
      </div>
      <button class="icon-btn" type="button" title="Schliessen (Esc)" @click="emit('close')">
        <X :size="16" />
      </button>
    </div>

    <!-- ===============================================================
         LIVE IMPACT ANALYSIS (the consistency check lives in Qualität)
         =============================================================== -->
    <div class="drawer-body">
      <div class="control-card">
        <div class="control-row-head">
          <label class="field-label" for="impact-root-select">Start-Element (System, DB, Prozess, Ziel)</label>
          <button
            v-if="workspace.selectedElementId && workspace.selectedElementId !== selectedRootId"
            type="button"
            class="link-btn"
            @click="useCurrentSelection"
          >
            Aktuelle Auswahl übernehmen
          </button>
        </div>

        <div class="search-input-wrap">
          <Search :size="13" class="search-ico" />
          <input
            v-model="elementFilter"
            type="text"
            class="form-input search-input"
            placeholder="Elemente filtern nach Name, Alias (z. B. T-03) oder Typ …"
          />
        </div>

        <select
          id="impact-root-select"
          v-model="selectedRootId"
          class="form-select"
          @change="executeImpactAnalysis"
        >
          <option value="">– Element auswählen –</option>
          <option v-for="el in filteredElementOptions" :key="el.id" :value="el.id">
            {{ el.alias ? `[${el.alias}] ` : '' }}{{ el.title }} ({{ formatTypeLabel(el.elementType) }})
          </option>
        </select>

        <!-- Direction Switch -->
        <div class="direction-switch" role="radiogroup" aria-label="Richtung">
          <button
            type="button"
            class="dir-btn"
            :class="{ active: direction === 'downstream' }"
            @click="direction = 'downstream'; selectedRootId && executeImpactAnalysis()"
          >
            <ArrowUpRight :size="13" />
            <span>Wirkungsbereich</span>
          </button>
          <button
            type="button"
            class="dir-btn"
            :class="{ active: direction === 'upstream' }"
            @click="direction = 'upstream'; selectedRootId && executeImpactAnalysis()"
          >
            <ArrowDownLeft :size="13" />
            <span>Abhängigkeiten</span>
          </button>
          <button
            type="button"
            class="dir-btn"
            :class="{ active: direction === 'both' }"
            title="Wirkungsbereich und Abhängigkeiten zusammen"
            @click="direction = 'both'; selectedRootId && executeImpactAnalysis()"
          >
            <ArrowLeftRight :size="13" />
            <span>Beide</span>
          </button>
        </div>

        <!-- Options -->
        <div class="options-row">
          <label class="opt-check">
            <input v-model="includeLinkedWorkspaces" type="checkbox" @change="selectedRootId && executeImpactAnalysis()" />
            <span>Verknüpfte Workspaces einbeziehen</span>
          </label>
          <label class="opt-check">
            <input
              v-model="onlyActiveLifecycle"
              type="checkbox"
              @change="selectedRootId && executeImpactAnalysis()"
            />
            <span>Nur aktive Ist-Systeme</span>
          </label>
          <label class="opt-check">
            <input
              v-model="includeInfluence"
              type="checkbox"
              @change="selectedRootId && executeImpactAnalysis()"
            />
            <span>Influence</span>
          </label>
          <label class="opt-check">
            <input
              v-model="includeAssociations"
              type="checkbox"
              @change="selectedRootId && executeImpactAnalysis()"
            />
            <span>Association</span>
          </label>
        </div>

        <div class="control-actions">
          <button
            type="button"
            class="btn btn-primary btn-sm"
            :disabled="!selectedRootId || workspace.impactLoading"
            @click="executeImpactAnalysis"
          >
            <Loader2 v-if="workspace.impactLoading" :size="13" class="spin" />
            <Activity v-else :size="13" />
            {{ workspace.impactLoading ? 'Berechnet …' : 'Auswirkung berechnen' }}
          </button>
          <button
            v-if="workspace.hasActiveImpactOverlay"
            type="button"
            class="btn btn-ghost btn-sm"
            @click="handleClearOverlay"
          >
            Hervorhebung beenden
          </button>
        </div>

        <div v-if="impactError" class="inline-error">{{ impactError }}</div>
      </div>

      <!-- Analysis Results -->
      <template v-if="analysis">
        <section v-if="analysis.linkedWorkspacePaths" class="section-block">
          <h3>Potenziell betroffen in verknüpften Workspaces</h3>
          <p>Umfang: lesbare Workspaces · bis {{ analysis.parameters.maxDepth }} Schritte</p>
          <p v-if="!analysis.linkedWorkspacePaths.length">Keine Treffer in anderen Workspaces im untersuchten Umfang.</p>
          <details v-for="path in analysis.linkedWorkspacePaths" :key="path.steps[path.steps.length - 1].elementId">
            <summary>{{ path.steps[path.steps.length - 1].workspace }} · {{ path.steps[path.steps.length - 1].title }}</summary>
            <ol><li v-for="step in path.steps" :key="step.elementId">
              {{ step.via === 'CatalogReference' ? 'Katalogverweis → ' : step.via ? step.via + ' → ' : '' }}{{ step.title }} ({{ step.workspace }})
            </li></ol>
          </details>
        </section>
        <!-- Mode Switch: Full Blast Radius vs Path Focus -->
        <div class="mode-toggle-bar">
          <button
            type="button"
            class="mode-pill"
            :class="{ active: activeFocusMode === 'blastRadius' }"
            @click="setFocusMode('blastRadius')"
          >
            <Network :size="13" />
            {{ analysis.linkedWorkspacePaths ? 'Wirkungsbereich im Start-Workspace' : 'Gesamter Wirkungsbereich' }} ({{ analysis.summary.totalAffectedElements }})
          </button>
          <button
            type="button"
            class="mode-pill"
            :class="{ active: activeFocusMode === 'pathFocus' }"
            :disabled="analysis.impactedElements.length === 0"
            @click="setFocusMode('pathFocus')"
          >
            <Route :size="13" />
            Pfad-Fokus (Kette)
          </button>
        </div>

        <!-- Active View visibility hint -->
        <div v-if="workspace.activeView" class="view-sync-hint">
          <Sparkles :size="12" />
          <span>
            Hervorhebung aktiv auf <strong>{{ workspace.activeView.name }}</strong>:
            {{ visibleImpactedInActiveView }} betroffene Elemente in dieser View sichtbar.
          </span>
        </div>

        <!-- KPI Scorecards -->
        <div class="kpi-grid">
          <div class="kpi-card" :class="{ 'kpi-danger': analysis.summary.affectedApplicationsPercent >= 50 }">
            <span class="kpi-label">Applikationen betroffen</span>
            <strong class="kpi-val">
              {{ analysis.summary.affectedApplicationsCount }} /
              {{ analysis.summary.totalApplicationsPopulationCount }}
              <small>({{ analysis.summary.affectedApplicationsPercent }} %)</small>
            </strong>
            <span v-if="analysis.summary.affectedCriticalApplicationsCount > 0" class="kpi-sub">
              davon {{ analysis.summary.affectedCriticalApplicationsCount }} hoch-/geschäftskritisch
            </span>
          </div>

          <div class="kpi-card">
            <span class="kpi-label">Prozesse &amp; Capabilities</span>
            <strong class="kpi-val">
              {{ analysis.summary.affectedProcessesCount }}/{{ analysis.summary.totalProcessesPopulationCount }}
              <small>Proz.</small> ·
              {{ analysis.summary.affectedCapabilitiesCount }}/{{ analysis.summary.totalCapabilitiesPopulationCount }}
              <small>Cap.</small>
            </strong>
            <span class="kpi-sub">
              Max. Tiefe: {{ analysis.summary.maxHopReached }} Hops
            </span>
          </div>

          <div
            v-if="analysis.summary.totalAnnualCostAtRisk > 0"
            class="kpi-card"
          >
            <span class="kpi-label">Betriebskosten im Wirkungsbereich</span>
            <strong class="kpi-val">
              {{ formatPortfolioCurrency(analysis.summary.totalAnnualCostAtRisk, analysis.summary.currencyCode) }}
            </strong>
            <span class="kpi-sub">Jährliches Betriebsbudget (Portfolio)</span>
          </div>

          <div
            v-if="analysis.summary.violatedMotivationElementsCount > 0"
            class="kpi-card kpi-danger"
          >
            <span class="kpi-label">Motivationsziele gefährdet</span>
            <strong class="kpi-val">{{ analysis.summary.violatedMotivationElementsCount }}</strong>
            <span class="kpi-sub">Goals / Outcomes in Wirkungskette</span>
          </div>
        </div>

        <!-- SLA Budget Box -->
        <div v-if="analysis.summary.slaImpacts.length > 0" class="sla-box">
          <div class="sla-head">
            <Clock :size="13" />
            <strong>Verfügbarkeits- &amp; SLA-Ausfallbudget</strong>
          </div>
          <div
            v-for="sla in analysis.summary.slaImpacts"
            :key="sla.elementId"
            class="sla-item"
          >
            <span class="sla-name">
              {{ sla.elementAlias ? `[${sla.elementAlias}] ` : '' }}{{ sla.elementTitle }}
            </span>
            <span class="sla-budget">
              <strong>{{ sla.targetPercent }} %</strong> → max.
              <strong>{{ sla.maxDowntimeHoursPerYear }} Std./Jahr</strong>
              ({{ sla.maxDowntimeMinutesPerYear }} Min.)
            </span>
          </div>
        </div>

        <!-- Layer Breakdown Bars -->
        <div v-if="analysis.layerSummaries.length > 0" class="section-block">
          <div class="section-head">
            <Layers :size="13" />
            <span>Betroffenheit nach Architektur-Schicht</span>
          </div>
          <div class="layer-bars">
            <div v-for="ls in analysis.layerSummaries" :key="ls.layerKey" class="layer-bar-row">
              <div class="layer-bar-top">
                <span class="layer-name">{{ ls.layerLabel }}</span>
                <span class="layer-stat">
                  {{ ls.affectedCount }} / {{ ls.totalPopulationCount }} ({{ ls.affectedPercentage }} %)
                </span>
              </div>
              <div class="bar-track">
                <div
                  class="bar-fill"
                  :class="{ 'bar-critical': ls.affectedPercentage >= 75 }"
                  :style="{ width: `${Math.min(100, ls.affectedPercentage)}%` }"
                />
              </div>
            </div>
          </div>
        </div>

        <!-- Focused Path Chain (Step-by-step table like WERO Section 5.1) -->
        <div
          v-if="displayedChain.length > 0 && (activeFocusMode === 'pathFocus' || analysis.highlightedChain.length > 0)"
          class="section-block"
        >
          <div class="section-head">
            <Route :size="13" />
            <span>
              {{
                focusedElement
                  ? `Fokussierte Wirkungskette → ${focusedElement.alias ? focusedElement.alias + ' ' : ''}${focusedElement.title}`
                  : 'Kritische Hauptkette (Weakest-Link-Ableitung)'
              }}
            </span>
          </div>
          <div class="chain-list">
            <div v-for="hop in displayedChain" :key="`${hop.hop}-${hop.relationshipId}`" class="chain-step">
              <div class="chain-step-head">
                <span class="hop-badge">Hop {{ hop.hop }}</span>
                <span class="rel-chip">{{ hop.relationshipType }}</span>
                <span
                  class="weakest-badge"
                  :class="{ 'weakest-goal': hop.derivedWeakestLink === 'GoalImpact' }"
                >
                  Weakest Link: {{ hop.derivedWeakestLinkLabel }}
                </span>
              </div>
              <div class="chain-nodes">
                <button
                  type="button"
                  class="node-link"
                  @click="jumpToElement(hop.sourceElementId)"
                >
                  {{ hop.sourceAlias ? `[${hop.sourceAlias}] ` : '' }}{{ hop.sourceTitle }}
                </button>
                <span class="chain-arrow">→</span>
                <button
                  type="button"
                  class="node-link"
                  @click="jumpToElement(hop.targetElementId)"
                >
                  {{ hop.targetAlias ? `[${hop.targetAlias}] ` : '' }}{{ hop.targetTitle }}
                </button>
              </div>
              <div v-if="hop.relationshipName" class="chain-note">{{ hop.relationshipName }}</div>
            </div>
          </div>
        </div>

        <!-- Full Impacted Elements List -->
        <div class="section-block">
          <div class="section-head">
            <GitBranch :size="13" />
            <span>Betroffene Elemente ({{ analysis.impactedElements.length }})</span>
          </div>
          <div v-if="analysis.impactedElements.length === 0" class="empty-box">
            Keine abhängigen Elemente in dieser Richtung gefunden.
          </div>
          <div v-else class="impact-list">
            <div
              v-for="item in analysis.impactedElements"
              :key="item.elementId"
              class="impact-row"
              :class="{ 'is-focused': workspace.impactFocusTargetId === item.elementId }"
            >
              <div class="impact-row-top">
                <div class="impact-row-title-wrap">
                  <span class="hop-pill">H{{ item.minHop }}</span>
                  <button
                    type="button"
                    class="impact-title-btn"
                    @click="jumpToElement(item.elementId)"
                  >
                    {{ item.alias ? `[${item.alias}] ` : '' }}{{ item.title }}
                  </button>
                </div>
                <button
                  type="button"
                  class="btn btn-xs"
                  :class="
                    workspace.impactFocusTargetId === item.elementId
                      ? 'btn-primary'
                      : 'btn-secondary'
                  "
                  title="Diesen Pfad im Canvas und in der Kette fokussieren"
                  @click="toggleFocusOnElement(item.elementId)"
                >
                  <Route :size="11" />
                  Kette
                </button>
              </div>

              <div class="impact-meta-badges">
                <span class="meta-chip">{{ formatTypeLabel(item.elementType) }}</span>
                <span
                  class="meta-chip"
                  :class="{
                    'chip-danger': item.impactSeverity === 'Critical',
                    'chip-warn': item.impactSeverity === 'High',
                  }"
                >
                  {{ item.derivedRelationshipLabel }}
                </span>
                <span
                  v-if="item.effectiveRecommendation && item.effectiveRecommendation !== 'Unclassified'"
                  class="meta-chip chip-time"
                >
                  TIME: {{ item.effectiveRecommendation }}
                </span>
                <span v-if="item.businessCriticality" class="meta-chip">
                  {{ PORTFOLIO_CRITICALITY_LABELS[item.businessCriticality] }}
                </span>
                <span v-if="item.technologyStandardStatus" class="meta-chip">
                  {{ TECHNOLOGY_STANDARD_STATUS_LABELS[item.technologyStandardStatus] }}
                </span>
              </div>

              <div v-if="item.views.length > 0" class="view-jump-row">
                <button
                  v-for="v in item.views"
                  :key="v.viewId"
                  type="button"
                  class="view-jump-pill"
                  :class="{ 'is-current': v.viewId === workspace.activeViewId }"
                  @click="jumpToElement(item.elementId, v.viewId)"
                >
                  <ExternalLink :size="10" />
                  {{ v.name }}
                </button>
              </div>
            </div>
          </div>
        </div>
      </template>

      <div v-else-if="!workspace.impactLoading" class="empty-box">
        Wähle oben ein beliebiges Element (z. B. Datenbank, Applikation, Prozess oder Ziel), um den
        vollständigen Wirkungsbereich oder die technischen Abhängigkeiten live in der View hervorzuheben.
      </div>
    </div>
  </component>
</template>

<style scoped>
.analysis-embedded {
  flex: 1;
  min-height: 0;
  width: 100%;
  display: flex;
  flex-direction: column;
  overflow: hidden;
  background: var(--bg-surface);
}

.analysis-drawer {
  position: fixed;
  top: 52px;
  right: 0;
  bottom: 0;
  width: min(500px, 94vw);
  z-index: 45;
  background: var(--bg-surface);
  border-left: 1px solid var(--border);
  box-shadow: -8px 0 32px rgba(15, 23, 42, 0.14);
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.drawer-header {
  padding: 12px 16px;
  border-bottom: 1px solid var(--border);
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
}

.drawer-title-group {
  display: flex;
  align-items: center;
  gap: 10px;
}

.drawer-icon {
  color: #dc2626;
  flex-shrink: 0;
}

.drawer-title-group h3 {
  margin: 0;
  font-size: 14px;
  font-weight: 700;
}

.drawer-sub {
  margin: 2px 0 0;
  font-size: 11.5px;
  color: var(--text-muted);
}

.drawer-tabs {
  display: flex;
  border-bottom: 1px solid var(--border);
  background: var(--bg-subtle);
  padding: 0 12px;
  gap: 4px;
}

.drawer-tab {
  flex: 1;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  padding: 10px 8px;
  border: none;
  border-bottom: 2px solid transparent;
  background: transparent;
  font-size: 12.5px;
  font-weight: 600;
  color: var(--text-secondary);
  cursor: pointer;
}

.drawer-tab.active {
  color: var(--accent);
  border-bottom-color: var(--accent);
}

.tab-pill {
  padding: 1px 6px;
  border-radius: 999px;
  font-size: 11px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
}

.tab-pill.pill-ok {
  background: #dcfce7;
  color: #166534;
  border-color: #86efac;
}

.tab-pill.pill-warn {
  background: #fef3c7;
  color: #92400e;
  border-color: #fcd34d;
}

.tab-pill.pill-err {
  background: #fee2e2;
  color: #991b1b;
  border-color: #fca5a5;
}

.drawer-body {
  flex: 1;
  overflow-y: auto;
  padding: 14px;
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.control-card {
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 11px;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.control-row-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.field-label {
  font-size: 11.5px;
  font-weight: 600;
  color: var(--text-secondary);
}

.link-btn {
  background: none;
  border: none;
  padding: 0;
  font-size: 11.5px;
  color: var(--accent);
  cursor: pointer;
  text-decoration: underline;
}

.search-input-wrap {
  position: relative;
}

.search-ico {
  position: absolute;
  left: 9px;
  top: 50%;
  transform: translateY(-50%);
  color: var(--text-muted);
}

.search-input {
  padding-left: 28px;
  font-size: 12px;
}

.direction-switch,
.scope-group {
  display: flex;
  gap: 6px;
}

.dir-btn {
  flex: 1;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 5px;
  padding: 6px 8px;
  border-radius: 6px;
  border: 1px solid var(--border);
  background: var(--bg-surface);
  font-size: 11.5px;
  font-weight: 600;
  color: var(--text-secondary);
  cursor: pointer;
}

.dir-btn.active {
  background: #eff6ff;
  border-color: var(--accent);
  color: var(--accent);
}

.dir-btn:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}

.options-row {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
}

.opt-check {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  font-size: 11.5px;
  color: var(--text-secondary);
  cursor: pointer;
}

.control-actions {
  display: flex;
  align-items: center;
  gap: 8px;
}

.inline-error {
  font-size: 12px;
  color: #b91c1c;
  background: #fef2f2;
  border: 1px solid #fecaca;
  border-radius: 6px;
  padding: 6px 8px;
}

.mode-toggle-bar {
  display: flex;
  gap: 6px;
}

.mode-pill {
  flex: 1;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  padding: 7px 10px;
  border-radius: 7px;
  border: 1px solid var(--border);
  background: var(--bg-surface);
  font-size: 12px;
  font-weight: 600;
  color: var(--text-secondary);
  cursor: pointer;
}

.mode-pill.active {
  background: #dc2626;
  border-color: #b91c1c;
  color: #ffffff;
}

.mode-pill:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}

.view-sync-hint {
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: 11.5px;
  color: #991b1b;
  background: #fef2f2;
  border: 1px solid #fecaca;
  border-radius: 7px;
  padding: 7px 10px;
}

.kpi-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 8px;
}

.kpi-card {
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 9px 10px;
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.kpi-card.kpi-danger {
  background: #fef2f2;
  border-color: #fca5a5;
}

.kpi-label {
  font-size: 11px;
  color: var(--text-muted);
  font-weight: 600;
}

.kpi-val {
  font-size: 14px;
  color: var(--text-primary);
}

.kpi-val small {
  font-size: 11.5px;
  font-weight: 600;
  color: var(--text-secondary);
}

.kpi-sub {
  font-size: 11px;
  color: var(--text-secondary);
}

.sla-box {
  background: #fff7ed;
  border: 1px solid #fdba74;
  border-radius: 8px;
  padding: 9px 11px;
  display: flex;
  flex-direction: column;
  gap: 5px;
}

.sla-head {
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: 12px;
  color: #9a3412;
}

.sla-item {
  display: flex;
  flex-direction: column;
  gap: 1px;
  font-size: 11.5px;
  color: #7c2d12;
}

.section-block {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.section-head {
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: 12px;
  font-weight: 700;
  color: var(--text-primary);
}

.layer-bars {
  display: flex;
  flex-direction: column;
  gap: 7px;
}

.layer-bar-row {
  display: flex;
  flex-direction: column;
  gap: 3px;
}

.layer-bar-top {
  display: flex;
  justify-content: space-between;
  font-size: 11.5px;
}

.layer-name {
  font-weight: 600;
  color: var(--text-primary);
}

.layer-stat {
  color: var(--text-secondary);
}

.bar-track {
  height: 7px;
  border-radius: 999px;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  overflow: hidden;
}

.bar-fill {
  height: 100%;
  background: #f97316;
  border-radius: 999px;
  transition: width 0.2s ease;
}

.bar-fill.bar-critical {
  background: #dc2626;
}

.chain-list {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.chain-step {
  background: #fffafa;
  border: 1px solid #fecaca;
  border-left: 3px solid #dc2626;
  border-radius: 6px;
  padding: 7px 9px;
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.chain-step-head {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 5px;
}

.hop-badge {
  font-size: 10.5px;
  font-weight: 700;
  padding: 1px 6px;
  border-radius: 4px;
  background: #dc2626;
  color: #ffffff;
}

.rel-chip {
  font-size: 10.5px;
  font-weight: 600;
  padding: 1px 6px;
  border-radius: 4px;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
}

.weakest-badge {
  font-size: 10.5px;
  font-weight: 600;
  padding: 1px 6px;
  border-radius: 4px;
  background: #ffedd5;
  color: #9a3412;
  margin-left: auto;
}

.weakest-badge.weakest-goal {
  background: #fee2e2;
  color: #991b1b;
}

.chain-nodes {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 5px;
  font-size: 12px;
}

.node-link {
  background: none;
  border: none;
  padding: 0;
  font-size: 12px;
  font-weight: 600;
  color: var(--text-primary);
  cursor: pointer;
  text-align: left;
}

.node-link:hover {
  color: var(--accent);
  text-decoration: underline;
}

.chain-arrow {
  color: #dc2626;
  font-weight: 700;
}

.chain-note {
  font-size: 11px;
  color: var(--text-muted);
}

.impact-list {
  display: flex;
  flex-direction: column;
  gap: 7px;
}

.impact-row {
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: 7px;
  padding: 8px 10px;
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.impact-row.is-focused {
  border-color: #dc2626;
  background: #fff5f5;
}

.impact-row-top {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.impact-row-title-wrap {
  display: flex;
  align-items: center;
  gap: 6px;
  min-width: 0;
}

.hop-pill {
  font-size: 10px;
  font-weight: 700;
  padding: 1px 5px;
  border-radius: 4px;
  background: #fee2e2;
  color: #991b1b;
  flex-shrink: 0;
}

.impact-title-btn {
  background: none;
  border: none;
  padding: 0;
  font-size: 12.5px;
  font-weight: 600;
  color: var(--text-primary);
  cursor: pointer;
  text-align: left;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.impact-title-btn:hover {
  color: var(--accent);
  text-decoration: underline;
}

.impact-meta-badges {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
}

.meta-chip {
  font-size: 10.5px;
  padding: 1px 6px;
  border-radius: 4px;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  color: var(--text-secondary);
}

.meta-chip.chip-danger {
  background: #fee2e2;
  border-color: #fca5a5;
  color: #991b1b;
  font-weight: 600;
}

.meta-chip.chip-warn {
  background: #ffedd5;
  border-color: #fdba74;
  color: #9a3412;
  font-weight: 600;
}

.meta-chip.chip-time {
  background: #eff6ff;
  border-color: #93c5fd;
  color: #1d4ed8;
}

.view-jump-row {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
}

.view-jump-pill {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  padding: 2px 7px;
  border-radius: 999px;
  border: 1px solid var(--border);
  background: var(--bg-subtle);
  font-size: 10.5px;
  color: var(--text-secondary);
  cursor: pointer;
}

.view-jump-pill:hover,
.view-jump-pill.is-current {
  border-color: var(--accent);
  color: var(--accent);
  background: #eff6ff;
}

.consistency-bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.metrics-grid {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 6px;
}

.metric-tile {
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  border-radius: 7px;
  padding: 8px 6px;
  text-align: center;
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.metric-tile strong {
  font-size: 15px;
  color: var(--text-primary);
}

.metric-tile span {
  font-size: 10.5px;
  color: var(--text-muted);
}

.metric-tile.metric-warn {
  background: #fef3c7;
  border-color: #fcd34d;
}

.rules-list {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.rule-card {
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--bg-surface);
  overflow: hidden;
}

.rule-card.rule-error {
  border-color: #fca5a5;
}

.rule-card.rule-warning {
  border-color: #fcd34d;
}

.rule-header {
  width: 100%;
  padding: 9px 11px;
  background: var(--bg-subtle);
  border: none;
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  cursor: pointer;
  text-align: left;
}

.rule-title-group {
  display: flex;
  align-items: center;
  gap: 8px;
}

.rule-cat {
  font-size: 10px;
  text-transform: uppercase;
  letter-spacing: 0.04em;
  color: var(--text-muted);
  font-weight: 700;
}

.rule-title {
  font-size: 12.5px;
  font-weight: 700;
  color: var(--text-primary);
}

.rule-badge {
  font-size: 11px;
  font-weight: 600;
  padding: 2px 8px;
  border-radius: 999px;
  white-space: nowrap;
}

.badge-passed {
  background: #dcfce7;
  color: #166534;
}

.badge-warning {
  background: #fef3c7;
  color: #92400e;
}

.badge-error {
  background: #fee2e2;
  color: #991b1b;
}

.rule-summary {
  padding: 7px 11px;
  font-size: 11.5px;
  color: var(--text-secondary);
  border-top: 1px solid var(--border);
}

.findings-list {
  border-top: 1px solid var(--border);
  padding: 8px 11px;
  display: flex;
  flex-direction: column;
  gap: 8px;
  background: #ffffff;
}

.finding-item {
  display: flex;
  flex-direction: column;
  gap: 4px;
  padding-bottom: 8px;
  border-bottom: 1px dashed var(--border);
}

.finding-item:last-child {
  padding-bottom: 0;
  border-bottom: none;
}

.finding-head {
  display: flex;
  align-items: flex-start;
  gap: 6px;
  font-size: 12px;
  color: var(--text-primary);
}

.finding-hint {
  font-size: 11px;
  color: var(--text-muted);
  padding-left: 19px;
}

.finding-actions {
  display: flex;
  gap: 6px;
  padding-left: 19px;
  margin-top: 2px;
}

.ico-pass {
  color: #16a34a;
  flex-shrink: 0;
}

.ico-warn {
  color: #d97706;
  flex-shrink: 0;
}

.ico-err {
  color: #dc2626;
  flex-shrink: 0;
}

.ico-info {
  color: var(--accent);
  flex-shrink: 0;
}

.empty-box {
  padding: 18px 14px;
  text-align: center;
  font-size: 12.5px;
  color: var(--text-muted);
  background: var(--bg-subtle);
  border: 1px dashed var(--border);
  border-radius: 8px;
}

.spin {
  animation: spin 1s linear infinite;
}

@keyframes spin {
  from {
    transform: rotate(0deg);
  }
  to {
    transform: rotate(360deg);
  }
}

.drawer-tab-link {
  text-decoration: none;
}
</style>
