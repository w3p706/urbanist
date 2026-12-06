<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import {
  AlertTriangle,
  ArrowLeft,
  ChevronLeft,
  ChevronRight,
  Cpu,
  ExternalLink,
  PanelLeftClose,
  PanelLeftOpen,
  RotateCcw,
  Save,
  Target,
} from 'lucide-vue-next'
import CapabilityRadarChart, { type RadarDimension } from '@/components/portfolio/CapabilityRadarChart.vue'
import CapabilityLineagePanel from '@/components/portfolio/CapabilityLineagePanel.vue'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import { usePortfolioFilters } from '@/composables/usePortfolioFilters'
import { usePortfolioNavigation } from '@/composables/usePortfolioNavigation'
import { usePortfolioPreferences } from '@/composables/usePortfolioPreferences'
import {
  ALL_CAPABILITY_DECISIONS,
  ALL_CAPABILITY_DIFFERENTIATIONS,
  ALL_CAPABILITY_DOMAIN_ROLES,
  ALL_CAPABILITY_PACE_LAYERS,
  ALL_CAPABILITY_SOURCING_STRATEGIES,
  CAPABILITY_COVERAGE_LABELS,
  CAPABILITY_DECISION_LABELS,
  CAPABILITY_DIFFERENTIATION_LABELS,
  CAPABILITY_DOMAIN_ROLE_LABELS,
  CAPABILITY_PACE_LAYER_LABELS,
  CAPABILITY_SOURCING_LABELS,
  PORTFOLIO_HISTORY_TYPE_LABELS,
  type CapabilityDifferentiation,
  type CapabilityDomainRole,
  type CapabilityPaceLayer,
  type CapabilityPlateauDecision,
  type CapabilityPortfolioItemDto,
  type CapabilitySourcingStrategy,
  type PatchCapabilityPortfolioRequest,
  type PortfolioHistoryEntryDto,
} from '@/types/models'
import { formatPortfolioCurrency } from '@/utils/portfolioCalculator'
import { adjacentElementId } from '@/utils/portfolioFilters'
import { isEditableTarget } from '@/utils/workspaceAreas'
import {
  CAPABILITY_DETAIL_TABS,
  CAPABILITY_DETAIL_TAB_LABELS,
  capabilityDetailLocation,
  portfolioSubpageLocation,
  type CapabilityDetailTab,
} from '@/utils/portfolioRoutes'

const props = defineProps<{
  elementId: string
  tab: CapabilityDetailTab
  embedded?: boolean
}>()

const emit = defineEmits<{
  'open-impact': [elementId: string]
  'show-in-model': [elementId: string]
  'update:tab': [tab: CapabilityDetailTab]
  'open-section': [section: string]
}>()

const workspace = useWorkspaceStore()
const toast = useToastStore()
const router = useRouter()
const filters = usePortfolioFilters()
const nav = usePortfolioNavigation()
const prefs = usePortfolioPreferences()

const activeTab = computed<CapabilityDetailTab>(() => props.tab)
const item = computed<CapabilityPortfolioItemDto | null>(() =>
  workspace.getCapabilityItemForElement(props.elementId),
)
const currencyCode = computed(() => workspace.portfolioConfig?.currencyCode ?? 'CHF')

const canEditMaster = computed(() => Boolean(item.value?.canEdit))
const canEditDecisions = computed(() =>
  Boolean(item.value && workspace.canEditPackage(item.value.packageId)),
)

// ─── Tab 1: Assessment & Maturity drafts ──────────────────────────────────────
const domainRoleDraft = ref<CapabilityDomainRole | ''>('')
const differentiationDraft = ref<CapabilityDifferentiation | ''>('')
const paceLayerDraft = ref<CapabilityPaceLayer | ''>('')
const sourcingDraft = ref<CapabilitySourcingStrategy | ''>('')
const importanceDraft = ref<number | null>(null)

const processCurDraft = ref<number | null>(null)
const processTgtDraft = ref<number | null>(null)
const dataCurDraft = ref<number | null>(null)
const dataTgtDraft = ref<number | null>(null)
const skillsCurDraft = ref<number | null>(null)
const skillsTgtDraft = ref<number | null>(null)
const autoCurDraft = ref<number | null>(null)
const autoTgtDraft = ref<number | null>(null)
const measCurDraft = ref<number | null>(null)
const measTgtDraft = ref<number | null>(null)
const techOverrideDraft = ref<number | null>(null)
const techTgtDraft = ref<number | null>(null)

const assessmentDirty = ref(false)
const savingAssessment = ref(false)
const noteDraft = ref('')

function syncAssessmentDrafts(src: CapabilityPortfolioItemDto | null) {
  if (!src) return
  domainRoleDraft.value = src.domainRole ?? ''
  differentiationDraft.value = src.differentiation ?? ''
  paceLayerDraft.value = src.paceLayer ?? ''
  sourcingDraft.value = src.sourcingStrategy ?? ''
  importanceDraft.value = src.strategicImportance ?? null
  processCurDraft.value = src.processMaturity ?? null
  processTgtDraft.value = src.targetProcessMaturity ?? null
  dataCurDraft.value = src.dataQualityMaturity ?? null
  dataTgtDraft.value = src.targetDataQualityMaturity ?? null
  skillsCurDraft.value = src.skillsPeopleMaturity ?? null
  skillsTgtDraft.value = src.targetSkillsPeopleMaturity ?? null
  autoCurDraft.value = src.automationMaturity ?? null
  autoTgtDraft.value = src.targetAutomationMaturity ?? null
  measCurDraft.value = src.measurabilityMaturity ?? null
  measTgtDraft.value = src.targetMeasurabilityMaturity ?? null
  techOverrideDraft.value = src.technologyMaturityOverride ?? null
  techTgtDraft.value = src.targetTechnologyMaturity ?? null
  assessmentDirty.value = false
}

// ─── Tab 3: Plateau decisions drafts ──────────────────────────────────────────
interface DecisionDraft {
  decision: CapabilityPlateauDecision | ''
  rationale: string
}
const decisionDrafts = ref<Record<string, DecisionDraft>>({})
const decisionsDirty = ref(false)
const savingDecisions = ref(false)

function syncDecisionDrafts(src: CapabilityPortfolioItemDto | null) {
  const next: Record<string, DecisionDraft> = {}
  for (const p of workspace.portfolioPlateaus) {
    const existing = src?.plateauDecisions.find((d) => d.plateauElementId === p.elementId)
    next[p.elementId] = {
      decision: existing?.decision ?? '',
      rationale: existing?.rationale ?? '',
    }
  }
  decisionDrafts.value = next
  decisionsDirty.value = false
}

watch(
  item,
  (val) => {
    if (val) {
      if (!assessmentDirty.value) syncAssessmentDrafts(val)
      if (!decisionsDirty.value) syncDecisionDrafts(val)
    }
  },
  { immediate: true },
)

watch(
  () => workspace.portfolioPlateaus,
  () => {
    if (item.value && !decisionsDirty.value) syncDecisionDrafts(item.value)
  },
)

const radarDimensions = computed<RadarDimension[]>(() => [
  {
    key: 'process',
    label: 'Prozessreife',
    current: processCurDraft.value,
    target: processTgtDraft.value,
  },
  {
    key: 'data',
    label: 'Datenreife',
    current: dataCurDraft.value,
    target: dataTgtDraft.value,
  },
  {
    key: 'skills',
    label: 'Skills & Team',
    current: skillsCurDraft.value,
    target: skillsTgtDraft.value,
  },
  {
    key: 'automation',
    label: 'Automatisierung',
    current: autoCurDraft.value,
    target: autoTgtDraft.value,
  },
  {
    key: 'measurability',
    label: 'Messbarkeit',
    current: measCurDraft.value,
    target: measTgtDraft.value,
  },
  {
    key: 'technology',
    label: 'Tech-Gesundheit',
    current: techOverrideDraft.value ?? item.value?.derivedTechnologyHealth ?? null,
    target: techTgtDraft.value,
  },
])

function buildAssessmentPatch(): PatchCapabilityPortfolioRequest {
  return {
    domainRole: domainRoleDraft.value || null,
    differentiation: differentiationDraft.value || null,
    paceLayer: paceLayerDraft.value || null,
    sourcingStrategy: sourcingDraft.value || null,
    strategicImportance: importanceDraft.value,
    processMaturity: processCurDraft.value,
    targetProcessMaturity: processTgtDraft.value,
    dataQualityMaturity: dataCurDraft.value,
    targetDataQualityMaturity: dataTgtDraft.value,
    skillsPeopleMaturity: skillsCurDraft.value,
    targetSkillsPeopleMaturity: skillsTgtDraft.value,
    automationMaturity: autoCurDraft.value,
    targetAutomationMaturity: autoTgtDraft.value,
    measurabilityMaturity: measCurDraft.value,
    targetMeasurabilityMaturity: measTgtDraft.value,
    technologyMaturityOverride: techOverrideDraft.value,
    targetTechnologyMaturity: techTgtDraft.value,
    justification: noteDraft.value.trim() || null,
  }
}

async function saveAssessment(): Promise<boolean> {
  if (!item.value || !canEditMaster.value || savingAssessment.value) return false
  savingAssessment.value = true
  try {
    const updated = await workspace.patchCapabilityPortfolio(item.value.elementId, buildAssessmentPatch())
    syncAssessmentDrafts(updated)
    noteDraft.value = ''
    toast.success(`Bewertung von „${updated.title}“ gespeichert.`)
    return true
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Capability-Bewertung konnte nicht gespeichert werden.')
    return false
  } finally {
    savingAssessment.value = false
  }
}

async function saveDecisions(): Promise<boolean> {
  if (!item.value || !canEditDecisions.value || savingDecisions.value) return false
  savingDecisions.value = true
  try {
    const src = item.value
    for (const p of workspace.portfolioPlateaus) {
      const draft = decisionDrafts.value[p.elementId]
      if (!draft) continue
      const existing = src.plateauDecisions.find((d) => d.plateauElementId === p.elementId)
      const prevDec = existing?.decision ?? ''
      const prevRat = existing?.rationale ?? ''
      if (draft.decision !== prevDec || draft.rationale.trim() !== prevRat) {
        await workspace.setCapabilityPlateauDecision(src.elementId, p.elementId, {
          decision: draft.decision ? (draft.decision as CapabilityPlateauDecision) : null,
          rationale: draft.rationale.trim(),
          justification: noteDraft.value.trim() || null,
        })
      }
    }
    syncDecisionDrafts(workspace.getCapabilityItemForElement(src.elementId))
    noteDraft.value = ''
    toast.success(`Steuerungsentscheide von „${src.title}“ gespeichert.`)
    return true
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Steuerungsentscheide konnten nicht gespeichert werden.')
    return false
  } finally {
    savingDecisions.value = false
  }
}

// ─── Tab 4: History ───────────────────────────────────────────────────────────
const historyEntries = ref<PortfolioHistoryEntryDto[]>([])
const historyLoading = ref(false)

async function loadHistory() {
  if (!item.value) return
  historyLoading.value = true
  try {
    historyEntries.value = await workspace.loadPortfolioHistory({
      elementId: item.value.elementId,
      limit: 80,
    })
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Historie konnte nicht geladen werden.')
  } finally {
    historyLoading.value = false
  }
}

watch(
  () => [activeTab.value, props.elementId] as const,
  ([t]) => {
    if (t === 'history') void loadHistory()
  },
  { immediate: true },
)

// ─── Short list, prev/next & unsaved guard ────────────────────────────────────
const orderedIds = computed(() => filters.filteredCapabilities.value.map((c) => c.elementId))
const prevId = computed(() => adjacentElementId(orderedIds.value, props.elementId, 'prev'))
const nextId = computed(() => adjacentElementId(orderedIds.value, props.elementId, 'next'))

const dirtyTabs = computed<Record<CapabilityDetailTab, boolean>>(() => ({
  assessment: assessmentDirty.value,
  lineage: false,
  target: decisionsDirty.value,
  history: false,
}))
const hasUnsaved = computed(() => assessmentDirty.value || decisionsDirty.value)

function discardAll() {
  syncAssessmentDrafts(item.value)
  syncDecisionDrafts(item.value)
  noteDraft.value = ''
}

async function saveAllDirty(): Promise<boolean> {
  if (assessmentDirty.value && !(await saveAssessment())) return false
  if (decisionsDirty.value && !(await saveDecisions())) return false
  return true
}

defineExpose({ hasUnsaved, dirtyTabs, saveAllDirty, discardAll })

function goToList() {
  if (hasUnsaved.value && !window.confirm('Ungespeicherte Änderungen verwerfen und zur Liste zurückkehren?')) {
    return
  }
  discardAll()
  void router.push(portfolioSubpageLocation(nav.projectId.value, 'capabilities', nav.filterQuery.value))
}

function goToCapability(targetId: string) {
  if (hasUnsaved.value && !window.confirm('Ungespeicherte Änderungen verwerfen und zur nächsten Capability wechseln?')) {
    return
  }
  discardAll()
  nav.replaceCapability(targetId, activeTab.value)
}

function switchTab(t: CapabilityDetailTab) {
  if (props.embedded) {
    emit('update:tab', t)
    return
  }
  void router.replace(capabilityDetailLocation(nav.projectId.value, props.elementId, t, nav.filterQuery.value))
}

function onKeydown(event: KeyboardEvent) {
  if (props.embedded || isEditableTarget(event.target)) return
  if (event.altKey && event.key === 'ArrowLeft' && prevId.value) {
    event.preventDefault()
    goToCapability(prevId.value)
  } else if (event.altKey && event.key === 'ArrowRight' && nextId.value) {
    event.preventDefault()
    goToCapability(nextId.value)
  }
}

onMounted(() => {
  window.addEventListener('keydown', onKeydown)
  if (!props.embedded) workspace.selectElement(props.elementId, null)
})
onBeforeUnmount(() => {
  window.removeEventListener('keydown', onKeydown)
})

const scaleValues = [1, 2, 3, 4, 5] as const

const scaleRows = computed(() => [
  { key: 'process', label: 'Prozessreife', cur: processCurDraft, tgt: processTgtDraft },
  { key: 'data', label: 'Datenreife', cur: dataCurDraft, tgt: dataTgtDraft },
  { key: 'skills', label: 'Skills & Organisation', cur: skillsCurDraft, tgt: skillsTgtDraft },
  { key: 'automation', label: 'Automatisierung & Produkt', cur: autoCurDraft, tgt: autoTgtDraft },
  { key: 'measurability', label: 'Steuerung & Messbarkeit', cur: measCurDraft, tgt: measTgtDraft },
])

function formatDateTime(iso: string): string {
  try {
    return new Date(iso).toLocaleString('de-CH', { dateStyle: 'short', timeStyle: 'short' })
  } catch {
    return iso
  }
}
</script>

<template>
  <div class="cap-detail" :class="{ 'is-embedded': embedded }">
    <!-- Short list sidebar (PF-40) -->
    <aside v-if="!embedded && !prefs.detailListCollapsed" class="short-sidebar">
      <div class="short-head">
        <span>Capabilities ({{ filters.filteredCapabilities.value.length }})</span>
        <button type="button" class="icon-btn" title="Kurzliste einklappen" @click="prefs.detailListCollapsed = true">
          <PanelLeftClose :size="15" />
        </button>
      </div>
      <div class="short-list">
        <button
          v-for="c in filters.filteredCapabilities.value"
          :key="c.elementId"
          type="button"
          class="short-item"
          :class="{ active: c.elementId === elementId }"
          @click="goToCapability(c.elementId)"
        >
          <span class="short-level">L{{ c.level }}</span>
          <span class="short-title">{{ c.title }}</span>
          <span class="short-count">{{ c.activeApplicationCount }}</span>
        </button>
      </div>
    </aside>

    <div class="detail-main">
      <!-- Page header -->
      <header v-if="!embedded" class="detail-header">
        <div class="detail-header-left">
          <button
            v-if="prefs.detailListCollapsed"
            type="button"
            class="btn btn-secondary btn-sm"
            title="Kurzliste einblenden"
            @click="prefs.detailListCollapsed = false"
          >
            <PanelLeftOpen :size="14" />
          </button>
          <button type="button" class="btn btn-secondary btn-sm" @click="goToList">
            <ArrowLeft :size="14" /> Liste
          </button>
          <div v-if="item" class="title-block">
            <div class="title-row">
              <span class="level-badge">L{{ item.level }}</span>
              <h1>{{ item.title }}</h1>
              <span v-if="item.isCatalogReference" class="catalog-badge" title="Aus Mandantenkatalog übernommen">
                Katalog ({{ item.catalogPublisher || 'Shared Core' }})
              </span>
            </div>
            <div class="meta-row">
              <span>{{ item.packagePath || '–' }}</span>
              <span v-if="item.effectiveDomainRole">· {{ CAPABILITY_DOMAIN_ROLE_LABELS[item.effectiveDomainRole] }}</span>
              <span>· {{ CAPABILITY_COVERAGE_LABELS[item.coverageStatus] }}</span>
              <span v-if="item.rollupAnnualCost !== null && item.rollupAnnualCost !== undefined">
                · {{ formatPortfolioCurrency(item.rollupAnnualCost, currencyCode) }} / J
              </span>
              <span v-if="item.ownerDisplayName">· Owner: {{ item.ownerDisplayName }}</span>
            </div>
          </div>
        </div>

        <div class="detail-header-right">
          <button
            type="button"
            class="btn btn-secondary btn-sm"
            :disabled="!prevId"
            title="Vorherige Capability (Alt+←)"
            @click="prevId && goToCapability(prevId)"
          >
            <ChevronLeft :size="14" />
          </button>
          <button
            type="button"
            class="btn btn-secondary btn-sm"
            :disabled="!nextId"
            title="Nächste Capability (Alt+→)"
            @click="nextId && goToCapability(nextId)"
          >
            <ChevronRight :size="14" />
          </button>
          <button
            v-if="item"
            type="button"
            class="btn btn-secondary btn-sm"
            @click="emit('open-impact', item.elementId)"
          >
            Auswirkung
          </button>
          <button
            v-if="item"
            type="button"
            class="btn btn-secondary btn-sm"
            @click="emit('show-in-model', item.elementId)"
          >
            <ExternalLink :size="13" /> Im Modell
          </button>
        </div>
      </header>

      <!-- Tab bar -->
      <nav v-if="!embedded" class="detail-tabs" aria-label="Reiter der Capability-Details">
        <button
          v-for="t in CAPABILITY_DETAIL_TABS"
          :key="t"
          type="button"
          class="detail-tab"
          :class="{ active: activeTab === t }"
          @click="switchTab(t)"
        >
          {{ CAPABILITY_DETAIL_TAB_LABELS[t] }}
          <span v-if="dirtyTabs[t]" class="dirty-dot" title="Ungespeicherte Änderungen" />
        </button>
      </nav>

      <div v-if="!item" class="empty-detail">
        Capability wird geladen oder ist im Workspace nicht vorhanden.
      </div>

      <div v-else class="detail-scroll">
        <!-- Guardrail Banner -->
        <div v-if="item.hasHowNamingWarning && item.howNamingHint" class="guardrail-banner">
          <AlertTriangle :size="15" />
          <div>
            <strong>Hinweis zur Benennung („What, never how“):</strong>
            {{ item.howNamingHint }}
          </div>
        </div>

        <div v-if="item.isCatalogReference && activeTab === 'assessment'" class="catalog-readonly-banner">
          Diese Capability stammt aus dem Mandantenkatalog ({{ item.catalogPublisher || 'Shared Core' }}).
          Domänengruppe, Differenzierung und Reifegrad werden zentral gepflegt; lokale Zielbild-Entscheide kannst du im Reiter
          „Zielbild &amp; Steuerung“ festhalten.
        </div>

        <!-- TAB 1: Bewertung & Reifegrad -->
        <div v-if="activeTab === 'assessment'" class="tab-content">
          <div class="assessment-grid">
            <!-- Left: Radar + KPI Summary -->
            <section class="card radar-card">
              <div class="card-head">
                <h2>Reifegrad-Radar (Ist vs. Soll)</h2>
                <div class="kpi-pills">
                  <span class="kpi-pill">
                    Ist: <strong>{{ item.currentMaturity !== null && item.currentMaturity !== undefined ? item.currentMaturity.toFixed(1) : '–' }}</strong>
                  </span>
                  <span class="kpi-pill">
                    Soll: <strong>{{ item.targetMaturity !== null && item.targetMaturity !== undefined ? item.targetMaturity.toFixed(1) : '–' }}</strong>
                  </span>
                  <span v-if="item.maturityGap !== null && item.maturityGap !== undefined" class="kpi-pill gap">
                    Lücke: <strong>{{ item.maturityGap > 0 ? `+${item.maturityGap.toFixed(1)}` : item.maturityGap.toFixed(1) }}</strong>
                  </span>
                </div>
              </div>
              <CapabilityRadarChart :dimensions="radarDimensions" />

              <!-- Derived Technology Health Box -->
              <div class="tech-health-box">
                <div class="tech-health-head">
                  <span class="tech-health-title"><Cpu :size="14" /> Technologie-Gesundheit (6. Dimension)</span>
                  <strong class="tech-health-score">
                    {{
                      (techOverrideDraft ?? item.derivedTechnologyHealth) !== null &&
                      (techOverrideDraft ?? item.derivedTechnologyHealth) !== undefined
                        ? (techOverrideDraft ?? item.derivedTechnologyHealth)!.toFixed(1)
                        : '–'
                    }} / 5,0
                  </strong>
                </div>
                <p class="tech-health-sub">
                  <template v-if="item.derivedTechnologyHealth !== null && item.derivedTechnologyHealth !== undefined">
                    Automatisch aus {{ item.activeApplicationCount }} realisierenden Applikation(en) abgeleitet:
                    <strong>{{ item.derivedTechnologyHealth.toFixed(1) }}</strong>.
                  </template>
                  <template v-else>
                    Keine aktiven realisierenden Applikationen vorhanden (noch kein abgeleiteter Wert).
                  </template>
                </p>
                <ul v-if="item.technologyHealthFactors.length > 0" class="tech-factors">
                  <li v-for="(f, idx) in item.technologyHealthFactors" :key="`${f.elementId}-${idx}`">
                    <AlertTriangle :size="12" />
                    <span><strong>{{ f.title }}:</strong> {{ f.reason }}</span>
                  </li>
                </ul>
                <div class="tech-override-row">
                  <label>
                    <span>Manuelles Override</span>
                    <select
                      :value="techOverrideDraft ?? ''"
                      :disabled="!canEditMaster"
                      @change="
                        techOverrideDraft = ($event.target as HTMLSelectElement).value
                          ? Number(($event.target as HTMLSelectElement).value)
                          : null;
                        assessmentDirty = true
                      "
                    >
                      <option value="">Automatisch ({{ item.derivedTechnologyHealth?.toFixed(1) ?? '–' }})</option>
                      <option v-for="n in scaleValues" :key="n" :value="n">{{ n }} / 5</option>
                    </select>
                  </label>
                  <label>
                    <span>Soll-Zielwert</span>
                    <select
                      :value="techTgtDraft ?? ''"
                      :disabled="!canEditMaster"
                      @change="
                        techTgtDraft = ($event.target as HTMLSelectElement).value
                          ? Number(($event.target as HTMLSelectElement).value)
                          : null;
                        assessmentDirty = true
                      "
                    >
                      <option value="">–</option>
                      <option v-for="n in scaleValues" :key="n" :value="n">{{ n }} / 5</option>
                    </select>
                  </label>
                </div>
              </div>
            </section>

            <!-- Right: Classification & 5 Dimensions -->
            <div class="right-col">
              <section class="card">
                <h2>Strategische Einordnung &amp; Sourcing</h2>
                <div class="form-grid">
                  <label class="field">
                    <span>Domänengruppe</span>
                    <select
                      v-model="domainRoleDraft"
                      :disabled="!canEditMaster"
                      @change="assessmentDirty = true"
                    >
                      <option value="">
                        {{
                          item.level > 1 && item.effectiveDomainRole
                            ? `Geerbt (${CAPABILITY_DOMAIN_ROLE_LABELS[item.effectiveDomainRole]})`
                            : 'Nicht zugeordnet'
                        }}
                      </option>
                      <option v-for="r in ALL_CAPABILITY_DOMAIN_ROLES" :key="r" :value="r">
                        {{ CAPABILITY_DOMAIN_ROLE_LABELS[r] }}
                      </option>
                    </select>
                  </label>

                  <label class="field">
                    <span>Strategische Wichtigkeit (1–5)</span>
                    <select
                      :value="importanceDraft ?? ''"
                      :disabled="!canEditMaster"
                      @change="
                        importanceDraft = ($event.target as HTMLSelectElement).value
                          ? Number(($event.target as HTMLSelectElement).value)
                          : null;
                        assessmentDirty = true
                      "
                    >
                      <option value="">Nicht bewertet</option>
                      <option v-for="n in scaleValues" :key="n" :value="n">{{ n }} / 5</option>
                    </select>
                  </label>

                  <label class="field">
                    <span>Differenzierung</span>
                    <select
                      v-model="differentiationDraft"
                      :disabled="!canEditMaster"
                      @change="assessmentDirty = true"
                    >
                      <option value="">Nicht festgelegt</option>
                      <option v-for="d in ALL_CAPABILITY_DIFFERENTIATIONS" :key="d" :value="d">
                        {{ CAPABILITY_DIFFERENTIATION_LABELS[d] }}
                      </option>
                    </select>
                  </label>

                  <label class="field">
                    <span>Pace Layer (Three-Speed)</span>
                    <select
                      v-model="paceLayerDraft"
                      :disabled="!canEditMaster"
                      @change="assessmentDirty = true"
                    >
                      <option value="">Nicht festgelegt</option>
                      <option v-for="p in ALL_CAPABILITY_PACE_LAYERS" :key="p" :value="p">
                        {{ CAPABILITY_PACE_LAYER_LABELS[p] }}
                      </option>
                    </select>
                  </label>

                  <label class="field">
                    <span>Sourcing-Ausrichtung</span>
                    <select
                      v-model="sourcingDraft"
                      :disabled="!canEditMaster"
                      @change="assessmentDirty = true"
                    >
                      <option value="">Nicht festgelegt</option>
                      <option v-for="s in ALL_CAPABILITY_SOURCING_STRATEGIES" :key="s" :value="s">
                        {{ CAPABILITY_SOURCING_LABELS[s] }}
                      </option>
                    </select>
                  </label>
                </div>
              </section>

              <section class="card">
                <h2>Fachliche Reifegrad-Dimensionen (Ist &amp; Soll)</h2>
                <div class="maturity-table">
                  <div class="maturity-head">
                    <span>Dimension</span>
                    <span>Ist (1–5)</span>
                    <span>Soll (1–5)</span>
                  </div>
                  <div v-for="row in scaleRows" :key="row.key" class="maturity-row">
                    <span class="dim-label">{{ row.label }}</span>
                    <div class="scale-pills">
                      <button
                        v-for="n in scaleValues"
                        :key="n"
                        type="button"
                        class="scale-pill"
                        :class="{ active: row.cur.value === n }"
                        :disabled="!canEditMaster"
                        @click="
                          row.cur.value = row.cur.value === n ? null : n;
                          assessmentDirty = true
                        "
                      >
                        {{ n }}
                      </button>
                    </div>
                    <div class="scale-pills">
                      <button
                        v-for="n in scaleValues"
                        :key="n"
                        type="button"
                        class="scale-pill target"
                        :class="{ active: row.tgt.value === n }"
                        :disabled="!canEditMaster"
                        @click="
                          row.tgt.value = row.tgt.value === n ? null : n;
                          assessmentDirty = true
                        "
                      >
                        {{ n }}
                      </button>
                    </div>
                  </div>
                </div>
              </section>
            </div>
          </div>

          <footer v-if="canEditMaster && !embedded" class="save-bar">
            <input
              v-model="noteDraft"
              type="text"
              class="note-input"
              placeholder="Optionale Änderungsnotiz für die Historie …"
              maxlength="2000"
            />
            <button
              type="button"
              class="btn btn-secondary btn-sm"
              :disabled="!assessmentDirty || savingAssessment"
              @click="syncAssessmentDrafts(item)"
            >
              <RotateCcw :size="13" /> Verwerfen
            </button>
            <button
              type="button"
              class="btn btn-primary btn-sm"
              :disabled="!assessmentDirty || savingAssessment"
              @click="saveAssessment"
            >
              <Save :size="13" /> {{ savingAssessment ? 'Wird gespeichert …' : 'Speichern' }}
            </button>
          </footer>
        </div>

        <!-- TAB 2: Wirkungskette -->
        <div v-else-if="activeTab === 'lineage'" class="tab-content">
          <CapabilityLineagePanel
            :item="item"
            @open-capability="goToCapability"
            @show-in-model="emit('show-in-model', $event)"
          />
        </div>

        <!-- TAB 3: Zielbild & Steuerung -->
        <div v-else-if="activeTab === 'target'" class="tab-content">
          <section class="card">
            <div class="card-head">
              <h2><Target :size="15" /> 4-Fragen-Steuerungsentscheid je Zielbild-Plateau</h2>
            </div>
            <p class="card-sub">
              Ordne jede Capability für das jeweilige Plateau explizit ein: <strong>Start</strong> (neu aufbauen),
              <strong>Improve</strong> (gezielt investieren), <strong>Keep</strong> (schützen / halten) oder
              <strong>Stop</strong> (auslaufen lassen / outsourcen).
            </p>

            <div v-if="workspace.portfolioPlateaus.length === 0" class="empty-inline">
              Im Workspace sind noch keine Elemente vom Typ <strong>ArchiMate Plateau</strong> vorhanden.
            </div>
            <div v-else class="decision-list">
              <div
                v-for="plateau in workspace.portfolioPlateaus"
                :key="plateau.elementId"
                class="decision-row"
                :class="{ 'is-active-plateau': workspace.portfolioConfig?.activePlateauElementId === plateau.elementId }"
              >
                <div class="decision-plateau">
                  <strong>{{ plateau.title }}</strong>
                  <span
                    v-if="workspace.portfolioConfig?.activePlateauElementId === plateau.elementId"
                    class="active-plateau-tag"
                  >
                    Aktives Zielbild
                  </span>
                </div>
                <div class="decision-buttons">
                  <button
                    v-for="dec in ALL_CAPABILITY_DECISIONS"
                    :key="dec"
                    type="button"
                    class="dec-btn"
                    :class="[`dec-${dec.toLowerCase()}`, { active: decisionDrafts[plateau.elementId]?.decision === dec }]"
                    :disabled="!canEditDecisions"
                    @click="
                      decisionDrafts[plateau.elementId].decision =
                        decisionDrafts[plateau.elementId].decision === dec ? '' : dec;
                      decisionsDirty = true
                    "
                  >
                    {{ CAPABILITY_DECISION_LABELS[dec] }}
                  </button>
                </div>
                <input
                  v-model="decisionDrafts[plateau.elementId].rationale"
                  type="text"
                  class="rationale-input"
                  placeholder="Begründung / Stossrichtung …"
                  maxlength="2000"
                  :disabled="!canEditDecisions"
                  @input="decisionsDirty = true"
                />
              </div>
            </div>
          </section>

          <section v-if="item.workPackagesAndGaps.length > 0" class="card">
            <h2>Verknüpfte Work Packages &amp; Gaps</h2>
            <div class="wp-list">
              <button
                v-for="wp in item.workPackagesAndGaps"
                :key="wp.elementId"
                type="button"
                class="wp-chip"
                @click="workspace.selectElement(wp.elementId, null)"
              >
                <span>{{ wp.elementType === 'ArchiMate_Gap' ? 'Gap' : 'Work Package' }}</span>
                <strong>{{ wp.title }}</strong>
              </button>
            </div>
          </section>

          <footer v-if="canEditDecisions && !embedded && workspace.portfolioPlateaus.length > 0" class="save-bar">
            <input
              v-model="noteDraft"
              type="text"
              class="note-input"
              placeholder="Optionale Änderungsnotiz für die Historie …"
              maxlength="2000"
            />
            <button
              type="button"
              class="btn btn-secondary btn-sm"
              :disabled="!decisionsDirty || savingDecisions"
              @click="syncDecisionDrafts(item)"
            >
              <RotateCcw :size="13" /> Verwerfen
            </button>
            <button
              type="button"
              class="btn btn-primary btn-sm"
              :disabled="!decisionsDirty || savingDecisions"
              @click="saveDecisions"
            >
              <Save :size="13" /> {{ savingDecisions ? 'Wird gespeichert …' : 'Speichern' }}
            </button>
          </footer>
        </div>

        <!-- TAB 4: Historie -->
        <div v-else class="tab-content">
          <section class="card">
            <h2>Änderungshistorie</h2>
            <div v-if="historyLoading" class="empty-inline">Historie wird geladen …</div>
            <div v-else-if="historyEntries.length === 0" class="empty-inline">Noch keine Einträge für diese Capability.</div>
            <ul v-else class="history-list">
              <li v-for="entry in historyEntries" :key="entry.id" class="history-item">
                <div class="history-top">
                  <span class="history-badge">
                    {{ PORTFOLIO_HISTORY_TYPE_LABELS[entry.changeType] || entry.changeType }}
                  </span>
                  <span class="history-meta">
                    {{ entry.changedByDisplayName }} · {{ formatDateTime(entry.changedAt) }}
                  </span>
                </div>
                <div class="history-summary">{{ entry.summary }}</div>
                <div v-if="entry.justification" class="history-note">Begründung: {{ entry.justification }}</div>
              </li>
            </ul>
          </section>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.cap-detail {
  flex: 1;
  min-height: 0;
  display: flex;
  background: var(--bg-app);
}

.short-sidebar {
  width: 240px;
  flex-shrink: 0;
  border-right: 1px solid var(--border);
  background: var(--bg-surface);
  display: flex;
  flex-direction: column;
  min-height: 0;
}

.short-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 10px 12px;
  border-bottom: 1px solid var(--border);
  font-size: 12px;
  font-weight: 600;
  color: var(--text-secondary);
}

.short-list {
  flex: 1;
  overflow-y: auto;
  padding: 6px;
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.short-item {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 6px 8px;
  border: none;
  border-radius: var(--radius-sm);
  background: transparent;
  color: var(--text-primary);
  font-size: 12.5px;
  text-align: left;
  cursor: pointer;
}

.short-item:hover {
  background: var(--bg-hover);
}

.short-item.active {
  background: var(--accent-soft, rgba(59, 130, 246, 0.12));
  color: var(--accent);
  font-weight: 600;
}

.short-level {
  font-size: 10px;
  font-weight: 700;
  padding: 1px 4px;
  border-radius: 4px;
  background: var(--bg-app);
  border: 1px solid var(--border);
  color: var(--text-secondary);
}

.short-title {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.short-count {
  font-size: 11px;
  color: var(--text-muted);
}

.detail-main {
  flex: 1;
  min-width: 0;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

.detail-header {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 10px 16px;
  padding: 12px 20px;
  background: var(--bg-surface);
  border-bottom: 1px solid var(--border);
}

.detail-header-left {
  display: flex;
  align-items: center;
  gap: 10px;
  min-width: 0;
}

.detail-header-right {
  display: flex;
  align-items: center;
  gap: 6px;
}

.title-block {
  min-width: 0;
}

.title-row {
  display: flex;
  align-items: center;
  gap: 8px;
}

.title-row h1 {
  margin: 0;
  font-size: 16px;
  font-weight: 700;
  color: var(--text-primary);
}

.level-badge {
  font-size: 11px;
  font-weight: 700;
  padding: 2px 6px;
  border-radius: 5px;
  background: var(--accent);
  color: #ffffff;
}

.catalog-badge {
  font-size: 11px;
  font-weight: 600;
  padding: 2px 7px;
  border-radius: 999px;
  background: #e5eef9;
  color: #244b78;
}

.meta-row {
  font-size: 12px;
  color: var(--text-secondary);
  margin-top: 2px;
}

.detail-tabs {
  display: flex;
  gap: 4px;
  padding: 0 20px;
  background: var(--bg-surface);
  border-bottom: 1px solid var(--border);
}

.detail-tab {
  position: relative;
  display: inline-flex;
  align-items: center;
  gap: 6px;
  padding: 10px 12px;
  border: none;
  border-bottom: 2px solid transparent;
  background: none;
  font-size: 13px;
  font-weight: 500;
  color: var(--text-secondary);
  cursor: pointer;
}

.detail-tab.active {
  color: var(--accent);
  border-bottom-color: var(--accent);
  font-weight: 600;
}

.dirty-dot {
  width: 6px;
  height: 6px;
  border-radius: 999px;
  background: var(--accent);
}

.detail-scroll {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  padding: 16px 20px 28px;
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.cap-detail.is-embedded .detail-scroll {
  padding: 4px 0 8px;
}

.guardrail-banner,
.catalog-readonly-banner {
  display: flex;
  align-items: flex-start;
  gap: 8px;
  padding: 10px 12px;
  border-radius: var(--radius-md);
  font-size: 12.5px;
}

.guardrail-banner {
  background: #fff3db;
  border: 1px solid #e0a944;
  color: #6b4108;
}

.catalog-readonly-banner {
  background: #e5eef9;
  border: 1px solid #96b8de;
  color: #1f4978;
}

.tab-content {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.assessment-grid {
  display: grid;
  grid-template-columns: minmax(320px, 420px) 1fr;
  gap: 16px;
  align-items: start;
}

@media (max-width: 980px) {
  .assessment-grid {
    grid-template-columns: 1fr;
  }
}

.right-col {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.card {
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  padding: 16px;
}

.card h2 {
  margin: 0 0 10px;
  font-size: 14px;
  font-weight: 650;
  color: var(--text-primary);
  display: flex;
  align-items: center;
  gap: 6px;
}

.card-head {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  margin-bottom: 10px;
}

.card-head h2 {
  margin: 0;
}

.card-sub {
  margin: 0 0 12px;
  font-size: 12.5px;
  color: var(--text-secondary);
}

.kpi-pills {
  display: flex;
  gap: 6px;
}

.kpi-pill {
  font-size: 11.5px;
  padding: 2px 8px;
  border-radius: 999px;
  background: var(--bg-app);
  border: 1px solid var(--border);
  color: var(--text-secondary);
}

.kpi-pill.gap {
  background: #fff3db;
  border-color: #d89b32;
  color: #7d4c0c;
}

.tech-health-box {
  margin-top: 12px;
  padding: 10px 12px;
  border-radius: var(--radius-sm);
  background: var(--bg-app);
  border: 1px solid var(--border);
}

.tech-health-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  font-size: 12.5px;
}

.tech-health-title {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  font-weight: 600;
}

.tech-health-sub {
  margin: 4px 0 8px;
  font-size: 12px;
  color: var(--text-secondary);
}

.tech-factors {
  margin: 0 0 8px;
  padding: 0;
  list-style: none;
  display: flex;
  flex-direction: column;
  gap: 4px;
  font-size: 11.5px;
  color: #8f2622;
}

.tech-factors li {
  display: flex;
  align-items: center;
  gap: 5px;
}

.tech-override-row {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 8px;
}

.tech-override-row label,
.field {
  display: flex;
  flex-direction: column;
  gap: 4px;
  font-size: 12px;
  color: var(--text-secondary);
}

.tech-override-row select,
.field select,
.rationale-input,
.note-input {
  padding: 6px 8px;
  border: 1px solid var(--border);
  border-radius: var(--radius-sm);
  background: var(--bg-surface);
  color: var(--text-primary);
  font-size: 12.5px;
}

.form-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(190px, 1fr));
  gap: 10px;
}

.maturity-table {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.maturity-head,
.maturity-row {
  display: grid;
  grid-template-columns: minmax(150px, 1fr) auto auto;
  gap: 12px;
  align-items: center;
}

.maturity-head {
  font-size: 11.5px;
  font-weight: 600;
  color: var(--text-secondary);
  padding-bottom: 4px;
  border-bottom: 1px solid var(--border);
}

.dim-label {
  font-size: 12.5px;
  font-weight: 500;
}

.scale-pills {
  display: inline-flex;
  gap: 3px;
}

.scale-pill {
  width: 26px;
  height: 26px;
  border-radius: 5px;
  border: 1px solid var(--border);
  background: var(--bg-app);
  color: var(--text-secondary);
  font-size: 12px;
  font-weight: 600;
  cursor: pointer;
}

.scale-pill.active {
  background: var(--accent);
  border-color: var(--accent);
  color: #ffffff;
}

.scale-pill.target.active {
  background: #0284c7;
  border-color: #0284c7;
  color: #ffffff;
}

.scale-pill:disabled {
  opacity: 0.6;
  cursor: default;
}

.decision-list {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.decision-row {
  border: 1px solid var(--border);
  border-radius: var(--radius-sm);
  padding: 10px 12px;
  background: var(--bg-app);
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.decision-row.is-active-plateau {
  border-color: var(--accent);
}

.decision-plateau {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: 13px;
}

.active-plateau-tag {
  font-size: 10.5px;
  font-weight: 600;
  padding: 1px 7px;
  border-radius: 999px;
  background: var(--accent);
  color: #ffffff;
}

.decision-buttons {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}

.dec-btn {
  padding: 5px 10px;
  border-radius: var(--radius-sm);
  border: 1px solid var(--border);
  background: var(--bg-surface);
  font-size: 12px;
  font-weight: 500;
  cursor: pointer;
}

.dec-btn.dec-start.active {
  background: #e4f2e9;
  border-color: #26764d;
  color: #1f5e3b;
  font-weight: 600;
}

.dec-btn.dec-improve.active {
  background: #e5eef9;
  border-color: #386da1;
  color: #244b78;
  font-weight: 600;
}

.dec-btn.dec-keep.active {
  background: #fff3db;
  border-color: #a66b1e;
  color: #7d4c0c;
  font-weight: 600;
}

.dec-btn.dec-stop.active {
  background: #fae7e6;
  border-color: #ae4444;
  color: #8f2622;
  font-weight: 600;
}

.wp-list {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}

.wp-chip {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  padding: 5px 10px;
  border: 1px solid var(--border);
  border-radius: var(--radius-sm);
  background: var(--bg-app);
  font-size: 12px;
  cursor: pointer;
}

.save-bar {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 10px 14px;
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  background: var(--bg-surface);
}

.note-input {
  flex: 1;
  min-width: 180px;
}

.history-list {
  list-style: none;
  margin: 0;
  padding: 0;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.history-item {
  border: 1px solid var(--border);
  border-radius: var(--radius-sm);
  padding: 8px 10px;
  background: var(--bg-app);
}

.history-top {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  margin-bottom: 4px;
}

.history-badge {
  font-size: 11px;
  font-weight: 600;
  padding: 1px 6px;
  border-radius: 4px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
}

.history-meta {
  font-size: 11.5px;
  color: var(--text-secondary);
}

.history-summary {
  font-size: 12.5px;
  color: var(--text-primary);
}

.history-note {
  font-size: 12px;
  color: var(--text-secondary);
  margin-top: 2px;
}

.empty-detail,
.empty-inline {
  padding: 18px;
  text-align: center;
  color: var(--text-secondary);
  font-size: 13px;
}

.icon-btn {
  background: none;
  border: none;
  color: var(--text-secondary);
  cursor: pointer;
  padding: 2px;
}
</style>
