<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRouter, type RouteLocationNormalized } from 'vue-router'
import {
  AlertTriangle,
  ArrowLeft,
  ArrowRight,
  Activity,
  CalendarRange,
  Check,
  CheckCircle2,
  ChevronLeft,
  ChevronRight,
  Cpu,
  ExternalLink,
  GitBranch,
  Layers,
  PanelLeftClose,
  PanelLeftOpen,
  Pencil,
  Plus,
  RefreshCw,
  RotateCcw,
  Save,
  Target,
  Trash2,
} from 'lucide-vue-next'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import { usePortfolioFilters } from '@/composables/usePortfolioFilters'
import { usePortfolioNavigation } from '@/composables/usePortfolioNavigation'
import { usePortfolioPreferences } from '@/composables/usePortfolioPreferences'
import {
  CAPABILITY_DECISION_LABELS,
  CAPABILITY_DIFFERENTIATION_LABELS,
} from '@/types/models'
import {
  ALL_PORTFOLIO_CRITICALITIES,
  ALL_PORTFOLIO_LIFECYCLE_STATUSES,
  ALL_PORTFOLIO_TARGET_STATUSES,
  ELEMENT_TYPE_META,
  PORTFOLIO_CRITICALITY_LABELS,
  PORTFOLIO_HISTORY_TYPE_LABELS,
  PORTFOLIO_LIFECYCLE_LABELS,
  PORTFOLIO_MISSING_FIELD_LABELS,
  PORTFOLIO_RECOMMENDATION_GUIDANCE,
  PORTFOLIO_SCALE_OPTIONS,
  PORTFOLIO_TARGET_STATUS_LABELS,
  TECHNOLOGY_STANDARD_STATUS_LABELS,
  type ApplicationExceptionDto,
  type ApplicationPortfolioItemDto,
  type ApplicationSuccessionDto,
  type PortfolioAssignableRecommendation,
  type PortfolioConfigDto,
  type PortfolioCriticality,
  type PortfolioHistoryEntryDto,
  type PortfolioLifecycleStatus,
  type PortfolioTargetStatus,
} from '@/types/models'
import {
  calculatePortfolioAssessment,
  formatPortfolioCurrency,
  formatPortfolioScore,
  getRecommendationStyle,
} from '@/utils/portfolioCalculator'
import { adjacentElementId } from '@/utils/portfolioFilters'
import { isEditableTarget } from '@/utils/workspaceAreas'
import {
  APPLICATION_DETAIL_TABS,
  APPLICATION_DETAIL_TAB_LABELS,
  applicationDetailLocation,
  portfolioSubpageLocation,
  type ApplicationDetailTab,
} from '@/utils/portfolioRoutes'

/**
 * Detail page of an application in the area "Portfolio" (REQ-IA-08 PF-40 … PF-46). It replaces the side panel that used
 * to sit between the list and the context panel: the whole work area belongs to the detail, a short list on the left
 * keeps the comparison with the other applications, and the context panel stays for identity, ownership, comments,
 * impact and the AI chat. Every field has exactly one place to be edited (PF-43), one "Speichern" saves the active tab
 * (PF-44).
 */
const props = defineProps<{
  elementId: string
  tab: ApplicationDetailTab
  /**
   * Shown inside the element editor popup: no short list, header or tab bar (the popup has its own), tabs change via
   * `update:tab` instead of the route, and leaving with unsaved input is handled by the popup.
   */
  embedded?: boolean
}>()

const emit = defineEmits<{
  'open-impact': [elementId: string]
  'show-in-model': [elementId: string]
  'update:tab': [tab: ApplicationDetailTab]
  /** Embedded only: a section of the element properties is requested (e.g. the owner). */
  'open-section': [section: string]
}>()

const workspace = useWorkspaceStore()
const toast = useToastStore()
const router = useRouter()
const filters = usePortfolioFilters()
const nav = usePortfolioNavigation()
const prefs = usePortfolioPreferences()

const activeTab = computed<ApplicationDetailTab>(() => props.tab)

const config = computed<PortfolioConfigDto | null>(() => workspace.portfolioConfig)
const item = computed<ApplicationPortfolioItemDto | null>(() =>
  workspace.getPortfolioItemForElement(props.elementId),
)

const canEdit = computed(() => Boolean(item.value?.canEdit))

const businessCriteria = computed(() =>
  (config.value?.criteria ?? [])
    .filter((c) => c.dimension === 'Business')
    .sort((a, b) => a.sortOrder - b.sortOrder || a.name.localeCompare(b.name)),
)

const technicalCriteria = computed(() =>
  (config.value?.criteria ?? [])
    .filter((c) => c.dimension === 'Technical')
    .sort((a, b) => a.sortOrder - b.sortOrder || a.name.localeCompare(b.name)),
)

// Tab "Bewertung": scores draft and manual recommendation draft
const draftScores = ref<Record<string, number | null>>({})
const savingScores = ref(false)
const scoresDirty = ref(false)

const manualRecDraft = ref<PortfolioAssignableRecommendation | ''>('')
const manualJustDraft = ref('')
const savingManual = ref(false)
const manualDirty = ref(false)

// Tab "Daten & Lebenszyklus": costs, criticality, organisation, lifecycle and dates (the owner lives in the context panel)
const costDraft = ref<string | number>('')
const criticalityDraft = ref<PortfolioCriticality | ''>('')
const lifecycleDraft = ref<PortfolioLifecycleStatus | ''>('')
const orgUnitDraft = ref('')
const categoryDraft = ref('')
const eolDateDraft = ref('')
const introDateDraft = ref('')
const retireDateDraft = ref('')
const plannedIntroDraft = ref('')
const plannedGoLiveDraft = ref('')
const plannedPhaseOutDraft = ref('')
const plannedRetireDraft = ref('')
const savingMeta = ref(false)
const metadataDirty = ref(false)

// Tab "Zielbild & Ausnahmen": status per plateau
const plateauDrafts = ref<Record<string, PortfolioTargetStatus | ''>>({})
const savingTargetStatus = ref(false)
const targetStatusDirty = ref(false)

/** Change note for the history, shared by the footer of the active tab. */
const noteDraft = ref('')

// Tab 4: Exceptions draft
const editingExceptionId = ref<string | null>(null)
const exTitleDraft = ref('')
const exRationaleDraft = ref('')
const exExpiresAtDraft = ref('')
const exLinkedElementIdDraft = ref('')
const exClosedAtDraft = ref('')
const exDirty = ref(false)
const showExceptionForm = ref(false)
const savingException = ref(false)

// Lifecycle & succession
const PLANNED_DATE_LABELS = [
  'Beginn der Einführung',
  'Produktivstart',
  'Beginn des Phase-outs',
  'Stilllegung',
] as const
const editingSuccessionId = ref<string | null>(null)
const succSuccessorDraft = ref('')
const succScopeDraft = ref('')
const succDirty = ref(false)
const savingSuccession = ref(false)

const plannedDatesOrderError = computed<string | null>(() => {
  const values = [
    plannedIntroDraft.value,
    plannedGoLiveDraft.value,
    plannedPhaseOutDraft.value,
    plannedRetireDraft.value,
  ].map((v) => v.trim())
  for (let i = 0; i < values.length; i++) {
    if (!values[i]) continue
    for (let j = i + 1; j < values.length; j++) {
      // ISO yyyy-MM-dd compares lexicographically; same day is allowed
      if (values[j] && values[j] < values[i]) {
        return `«${PLANNED_DATE_LABELS[j]}» darf nicht vor «${PLANNED_DATE_LABELS[i]}» liegen.`
      }
    }
  }
  return null
})

const successors = computed<ApplicationSuccessionDto[]>(() => item.value?.successors ?? [])
const predecessors = computed<ApplicationSuccessionDto[]>(() => item.value?.predecessors ?? [])
const retiredWithoutSuccessor = computed(() => Boolean(item.value?.retiredWithoutSuccessor))

const linkedCapabilityContexts = computed(() =>
  (item.value?.capabilities ?? []).map((c) => {
    const cap = workspace.getCapabilityItemForElement(c.elementId)
    return {
      elementId: c.elementId,
      title: c.title,
      level: cap?.level ?? null,
      strategicImportance: cap?.strategicImportance ?? null,
      differentiation: cap?.differentiation ?? null,
      activeDecision: cap?.activePlateauDecision ?? null,
    }
  }),
)

const investCommodityWarning = computed(() => {
  if (!item.value || linkedCapabilityContexts.value.length === 0) return false
  const effective = manualRecDraft.value || livePreview.value?.autoRecommendation || item.value.effectiveRecommendation
  if (effective !== 'Invest') return false
  return linkedCapabilityContexts.value.every(
    (c) => c.differentiation === 'Commodity' || c.activeDecision === 'Stop',
  )
})

/** Applications reachable from `startId` over existing successions (excluding the edited one). */
function reachableSuccessors(startId: string, excludeSuccessionId: string | null): Set<string> {
  const adjacency = new Map<string, string[]>()
  for (const it of workspace.portfolioItems) {
    for (const s of it.successors ?? []) {
      if (s.id === excludeSuccessionId) continue
      const list = adjacency.get(s.predecessorElementId) ?? []
      list.push(s.successorElementId)
      adjacency.set(s.predecessorElementId, list)
    }
  }
  const seen = new Set<string>([startId])
  const queue = [startId]
  while (queue.length) {
    const cur = queue.shift()!
    for (const n of adjacency.get(cur) ?? []) {
      if (!seen.has(n)) {
        seen.add(n)
        queue.push(n)
      }
    }
  }
  return seen
}

const successorCandidates = computed(() => {
  const selfId = props.elementId
  const assigned = new Set(
    successors.value.filter((s) => s.id !== editingSuccessionId.value).map((s) => s.successorElementId),
  )
  return workspace.portfolioItems
    .filter((it) => {
      if (it.elementId === selfId || assigned.has(it.elementId)) return false
      // Adding self -> candidate would close a cycle if self is reachable from the candidate
      return !reachableSuccessors(it.elementId, editingSuccessionId.value).has(selfId)
    })
    .map((it) => ({ elementId: it.elementId, title: it.title, packagePath: it.packagePath }))
    .sort((a, b) => a.title.localeCompare(b.title, 'de'))
})

function resetSuccessionForm() {
  editingSuccessionId.value = null
  succSuccessorDraft.value = ''
  succScopeDraft.value = ''
  succDirty.value = false
}

function startEditSuccession(s: ApplicationSuccessionDto) {
  editingSuccessionId.value = s.id
  succSuccessorDraft.value = s.successorElementId
  succScopeDraft.value = s.scope
  succDirty.value = false
}

// External SignalR update notice when a local draft is open
const hasExternalUpdateNotice = ref(false)

// Tab 5: History
const historyEntries = ref<PortfolioHistoryEntryDto[]>([])
const loadingHistory = ref(false)
const expandedHistoryIds = ref<Record<string, boolean>>({})

const suggestedDepartmentName = computed(() => {
  if (!item.value) return null
  return workspace.getEffectivePackageOwner(item.value.packageId).teamName
})

const openExceptionsCount = computed(() =>
  (item.value?.exceptions ?? []).filter((e) => e.isOpen).length,
)

function syncScoresDraft(current: ApplicationPortfolioItemDto | null) {
  if (!current) return
  const map: Record<string, number | null> = {}
  for (const c of config.value?.criteria ?? []) {
    map[c.id] = null
  }
  for (const s of current.scores) {
    map[s.criterionId] = s.score
  }
  draftScores.value = map
  scoresDirty.value = false
}

function syncManualDraft(current: ApplicationPortfolioItemDto | null) {
  if (!current) return
  manualRecDraft.value = current.manualRecommendation ?? ''
  manualJustDraft.value = current.manualJustification ?? ''
  manualDirty.value = false
}

function syncMetadataDraft(current: ApplicationPortfolioItemDto | null) {
  if (!current) return
  costDraft.value = current.annualOperatingCost !== null ? String(current.annualOperatingCost) : ''
  criticalityDraft.value = current.businessCriticality ?? ''
  lifecycleDraft.value = current.lifecycleStatus ?? ''
  orgUnitDraft.value = current.organizationalUnit ?? ''
  categoryDraft.value = current.applicationCategory ?? ''
  eolDateDraft.value = current.endOfLifeDate ?? ''
  introDateDraft.value = current.actualIntroductionDate ?? ''
  retireDateDraft.value = current.actualRetirementDate ?? ''
  plannedIntroDraft.value = current.plannedIntroductionStartDate ?? ''
  plannedGoLiveDraft.value = current.plannedGoLiveDate ?? ''
  plannedPhaseOutDraft.value = current.plannedPhaseOutStartDate ?? ''
  plannedRetireDraft.value = current.plannedRetirementDate ?? ''
  metadataDirty.value = false
}

function storedPlateauStatus(current: ApplicationPortfolioItemDto | null, plateauId: string): PortfolioTargetStatus | '' {
  return current?.plateauStatuses?.find((p) => p.plateauElementId === plateauId)?.targetStatus ?? ''
}

function syncPlateauDrafts(current: ApplicationPortfolioItemDto | null) {
  const next: Record<string, PortfolioTargetStatus | ''> = {}
  for (const plateau of workspace.portfolioPlateaus) {
    next[plateau.elementId] = storedPlateauStatus(current, plateau.elementId)
  }
  plateauDrafts.value = next
  targetStatusDirty.value = false
}

function setPlateauDraft(plateauId: string, value: PortfolioTargetStatus | '') {
  if (!canEdit.value) return
  plateauDrafts.value = { ...plateauDrafts.value, [plateauId]: value }
  targetStatusDirty.value = true
}

function resetExceptionForm() {
  editingExceptionId.value = null
  exTitleDraft.value = ''
  exRationaleDraft.value = ''
  exExpiresAtDraft.value = ''
  exLinkedElementIdDraft.value = ''
  exClosedAtDraft.value = ''
  exDirty.value = false
  showExceptionForm.value = false
}

function startEditException(ex: ApplicationExceptionDto) {
  editingExceptionId.value = ex.id
  exTitleDraft.value = ex.title
  exRationaleDraft.value = ex.rationale
  exExpiresAtDraft.value = ex.expiresAt ?? ''
  exLinkedElementIdDraft.value = ex.linkedElementId ?? ''
  exClosedAtDraft.value = ex.closedAt ?? ''
  exDirty.value = false
  showExceptionForm.value = true
}

function startNewException() {
  resetExceptionForm()
  showExceptionForm.value = true
}

function syncAllDraftsFromItem(current: ApplicationPortfolioItemDto | null) {
  if (!current) return
  syncScoresDraft(current)
  syncManualDraft(current)
  syncMetadataDraft(current)
  syncPlateauDrafts(current)
  noteDraft.value = ''
  resetExceptionForm()
  resetSuccessionForm()
  hasExternalUpdateNotice.value = false
}

watch(
  () => props.elementId,
  () => {
    syncAllDraftsFromItem(item.value)
    if (activeTab.value === 'history') {
      void fetchHistory()
    }
  },
  { immediate: true },
)

// Preserve open local drafts when incoming SignalR updates arrive for the currently open application
watch(
  () => item.value,
  (next, prev) => {
    if (!next || !prev || next.elementId !== prev.elementId) return
    let preservedDraft = false

    if (!scoresDirty.value) {
      syncScoresDraft(next)
    } else if (JSON.stringify(next.scores) !== JSON.stringify(prev.scores)) {
      preservedDraft = true
    }

    if (!manualDirty.value) {
      syncManualDraft(next)
    } else if (
      next.manualRecommendation !== prev.manualRecommendation ||
      next.manualJustification !== prev.manualJustification
    ) {
      preservedDraft = true
    }

    if (!metadataDirty.value) {
      syncMetadataDraft(next)
    } else if (
      next.annualOperatingCost !== prev.annualOperatingCost ||
      next.businessCriticality !== prev.businessCriticality ||
      next.lifecycleStatus !== prev.lifecycleStatus ||
      next.organizationalUnit !== prev.organizationalUnit ||
      next.applicationCategory !== prev.applicationCategory ||
      next.endOfLifeDate !== prev.endOfLifeDate ||
      next.actualIntroductionDate !== prev.actualIntroductionDate ||
      next.actualRetirementDate !== prev.actualRetirementDate ||
      next.plannedIntroductionStartDate !== prev.plannedIntroductionStartDate ||
      next.plannedGoLiveDate !== prev.plannedGoLiveDate ||
      next.plannedPhaseOutStartDate !== prev.plannedPhaseOutStartDate ||
      next.plannedRetirementDate !== prev.plannedRetirementDate
    ) {
      preservedDraft = true
    }

    if (!targetStatusDirty.value) {
      syncPlateauDrafts(next)
    } else if (JSON.stringify(next.plateauStatuses) !== JSON.stringify(prev.plateauStatuses)) {
      preservedDraft = true
    }

    if (succDirty.value && JSON.stringify(next.successors) !== JSON.stringify(prev.successors)) {
      preservedDraft = true
    }

    if (exDirty.value && JSON.stringify(next.exceptions) !== JSON.stringify(prev.exceptions)) {
      preservedDraft = true
    }

    if (preservedDraft) {
      hasExternalUpdateNotice.value = true
    }
  },
)

// A new or removed plateau changes the rows of the plateau table
watch(
  () => workspace.portfolioPlateaus.map((p) => p.elementId).join('|'),
  () => {
    if (!targetStatusDirty.value) syncPlateauDrafts(item.value)
  },
)

function reloadFromServer() {
  syncAllDraftsFromItem(item.value)
}

const livePreview = computed(() => {
  if (!config.value) return null
  const scoreMap = new Map<string, number>()
  for (const [criterionId, score] of Object.entries(draftScores.value)) {
    if (score !== null && score >= 1 && score <= 5) {
      scoreMap.set(criterionId, score)
    }
  }
  return calculatePortfolioAssessment(
    config.value.criteria,
    scoreMap,
    config.value.businessThreshold,
    config.value.technicalThreshold,
  )
})

async function fetchHistory() {
  loadingHistory.value = true
  try {
    historyEntries.value = await workspace.loadPortfolioHistory({
      elementId: props.elementId,
      limit: 100,
    })
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Historie konnte nicht geladen werden.')
  } finally {
    loadingHistory.value = false
  }
}

watch(activeTab, (tab) => {
  if (tab === 'history') {
    void fetchHistory()
  }
})

onMounted(() => {
  if (activeTab.value === 'history') {
    void fetchHistory()
  }
})

function setScore(criterionId: string, score: number | null) {
  if (!canEdit.value) return
  draftScores.value = {
    ...draftScores.value,
    [criterionId]: score,
  }
  scoresDirty.value = true
}

async function saveScores(): Promise<boolean> {
  if (!canEdit.value || !config.value || savingScores.value) return false
  const prevUndoId = workspace.lastUndoEntryId
  savingScores.value = true
  try {
    const scoresPayload = config.value.criteria.map((c) => ({
      criterionId: c.id,
      score: draftScores.value[c.id] ?? null,
    }))
    await workspace.updateApplicationAssessment(props.elementId, {
      scores: scoresPayload,
      justification: noteDraft.value.trim() || null,
    })
    scoresDirty.value = false
    toast.success('Kriterienbewertung erfolgreich gespeichert.', workspace.consumeUndoToastAction(prevUndoId))
    return true
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Bewertung konnte nicht gespeichert werden.')
    return false
  } finally {
    savingScores.value = false
  }
}

async function saveManualOverride(): Promise<boolean> {
  if (!canEdit.value || savingManual.value) return false
  if (!manualRecDraft.value) {
    toast.error('Bitte wähle eine manuelle Handlungsempfehlung aus.')
    return false
  }
  if (!manualJustDraft.value.trim()) {
    toast.error('Für eine manuelle Handlungsempfehlung ist eine Begründung erforderlich.')
    return false
  }
  const prevUndoId = workspace.lastUndoEntryId
  savingManual.value = true
  try {
    await workspace.updateApplicationManualRecommendation(props.elementId, {
      manualRecommendation: manualRecDraft.value,
      justification: manualJustDraft.value.trim(),
    })
    manualDirty.value = false
    toast.success('Manuelle Handlungsempfehlung gespeichert.', workspace.consumeUndoToastAction(prevUndoId))
    return true
  } catch (err) {
    toast.error(
      err instanceof Error ? err.message : 'Manuelle Handlungsempfehlung konnte nicht gespeichert werden.',
    )
    return false
  } finally {
    savingManual.value = false
  }
}

async function clearManualOverride(): Promise<boolean> {
  if (!canEdit.value || savingManual.value) return false
  const prevUndoId = workspace.lastUndoEntryId
  savingManual.value = true
  try {
    await workspace.updateApplicationManualRecommendation(props.elementId, {
      manualRecommendation: null,
      justification: manualJustDraft.value.trim() || 'Manuelle Abweichung aufgehoben',
    })
    manualRecDraft.value = ''
    manualJustDraft.value = ''
    manualDirty.value = false
    toast.info(
      'Manuelle Abweichung aufgehoben – es gilt wieder die automatische Empfehlung.',
      workspace.consumeUndoToastAction(prevUndoId),
    )
    return true
  } catch (err) {
    toast.error(
      err instanceof Error ? err.message : 'Manuelle Abweichung konnte nicht aufgehoben werden.',
    )
    return false
  } finally {
    savingManual.value = false
  }
}

async function saveMetadata(): Promise<boolean> {
  if (!canEdit.value || savingMeta.value) return false
  let parsedCost: number | null = null
  const trimmedCost = String(costDraft.value ?? '').trim().replace(',', '.')
  if (trimmedCost !== '') {
    const num = Number(trimmedCost)
    if (!Number.isFinite(num) || num < 0) {
      toast.error('Jährliche Betriebskosten müssen eine nicht-negative Zahl sein.')
      return false
    }
    parsedCost = num
  }
  if (plannedDatesOrderError.value) {
    toast.error(plannedDatesOrderError.value)
    return false
  }

  const prevUndoId = workspace.lastUndoEntryId
  savingMeta.value = true
  try {
    await workspace.patchApplicationPortfolioMetadata(props.elementId, {
      annualOperatingCost: parsedCost,
      businessCriticality: criticalityDraft.value || null,
      lifecycleStatus: lifecycleDraft.value || null,
      organizationalUnit: orgUnitDraft.value.trim(),
      applicationCategory: categoryDraft.value.trim(),
      endOfLifeDate: eolDateDraft.value.trim() || null,
      actualIntroductionDate: introDateDraft.value.trim() || null,
      actualRetirementDate: retireDateDraft.value.trim() || null,
      plannedIntroductionStartDate: plannedIntroDraft.value.trim() || null,
      plannedGoLiveDate: plannedGoLiveDraft.value.trim() || null,
      plannedPhaseOutStartDate: plannedPhaseOutDraft.value.trim() || null,
      plannedRetirementDate: plannedRetireDraft.value.trim() || null,
      justification: noteDraft.value.trim() || null,
    })
    metadataDirty.value = false
    toast.success('Applikationseigenschaften gespeichert.', workspace.consumeUndoToastAction(prevUndoId))
    return true
  } catch (err) {
    toast.error(
      err instanceof Error ? err.message : 'Eigenschaften konnten nicht gespeichert werden.',
    )
    return false
  } finally {
    savingMeta.value = false
  }
}

async function savePlateauStatuses(): Promise<boolean> {
  if (!canEdit.value || savingTargetStatus.value) return false
  const prevUndoId = workspace.lastUndoEntryId
  savingTargetStatus.value = true
  try {
    const elTitle = item.value?.title ?? 'Applikation'
    await workspace.runUndoGroup(
      `Zielbildstatus für „${elTitle}“ geändert`,
      async () => {
        for (const plateau of workspace.portfolioPlateaus) {
          const draft = plateauDrafts.value[plateau.elementId] ?? ''
          if (draft === storedPlateauStatus(item.value, plateau.elementId)) continue
          await workspace.setApplicationPlateauStatus(props.elementId, plateau.elementId, {
            targetStatus: draft || null,
            justification: noteDraft.value.trim() || null,
          })
        }
      },
      { area: 'portfolio', elementId: props.elementId },
    )
    targetStatusDirty.value = false
    toast.success('Zielbildstatus gespeichert.', workspace.consumeUndoToastAction(prevUndoId))
    return true
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Zielbildstatus konnte nicht gespeichert werden.')
    return false
  } finally {
    savingTargetStatus.value = false
  }
}

async function saveException() {
  if (!canEdit.value || savingException.value) return
  if (!exTitleDraft.value.trim()) {
    toast.error('Bitte gib einen Titel für die Ausnahme ein.')
    return
  }
  if (!exRationaleDraft.value.trim()) {
    toast.error('Bitte gib eine Begründung für die Ausnahme ein.')
    return
  }

  const prevUndoId = workspace.lastUndoEntryId
  savingException.value = true
  try {
    if (editingExceptionId.value) {
      await workspace.patchApplicationException(props.elementId, editingExceptionId.value, {
        title: exTitleDraft.value.trim(),
        rationale: exRationaleDraft.value.trim(),
        expiresAt: exExpiresAtDraft.value.trim() || null,
        linkedElementId: exLinkedElementIdDraft.value || null,
        closedAt: exClosedAtDraft.value.trim() || null,
      })
      toast.success('Ausnahme aktualisiert.', workspace.consumeUndoToastAction(prevUndoId))
    } else {
      await workspace.createApplicationException(props.elementId, {
        title: exTitleDraft.value.trim(),
        rationale: exRationaleDraft.value.trim(),
        expiresAt: exExpiresAtDraft.value.trim() || null,
        linkedElementId: exLinkedElementIdDraft.value || null,
        closedAt: exClosedAtDraft.value.trim() || null,
      })
      toast.success('Ausnahme erfasst.', workspace.consumeUndoToastAction(prevUndoId))
    }
    resetExceptionForm()
    hasExternalUpdateNotice.value = false
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Ausnahme konnte nicht gespeichert werden.')
  } finally {
    savingException.value = false
  }
}

async function setRetiredWithoutSuccessor(value: boolean) {
  if (!canEdit.value || savingSuccession.value) return
  if (value && successors.value.length > 0) {
    toast.error('«Ersatzlose Stilllegung» ist erst möglich, wenn keine Nachfolger mehr zugeordnet sind.')
    return
  }
  const prevUndoId = workspace.lastUndoEntryId
  savingSuccession.value = true
  try {
    await workspace.patchApplicationPortfolioMetadata(props.elementId, { retiredWithoutSuccessor: value })
    toast.success(
      value ? 'Als «Ersatzlose Stilllegung» markiert.' : 'Nachfolge auf «Nachfolge offen» gesetzt.',
      workspace.consumeUndoToastAction(prevUndoId),
    )
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Nachfolgestatus konnte nicht gespeichert werden.')
  } finally {
    savingSuccession.value = false
  }
}

async function saveSuccession() {
  if (!canEdit.value || savingSuccession.value) return
  if (!succSuccessorDraft.value) {
    toast.error('Bitte wähle eine Nachfolger-Applikation aus.')
    return
  }
  const prevUndoId = workspace.lastUndoEntryId
  savingSuccession.value = true
  try {
    const scope = succScopeDraft.value.trim()
    if (editingSuccessionId.value) {
      await workspace.patchApplicationSuccession(props.elementId, editingSuccessionId.value, {
        successorElementId: succSuccessorDraft.value,
        scope,
      })
      toast.success('Nachfolgezuordnung aktualisiert.', workspace.consumeUndoToastAction(prevUndoId))
    } else {
      await workspace.createApplicationSuccession(props.elementId, {
        successorElementId: succSuccessorDraft.value,
        scope,
      })
      toast.success('Nachfolger zugeordnet.', workspace.consumeUndoToastAction(prevUndoId))
    }
    resetSuccessionForm()
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Nachfolgezuordnung konnte nicht gespeichert werden.')
  } finally {
    savingSuccession.value = false
  }
}

async function deleteSuccession(s: ApplicationSuccessionDto) {
  if (!canEdit.value || savingSuccession.value) return
  const prevUndoId = workspace.lastUndoEntryId
  savingSuccession.value = true
  try {
    await workspace.deleteApplicationSuccession(props.elementId, s.id)
    if (editingSuccessionId.value === s.id) resetSuccessionForm()
    toast.info(`Zuordnung zu «${s.successorTitle}» entfernt.`, workspace.consumeUndoToastAction(prevUndoId))
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Nachfolgezuordnung konnte nicht entfernt werden.')
  } finally {
    savingSuccession.value = false
  }
}

async function closeException(ex: ApplicationExceptionDto) {
  if (!canEdit.value || savingException.value) return
  const prevUndoId = workspace.lastUndoEntryId
  savingException.value = true
  try {
    await workspace.closeApplicationException(props.elementId, ex.id, {})
    if (editingExceptionId.value === ex.id) {
      resetExceptionForm()
    }
    toast.success(`Ausnahme «${ex.title}» abgeschlossen.`, workspace.consumeUndoToastAction(prevUndoId))
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Ausnahme konnte nicht abgeschlossen werden.')
  } finally {
    savingException.value = false
  }
}

async function deleteException(ex: ApplicationExceptionDto) {
  if (!canEdit.value || savingException.value) return
  const prevUndoId = workspace.lastUndoEntryId
  savingException.value = true
  try {
    await workspace.deleteApplicationException(props.elementId, ex.id)
    if (editingExceptionId.value === ex.id) {
      resetExceptionForm()
    }
    toast.info(`Ausnahme «${ex.title}» gelöscht.`, workspace.consumeUndoToastAction(prevUndoId))
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Ausnahme konnte nicht gelöscht werden.')
  } finally {
    savingException.value = false
  }
}


// ─── One "Speichern" per tab (PF-44) ────────────────────────────────────────────────────────────

const dirtyTabs = computed<Record<ApplicationDetailTab, boolean>>(() => ({
  scores: scoresDirty.value || manualDirty.value,
  data: metadataDirty.value,
  target: targetStatusDirty.value || succDirty.value || exDirty.value,
  history: false,
}))
const hasUnsaved = computed(() => Object.values(dirtyTabs.value).some(Boolean))
const saving = computed(
  () => savingScores.value || savingManual.value || savingMeta.value || savingTargetStatus.value || savingException.value || savingSuccession.value,
)

async function saveScoresTab(): Promise<boolean> {
  const elTitle = item.value?.title ?? 'Applikation'
  let ok = true
  await workspace.runUndoGroup(
    `Bewertung für „${elTitle}“ gespeichert`,
    async () => {
      if (scoresDirty.value) ok = (await saveScores()) && ok
      if (manualDirty.value) {
        if (manualRecDraft.value) ok = (await saveManualOverride()) && ok
        else if (item.value?.hasManualOverride) ok = (await clearManualOverride()) && ok
        else manualDirty.value = false
      }
    },
    { area: 'portfolio', elementId: props.elementId },
  )
  return ok
}

async function saveTargetTab(): Promise<boolean> {
  const elTitle = item.value?.title ?? 'Applikation'
  let ok = true
  await workspace.runUndoGroup(
    `Zielplanung für „${elTitle}“ gespeichert`,
    async () => {
      if (targetStatusDirty.value) ok = (await savePlateauStatuses()) && ok
      // Open forms are saved when they are complete, otherwise they are dropped
      if (exDirty.value) {
        if (exTitleDraft.value.trim() && exRationaleDraft.value.trim()) {
          await saveException()
          ok = !exDirty.value && ok
        } else {
          resetExceptionForm()
        }
      }
      if (succDirty.value) {
        if (succSuccessorDraft.value) {
          await saveSuccession()
          ok = !succDirty.value && ok
        } else {
          resetSuccessionForm()
        }
      }
    },
    { area: 'portfolio', elementId: props.elementId },
  )
  return ok
}

async function saveTab(tab: ApplicationDetailTab): Promise<boolean> {
  let ok = true
  if (tab === 'scores') ok = await saveScoresTab()
  else if (tab === 'data') ok = metadataDirty.value ? await saveMetadata() : true
  else if (tab === 'target') ok = await saveTargetTab()
  if (ok && !hasUnsaved.value) {
    noteDraft.value = ''
    hasExternalUpdateNotice.value = false
  }
  return ok
}

async function saveAllDirty(): Promise<boolean> {
  const elTitle = item.value?.title ?? 'Applikation'
  let ok = true
  await workspace.runUndoGroup(
    `Änderungen an „${elTitle}“ gespeichert`,
    async () => {
      for (const tab of APPLICATION_DETAIL_TABS) {
        if (dirtyTabs.value[tab] && !(await saveTab(tab))) {
          ok = false
          break
        }
      }
    },
    { area: 'portfolio', elementId: props.elementId },
  )
  return ok
}

// ─── Unsaved changes: ask before leaving the tab, the application or the page (PF-44) ──────────

const leaveRequest = ref<RouteLocationNormalized | null>(null)
let bypassGuard = false

const removeGuard = router.beforeEach((to, from) => {
  if (props.embedded || bypassGuard || !hasUnsaved.value) return true
  const sameView =
    to.name === from.name &&
    to.params.elementId === from.params.elementId &&
    (to.params.tab || 'scores') === (from.params.tab || 'scores')
  if (sameView) return true // only the filters in the URL changed
  leaveRequest.value = to
  return false
})

async function proceedToRequested() {
  const target = leaveRequest.value
  leaveRequest.value = null
  if (!target) return
  bypassGuard = true
  try {
    await router.push(target.fullPath)
  } finally {
    bypassGuard = false
  }
}

async function leaveSave() {
  if (await saveAllDirty()) await proceedToRequested()
}

async function leaveDiscard() {
  syncAllDraftsFromItem(item.value)
  await proceedToRequested()
}

onBeforeUnmount(() => {
  removeGuard()
  window.removeEventListener('keydown', onWindowKeydown)
})

// ─── Navigation: short list, ‹ ›, tabs, back to the list (PF-41, PF-46) ─────────────────────────

const orderedIds = computed(() => filters.sortedApplications.value.map((a) => a.elementId))
const previousId = computed(() => adjacentElementId(orderedIds.value, props.elementId, 'prev'))
const nextId = computed(() => adjacentElementId(orderedIds.value, props.elementId, 'next'))
const positionLabel = computed(() => {
  const index = orderedIds.value.indexOf(props.elementId)
  return index < 0 ? '' : `${index + 1} / ${orderedIds.value.length}`
})

function goToApplication(elementId: string | null) {
  if (elementId) nav.replaceApplication(elementId, props.tab)
}

function goToTab(tab: ApplicationDetailTab) {
  if (tab === props.tab) return
  if (props.embedded) {
    emit('update:tab', tab)
    return
  }
  if (!nav.projectId.value) return
  void router.push(applicationDetailLocation(nav.projectId.value, props.elementId, tab, nav.filterQuery.value))
}

function backToList() {
  if (!nav.projectId.value) return
  void router.push(portfolioSubpageLocation(nav.projectId.value, 'applications', nav.filterQuery.value))
}

function onWindowKeydown(event: KeyboardEvent) {
  if (props.embedded) return
  if (!event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return
  if (event.key !== 'ArrowLeft' && event.key !== 'ArrowRight') return
  if (isEditableTarget(event.target)) return
  event.preventDefault()
  goToApplication(event.key === 'ArrowLeft' ? previousId.value : nextId.value)
}
window.addEventListener('keydown', onWindowKeydown)

// Short list: collapsible, closes by itself below 1100 px of work area (PF-41, PF-52)
const rootEl = ref<HTMLElement | null>(null)
const pageWidth = ref(0)
let resizeObserver: ResizeObserver | null = null
onMounted(() => {
  if (!rootEl.value) return
  pageWidth.value = rootEl.value.clientWidth
  if (typeof ResizeObserver !== 'undefined') {
    resizeObserver = new ResizeObserver((entries) => {
      const width = entries[0]?.contentRect.width
      if (typeof width === 'number') pageWidth.value = Math.round(width)
    })
    resizeObserver.observe(rootEl.value)
  }
})
onBeforeUnmount(() => resizeObserver?.disconnect())

const autoCollapsed = computed(() => pageWidth.value > 0 && pageWidth.value < 1100)
const listOpen = computed(() => !props.embedded && !prefs.detailListCollapsed && !autoCollapsed.value)

const listSearch = ref('')
const listItems = computed(() => {
  const q = listSearch.value.trim().toLowerCase()
  const all = filters.sortedApplications.value
  return q ? all.filter((a) => `${a.title} ${a.alias}`.toLowerCase().includes(q)) : all
})

function openOwnership() {
  if (props.embedded) emit('open-section', 'ownership')
  else workspace.requestInspectorSection('ownership')
}

const missingLabels = computed(() =>
  (item.value?.missingFields ?? []).map((f) => PORTFOLIO_MISSING_FIELD_LABELS[f] || f),
)

// Timeline above the date fields (PF-41, tab "Daten & Lebenszyklus")
const timelineMarks = computed(() => {
  const marks = [
    { key: 'intro', label: 'Einführung', date: plannedIntroDraft.value },
    { key: 'golive', label: 'Produktivstart', date: plannedGoLiveDraft.value },
    { key: 'phaseout', label: 'Phase-out', date: plannedPhaseOutDraft.value },
    { key: 'retire', label: 'Stilllegung', date: plannedRetireDraft.value },
    { key: 'eol', label: 'EoL', date: eolDateDraft.value },
  ]
    .filter((m) => m.date && !Number.isNaN(Date.parse(m.date)))
    .map((m) => ({ ...m, time: Date.parse(m.date) }))
  if (marks.length < 2) return { marks: [], today: null as number | null }
  const today = Date.now()
  const times = [...marks.map((m) => m.time), today]
  const min = Math.min(...times)
  const max = Math.max(...times)
  const span = Math.max(1, max - min)
  return {
    marks: marks
      .sort((a, b) => a.time - b.time)
      .map((m, i) => ({ ...m, left: ((m.time - min) / span) * 100, below: i % 2 === 1 })),
    today: ((today - min) / span) * 100,
  }
})

function formatDateTime(iso: string): string {
  const d = new Date(iso)
  if (Number.isNaN(d.getTime())) return iso
  return d.toLocaleString('de-CH', {
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
  })
}

function prettyJson(raw: string): string {
  try {
    return JSON.stringify(JSON.parse(raw), null, 2)
  } catch {
    return raw
  }
}

defineExpose({
  hasUnsaved,
  dirtyTabs,
  saveAllDirty,
  discardAll: () => syncAllDraftsFromItem(item.value),
  openExceptionsCount,
})

const assignableRecommendations: PortfolioAssignableRecommendation[] = [
  'Invest',
  'Migrate',
  'Sustain',
  'Retire',
]
</script>

<template>
  <div ref="rootEl" class="detail-page" :class="{ 'list-open': listOpen, 'is-embedded': embedded }">
    <!-- Short list of the filtered applications (PF-41) -->
    <aside v-if="listOpen" class="detail-list" aria-label="Applikationen der aktuellen Filterung">
      <div class="detail-list-head">
        <button type="button" class="back-link" @click="backToList"><ArrowLeft :size="13" /> Liste</button>
        <button
          type="button"
          class="icon-btn"
          title="Kurzliste einklappen"
          aria-label="Kurzliste einklappen"
          @click="prefs.detailListCollapsed = true"
        >
          <PanelLeftClose :size="15" />
        </button>
      </div>
      <input v-model="listSearch" type="search" class="form-input list-search" placeholder="Suchen …" aria-label="Kurzliste durchsuchen" />
      <ul class="detail-list-items" role="listbox" aria-label="Applikationen">
        <li v-for="a in listItems" :key="a.elementId" role="option" :aria-selected="a.elementId === elementId">
          <button
            type="button"
            class="detail-list-item"
            :class="{ active: a.elementId === elementId }"
            :title="a.title"
            @click="goToApplication(a.elementId)"
          >
            {{ a.title }}
          </button>
        </li>
        <li v-if="listItems.length === 0" class="detail-list-empty">Keine Treffer.</li>
      </ul>
    </aside>

    <section class="detail-main" aria-label="Applikationsdetails">
      <header v-if="!embedded" class="detail-head">
        <div class="detail-head-left">
          <button
            v-if="!listOpen"
            type="button"
            class="icon-btn"
            :title="autoCollapsed ? 'Kurzliste bei schmaler Arbeitsfläche eingeklappt' : 'Kurzliste ausklappen'"
            :aria-label="autoCollapsed ? 'Kurzliste bei schmaler Arbeitsfläche eingeklappt' : 'Kurzliste ausklappen'"
            :disabled="autoCollapsed"
            @click="prefs.detailListCollapsed = false"
          >
            <PanelLeftOpen :size="15" />
          </button>
          <nav class="crumbs" aria-label="Pfad">
            <button type="button" class="back-link" @click="backToList"><ArrowLeft :size="13" /> Applikationen</button>
            <span class="crumb-sep" aria-hidden="true">›</span>
            <h2 class="crumb-title" :title="item?.title">{{ item?.title || 'Applikation' }}</h2>
            <span v-if="item?.alias" class="alias-tag">{{ item.alias }}</span>
            <span v-if="!canEdit && item" class="readonly-tag">Schreibgeschützt</span>
          </nav>
        </div>
        <div class="detail-head-right">
          <span v-if="positionLabel" class="position">{{ positionLabel }}</span>
          <button
            type="button"
            class="icon-btn"
            title="Vorherige Applikation (Alt + ←)"
            aria-label="Vorherige Applikation"
            :disabled="!previousId"
            @click="goToApplication(previousId)"
          >
            <ChevronLeft :size="16" />
          </button>
          <button
            type="button"
            class="icon-btn"
            title="Nächste Applikation (Alt + →)"
            aria-label="Nächste Applikation"
            :disabled="!nextId"
            @click="goToApplication(nextId)"
          >
            <ChevronRight :size="16" />
          </button>
          <button type="button" class="icon-btn" title="Auswirkung anzeigen" aria-label="Auswirkung anzeigen" @click="emit('open-impact', elementId)">
            <Activity :size="15" />
          </button>
          <button type="button" class="icon-btn" title="Im Modell öffnen" aria-label="Im Modell öffnen" @click="emit('show-in-model', elementId)">
            <ExternalLink :size="15" />
          </button>
        </div>
      </header>

      <dl v-if="item && config" class="metrics">
        <div class="metric">
          <dt>Handlungsempfehlung</dt>
          <dd>
            <span
              class="rec-pill"
              :style="{
                background: getRecommendationStyle(item.effectiveRecommendation, config).bgColor,
                color: getRecommendationStyle(item.effectiveRecommendation, config).pointColor,
                borderColor: getRecommendationStyle(item.effectiveRecommendation, config).pointColor,
              }"
            >
              {{ getRecommendationStyle(item.effectiveRecommendation, config).label }}
            </span>
          </dd>
        </div>
        <div class="metric"><dt>Fachlich</dt><dd>{{ formatPortfolioScore(item.businessScore) }}</dd></div>
        <div class="metric"><dt>Technisch</dt><dd>{{ formatPortfolioScore(item.technicalScore) }}</dd></div>
        <div class="metric">
          <dt>Owner</dt>
          <dd>
            <button type="button" class="link-btn" title="Im Kontextpanel öffnen: Eigenschaften › Verantwortung" @click="openOwnership">
              {{ item.owner || 'Nicht zugeordnet' }}
            </button>
          </dd>
        </div>
        <div class="metric">
          <dt>Pflegebedarf</dt>
          <dd :class="{ warn: missingLabels.length > 0 }" :title="missingLabels.join(', ')">
            {{ missingLabels.length > 0 ? `${missingLabels.length} offen` : 'Vollständig' }}
          </dd>
        </div>
      </dl>

      <div v-if="!embedded" class="detail-tabs" role="tablist" aria-label="Bereiche der Detailseite">
        <button
          v-for="t in APPLICATION_DETAIL_TABS"
          :key="t"
          type="button"
          role="tab"
          class="detail-tab"
          :class="{ active: activeTab === t }"
          :aria-selected="activeTab === t"
          @click="goToTab(t)"
        >
          {{ APPLICATION_DETAIL_TAB_LABELS[t] }}
          <span v-if="dirtyTabs[t]" class="dirty-dot" role="img" aria-label="Ungespeicherte Änderungen" title="Ungespeicherte Änderungen" />
          <span v-if="t === 'target' && openExceptionsCount > 0" class="tab-count">{{ openExceptionsCount }}</span>
        </button>
      </div>

      <div v-if="hasExternalUpdateNotice" class="external-update-banner">
        <div class="external-update-text">
          <AlertTriangle :size="14" />
          <span>Externe Aktualisierung empfangen – dein offener lokaler Entwurf bleibt erhalten.</span>
        </div>
        <button type="button" class="btn btn-xs btn-secondary" @click="reloadFromServer">
          <RefreshCw :size="11" /> Serverstand übernehmen
        </button>
      </div>

      <div v-if="!item || !config" class="detail-missing">
        Diese Applikation wurde nicht gefunden oder ist im Workspace nicht mehr vorhanden.
        <button v-if="!embedded" type="button" class="btn btn-secondary btn-sm" @click="backToList">Zur Liste</button>
      </div>

      <div v-else class="detail-content">
        <!-- Tab: Bewertung -->
        <template v-if="activeTab === 'scores'">
          <div v-if="livePreview" class="live-preview-bar">
            <div class="preview-metric">
              <span class="metric-label">Fachliche Eignung</span>
              <strong>{{ formatPortfolioScore(livePreview.businessScore) }}</strong>
              <span class="metric-sub">
                ({{ livePreview.ratedBusinessCount }}/{{ livePreview.totalBusinessCount }} Kriterien · Schwelle
                {{ formatPortfolioScore(config.businessThreshold, 1) }})
              </span>
            </div>
            <div class="preview-metric">
              <span class="metric-label">Technische Eignung</span>
              <strong>{{ formatPortfolioScore(livePreview.technicalScore) }}</strong>
              <span class="metric-sub">
                ({{ livePreview.ratedTechnicalCount }}/{{ livePreview.totalTechnicalCount }} Kriterien · Schwelle
                {{ formatPortfolioScore(config.technicalThreshold, 1) }})
              </span>
            </div>
            <div class="preview-metric">
              <span class="metric-label">Automatische Empfehlung</span>
              <span
                class="rec-pill"
                :style="{
                  background: getRecommendationStyle(livePreview.autoRecommendation, config).bgColor,
                  color: getRecommendationStyle(livePreview.autoRecommendation, config).pointColor,
                  borderColor: getRecommendationStyle(livePreview.autoRecommendation, config).pointColor,
                }"
              >
                {{ getRecommendationStyle(livePreview.autoRecommendation, config).label }}
              </span>
            </div>
          </div>

          <p class="scale-legend">
            Skala: <strong>1</strong> = Sehr gering · <strong>2</strong> = Gering · <strong>3</strong> = Mittel ·
            <strong>4</strong> = Hoch · <strong>5</strong> = Sehr hoch · <strong>–</strong> = Nicht bewertet
            (wird ausgeschlossen, nicht als 0 gezählt).
          </p>

          <div class="dimensions-grid">
            <section class="dim-section">
              <h4 class="dim-title">Fachliche Eignung</h4>
              <div v-if="businessCriteria.length === 0" class="empty-dim">
                Keine fachlichen Kriterien konfiguriert.
              </div>
              <div v-for="c in businessCriteria" :key="c.id" class="criterion-row">
                <div class="criterion-info">
                  <div class="criterion-name">
                    <span>{{ c.name }}</span>
                    <span class="weight-pill" :title="`Gewichtung: ${c.weight}`">
                      ×{{ c.weight }}
                    </span>
                  </div>
                  <p v-if="c.description" class="criterion-desc">{{ c.description }}</p>
                </div>
                <div class="score-buttons">
                  <button
                    v-for="opt in PORTFOLIO_SCALE_OPTIONS"
                    :key="opt.value"
                    type="button"
                    class="score-btn"
                    :class="{ active: draftScores[c.id] === opt.value }"
                    :disabled="!canEdit"
                    :title="`${opt.value} – ${opt.label}`"
                    @click="setScore(c.id, opt.value)"
                  >
                    {{ opt.value }}
                  </button>
                  <button
                    type="button"
                    class="score-btn score-btn-clear"
                    :class="{ active: draftScores[c.id] === null || draftScores[c.id] === undefined }"
                    :disabled="!canEdit"
                    title="Nicht bewertet"
                    @click="setScore(c.id, null)"
                  >
                    –
                  </button>
                </div>
              </div>
            </section>

            <section class="dim-section">
              <h4 class="dim-title">Technische Eignung</h4>
              <div v-if="technicalCriteria.length === 0" class="empty-dim">
                Keine technischen Kriterien konfiguriert.
              </div>
              <div v-for="c in technicalCriteria" :key="c.id" class="criterion-row">
                <div class="criterion-info">
                  <div class="criterion-name">
                    <span>{{ c.name }}</span>
                    <span class="weight-pill" :title="`Gewichtung: ${c.weight}`">
                      ×{{ c.weight }}
                    </span>
                  </div>
                  <p v-if="c.description" class="criterion-desc">{{ c.description }}</p>
                </div>
                <div class="score-buttons">
                  <button
                    v-for="opt in PORTFOLIO_SCALE_OPTIONS"
                    :key="opt.value"
                    type="button"
                    class="score-btn"
                    :class="{ active: draftScores[c.id] === opt.value }"
                    :disabled="!canEdit"
                    :title="`${opt.value} – ${opt.label}`"
                    @click="setScore(c.id, opt.value)"
                  >
                    {{ opt.value }}
                  </button>
                  <button
                    type="button"
                    class="score-btn score-btn-clear"
                    :class="{ active: draftScores[c.id] === null || draftScores[c.id] === undefined }"
                    :disabled="!canEdit"
                    title="Nicht bewertet"
                    @click="setScore(c.id, null)"
                  >
                    –
                  </button>
                </div>
              </div>
            </section>
          </div>

          <section v-if="linkedCapabilityContexts.length > 0" class="sub-card cap-context-card">
            <h4 class="sub-card-title"><Layers :size="14" /> Capability-Kontext (Unterstützte Fähigkeiten)</h4>
            <div class="chip-wrap">
              <button
                v-for="cap in linkedCapabilityContexts"
                :key="cap.elementId"
                type="button"
                class="tech-jump-chip"
                @click="nav.openCapability(cap.elementId)"
              >
                <span v-if="cap.level">L{{ cap.level }}</span>
                <span>{{ cap.title }}</span>
                <span v-if="cap.strategicImportance" class="chip-sub">W{{ cap.strategicImportance }}</span>
                <span v-if="cap.differentiation" class="chip-sub">{{ CAPABILITY_DIFFERENTIATION_LABELS[cap.differentiation] }}</span>
                <span v-if="cap.activeDecision" class="chip-sub">{{ CAPABILITY_DECISION_LABELS[cap.activeDecision] }}</span>
              </button>
            </div>
            <p v-if="investCommodityWarning" class="warn-inline" style="margin-top: 8px">
              <AlertTriangle :size="13" />
              Hinweis: Diese Applikation ist mit «Investieren» bewertet, unterstützt aber ausschliesslich Commodity- oder auslaufende (Stop) Capabilities.
            </p>
          </section>

          <div class="rec-panel">
            <div class="auto-rec-card">
              <div class="card-eyebrow">Automatisch ermittelte Handlungsempfehlung</div>
              <div class="auto-rec-head">
                <span
                  class="rec-pill rec-pill-lg"
                  :style="{
                    background: getRecommendationStyle(item.autoRecommendation, config).bgColor,
                    color: getRecommendationStyle(item.autoRecommendation, config).pointColor,
                    borderColor: getRecommendationStyle(item.autoRecommendation, config).pointColor,
                  }"
                >
                  {{ getRecommendationStyle(item.autoRecommendation, config).label }}
                </span>
                <span class="auto-rec-scores">
                  Fachlich: <strong>{{ formatPortfolioScore(item.businessScore, 2) }}</strong> ·
                  Technisch: <strong>{{ formatPortfolioScore(item.technicalScore, 2) }}</strong>
                </span>
              </div>

              <template v-if="item.autoRecommendation !== 'Unclassified'">
                <p class="guidance-summary">
                  {{ PORTFOLIO_RECOMMENDATION_GUIDANCE[item.autoRecommendation].summary }}
                </p>
                <ul class="guidance-list">
                  <li
                    v-for="action in PORTFOLIO_RECOMMENDATION_GUIDANCE[item.autoRecommendation].actions"
                    :key="action"
                  >
                    {{ action }}
                  </li>
                </ul>
              </template>
              <p v-else class="guidance-summary">
                Für eine automatische Klassifizierung werden Bewertungen in beiden Dimensionen
                (fachliche und technische Eignung) benötigt.
              </p>
            </div>

            <div class="manual-rec-card">
              <div class="card-eyebrow">Manuelle Handlungsempfehlung (Abweichung)</div>
              <p class="manual-hint">
                Eine manuell festgelegte Handlungsempfehlung wird unabhängig von der automatischen
                Klassifizierung gespeichert und bei späteren Neubewertungen oder Schwellenwertänderungen
                nicht überschrieben.
              </p>

              <div v-if="item.hasManualOverride" class="active-override-banner">
                <CheckCircle2 :size="15" />
                <div>
                  Aktive manuelle Abweichung:
                  <strong>{{
                    getRecommendationStyle(item.manualRecommendation!, config).label
                  }}</strong>
                  <span v-if="item.manualUpdatedByDisplayName" class="override-meta">
                    (festgelegt von {{ item.manualUpdatedByDisplayName }}
                    <template v-if="item.manualUpdatedAt">
                      am {{ formatDateTime(item.manualUpdatedAt) }}
                    </template>)
                  </span>
                </div>
              </div>

              <div class="form-group">
                <label class="form-label" for="manual-rec-select">Manuelle Kategorie</label>
                <select
                  id="manual-rec-select"
                  v-model="manualRecDraft"
                  class="form-select"
                  :disabled="!canEdit"
                  @change="manualDirty = true"
                >
                  <option value="">– Keine manuelle Abweichung –</option>
                  <option v-for="rec in assignableRecommendations" :key="rec" :value="rec">
                    {{ getRecommendationStyle(rec, config).label }}
                  </option>
                </select>
              </div>

              <div class="form-group">
                <label class="form-label" for="manual-rec-just">
                  Begründung {{ manualRecDraft ? '*' : '' }}
                </label>
                <textarea
                  id="manual-rec-just"
                  v-model="manualJustDraft"
                  rows="3"
                  maxlength="2000"
                  class="form-textarea"
                  :disabled="!canEdit"
                  placeholder="Begründung für die Abweichung von der automatischen Handlungsempfehlung …"
                  @input="manualDirty = true"
                />
              </div>

              <div v-if="canEdit && item.hasManualOverride" class="manual-actions">
                <button
                  class="btn btn-secondary"
                  type="button"
                  :disabled="savingManual"
                  @click="clearManualOverride"
                >
                  <RotateCcw :size="14" /> Abweichung aufheben
                </button>
              </div>

              <p class="lifecycle-note">
                Hinweis: Eine Handlungsempfehlung dient der Entscheidungsunterstützung und löst keine
                automatische Änderung des Applikationslebenszyklus aus.
              </p>
            </div>
          </div>
        </template>

        <!-- Tab: Daten & Lebenszyklus -->
        <template v-else-if="activeTab === 'data'">
          <form class="meta-form" @submit.prevent="saveTab('data')">
            <div class="meta-grid">
              <div class="form-group">
                <label class="form-label" for="meta-cost">
                  Jährliche Betriebskosten ({{ config.currencyCode }})
                </label>
                <input
                  id="meta-cost"
                  v-model="costDraft"
                  type="number"
                  min="0"
                  step="100"
                  class="form-input"
                  :disabled="!canEdit"
                  placeholder="z. B. 120000"
                  @input="metadataDirty = true"
                />
              </div>

              <div class="form-group">
                <label class="form-label" for="meta-crit">Geschäftskritikalität</label>
                <select
                  id="meta-crit"
                  v-model="criticalityDraft"
                  class="form-select"
                  :disabled="!canEdit"
                  @change="metadataDirty = true"
                >
                  <option value="">– Nicht angegeben –</option>
                  <option v-for="c in ALL_PORTFOLIO_CRITICALITIES" :key="c" :value="c">
                    {{ PORTFOLIO_CRITICALITY_LABELS[c] }}
                  </option>
                </select>
              </div>

              <div class="form-group">
                <label class="form-label" for="meta-org">
                  Organisationseinheit
                  <button
                    v-if="canEdit && suggestedDepartmentName && orgUnitDraft !== suggestedDepartmentName"
                    type="button"
                    class="inline-suggest-btn"
                    @click="
                      orgUnitDraft = suggestedDepartmentName;
                      metadataDirty = true
                    "
                  >
                    Abteilung übernehmen ({{ suggestedDepartmentName }})
                  </button>
                </label>
                <input
                  id="meta-org"
                  v-model="orgUnitDraft"
                  type="text"
                  maxlength="200"
                  class="form-input"
                  :disabled="!canEdit"
                  placeholder="z. B. Finanzen / IT-Betrieb"
                  @input="metadataDirty = true"
                />
              </div>

              <div class="form-group">
                <label class="form-label" for="meta-cat">Applikationskategorie</label>
                <input
                  id="meta-cat"
                  v-model="categoryDraft"
                  type="text"
                  maxlength="200"
                  class="form-input"
                  :disabled="!canEdit"
                  placeholder="z. B. Kernanwendung, Querschnittssystem"
                  @input="metadataDirty = true"
                />
              </div>
            </div>

            <section class="sub-card lifecycle-card">
              <div class="sub-card-head">
                <h4 class="sub-card-title"><CalendarRange :size="14" /> Lebenszyklus</h4>
              </div>

              <div class="form-group lifecycle-phase">
                <label class="form-label" for="meta-life">Aktuelle Phase</label>
                <select
                  id="meta-life"
                  v-model="lifecycleDraft"
                  class="form-select"
                  :disabled="!canEdit"
                  @change="metadataDirty = true"
                >
                  <option value="">– Nicht angegeben –</option>
                  <option v-for="st in ALL_PORTFOLIO_LIFECYCLE_STATUSES" :key="st" :value="st">
                    {{ PORTFOLIO_LIFECYCLE_LABELS[st] }}
                  </option>
                </select>
              </div>

              <div v-if="timelineMarks.marks.length > 0" class="timeline" role="img" aria-label="Zeitleiste der Termine">
                <div class="timeline-track">
                  <span v-if="timelineMarks.today !== null" class="timeline-today" :style="{ left: `${timelineMarks.today}%` }" title="Heute" />
                  <span
                    v-for="m in timelineMarks.marks"
                    :key="m.key"
                    class="timeline-mark"
                    :class="{ below: m.below }"
                    :style="{ left: `${m.left}%` }"
                  >
                    <span class="timeline-dot" />
                    <span class="timeline-label">{{ m.label }}<br />{{ m.date }}</span>
                  </span>
                </div>
              </div>
              <p v-else class="form-hint">Trage mindestens zwei Termine ein, dann erscheint hier die Zeitleiste.</p>

              <h5 class="lifecycle-subtitle">Plantermine (Soll)</h5>
              <div class="planned-grid">
                <div class="form-group">
                  <label class="form-label" for="meta-plan-intro">Beginn der Einführung</label>
                  <input
                    id="meta-plan-intro"
                    v-model="plannedIntroDraft"
                    type="date"
                    class="form-input"
                    :class="{ invalid: !!plannedDatesOrderError }"
                    :disabled="!canEdit"
                    @input="metadataDirty = true"
                  />
                </div>
                <div class="form-group">
                  <label class="form-label" for="meta-plan-golive">Produktivstart</label>
                  <input
                    id="meta-plan-golive"
                    v-model="plannedGoLiveDraft"
                    type="date"
                    class="form-input"
                    :class="{ invalid: !!plannedDatesOrderError }"
                    :disabled="!canEdit"
                    @input="metadataDirty = true"
                  />
                </div>
                <div class="form-group">
                  <label class="form-label" for="meta-plan-phaseout">Beginn des Phase-outs</label>
                  <input
                    id="meta-plan-phaseout"
                    v-model="plannedPhaseOutDraft"
                    type="date"
                    class="form-input"
                    :class="{ invalid: !!plannedDatesOrderError }"
                    :disabled="!canEdit"
                    @input="metadataDirty = true"
                  />
                </div>
                <div class="form-group">
                  <label class="form-label" for="meta-plan-retire">Stilllegung</label>
                  <input
                    id="meta-plan-retire"
                    v-model="plannedRetireDraft"
                    type="date"
                    class="form-input"
                    :class="{ invalid: !!plannedDatesOrderError }"
                    :disabled="!canEdit"
                    @input="metadataDirty = true"
                  />
                </div>
              </div>
              <p v-if="plannedDatesOrderError" class="form-error" role="alert">
                <AlertTriangle :size="12" /> {{ plannedDatesOrderError }}
              </p>
              <p v-else class="form-hint">
                Die Plantermine müssen chronologisch sein; gleiche Kalendertage sind zulässig.
              </p>

              <h5 class="lifecycle-subtitle">Bestehende Termine (Ist &amp; EoL)</h5>
              <div class="planned-grid actual-grid">
                <div class="form-group">
                  <label class="form-label" for="meta-intro">Tatsächliches Einführungsdatum</label>
                  <input
                    id="meta-intro"
                    v-model="introDateDraft"
                    type="date"
                    class="form-input"
                    :disabled="!canEdit"
                    @input="metadataDirty = true"
                  />
                </div>
                <div class="form-group">
                  <label class="form-label" for="meta-retire">Tatsächliches Stilllegungsdatum</label>
                  <input
                    id="meta-retire"
                    v-model="retireDateDraft"
                    type="date"
                    class="form-input"
                    :disabled="!canEdit"
                    @input="metadataDirty = true"
                  />
                </div>
                <div class="form-group">
                  <label class="form-label" for="meta-eol">EoL-Datum (End of Life)</label>
                  <input
                    id="meta-eol"
                    v-model="eolDateDraft"
                    type="date"
                    class="form-input"
                    :disabled="!canEdit"
                    @input="metadataDirty = true"
                  />
                </div>
              </div>
              <p class="form-hint">
                Das tatsächliche Stilllegungsdatum lässt den Plantermin «Stilllegung» für den Soll-Ist-Vergleich
                unverändert. Das EoL-Datum ist unabhängig von der Reihenfolge der Plantermine.
              </p>
            </section>
          </form>

          <!-- Kosten: eigene + anteilige Technologiekosten -->
          <section class="sub-card cost-card" aria-label="Kostenübersicht">
            <h4 class="sub-card-title"><Cpu :size="14" /> Kosten</h4>
            <dl class="cost-summary">
              <div>
                <dt>Eigene Kosten</dt>
                <dd>{{ formatPortfolioCurrency(item.annualOperatingCost, config.currencyCode) }}</dd>
              </div>
              <div>
                <dt>Anteilige Technologiekosten</dt>
                <dd>{{ formatPortfolioCurrency(item.allocatedTechnologyCost, config.currencyCode) }}</dd>
              </div>
              <div class="cost-total">
                <dt>Total</dt>
                <dd>{{ formatPortfolioCurrency(item.totalAnnualCost, config.currencyCode) }}</dd>
              </div>
            </dl>
            <p v-if="item.lifecycleStatus === 'Retired'" class="muted-note">
              Ausgemusterte Applikationen erhalten keinen Anteil an den Technologiekosten.
            </p>
            <p v-else-if="(item.technologyCostShares?.length ?? 0) === 0" class="muted-note">
              Für die verknüpften Technologien sind keine jährlichen Kosten erfasst.
            </p>
            <table v-else class="cost-table">
              <thead>
                <tr>
                  <th>Technologieelement</th>
                  <th class="num">Jahreskosten</th>
                  <th class="num">Geteilt durch</th>
                  <th class="num">Anteil</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="s in item.technologyCostShares" :key="s.elementId">
                  <td>
                    <button type="button" class="link-btn" @click="nav.openTechnology(s.elementId)">{{ s.title }}</button>
                    <span class="chip-sub">
                      · {{ s.linkKind === 'DirectServing' ? 'direkt' : s.linkKind === 'ViaTechnologyService' ? 'über Technology Service' : 'abgeleitet' }}
                    </span>
                  </td>
                  <td class="num">{{ formatPortfolioCurrency(s.annualCost, config.currencyCode) }}</td>
                  <td class="num">{{ s.sharedByApplications }}</td>
                  <td class="num">{{ formatPortfolioCurrency(s.share, config.currencyCode) }}</td>
                </tr>
              </tbody>
            </table>
          </section>

          <!-- Verknüpfte Elemente (Capabilities, Technologien, Flows, Interfaces) -->
          <section class="sub-card">
            <h4 class="sub-card-title"><Layers :size="14" /> Modellverknüpfungen</h4>
            <div class="relations-grid">
              <div class="rel-box">
                <div class="rel-label">Capabilities (direkte Realization)</div>
                <div v-if="(item.capabilities?.length ?? 0) === 0" class="warn-inline">
                  Keine Capability zugeordnet
                </div>
                <div v-else class="chip-wrap">
                  <span v-for="c in item.capabilities" :key="c.elementId" class="info-chip">
                    {{ c.title }}
                  </span>
                </div>
              </div>

              <div class="rel-box">
                <div class="rel-label">Technologien (Serving / Technology Service)</div>
                <div v-if="(item.technologies?.length ?? 0) === 0" class="muted-note">
                  Keine Technologie verknüpft
                </div>
                <div v-else class="chip-wrap">
                  <button
                    v-for="t in item.technologies"
                    :key="t.elementId"
                    type="button"
                    class="tech-jump-chip"
                    :title="
                      t.linkKind === 'ViaTechnologyService' && t.viaTechnologyServiceTitle
                        ? `Über Technology Service: ${t.viaTechnologyServiceTitle}`
                        : 'Direkte Serving-Beziehung'
                    "
                    @click="nav.openTechnology(t.elementId)"
                  >
                    <Cpu :size="11" />
                    <span>{{ t.title }}</span>
                    <span v-if="t.technologyStandardStatus" class="chip-sub">
                      · {{ TECHNOLOGY_STANDARD_STATUS_LABELS[t.technologyStandardStatus] }}
                    </span>
                    <span v-if="t.vendorSupportEndDate" class="chip-sub">
                      · EoS {{ t.vendorSupportEndDate }}
                    </span>
                  </button>
                </div>
              </div>

              <div class="rel-box">
                <div class="rel-label">Application Interfaces ({{ item.applicationInterfaces?.length ?? 0 }})</div>
                <div v-if="(item.applicationInterfaces?.length ?? 0) === 0" class="muted-note">
                  Keine Application Interfaces verknüpft
                </div>
                <div v-else class="chip-wrap">
                  <span v-for="iface in item.applicationInterfaces" :key="iface.elementId" class="info-chip">
                    {{ iface.title }}
                  </span>
                </div>
              </div>

              <div class="rel-box">
                <div class="rel-label">Flow-Beziehungen ({{ item.flows?.length ?? 0 }})</div>
                <div v-if="(item.flows?.length ?? 0) === 0" class="muted-note">
                  Keine Flow-Beziehungen vorhanden
                </div>
                <div v-else class="chip-wrap">
                  <span v-for="fl in item.flows" :key="fl.relationshipId" class="info-chip">
                    {{ fl.direction === 'Outgoing' ? '→' : '←' }} {{ fl.otherElementTitle }}
                    <template v-if="fl.name">({{ fl.name }})</template>
                  </span>
                </div>
              </div>
            </div>
          </section>
        </template>

        <!-- Tab: Zielbild & Ausnahmen -->
        <template v-else-if="activeTab === 'target'">
          <section class="sub-card">
            <div class="sub-card-head">
              <h4 class="sub-card-title"><Target :size="14" /> Zielbildstatus nach Plateau</h4>
              <span v-if="config.activePlateauTitle" class="sub-card-meta">
                Aktives Zielbild des Workspaces: <strong>{{ config.activePlateauTitle }}</strong>
              </span>
            </div>
            <p v-if="workspace.portfolioPlateaus.length === 0" class="muted-note">
              Noch kein ArchiMate Plateau im Workspace vorhanden. Lege ein Plateau-Element an, um Zielbildstatus zu pflegen.
            </p>
            <table v-else class="plateau-table">
              <thead>
                <tr><th scope="col">Plateau</th><th scope="col">Status</th></tr>
              </thead>
              <tbody>
                <tr v-for="p in workspace.portfolioPlateaus" :key="p.elementId">
                  <td>
                    {{ p.title }}
                    <span v-if="p.elementId === config.activePlateauElementId" class="active-tag">aktiv</span>
                  </td>
                  <td>
                    <select
                      class="form-select"
                      :value="plateauDrafts[p.elementId] ?? ''"
                      :disabled="!canEdit"
                      :aria-label="`Zielbildstatus im Plateau ${p.title}`"
                      @change="setPlateauDraft(p.elementId, ($event.target as HTMLSelectElement).value as PortfolioTargetStatus | '')"
                    >
                      <option value="">– Nicht zugeordnet –</option>
                      <option v-for="st in ALL_PORTFOLIO_TARGET_STATUSES" :key="st" :value="st">
                        {{ PORTFOLIO_TARGET_STATUS_LABELS[st] }}
                      </option>
                    </select>
                  </td>
                </tr>
              </tbody>
            </table>
          </section>

          <section class="sub-card succession-card">
            <div class="sub-card-head">
              <h4 class="sub-card-title"><GitBranch :size="14" /> Nachfolge</h4>
              <span class="succ-status" :class="successors.length ? 'assigned' : retiredWithoutSuccessor ? 'none' : 'open'">
                {{
                  successors.length
                    ? `Wird abgelöst durch ${successors.length} Applikation${successors.length === 1 ? '' : 'en'}`
                    : retiredWithoutSuccessor
                      ? 'Ersatzlose Stilllegung'
                      : 'Nachfolge offen'
                }}
              </span>
            </div>

            <div v-if="successors.length === 0" class="succ-mode-row" role="radiogroup" aria-label="Nachfolgestatus">
              <label class="succ-mode">
                <input
                  type="radio"
                  name="succ-mode"
                  :checked="!retiredWithoutSuccessor"
                  :disabled="!canEdit || savingSuccession"
                  @change="setRetiredWithoutSuccessor(false)"
                />
                Nachfolge offen
              </label>
              <label class="succ-mode">
                <input
                  type="radio"
                  name="succ-mode"
                  :checked="retiredWithoutSuccessor"
                  :disabled="!canEdit || savingSuccession"
                  @change="setRetiredWithoutSuccessor(true)"
                />
                Ersatzlose Stilllegung
              </label>
            </div>
            <p v-else class="form-hint">
              «Ersatzlose Stilllegung» ist gesperrt, solange Nachfolger zugeordnet sind.
            </p>

            <h5 class="lifecycle-subtitle">Wird abgelöst durch</h5>
            <p v-if="successors.length === 0" class="muted-note">Keine Nachfolger zugeordnet.</p>
            <ul v-else class="succ-list">
              <li v-for="s in successors" :key="s.id" class="succ-item" :class="{ editing: editingSuccessionId === s.id }">
                <div class="succ-main">
                  <button type="button" class="succ-link" @click="nav.openApplication(s.successorElementId)">
                    {{ s.successorTitle || '(unbenannt)' }}
                  </button>
                  <span v-if="s.successorPackagePath" class="succ-path">{{ s.successorPackagePath }}</span>
                  <p class="succ-scope">
                    <span class="succ-scope-label">Übernommener Aufgabenbereich:</span>
                    {{ s.scope || '–' }}
                  </p>
                </div>
                <div v-if="canEdit" class="ex-actions">
                  <button type="button" class="icon-btn" title="Bearbeiten" :disabled="savingSuccession" @click="startEditSuccession(s)">
                    <Pencil :size="13" />
                  </button>
                  <button type="button" class="icon-btn danger" title="Zuordnung entfernen" :disabled="savingSuccession" @click="deleteSuccession(s)">
                    <Trash2 :size="13" />
                  </button>
                </div>
              </li>
            </ul>

            <form v-if="canEdit && !retiredWithoutSuccessor" class="ex-form" @submit.prevent="saveSuccession">
              <div class="ex-form-head">
                <strong class="sub-card-title">
                  <component :is="editingSuccessionId ? Pencil : Plus" :size="13" />
                  {{ editingSuccessionId ? 'Nachfolgezuordnung bearbeiten' : 'Nachfolger hinzufügen' }}
                </strong>
              </div>
              <div class="meta-grid">
                <div class="form-group">
                  <label class="form-label" for="succ-successor">Nachfolger-Applikation</label>
                  <select
                    id="succ-successor"
                    v-model="succSuccessorDraft"
                    class="form-select"
                    @change="succDirty = true"
                  >
                    <option value="">– Applikation wählen –</option>
                    <option v-for="c in successorCandidates" :key="c.elementId" :value="c.elementId">
                      {{ c.title }}{{ c.packagePath ? ` (${c.packagePath})` : '' }}
                    </option>
                  </select>
                </div>
                <div class="form-group">
                  <label class="form-label" for="succ-scope">Übernommener Aufgabenbereich (optional)</label>
                  <input
                    id="succ-scope"
                    v-model="succScopeDraft"
                    type="text"
                    maxlength="500"
                    class="form-input"
                    placeholder="z. B. Kundenstammdaten"
                    @input="succDirty = true"
                  />
                </div>
              </div>
              <p v-if="successorCandidates.length === 0" class="form-hint">
                Keine weiteren Applikationen wählbar (bereits zugeordnet oder würde einen Zyklus erzeugen).
              </p>
              <div class="succ-form-actions">
                <button v-if="editingSuccessionId" type="button" class="btn btn-ghost" @click="resetSuccessionForm">
                  Abbrechen
                </button>
                <button class="btn btn-primary" type="submit" :disabled="savingSuccession || !succSuccessorDraft">
                  <Check :size="14" /> {{ editingSuccessionId ? 'Änderung speichern' : 'Nachfolger zuordnen' }}
                </button>
              </div>
            </form>

            <h5 class="lifecycle-subtitle">Löst ab</h5>
            <p v-if="predecessors.length === 0" class="muted-note">Diese Applikation löst keine andere Applikation ab.</p>
            <ul v-else class="succ-list">
              <li v-for="p in predecessors" :key="p.id" class="succ-item">
                <div class="succ-main">
                  <button type="button" class="succ-link" @click="nav.openApplication(p.predecessorElementId)">
                    {{ p.predecessorTitle || '(unbenannt)' }} <ArrowRight :size="12" />
                  </button>
                  <span v-if="p.predecessorPackagePath" class="succ-path">{{ p.predecessorPackagePath }}</span>
                  <p class="succ-scope">
                    <span class="succ-scope-label">Übernommener Aufgabenbereich:</span>
                    {{ p.scope || '–' }}
                  </p>
                </div>
              </li>
            </ul>
            <p class="form-hint">«Löst ab» wird automatisch aus den Zuordnungen der Vorgänger abgeleitet und ist hier schreibgeschützt.</p>
          </section>

          <div class="exceptions-wrap">
            <div class="ex-list-head">
              <h4 class="sub-card-title"><AlertTriangle :size="14" /> Architektur-Ausnahmen</h4>
              <button v-if="canEdit && !showExceptionForm" type="button" class="btn btn-xs btn-secondary" @click="startNewException">
                <Plus :size="12" /> Ausnahme
              </button>
            </div>
            <div v-if="(item.exceptions ?? []).length === 0" class="muted-note">
              Für diese Applikation sind aktuell keine Ausnahmen erfasst.
            </div>
            <div v-else class="exceptions-list">
              <div
                v-for="ex in item.exceptions"
                :key="ex.id"
                class="exception-card"
                :class="{ closed: !ex.isOpen }"
              >
                <div class="ex-head">
                  <div class="ex-title-row">
                    <strong>{{ ex.title }}</strong>
                    <span class="ex-badge" :class="ex.isOpen ? 'ex-open' : 'ex-closed'">
                      {{ ex.isOpen ? 'Offen' : `Abgeschlossen (${ex.closedAt})` }}
                    </span>
                  </div>
                  <div v-if="canEdit" class="ex-actions">
                    <button
                      v-if="ex.isOpen"
                      type="button"
                      class="btn btn-xs btn-secondary"
                      :disabled="savingException"
                      title="Ausnahme abschliessen (speichert Abschlussdatum)"
                      @click="closeException(ex)"
                    >
                      <Check :size="12" /> Abschliessen
                    </button>
                    <button
                      type="button"
                      class="icon-btn"
                      title="Bearbeiten"
                      @click="startEditException(ex)"
                    >
                      <Pencil :size="13" />
                    </button>
                    <button
                      type="button"
                      class="icon-btn"
                      title="Löschen"
                      :disabled="savingException"
                      @click="deleteException(ex)"
                    >
                      <Trash2 :size="13" />
                    </button>
                  </div>
                </div>
                <p class="ex-rationale">{{ ex.rationale }}</p>
                <div class="ex-meta">
                  <span>Ablaufdatum: <strong>{{ ex.expiresAt || '–' }}</strong></span>
                  <span v-if="ex.linkedElementTitle">
                    Verknüpft:
                    <strong>{{ ex.linkedElementTitle }}</strong>
                    ({{ ex.linkedElementType ? ELEMENT_TYPE_META[ex.linkedElementType]?.label : '' }})
                  </span>
                </div>
              </div>
            </div>

            <form v-if="canEdit && showExceptionForm" class="ex-form" @submit.prevent="saveException">
              <div class="ex-form-head">
                <h4 class="sub-card-title">
                  {{ editingExceptionId ? 'Ausnahme bearbeiten' : 'Neue Ausnahme erfassen' }}
                </h4>
                <button
                  v-if="editingExceptionId"
                  type="button"
                  class="btn btn-xs btn-ghost"
                  @click="resetExceptionForm"
                >
                  Abbrechen
                </button>
              </div>
              <div class="meta-grid">
                <div class="form-group">
                  <label class="form-label" for="ex-title">Titel *</label>
                  <input
                    id="ex-title"
                    v-model="exTitleDraft"
                    type="text"
                    maxlength="200"
                    class="form-input"
                    placeholder="z. B. Übergangsbetrieb ohne SSO"
                    @input="exDirty = true"
                  />
                </div>
                <div class="form-group">
                  <label class="form-label" for="ex-expires">Ablaufdatum</label>
                  <input
                    id="ex-expires"
                    v-model="exExpiresAtDraft"
                    type="date"
                    class="form-input"
                    @input="exDirty = true"
                  />
                </div>
                <div class="form-group">
                  <label class="form-label" for="ex-link">Verknüpftes Constraint / Assessment</label>
                  <select
                    id="ex-link"
                    v-model="exLinkedElementIdDraft"
                    class="form-select"
                    @change="exDirty = true"
                  >
                    <option value="">– Keine Verknüpfung –</option>
                    <option
                      v-for="opt in workspace.portfolioExceptionLinkTargets"
                      :key="opt.elementId"
                      :value="opt.elementId"
                    >
                      {{ opt.title }} ({{ ELEMENT_TYPE_META[opt.elementType]?.label || opt.elementType }})
                    </option>
                  </select>
                </div>
                <div v-if="editingExceptionId" class="form-group">
                  <label class="form-label" for="ex-closed">Abschlussdatum (leer = offen)</label>
                  <input
                    id="ex-closed"
                    v-model="exClosedAtDraft"
                    type="date"
                    class="form-input"
                    @input="exDirty = true"
                  />
                </div>
              </div>
              <div class="form-group">
                <label class="form-label" for="ex-rationale">Begründung *</label>
                <textarea
                  id="ex-rationale"
                  v-model="exRationaleDraft"
                  rows="3"
                  maxlength="2000"
                  class="form-textarea"
                  placeholder="Begründung, Kompensationsmassnahmen und geplanter Abbau …"
                  @input="exDirty = true"
                />
              </div>
              <div>
                <button class="btn btn-primary btn-sm" type="submit" :disabled="savingException">
                  <Plus v-if="!editingExceptionId" :size="13" />
                  <Save v-else :size="13" />
                  {{ editingExceptionId ? 'Änderungen speichern' : 'Ausnahme hinzufügen' }}
                </button>
              </div>
            </form>
          </div>
        </template>

        <!-- Tab: Historie -->
        <template v-else-if="activeTab === 'history'">
          <div v-if="loadingHistory" class="history-loading">Änderungshistorie wird geladen …</div>
          <div v-else-if="historyEntries.length === 0" class="history-empty">
            Für diese Applikation sind noch keine protokollierten Änderungen vorhanden.
          </div>
          <div v-else class="history-list">
            <div v-for="entry in historyEntries" :key="entry.id" class="history-item">
              <div class="history-head">
                <span class="badge badge-neutral">
                  {{ PORTFOLIO_HISTORY_TYPE_LABELS[entry.changeType] || entry.changeType }}
                </span>
                <span class="history-meta">
                  {{ formatDateTime(entry.changedAt) }} · <strong>{{ entry.changedByDisplayName }}</strong>
                </span>
              </div>
              <div class="history-summary">{{ entry.summary }}</div>
              <div v-if="entry.justification" class="history-just">
                Begründung: {{ entry.justification }}
              </div>
              <button
                type="button"
                class="history-diff-toggle"
                @click="expandedHistoryIds[entry.id] = !expandedHistoryIds[entry.id]"
              >
                {{ expandedHistoryIds[entry.id] ? 'Vorher/Nachher ausblenden' : 'Vorher/Nachher anzeigen' }}
              </button>
              <div v-if="expandedHistoryIds[entry.id]" class="history-diff-grid">
                <div>
                  <div class="diff-label">Bisheriger Wert</div>
                  <pre class="diff-pre">{{ prettyJson(entry.previousValueJson) }}</pre>
                </div>
                <div>
                  <div class="diff-label">Neuer Wert</div>
                  <pre class="diff-pre">{{ prettyJson(entry.newValueJson) }}</pre>
                </div>
              </div>
            </div>
          </div>
        </template>
      </div>

      <!-- One Speichern for the active tab (PF-44, R-01: without the right there is no footer) -->
      <footer v-if="item && config && canEdit && activeTab !== 'history'" class="detail-foot">
        <input
          v-model="noteDraft"
          type="text"
          maxlength="2000"
          class="form-input"
          placeholder="Änderungsnotiz für die Historie (optional) …"
          aria-label="Änderungsnotiz"
        />
        <button
          type="button"
          class="btn btn-primary"
          :disabled="saving || !dirtyTabs[activeTab] || (activeTab === 'data' && !!plannedDatesOrderError)"
          @click="saveTab(activeTab)"
        >
          <Save :size="14" /> {{ saving ? 'Speichert …' : 'Speichern' }}
        </button>
      </footer>
    </section>

    <!-- Unsaved changes (PF-44) -->
    <div v-if="leaveRequest" class="leave-backdrop">
      <div class="leave-dialog" role="alertdialog" aria-modal="true" aria-labelledby="leave-title" aria-describedby="leave-text">
        <h2 id="leave-title">Änderungen speichern?</h2>
        <p id="leave-text">Auf dieser Seite gibt es ungespeicherte Änderungen.</p>
        <div class="leave-actions">
          <button type="button" class="btn btn-ghost btn-sm" @click="leaveRequest = null">Abbrechen</button>
          <button type="button" class="btn btn-secondary btn-sm" @click="leaveDiscard">Verwerfen</button>
          <button type="button" class="btn btn-primary btn-sm" :disabled="saving" @click="leaveSave">Speichern</button>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.detail-page {
  flex: 1;
  min-width: 0;
  min-height: 0;
  display: flex;
  background: var(--bg-app);
  position: relative;
}

.detail-page.is-embedded {
  background: transparent;
}

.detail-page.is-embedded .metrics {
  padding-top: 12px;
}

.detail-list {
  flex: 0 0 240px;
  width: 240px;
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 10px;
  border-right: 1px solid var(--border);
  background: var(--bg-surface);
}

.detail-list-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.list-search {
  width: 100%;
}

.detail-list-items {
  flex: 1;
  min-height: 0;
  margin: 0;
  padding: 0;
  list-style: none;
  overflow-y: auto;
}

.detail-list-item {
  display: block;
  width: 100%;
  padding: 6px 8px;
  border: 0;
  border-left: 3px solid transparent;
  border-radius: var(--radius-sm);
  background: transparent;
  font: inherit;
  font-size: 12.5px;
  text-align: left;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
  cursor: pointer;
}

.detail-list-item:hover {
  background: var(--bg-hover);
}

.detail-list-item.active {
  border-left-color: var(--accent);
  background: var(--accent-soft);
  font-weight: 700;
}

.detail-list-empty {
  padding: 8px;
  font-size: 12px;
  color: var(--text-muted);
}

.detail-main {
  flex: 1;
  min-width: 0;
  min-height: 0;
  display: flex;
  flex-direction: column;
  container-type: inline-size;
  container-name: detail;
}

.detail-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  padding: 10px 16px 6px;
  flex-shrink: 0;
}

.detail-head-left,
.detail-head-right {
  display: flex;
  align-items: center;
  gap: 6px;
  min-width: 0;
}

.crumbs {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
}

.back-link {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  padding: 2px 4px;
  border: 0;
  border-radius: var(--radius-sm);
  background: transparent;
  color: var(--text-secondary);
  font: inherit;
  font-size: 12.5px;
  font-weight: 600;
  white-space: nowrap;
  cursor: pointer;
}

.back-link:hover {
  background: var(--bg-hover);
  color: var(--text-primary);
}

.crumb-sep {
  color: var(--text-muted);
}

.crumb-title {
  margin: 0;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  font-size: 16px;
  font-weight: 700;
}

.alias-tag {
  flex: none;
  padding: 1px 6px;
  border: 1px solid var(--border);
  border-radius: 4px;
  background: var(--bg-subtle);
  color: var(--text-muted);
  font-size: 11px;
}

.position {
  margin-right: 4px;
  font-size: 11.5px;
  color: var(--text-muted);
  font-variant-numeric: tabular-nums;
}

.readonly-tag {
  background: var(--warning-soft);
  color: #92400e;
  padding: 1px 7px;
  border-radius: 999px;
  font-weight: 600;
  font-size: 11px;
  white-space: nowrap;
}

.metrics {
  display: flex;
  flex-wrap: wrap;
  gap: 4px 24px;
  margin: 0;
  padding: 2px 16px 10px;
  flex-shrink: 0;
}

.metric {
  display: flex;
  align-items: baseline;
  gap: 6px;
  font-size: 12.5px;
}

.metric dt {
  color: var(--text-muted);
}

.metric dd {
  margin: 0;
  font-weight: 600;
  color: var(--text-primary);
}

.metric dd.warn {
  color: #92400e;
}

.link-btn {
  padding: 0;
  border: 0;
  background: none;
  color: var(--accent);
  font: inherit;
  font-weight: 600;
  cursor: pointer;
}

.link-btn:hover {
  text-decoration: underline;
}

.detail-tabs {
  display: flex;
  flex-wrap: wrap;
  gap: 2px;
  padding: 0 12px;
  background: var(--bg-subtle);
  border-top: 1px solid var(--border);
  border-bottom: 1px solid var(--border);
  flex-shrink: 0;
}

.detail-tab {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  padding: 9px 12px;
  border: 0;
  border-bottom: 2px solid transparent;
  background: transparent;
  font: inherit;
  font-size: 12.5px;
  font-weight: 600;
  color: var(--text-secondary);
  cursor: pointer;
  white-space: nowrap;
}

.detail-tab.active {
  color: var(--accent);
  border-bottom-color: var(--accent);
}

.dirty-dot {
  width: 7px;
  height: 7px;
  border-radius: 999px;
  background: #d97706;
}

.detail-content {
  flex: 1;
  min-height: 0;
  padding: 14px 16px 18px;
  overflow-y: auto;
}

.detail-missing {
  padding: 28px;
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: 10px;
  color: var(--text-secondary);
}

.detail-foot {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 10px 16px;
  border-top: 1px solid var(--border);
  background: var(--bg-surface);
  flex-shrink: 0;
}

.detail-foot .form-input {
  flex: 1;
}

.ex-list-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 8px;
}

.plateau-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 12.5px;
}

.plateau-table th,
.plateau-table td {
  padding: 6px 8px;
  border-bottom: 1px solid var(--border);
  text-align: left;
}

.plateau-table th {
  color: var(--text-secondary);
  font-weight: 600;
}

.active-tag {
  margin-left: 6px;
  padding: 0 6px;
  border-radius: 999px;
  background: var(--accent-soft);
  color: var(--accent);
  font-size: 10.5px;
  font-weight: 700;
}

.timeline {
  padding: 22px 28px 26px;
}

.timeline-track {
  position: relative;
  height: 2px;
  background: var(--border-strong);
}

.timeline-mark {
  position: absolute;
  top: 0;
  transform: translateX(-50%);
}

.timeline-dot {
  position: absolute;
  top: -4px;
  left: -5px;
  width: 10px;
  height: 10px;
  border-radius: 999px;
  background: var(--accent);
}

.timeline-label {
  position: absolute;
  bottom: 10px;
  left: 0;
  transform: translateX(-50%);
  font-size: 10.5px;
  line-height: 1.25;
  text-align: center;
  white-space: nowrap;
  color: var(--text-secondary);
}

.timeline-mark.below .timeline-label {
  bottom: auto;
  top: 10px;
}

.timeline-today {
  position: absolute;
  top: -8px;
  width: 2px;
  height: 18px;
  background: #dc2626;
}

.leave-backdrop {
  position: absolute;
  inset: 0;
  z-index: 40;
  display: flex;
  align-items: center;
  justify-content: center;
  background: rgba(15, 23, 42, 0.3);
}

.leave-dialog {
  width: min(380px, calc(100% - 32px));
  padding: 18px 20px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  box-shadow: var(--shadow-lg);
}

.leave-dialog h2 {
  margin: 0 0 6px;
  font-size: 15px;
}

.leave-dialog p {
  margin: 0 0 14px;
  font-size: 13px;
  color: var(--text-secondary);
}

.leave-actions {
  display: flex;
  justify-content: flex-end;
  gap: 8px;
}

/* PF-41: both groups of suitability next to each other from 1100 px of content width, otherwise stacked */
.dimensions-grid {
  grid-template-columns: 1fr;
}

@container detail (min-width: 1100px) {
  .dimensions-grid {
    grid-template-columns: 1fr 1fr;
  }
}

@container detail (max-width: 700px) {
  .live-preview-bar,
  .meta-grid {
    grid-template-columns: 1fr;
  }
}

.live-preview-bar {
  display: grid;
  grid-template-columns: repeat(3, 1fr);
  gap: 10px;
  padding: 12px 14px;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  border-radius: 8px;
  margin-bottom: 10px;
}

.preview-metric {
  display: flex;
  flex-direction: column;
  gap: 3px;
}

.metric-label {
  font-size: 11px;
  font-weight: 600;
  color: var(--text-muted);
  text-transform: uppercase;
  letter-spacing: 0.03em;
}

.preview-metric strong {
  font-size: 18px;
  color: var(--text-primary);
}

.metric-sub {
  font-size: 11px;
  color: var(--text-muted);
}

.rec-pill {
  display: inline-flex;
  align-items: center;
  width: fit-content;
  padding: 3px 10px;
  border-radius: 999px;
  border: 1px solid transparent;
  font-size: 12px;
  font-weight: 700;
}

.rec-pill-lg {
  font-size: 13.5px;
  padding: 5px 12px;
}

.scale-legend {
  margin: 0 0 12px;
  font-size: 11.5px;
  color: var(--text-muted);
}

.dimensions-grid {
  display: grid;
  gap: 16px;
}

.dim-section {
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 12px;
  background: var(--bg-surface);
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.dim-title {
  margin: 0;
  font-size: 13.5px;
  font-weight: 700;
  color: var(--text-primary);
  padding-bottom: 6px;
  border-bottom: 1px solid var(--border);
}

.empty-dim {
  font-size: 12px;
  color: var(--text-muted);
}

.criterion-row {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 10px;
  padding-bottom: 8px;
  border-bottom: 1px dashed var(--border);
}

.criterion-row:last-child {
  border-bottom: 0;
  padding-bottom: 0;
}

.criterion-info {
  min-width: 0;
  flex: 1;
}

.criterion-name {
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: 12.5px;
  font-weight: 600;
}

.weight-pill {
  font-size: 10.5px;
  color: var(--text-muted);
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  padding: 0 5px;
  border-radius: 4px;
  font-weight: 500;
}

.criterion-desc {
  margin: 2px 0 0;
  font-size: 11px;
  color: var(--text-muted);
  line-height: 1.35;
}

.score-buttons {
  display: inline-flex;
  gap: 3px;
  flex-shrink: 0;
}

.score-btn {
  width: 26px;
  height: 26px;
  border-radius: 6px;
  border: 1px solid var(--border-strong);
  background: var(--bg-surface);
  color: var(--text-secondary);
  font-size: 12px;
  font-weight: 600;
  cursor: pointer;
}

.score-btn:hover:not(:disabled) {
  border-color: var(--accent);
  color: var(--accent);
}

.score-btn.active {
  background: var(--accent);
  border-color: var(--accent);
  color: #ffffff;
}

.score-btn-clear.active {
  background: #64748b;
  border-color: #64748b;
  color: #ffffff;
}

.score-btn:disabled {
  opacity: 0.65;
  cursor: not-allowed;
}

.rec-panel {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.auto-rec-card,
.manual-rec-card {
  border: 1px solid var(--border);
  border-radius: 9px;
  padding: 14px 16px;
  background: var(--bg-surface);
}

.card-eyebrow {
  font-size: 11px;
  font-weight: 700;
  text-transform: uppercase;
  letter-spacing: 0.04em;
  color: var(--text-muted);
  margin-bottom: 8px;
}

.auto-rec-head {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 12px;
  margin-bottom: 8px;
}

.auto-rec-scores {
  font-size: 12.5px;
  color: var(--text-secondary);
}

.guidance-summary {
  margin: 0 0 6px;
  font-size: 13px;
  color: var(--text-primary);
}

.guidance-list {
  margin: 0;
  padding-left: 18px;
  font-size: 12.5px;
  color: var(--text-secondary);
}

.guidance-list li {
  margin: 3px 0;
}

.manual-hint {
  margin: 0 0 10px;
  font-size: 12px;
  color: var(--text-muted);
}

.active-override-banner {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 9px 12px;
  border-radius: 7px;
  background: #eff6ff;
  border: 1px solid #bfdbfe;
  color: #1e3a8a;
  font-size: 12.5px;
  margin-bottom: 12px;
}

.override-meta {
  font-size: 11.5px;
  color: #3b82f6;
}

.manual-actions {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-top: 8px;
}

.lifecycle-note {
  margin: 12px 0 0;
  font-size: 11.5px;
  color: var(--text-muted);
  font-style: italic;
}

.meta-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
}

.inline-suggest-btn {
  margin-left: 8px;
  border: 0;
  background: none;
  color: var(--accent);
  font-size: 11px;
  font-weight: 600;
  cursor: pointer;
  padding: 0;
  text-decoration: underline;
}

.history-loading,
.history-empty {
  padding: 24px;
  text-align: center;
  color: var(--text-muted);
  font-size: 13px;
}

.history-list {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.history-item {
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 10px 12px;
  background: var(--bg-subtle);
  display: flex;
  flex-direction: column;
  gap: 5px;
}

.history-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  font-size: 11.5px;
}

.history-meta {
  color: var(--text-muted);
}

.history-summary {
  font-size: 12.5px;
  font-weight: 600;
  color: var(--text-primary);
}

.history-just {
  font-size: 12px;
  color: var(--text-secondary);
  background: var(--bg-surface);
  border-left: 3px solid var(--accent);
  padding: 5px 9px;
  border-radius: 4px;
}

.history-diff-toggle {
  align-self: flex-start;
  border: 0;
  background: none;
  color: var(--accent);
  font-size: 11.5px;
  font-weight: 600;
  cursor: pointer;
  padding: 0;
}

.history-diff-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 8px;
  margin-top: 4px;
}

.diff-label {
  font-size: 11px;
  font-weight: 600;
  color: var(--text-muted);
  margin-bottom: 3px;
}

.diff-pre {
  margin: 0;
  padding: 8px;
  border-radius: 6px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  font-family: var(--font-mono);
  font-size: 10.5px;
  max-height: 180px;
  overflow: auto;
  white-space: pre-wrap;
  word-break: break-word;
}

.tab-count {
  padding: 0 5px;
  border-radius: 999px;
  background: #fef3c7;
  color: #92400e;
  font-size: 10.5px;
  font-weight: 700;
}

.external-update-banner {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  padding: 8px 18px;
  background: #fffbeb;
  border-bottom: 1px solid #fde68a;
  color: #92400e;
  font-size: 12px;
}

.external-update-text {
  display: inline-flex;
  align-items: center;
  gap: 6px;
}

.sub-card {
  margin-top: 14px;
  padding: 12px 14px;
  border: 1px solid var(--border);
  border-radius: 9px;
  background: var(--bg-subtle);
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.sub-card-head,
.review-row-head,
.ex-form-head {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.sub-card-title {
  margin: 0;
  font-size: 13px;
  font-weight: 700;
  display: inline-flex;
  align-items: center;
  gap: 6px;
}

.cost-summary {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 10px;
  margin: 0;
}

.cost-summary dt {
  font-size: 11px;
  color: var(--text-muted);
}

.cost-summary dd {
  margin: 2px 0 0;
  font-size: 14px;
  font-weight: 600;
  font-variant-numeric: tabular-nums;
}

.cost-total dd {
  color: var(--accent);
}

.cost-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 12px;
}

.cost-table th,
.cost-table td {
  padding: 4px 6px;
  border-bottom: 1px solid var(--border);
  text-align: left;
}

.cost-table .num {
  text-align: right;
  font-variant-numeric: tabular-nums;
}

.sub-card-meta,
.muted-note {
  margin: 0;
  font-size: 12px;
  color: var(--text-muted);
}


.plateau-chip-row,
.chip-wrap {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}

.info-chip {
  font-size: 11.5px;
  padding: 3px 8px;
  border-radius: 6px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
}

.tech-jump-chip {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  font-size: 11.5px;
  padding: 3px 8px;
  border-radius: 6px;
  background: var(--bg-surface);
  border: 1px solid var(--border-strong);
  color: var(--text-primary);
  cursor: pointer;
}

.tech-jump-chip:hover {
  border-color: var(--accent);
  background: #f0f9ff;
}

.chip-sub {
  color: var(--text-muted);
  font-size: 11px;
}

.relations-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 10px;
}

.rel-box {
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: 7px;
  padding: 8px 10px;
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.rel-label {
  font-size: 11px;
  font-weight: 700;
  color: var(--text-secondary);
}

.warn-inline {
  font-size: 11.5px;
  font-weight: 600;
  color: #92400e;
  background: #fef3c7;
  padding: 3px 7px;
  border-radius: 5px;
  width: fit-content;
}



.exceptions-wrap {
  display: flex;
  flex-direction: column;
  gap: 14px;
  margin-top: 16px;
}

.exceptions-list {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.exception-card {
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 10px 12px;
  background: var(--bg-surface);
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.exception-card.closed {
  background: var(--bg-subtle);
  opacity: 0.85;
}

.ex-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 8px;
}

.ex-title-row {
  display: flex;
  align-items: center;
  gap: 8px;
}

.ex-badge {
  font-size: 10.5px;
  font-weight: 600;
  padding: 2px 7px;
  border-radius: 999px;
}

.ex-open {
  background: #fef3c7;
  color: #92400e;
}

.ex-closed {
  background: #dcfce7;
  color: #166534;
}

.ex-actions {
  display: inline-flex;
  align-items: center;
  gap: 4px;
}

.ex-rationale {
  margin: 0;
  font-size: 12.5px;
  color: var(--text-primary);
  white-space: pre-wrap;
}

.ex-meta {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
  font-size: 11.5px;
  color: var(--text-muted);
}

.ex-form {
  border-top: 1px solid var(--border);
  padding-top: 12px;
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.lifecycle-subtitle {
  margin: 4px 0 0;
  font-size: 11.5px;
  font-weight: 700;
  text-transform: uppercase;
  letter-spacing: 0.04em;
  color: var(--text-muted);
}

.lifecycle-phase {
  max-width: 50%;
}

.planned-grid {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 10px;
}

.planned-grid.actual-grid {
  grid-template-columns: repeat(3, minmax(0, 1fr));
}

.form-input.invalid {
  border-color: var(--danger, #dc2626);
}

.form-error {
  margin: 0;
  font-size: 12px;
  color: var(--danger, #dc2626);
  display: inline-flex;
  align-items: center;
  gap: 4px;
}

.succ-status {
  font-size: 11px;
  font-weight: 600;
  padding: 2px 8px;
  border-radius: 999px;
  background: var(--bg-elevated, var(--bg-subtle));
  border: 1px solid var(--border);
}

.succ-status.assigned {
  border-color: var(--accent);
  color: var(--accent);
}

.succ-status.none {
  color: var(--text-muted);
}

.succ-mode-row {
  display: flex;
  gap: 16px;
  font-size: 12.5px;
}

.succ-mode {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  cursor: pointer;
}

.succ-list {
  list-style: none;
  margin: 0;
  padding: 0;
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.succ-item {
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  gap: 8px;
  padding: 8px 10px;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--bg-surface, #fff);
}

.succ-item.editing {
  border-color: var(--accent);
}

.succ-main {
  display: flex;
  flex-direction: column;
  gap: 2px;
  min-width: 0;
}

.succ-link {
  border: 0;
  background: none;
  padding: 0;
  font-size: 13px;
  font-weight: 600;
  color: var(--accent);
  cursor: pointer;
  display: inline-flex;
  align-items: center;
  gap: 4px;
  text-align: left;
}

.succ-link:hover {
  text-decoration: underline;
}

.succ-path {
  font-size: 11px;
  color: var(--text-muted);
}

.succ-scope {
  margin: 0;
  font-size: 12px;
  color: var(--text-primary);
}

.succ-scope-label {
  color: var(--text-muted);
}

.succ-form-actions {
  display: flex;
  justify-content: flex-end;
  gap: 8px;
}
</style>
