<script setup lang="ts">
import { computed, ref } from 'vue'
import {
  AlertTriangle,
  CheckCircle2,
  ExternalLink,
  LayoutGrid,
  Pencil,
  UserRound,
} from 'lucide-vue-next'
import { api } from '@/services/api'
import { useToastStore } from '@/stores/toast'
import QualityScoreBar from '@/components/governance/QualityScoreBar.vue'
import { entityCardActions } from '@/utils/entityCardActions'
import ArchiMateIcon from '@/components/ArchiMateIcon.vue'
import {
  ALL_VIEW_STATUSES,
  ELEMENT_TYPE_META,
  VIEW_STATUS_LABELS,
  VIEW_TYPE_LABELS,
  type ElementType,
  type AssignableOwnerDto,
  type OwnedEntityItemDto,
  type ViewStatus,
  type ViewType,
} from '@/types/models'

const props = withDefaults(
  defineProps<{
    item: OwnedEntityItemDto
    /** Element without owner/quality relevance: no score, no chips, no quick actions. */
    minimal?: boolean
    /** Optional sentence from the assistant explaining why the entity is shown. */
    reason?: string | null
    /** Label for the open button. */
    openLabel?: string
  }>(),
  { minimal: false, reason: null, openLabel: 'Im Workspace öffnen' },
)

const emit = defineEmits<{
  /** The entity was changed through one of the actions; `patch` holds the locally known new values. */
  changed: [patch: Partial<OwnedEntityItemDto>]
  open: []
}>()

const toast = useToastStore()

const editing = ref(false)
const descriptionDraft = ref('')
const statusDraft = ref<ViewStatus>('Draft')
const busy = ref(false)

const assigningOwner = ref(false)
const ownerCandidates = ref<AssignableOwnerDto[]>([])
const ownerLoading = ref(false)

const actions = computed(() => entityCardActions(props.item, props.minimal))

const typeLabel = computed(() => {
  if (props.item.entityKind === 'View') return VIEW_TYPE_LABELS[props.item.typeKey as ViewType] ?? 'View'
  return ELEMENT_TYPE_META[props.item.typeKey as ElementType]?.label ?? props.item.typeKey
})

function startEdit() {
  editing.value = !editing.value
  descriptionDraft.value = props.item.description ?? ''
  statusDraft.value = (props.item.viewStatus as ViewStatus) ?? 'Draft'
}

async function run(fn: () => Promise<Partial<OwnedEntityItemDto> | void>, msg: string) {
  busy.value = true
  try {
    const patch = (await fn()) ?? {}
    toast.success(msg)
    editing.value = false
    assigningOwner.value = false
    emit('changed', patch)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Änderung konnte nicht gespeichert werden.')
  } finally {
    busy.value = false
  }
}

function withoutMissingDescription(description: string) {
  return description ? props.item.issues.filter((i) => i.code !== 'MISSING_DESCRIPTION') : props.item.issues
}

function saveEdit() {
  const description = descriptionDraft.value.trim()
  void run(async () => {
    if (props.item.entityKind === 'Element') {
      await api.updateElement(props.item.projectId, props.item.entityId, { description })
      return { description, issues: withoutMissingDescription(description) }
    }
    await api.updateView(props.item.projectId, props.item.entityId, { description, status: statusDraft.value })
    return { description, viewStatus: statusDraft.value, issues: withoutMissingDescription(description) }
  }, 'Änderungen gespeichert.')
}

function markReviewed() {
  void run(async () => {
    const res = await api.confirmElementReview(props.item.projectId, props.item.entityId)
    return {
      lastReviewedAt: res.lastReviewedAt ?? new Date().toISOString().slice(0, 10),
      lastReviewedByDisplayName: res.lastReviewedByDisplayName ?? props.item.lastReviewedByDisplayName,
      issues: props.item.issues.filter((i) => i.code !== 'REVIEW_MISSING' && i.code !== 'REVIEW_OVERDUE'),
    }
  }, `„${props.item.title}“ als geprüft markiert.`)
}

async function startAssignOwner() {
  assigningOwner.value = !assigningOwner.value
  if (!assigningOwner.value || ownerCandidates.value.length > 0) return
  ownerLoading.value = true
  try {
    ownerCandidates.value = await api.getAssignableOwners(props.item.projectId)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Mitglieder konnten nicht geladen werden.')
    assigningOwner.value = false
  } finally {
    ownerLoading.value = false
  }
}

function assignOwner(event: Event) {
  const value = (event.target as HTMLSelectElement).value || null
  const owner = ownerCandidates.value.find((o) => o.userId === value)
  void run(async () => {
    if (props.item.entityKind === 'Element') {
      await api.updateElement(props.item.projectId, props.item.entityId, { ownerUserId: value })
    } else {
      await api.updateView(props.item.projectId, props.item.entityId, { ownerUserId: value })
    }
    return {
      ownerUserId: value,
      ownerDisplayName: owner?.displayName ?? null,
      issues: props.item.issues.filter((i) => i.code !== 'MISSING_OWNER' && i.code !== 'INACTIVE_OWNER'),
    }
  }, value ? 'Owner zugewiesen.' : 'Owner entfernt.')
}
</script>

<template>
  <article class="eq-card" :class="{ busy, minimal }">
    <div class="eq-head">
      <div class="eq-title">
        <LayoutGrid v-if="item.entityKind === 'View'" :size="15" class="eq-icon" />
        <ArchiMateIcon v-else :type="item.typeKey as ElementType" :size="15" />
        <strong>{{ item.title }}</strong>
        <span v-if="item.projectName" class="project-badge">{{ item.projectName }}</span>
      </div>
      <div class="eq-head-right">
        <QualityScoreBar v-if="!minimal" :score="item.qualityScore" :level="item.qualityLevel" show-label />
        <slot name="header-extra" />
      </div>
    </div>

    <div class="eq-meta">
      {{ typeLabel }}<template v-if="item.packagePath"> · {{ item.packagePath }}</template>
      <template v-if="item.teamName"> · Team {{ item.teamName }}</template>
      <template v-if="item.entityKind === 'View' && item.viewStatus">
        · Status: {{ VIEW_STATUS_LABELS[item.viewStatus] }}
      </template>
      <template v-if="!minimal && item.ownerDisplayName"> · Owner: {{ item.ownerDisplayName }}</template>
    </div>

    <p v-if="reason" class="eq-reason">{{ reason }}</p>

    <div v-if="!minimal" class="chips">
      <span v-for="issue in item.issues" :key="issue.code" class="chip" :class="`sev-${issue.severity}`">
        <AlertTriangle v-if="issue.severity === 'Error'" :size="10" /> {{ issue.message }}
      </span>
      <span v-if="item.issues.length === 0" class="chip ok"><CheckCircle2 :size="10" /> Vollständig</span>
    </div>

    <form v-if="editing" class="eq-edit" @submit.prevent="saveEdit">
      <div v-if="item.entityKind === 'View'" class="form-group">
        <label class="form-label" :for="`eq-st-${item.entityId}`">Status</label>
        <select :id="`eq-st-${item.entityId}`" v-model="statusDraft" class="form-select">
          <option v-for="st in ALL_VIEW_STATUSES" :key="st" :value="st">{{ VIEW_STATUS_LABELS[st] }}</option>
        </select>
      </div>
      <div class="form-group">
        <label class="form-label" :for="`eq-desc-${item.entityId}`">Beschreibung</label>
        <textarea :id="`eq-desc-${item.entityId}`" v-model="descriptionDraft" class="form-input" rows="3" />
      </div>
      <div class="eq-actions">
        <button class="btn btn-primary btn-sm" type="submit" :disabled="busy">Speichern</button>
        <button class="btn btn-ghost btn-sm" type="button" @click="editing = false">Abbrechen</button>
      </div>
    </form>

    <div v-if="assigningOwner" class="eq-edit">
      <label class="form-label" :for="`eq-own-${item.entityId}`">Owner zuweisen</label>
      <select
        :id="`eq-own-${item.entityId}`"
        class="form-select"
        :value="item.ownerUserId ?? ''"
        :disabled="busy || ownerLoading"
        @change="assignOwner"
      >
        <option value="">Kein Owner</option>
        <option v-for="o in ownerCandidates" :key="o.userId" :value="o.userId">{{ o.displayName }}</option>
      </select>
    </div>

    <div class="eq-actions">
      <button v-if="actions.quickEdit" class="btn btn-ghost btn-sm" type="button" @click="startEdit">
        <Pencil :size="13" /> {{ item.description ? 'Schnellpflege' : 'Beschreibung ergänzen' }}
      </button>
      <button
        v-if="actions.review"
        class="btn btn-ghost btn-sm"
        type="button"
        :disabled="busy"
        @click="markReviewed"
      >
        <CheckCircle2 :size="13" /> Review bestätigen
      </button>
      <button
        v-if="actions.assignOwner"
        class="btn btn-ghost btn-sm"
        type="button"
        :disabled="busy"
        @click="startAssignOwner"
      >
        <UserRound :size="13" /> Owner zuweisen
      </button>
      <button class="btn btn-secondary btn-sm" type="button" @click="emit('open')">
        <ExternalLink :size="13" /> {{ openLabel }}
      </button>
    </div>
  </article>
</template>

<style scoped>
.eq-card {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 14px;
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  background: var(--bg-surface);
  box-shadow: var(--shadow-xs);
  min-width: 0;
}

.eq-card.busy {
  opacity: 0.6;
}

.eq-head {
  display: flex;
  justify-content: space-between;
  gap: 10px;
  align-items: center;
  flex-wrap: wrap;
}

.eq-head-right {
  display: flex;
  align-items: center;
  gap: 8px;
}

.eq-title {
  display: flex;
  align-items: center;
  gap: 6px;
  min-width: 0;
}

.eq-title strong {
  overflow-wrap: anywhere;
}

.eq-icon {
  color: var(--accent);
}

.project-badge {
  font-size: 11px;
  padding: 1px 7px;
  border-radius: 999px;
  background: var(--accent-soft);
  color: var(--accent);
  white-space: nowrap;
}

.eq-meta {
  font-size: 12px;
  color: var(--text-muted);
}

.eq-reason {
  margin: 0;
  font-size: 12.5px;
  color: var(--text-secondary);
}

.chips {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
}

.chip {
  display: inline-flex;
  align-items: center;
  gap: 3px;
  border: 1px solid var(--border);
  background: var(--bg-subtle);
  border-radius: 999px;
  padding: 1px 8px;
  font-size: 11px;
  color: var(--text-secondary);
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
}

.eq-edit {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: 10px;
  background: var(--bg-subtle);
  border-radius: var(--radius-md);
}

.eq-actions {
  display: flex;
  gap: 6px;
  flex-wrap: wrap;
}
</style>
