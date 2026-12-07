<script setup lang="ts">
import { computed, onMounted, ref, toRef, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import {
  AlertTriangle,
  CalendarClock,
  CheckCircle2,
  ChevronDown,
  ChevronRight,
  Gauge,
  LayoutGrid,
  MapPin,
  RefreshCw,
  Search,
  ShieldCheck,
  UserRound,
  UserX,
} from 'lucide-vue-next'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import OwnerSelect from '@/components/governance/OwnerSelect.vue'
import QualityScoreBar from '@/components/governance/QualityScoreBar.vue'
import ArchiMateIcon from '@/components/ArchiMateIcon.vue'
import {
  ALL_TECHNOLOGY_STANDARD_STATUSES,
  ALL_VIEW_STATUSES,
  ELEMENT_TYPE_META,
  OWNER_CATEGORY_LABELS,
  QUALITY_LEVEL_LABELS,
  TECHNOLOGY_STANDARD_STATUS_LABELS,
  VIEW_STATUS_LABELS,
  VIEW_TYPE_LABELS,
  isTechnologyElementType,
  type ElementType,
  type OwnedEntityItemDto,
  type QualityIssueDto,
  type TechnologyStandardStatus,
  type ViewStatus,
  type ViewType,
} from '@/types/models'

type AssessTab = 'scores' | 'recommendation' | 'metadata' | 'exceptions' | 'history'

const props = defineProps<{
  focusEntityId?: string | null
}>()

const emit = defineEmits<{
  'open-assess': [payload: { elementId: string; tab?: AssessTab }]
  'open-tech': [elementId: string]
  'open-capability': [elementId: string]
  'open-data': [elementId: string]
  'show-in-diagram': [payload: { entityKind: 'Element' | 'View'; entityId: string }]
}>()

const workspace = useWorkspaceStore()
const toast = useToastStore()
const route = useRoute()
const router = useRouter()

// BN-13: tab and filters survive switching areas (state lives in the workspace store).
const ownershipState = workspace.areaState.quality.ownership
const quickTab = toRef(ownershipState, 'quickTab')
const quickTabInitialized = toRef(ownershipState, 'quickTabInitialized')
const ownerFilter = toRef(ownershipState, 'ownerFilter')
const categoryFilter = toRef(ownershipState, 'categoryFilter')
const qualityFilter = toRef(ownershipState, 'qualityFilter')
/** Preset from the inbox deep link (`?filter=overdue-reviews`): only entities with the "Review überfällig" defect. */
const issueFilter = toRef(ownershipState, 'issueFilter')
const pendingOverdueReviewPreset = ref(route.query.filter === 'overdue-reviews')
/** Preset from the tenant overview (`?issue=MISSING_OWNER`): all entities with exactly that defect. */
const pendingIssuePreset = ref<string | null>(typeof route.query.issue === 'string' && route.query.issue ? route.query.issue : null)
const searchQuery = toRef(ownershipState, 'searchQuery')
const expandedId = ref<string | null>(null)
const busyId = ref<string | null>(null)

const overview = computed(() => workspace.ownershipOverview)
const kpis = computed(() => overview.value?.kpis ?? null)

onMounted(() => {
  void workspace.loadOwnershipOverview(true)
})

watch(
  () => workspace.project?.id,
  () => {
    quickTabInitialized.value = false
    issueFilter.value = 'all'
    void workspace.loadOwnershipOverview(true)
  },
)

/** Applies the inbox preset: "Nur meine" + defect "Review überfällig", then consumes the query parameter. */
function applyOverdueReviewPreset() {
  quickTab.value = 'mine'
  quickTabInitialized.value = true
  ownerFilter.value = 'all'
  categoryFilter.value = 'all'
  qualityFilter.value = 'all'
  issueFilter.value = 'REVIEW_OVERDUE'
  searchQuery.value = ''
  pendingOverdueReviewPreset.value = false
  const next = { ...route.query }
  delete next.filter
  void router.replace({ query: next })
}

watch(
  () => route.query.filter,
  (filter) => {
    if (filter !== 'overdue-reviews') return
    pendingOverdueReviewPreset.value = true
    if (overview.value) applyOverdueReviewPreset()
  },
)

/** Applies the preset of the tenant overview: all entities (not only mine) with the chosen defect, then consumes the parameter. */
function applyIssuePreset() {
  const code = pendingIssuePreset.value
  if (!code) return
  quickTab.value = 'all'
  quickTabInitialized.value = true
  ownerFilter.value = 'all'
  categoryFilter.value = 'all'
  qualityFilter.value = 'all'
  issueFilter.value = code
  searchQuery.value = ''
  pendingIssuePreset.value = null
  const next = { ...route.query }
  delete next.issue
  void router.replace({ query: next })
}

watch(
  () => route.query.issue,
  (issue) => {
    if (typeof issue !== 'string' || !issue) return
    pendingIssuePreset.value = issue
    if (overview.value) applyIssuePreset()
  },
)

// Default tab: "Meine Entitäten" if the user owns anything, otherwise all relevant entities.
watch(
  overview,
  (ov) => {
    if (!ov) return
    if (pendingOverdueReviewPreset.value) {
      applyOverdueReviewPreset()
      return
    }
    if (pendingIssuePreset.value) {
      applyIssuePreset()
      return
    }
    if (quickTabInitialized.value) return
    quickTab.value = ov.kpis.myEntities > 0 ? 'mine' : 'all'
    quickTabInitialized.value = true
  },
  { immediate: true },
)

watch(
  () => [props.focusEntityId, overview.value] as const,
  ([id, ov]) => {
    if (!id || !ov) return
    const item = ov.items.find((i) => i.entityId === id)
    if (!item) return
    quickTab.value = 'all'
    selectRow(item)
    expandedId.value = item.entityId
  },
  { immediate: true },
)

function matchesDepartment(item: OwnedEntityItemDto): boolean {
  const f = workspace.departmentFilter
  if (f === 'all') return true
  const team = item.effectiveOwnerTeamId ?? null
  if (f === 'mine') return !team || workspace.editableTeamIdSet.has(team)
  return team === f
}

const filteredItems = computed(() => {
  const items = overview.value?.items ?? []
  const q = searchQuery.value.trim().toLowerCase()
  return items
    .filter((i) => {
      if (quickTab.value === 'mine' && !workspace.isEntityOwnedByMe(i.ownerUserId)) return false
      if (quickTab.value === 'unassigned' && i.ownerUserId) return false
      if (ownerFilter.value !== 'all') {
        if (ownerFilter.value === '__none__' ? !!i.ownerUserId : i.ownerUserId !== ownerFilter.value) return false
      }
      if (categoryFilter.value !== 'all' && i.category !== categoryFilter.value) return false
      if (issueFilter.value !== 'all' && !i.issues.some((x) => x.code === issueFilter.value)) return false
      if (qualityFilter.value === 'issues' && i.issues.length === 0) return false
      if (qualityFilter.value !== 'all' && qualityFilter.value !== 'issues' && i.qualityLevel !== qualityFilter.value)
        return false
      if (!matchesDepartment(i)) return false
      if (q) {
        const hay = `${i.title} ${i.packagePath} ${i.ownerDisplayName ?? ''} ${typeLabel(i)}`.toLowerCase()
        if (!hay.includes(q)) return false
      }
      return true
    })
    .sort((a, b) => a.qualityScore - b.qualityScore || a.title.localeCompare(b.title))
})

const tabCounts = computed(() => {
  const items = overview.value?.items ?? []
  return {
    mine: items.filter((i) => workspace.isEntityOwnedByMe(i.ownerUserId)).length,
    unassigned: items.filter((i) => !i.ownerUserId).length,
    all: items.length,
  }
})

function typeLabel(item: OwnedEntityItemDto): string {
  if (item.entityKind === 'View') return VIEW_TYPE_LABELS[item.typeKey as ViewType] ?? 'View'
  return ELEMENT_TYPE_META[item.typeKey as ElementType]?.label ?? item.typeKey
}

function formatDate(value: string | null | undefined): string {
  if (!value) return '–'
  const d = new Date(value)
  return Number.isNaN(d.getTime()) ? value : d.toLocaleDateString('de-DE')
}

function selectRow(item: OwnedEntityItemDto) {
  if (item.entityKind === 'Element') {
    workspace.selectElement(item.entityId, null)
  } else {
    workspace.selectElement(null, null)
    void workspace.setActiveView(item.entityId)
  }
}

function toggleExpand(item: OwnedEntityItemDto) {
  expandedId.value = expandedId.value === item.entityId ? null : item.entityId
  if (expandedId.value) syncDrafts(item)
}

// ---------- Inline quick edit drafts ----------
const titleDraft = ref('')
const descriptionDraft = ref('')
const viewStatusDraft = ref<ViewStatus>('Draft')
const supportEndDraft = ref('')
const techStatusDraft = ref<TechnologyStandardStatus | ''>('')

function syncDrafts(item: OwnedEntityItemDto) {
  titleDraft.value = item.title
  descriptionDraft.value = item.description ?? ''
  viewStatusDraft.value = (item.viewStatus as ViewStatus) ?? 'Draft'
  supportEndDraft.value = item.vendorSupportEndDate ?? ''
  techStatusDraft.value = item.technologyStandardStatus ?? ''
}

async function runBusy(item: OwnedEntityItemDto, fn: () => Promise<unknown>, success: string) {
  const prevUndoId = workspace.lastUndoEntryId
  busyId.value = item.entityId
  try {
    await fn()
    toast.success(success, workspace.consumeUndoToastAction(prevUndoId))
    await workspace.loadOwnershipOverview(true)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Änderung konnte nicht gespeichert werden.')
  } finally {
    busyId.value = null
  }
}

async function saveQuickEdit(item: OwnedEntityItemDto) {
  const title = titleDraft.value.trim()
  if (!title) {
    toast.error('Der Name darf nicht leer sein.')
    return
  }
  await runBusy(
    item,
    async () => {
      await workspace.runUndoGroup(
        `Änderungen an „${item.title}“ gespeichert`,
        async () => {
          if (item.entityKind === 'Element') {
            const patch: { title?: string; description?: string } = {}
            if (title !== item.title) patch.title = title
            if (descriptionDraft.value.trim() !== (item.description ?? '')) patch.description = descriptionDraft.value.trim()
            if (Object.keys(patch).length > 0) await workspace.updateElement(item.entityId, patch)
            if (
              isTechnologyElementType(item.typeKey) &&
              (supportEndDraft.value !== (item.vendorSupportEndDate ?? '') ||
                techStatusDraft.value !== (item.technologyStandardStatus ?? ''))
            ) {
              await workspace.ensurePortfolioLoaded()
              await workspace.patchTechnologyGovernance(item.entityId, {
                vendorSupportEndDate: supportEndDraft.value || null,
                technologyStandardStatus: techStatusDraft.value || null,
              })
            }
          } else {
            const patch: { name?: string; description?: string; status?: ViewStatus } = {}
            if (title !== item.title) patch.name = title
            if (descriptionDraft.value.trim() !== (item.description ?? '')) patch.description = descriptionDraft.value.trim()
            if (viewStatusDraft.value !== item.viewStatus) patch.status = viewStatusDraft.value
            if (Object.keys(patch).length > 0) await workspace.updateView(item.entityId, patch)
          }
        },
        { area: 'quality', elementId: item.entityKind === 'Element' ? item.entityId : undefined, viewId: item.entityKind === 'View' ? item.entityId : undefined },
      )
      expandedId.value = null
    },
    'Änderungen gespeichert.',
  )
}

async function markReviewed(item: OwnedEntityItemDto) {
  await runBusy(item, () => workspace.confirmElementReview(item.entityId), `„${item.title}“ als geprüft markiert.`)
}

async function changeOwner(item: OwnedEntityItemDto, ownerUserId: string | null) {
  await runBusy(
    item,
    () =>
      item.entityKind === 'Element'
        ? workspace.updateElement(item.entityId, { ownerUserId })
        : workspace.updateView(item.entityId, { ownerUserId }),
    ownerUserId ? 'Owner zugewiesen.' : 'Owner entfernt.',
  )
}

function handleIssueClick(item: OwnedEntityItemDto, issue: QualityIssueDto) {
  selectRow(item)
  switch (issue.quickFixKind) {
    case 'MarkReviewed':
      if (item.canEdit) void markReviewed(item)
      return
    case 'ApplicationAssessment':
      emit('open-assess', { elementId: item.entityId, tab: 'scores' })
      return
    case 'ApplicationMetadata':
      emit('open-assess', { elementId: item.entityId, tab: 'metadata' })
      return
    case 'ApplicationStewardship':
      emit('open-assess', {
        elementId: item.entityId,
        tab: issue.code === 'EXCEPTION_EXPIRED' ? 'exceptions' : 'metadata',
      })
      return
    case 'TechnologyGovernance':
      emit('open-tech', item.entityId)
      return
    case 'CapabilityPortfolio':
      emit('open-capability', item.entityId)
      return
    case 'DataGovernance':
      emit('open-data', item.entityId)
      return
    case 'OpenModel':
      emit('show-in-diagram', { entityKind: item.entityKind, entityId: item.entityId })
      return
    default:
      expandedId.value = item.entityId
      syncDrafts(item)
  }
}

</script>

<template>
  <section class="ownership-workspace" aria-label="Verantwortung & Qualität">
    <div class="ow-main">
      <header class="ow-header">
        <div>
          <h2 class="ow-title"><ShieldCheck :size="18" /> Verantwortung &amp; Qualität</h2>
          <p class="ow-subtitle">
            Owner und Qualität deiner Elemente und Views mit einheitlichem Qualitätsscore.
            <template v-if="overview">Review-Intervall: {{ overview.reviewIntervalMonths }} Monate.</template>
          </p>
        </div>
        <button
          class="btn btn-ghost btn-sm"
          type="button"
          :disabled="workspace.ownershipLoading"
          @click="workspace.loadOwnershipOverview(true)"
        >
          <RefreshCw :size="13" :class="{ spin: workspace.ownershipLoading }" /> Aktualisieren
        </button>
      </header>

      <div v-if="kpis" class="ow-kpis">
        <button type="button" class="kpi" :class="{ active: quickTab === 'mine' }" @click="quickTab = 'mine'">
          <UserRound :size="16" />
          <span class="kpi-value">{{ kpis.myEntities }}</span>
          <span class="kpi-label">Meine Entitäten</span>
        </button>
        <div class="kpi">
          <Gauge :size="16" />
          <span class="kpi-value">{{ kpis.myEntities > 0 ? `${kpis.myAverageQuality} %` : '–' }}</span>
          <span class="kpi-label">Ø Qualität meiner Entitäten</span>
        </div>
        <div class="kpi" :class="{ warn: kpis.myOverdueReviews > 0 }">
          <CalendarClock :size="16" />
          <span class="kpi-value">{{ kpis.myOverdueReviews }}</span>
          <span class="kpi-label">Überfällige Reviews</span>
        </div>
        <button
          type="button"
          class="kpi"
          :class="{ active: quickTab === 'unassigned', warn: kpis.unassignedEntities > 0 }"
          @click="quickTab = 'unassigned'"
        >
          <UserX :size="16" />
          <span class="kpi-value">{{ kpis.unassignedEntities }}</span>
          <span class="kpi-label">Entitäten ohne Owner</span>
        </button>
      </div>

      <div class="ow-toolbar">
        <div class="ow-tabs" role="tablist">
          <button
            v-for="tab in (['mine', 'unassigned', 'all'] as const)"
            :key="tab"
            type="button"
            role="tab"
            class="ow-tab"
            :class="{ active: quickTab === tab }"
            :aria-selected="quickTab === tab"
            @click="quickTab = tab"
          >
            {{ tab === 'mine' ? 'Meine Entitäten' : tab === 'unassigned' ? 'Ohne Owner' : 'Alle Entitäten' }}
            <span class="ow-count">{{ tabCounts[tab] }}</span>
          </button>
        </div>

        <div class="ow-filters">
          <label class="search-field">
            <Search :size="13" />
            <input v-model="searchQuery" type="search" class="form-input" placeholder="Suchen …" />
          </label>
          <select v-model="ownerFilter" class="form-select" aria-label="Owner filtern">
            <option value="all">Alle Personen</option>
            <option value="__none__">Ohne Owner</option>
            <option
              v-for="o in (overview?.owners ?? []).filter((x) => x.ownerUserId)"
              :key="o.ownerUserId!"
              :value="o.ownerUserId!"
            >
              {{ o.displayName }} ({{ o.entityCount }})
            </option>
          </select>
          <select v-model="categoryFilter" class="form-select" aria-label="Kategorie filtern">
            <option value="all">Alle Kategorien</option>
            <option v-for="(label, key) in OWNER_CATEGORY_LABELS" :key="key" :value="key">{{ label }}</option>
          </select>
          <select v-model="issueFilter" class="form-select" aria-label="Mangel filtern">
            <option value="all">Alle Mängel</option>
            <option value="REVIEW_OVERDUE">Review überfällig</option>
            <option value="MISSING_OWNER">Kein Owner</option>
            <option value="INACTIVE_OWNER">Owner inaktiv</option>
            <option value="EMPTY_VIEW">Leere View</option>
            <option value="VIEW_NOT_APPROVED">View nicht freigegeben</option>
          </select>
          <select v-model="qualityFilter" class="form-select" aria-label="Qualität filtern">
            <option value="all">Alle Qualitätsstufen</option>
            <option value="issues">Nur mit Mängeln</option>
            <option value="Critical">{{ QUALITY_LEVEL_LABELS.Critical }}</option>
            <option value="NeedsAttention">{{ QUALITY_LEVEL_LABELS.NeedsAttention }}</option>
            <option value="Good">{{ QUALITY_LEVEL_LABELS.Good }}</option>
          </select>
        </div>
      </div>

      <div v-if="workspace.ownershipError" class="alert-error">{{ workspace.ownershipError }}</div>

      <div v-else-if="!overview && workspace.ownershipLoading" class="ow-empty">Owner werden geladen …</div>

      <div v-else-if="filteredItems.length === 0" class="ow-empty">
        <CheckCircle2 :size="20" />
        <span>
          {{
            quickTab === 'mine'
              ? 'Dir sind in diesem Workspace (mit den aktuellen Filtern) keine Entitäten zugewiesen.'
              : 'Keine Entitäten für die aktuellen Filter gefunden.'
          }}
        </span>
      </div>

      <div v-else class="ow-table-wrap">
        <table class="ow-table">
          <thead>
            <tr>
              <th class="col-exp" />
              <th>Entität</th>
              <th>Owner</th>
              <th>Qualität</th>
              <th>Mängel</th>
              <th>Letztes Review</th>
              <th class="col-actions" />
            </tr>
          </thead>
          <tbody>
            <template v-for="item in filteredItems" :key="item.entityId">
              <tr
                class="ow-row"
                :class="{
                  selected:
                    item.entityKind === 'Element'
                      ? workspace.selectedElementId === item.entityId
                      : !workspace.selectedElementId && workspace.activeViewId === item.entityId,
                  busy: busyId === item.entityId,
                }"
                @click="selectRow(item)"
              >
                <td class="col-exp">
                  <button
                    v-if="item.canEdit"
                    type="button"
                    class="icon-btn"
                    :title="expandedId === item.entityId ? 'Schnellpflege schliessen' : 'Schnellpflege öffnen'"
                    @click.stop="toggleExpand(item)"
                  >
                    <ChevronDown v-if="expandedId === item.entityId" :size="14" />
                    <ChevronRight v-else :size="14" />
                  </button>
                </td>
                <td class="col-entity">
                  <div class="entity-line">
                    <LayoutGrid v-if="item.entityKind === 'View'" :size="14" class="entity-icon" />
                    <ArchiMateIcon v-else :type="item.typeKey as ElementType" :size="14" />
                    <span class="entity-title">{{ item.title }}</span>
                  </div>
                  <div class="entity-meta">
                    {{ typeLabel(item) }}<template v-if="item.packagePath"> · {{ item.packagePath }}</template>
                  </div>
                </td>
                <td class="col-owner" @click.stop>
                  <OwnerSelect
                    compact
                    :owner-user-id="item.ownerUserId"
                    :owner-display-name="item.ownerDisplayName"
                    :can-assign="item.canAssignOwner && workspace.canEdit"
                    :disabled="busyId === item.entityId"
                    @change="changeOwner(item, $event)"
                  />
                </td>
                <td class="col-quality">
                  <QualityScoreBar :score="item.qualityScore" :level="item.qualityLevel" />
                </td>
                <td class="col-issues" @click.stop>
                  <div class="chips">
                    <button
                      v-for="issue in item.issues"
                      :key="issue.code"
                      type="button"
                      class="chip"
                      :class="`sev-${issue.severity}`"
                      :title="item.canEdit ? 'Direkt beheben' : issue.message"
                      @click="handleIssueClick(item, issue)"
                    >
                      <AlertTriangle v-if="issue.severity === 'Error'" :size="10" />
                      {{ issue.message }}
                    </button>
                    <span v-if="item.issues.length === 0" class="chip ok">
                      <CheckCircle2 :size="10" /> Vollständig
                    </span>
                  </div>
                </td>
                <td class="col-review">
                  <template v-if="item.entityKind === 'Element'">
                    {{ formatDate(item.lastReviewedAt) }}
                    <div v-if="item.lastReviewedByDisplayName" class="entity-meta">
                      {{ item.lastReviewedByDisplayName }}
                    </div>
                  </template>
                  <span v-else class="badge badge-neutral">
                    {{ VIEW_STATUS_LABELS[(item.viewStatus as ViewStatus) ?? 'Draft'] }}
                  </span>
                </td>
                <td class="col-actions" @click.stop>
                  <button
                    v-if="item.entityKind === 'Element' && item.canEdit"
                    type="button"
                    class="icon-btn"
                    title="Als geprüft markieren"
                    :disabled="busyId === item.entityId"
                    @click="markReviewed(item)"
                  >
                    <CheckCircle2 :size="14" />
                  </button>
                  <button
                    type="button"
                    class="icon-btn"
                    title="In View zeigen"
                    @click="emit('show-in-diagram', { entityKind: item.entityKind, entityId: item.entityId })"
                  >
                    <MapPin :size="14" />
                  </button>
                </td>
              </tr>
              <tr v-if="expandedId === item.entityId && item.canEdit" class="ow-edit-row">
                <td />
                <td colspan="6">
                  <form class="quick-edit" @submit.prevent="saveQuickEdit(item)">
                    <div class="qe-grid">
                      <div class="form-group">
                        <label class="form-label" :for="`qe-title-${item.entityId}`">
                          {{ item.entityKind === 'View' ? 'View-Name' : 'Titel' }}
                        </label>
                        <input :id="`qe-title-${item.entityId}`" v-model="titleDraft" class="form-input" required />
                      </div>
                      <div v-if="item.entityKind === 'View'" class="form-group">
                        <label class="form-label" :for="`qe-status-${item.entityId}`">Status</label>
                        <select :id="`qe-status-${item.entityId}`" v-model="viewStatusDraft" class="form-select">
                          <option v-for="st in ALL_VIEW_STATUSES" :key="st" :value="st">{{ VIEW_STATUS_LABELS[st] }}</option>
                        </select>
                      </div>
                      <template v-if="item.entityKind === 'Element' && isTechnologyElementType(item.typeKey)">
                        <div class="form-group">
                          <label class="form-label" :for="`qe-sup-${item.entityId}`">Hersteller-Supportende</label>
                          <input :id="`qe-sup-${item.entityId}`" v-model="supportEndDraft" type="date" class="form-input" />
                        </div>
                        <div class="form-group">
                          <label class="form-label" :for="`qe-std-${item.entityId}`">Standardstatus</label>
                          <select :id="`qe-std-${item.entityId}`" v-model="techStatusDraft" class="form-select">
                            <option value="">– Nicht angegeben –</option>
                            <option v-for="st in ALL_TECHNOLOGY_STANDARD_STATUSES" :key="st" :value="st">
                              {{ TECHNOLOGY_STANDARD_STATUS_LABELS[st] }}
                            </option>
                          </select>
                        </div>
                      </template>
                      <div class="form-group qe-wide">
                        <label class="form-label" :for="`qe-desc-${item.entityId}`">Beschreibung</label>
                        <textarea :id="`qe-desc-${item.entityId}`" v-model="descriptionDraft" class="form-input" rows="3" />
                      </div>
                    </div>
                    <div class="qe-actions">
                      <button class="btn btn-primary btn-sm" type="submit" :disabled="busyId === item.entityId">
                        Speichern
                      </button>
                      <button class="btn btn-ghost btn-sm" type="button" @click="expandedId = null">Abbrechen</button>
                      <button
                        v-if="item.typeKey === 'ArchiMate_ApplicationComponent'"
                        class="btn btn-secondary btn-sm"
                        type="button"
                        @click="emit('open-assess', { elementId: item.entityId, tab: 'metadata' })"
                      >
                        Applikationsdaten pflegen
                      </button>
                      <span class="qe-hint">
                        Weitere Felder (Notizen, Tags, Attribute) im Inspector rechts.
                      </span>
                    </div>
                  </form>
                </td>
              </tr>
            </template>
          </tbody>
        </table>
      </div>
    </div>

  </section>
</template>

<style scoped>
.ownership-workspace {
  flex: 1;
  min-width: 0;
  display: flex;
  overflow: hidden;
  background: var(--bg-app);
}

.ow-main {
  flex: 1;
  min-width: 0;
  overflow: auto;
  padding: 18px 20px 28px;
  display: flex;
  flex-direction: column;
  gap: 14px;
}


.ow-header {
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  gap: 12px;
}

.ow-title {
  display: flex;
  align-items: center;
  gap: 8px;
  margin: 0;
  font-size: 17px;
}

.ow-subtitle {
  margin: 4px 0 0;
  color: var(--text-secondary);
  font-size: 12.5px;
}

.ow-kpis {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 10px;
}

.kpi {
  display: grid;
  grid-template-columns: auto 1fr;
  grid-template-rows: auto auto;
  column-gap: 8px;
  align-items: center;
  text-align: left;
  padding: 12px 14px;
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  background: var(--bg-surface);
  box-shadow: var(--shadow-xs);
  color: var(--text-secondary);
  font: inherit;
}

button.kpi {
  cursor: pointer;
}

button.kpi:hover {
  border-color: var(--border-strong);
}

.kpi.active {
  border-color: var(--accent);
  box-shadow: 0 0 0 2px var(--accent-ring);
}

.kpi.warn .kpi-value {
  color: var(--warning);
}

.kpi-value {
  font-size: 20px;
  font-weight: 700;
  color: var(--text-primary);
  font-variant-numeric: tabular-nums;
}

.kpi-label {
  grid-column: 1 / -1;
  font-size: 12px;
  margin-top: 2px;
}

.ow-toolbar {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
  justify-content: space-between;
  align-items: center;
}

.ow-tabs {
  display: inline-flex;
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  background: var(--bg-surface);
  padding: 2px;
}

.ow-tab {
  border: 0;
  background: transparent;
  padding: 5px 10px;
  font: inherit;
  font-size: 12.5px;
  border-radius: var(--radius-sm);
  cursor: pointer;
  color: var(--text-secondary);
  display: inline-flex;
  gap: 6px;
  align-items: center;
}

.ow-tab.active {
  background: var(--accent-soft);
  color: var(--accent);
  font-weight: 600;
}

.ow-count {
  font-size: 11px;
  background: var(--bg-subtle);
  border-radius: 999px;
  padding: 0 6px;
}

.ow-filters {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
}

.ow-filters .form-select {
  width: auto;
  min-width: 150px;
  font-size: 12.5px;
}

.search-field {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  position: relative;
}

.search-field svg {
  position: absolute;
  left: 8px;
  color: var(--text-muted);
}

.search-field .form-input {
  padding-left: 26px;
  width: 200px;
  font-size: 12.5px;
}

.ow-empty {
  display: flex;
  align-items: center;
  gap: 8px;
  justify-content: center;
  padding: 40px 16px;
  color: var(--text-muted);
  border: 1px dashed var(--border);
  border-radius: var(--radius-lg);
  background: var(--bg-surface);
}

.ow-table-wrap {
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  background: var(--bg-surface);
  overflow: auto;
}

.ow-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 12.5px;
}

.ow-table th {
  text-align: left;
  font-weight: 600;
  color: var(--text-secondary);
  padding: 8px 10px;
  border-bottom: 1px solid var(--border);
  background: var(--bg-subtle);
  position: sticky;
  top: 0;
  z-index: 1;
  white-space: nowrap;
}

.ow-table td {
  padding: 8px 10px;
  border-bottom: 1px solid var(--border);
  vertical-align: top;
}

.ow-row {
  cursor: pointer;
}

.ow-row:hover {
  background: var(--bg-hover);
}

.ow-row.selected {
  background: var(--accent-soft);
}

.ow-row.busy {
  opacity: 0.6;
}

.col-exp {
  width: 26px;
  padding-right: 0 !important;
}

.col-actions {
  width: 60px;
  white-space: nowrap;
}

.entity-line {
  display: flex;
  align-items: center;
  gap: 6px;
  font-weight: 600;
  color: var(--text-primary);
}

.entity-icon {
  color: var(--accent);
}

.entity-meta {
  color: var(--text-muted);
  font-size: 11.5px;
  margin-top: 2px;
}

.chips {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
  max-width: 360px;
}

.chip {
  display: inline-flex;
  align-items: center;
  gap: 3px;
  border: 1px solid var(--border);
  background: var(--bg-subtle);
  border-radius: 999px;
  padding: 1px 8px;
  font: inherit;
  font-size: 11px;
  cursor: pointer;
  color: var(--text-secondary);
}

.chip:hover {
  border-color: var(--border-strong);
}

.chip.sev-Error {
  background: var(--danger-soft);
  border-color: var(--danger);
  color: var(--danger);
}

.chip.sev-Warning {
  background: var(--warning-soft);
  border-color: var(--warning);
  color: #92400e;
}

.chip.ok {
  background: var(--success-soft);
  border-color: var(--success);
  color: var(--success);
  cursor: default;
}

.icon-btn {
  border: 0;
  background: transparent;
  cursor: pointer;
  padding: 3px;
  border-radius: var(--radius-sm);
  color: var(--text-secondary);
}

.icon-btn:hover:not(:disabled) {
  background: var(--bg-hover);
  color: var(--text-primary);
}

.ow-edit-row td {
  background: var(--bg-subtle);
}

.quick-edit {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.qe-grid {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 8px 12px;
}

.qe-wide {
  grid-column: 1 / -1;
}

.qe-actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.qe-hint {
  font-size: 11.5px;
  color: var(--text-muted);
}

.spin {
  animation: ow-spin 0.9s linear infinite;
}

@keyframes ow-spin {
  to {
    transform: rotate(360deg);
  }
}

@media (max-width: 1280px) {
  .ow-kpis {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }

  .qe-grid {
    grid-template-columns: 1fr;
  }
}
</style>
