<script setup lang="ts">
import { computed, reactive, ref, watch } from 'vue'
import { ArrowRight, CalendarClock, Flag, Plus, Trash2, UserCheck, X } from 'lucide-vue-next'
import SynchronizationCriterionRow from '@/components/SynchronizationCriterionRow.vue'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import type {
  SynchronizationPointCriterionDto,
  SynchronizationPointDto,
} from '@/types/models'

/**
 * Synchronization point of an ArchiMate Implementation Event: plateau transition, target date,
 * approver and acceptance criteria. Master data follows the package authority of the event;
 * acceptance criteria can be maintained by every project editor.
 */
const props = defineProps<{
  elementId: string
  /** Current (possibly unsaved) title from the inspector form – saved together with the synchronization point. */
  pendingTitle?: string
}>()

const workspace = useWorkspaceStore()
const toast = useToastStore()

const FREE_TEXT = '__free__'

const element = computed(() => workspace.elementById.get(props.elementId) ?? null)
const sp = computed<SynchronizationPointDto | null>(
  () => workspace.synchronizationPointByElementId.get(props.elementId) ?? null,
)
const canEditMaster = computed(() => workspace.canEditPackage(element.value?.packageId))
const canEditCriteria = computed(() => workspace.canEdit)
const plateaus = computed(() => workspace.projectPlateaus)
const deliverables = computed(() => workspace.projectDeliverables)
const members = computed(() => workspace.assignableOwners)
const teams = computed(() => workspace.participatingTeams)

const fulfilledCount = computed(() => sp.value?.criteria.filter((c) => c.isFulfilled).length ?? 0)
const totalCount = computed(() => sp.value?.criteria.length ?? 0)

function titleOf(elementId: string | null | undefined, fallback?: string | null): string {
  if (!elementId) return fallback ?? ''
  return workspace.elementById.get(elementId)?.title ?? fallback ?? '–'
}

function formatDate(iso: string | null): string {
  if (!iso) return ''
  const [y, m, d] = iso.split('-')
  return `${d}.${m}.${y}`
}

function approverLabel(s: SynchronizationPointDto): string | null {
  return s.approverUserDisplayName || s.approverName || null
}

async function focusElement(elementId: string) {
  const nodeInActive = workspace.activeView?.nodes.find((n) => n.elementId === elementId)
  if (nodeInActive) {
    workspace.selectElement(elementId, nodeInActive.id)
    return
  }
  const viewsWithEl = workspace.getViewsForElement(elementId)
  if (viewsWithEl.length > 0) await workspace.jumpToElementInView(viewsWithEl[0].id, elementId)
  else workspace.selectElement(elementId, null)
}

// ---------------------------------------------------------------------------
// Master data form (create & edit) with local dirty tracking
// ---------------------------------------------------------------------------
const showCreateForm = ref(false)
const masterDirty = ref(false)
const savingMaster = ref(false)
const master = reactive({
  sourcePlateauElementId: '',
  targetPlateauElementId: '',
  targetDate: '',
  approverChoice: '',
  approverName: '',
})

function syncMasterFromStore() {
  const s = sp.value
  master.sourcePlateauElementId = s?.sourcePlateauElementId ?? ''
  master.targetPlateauElementId = s?.targetPlateauElementId ?? ''
  master.targetDate = s?.targetDate ?? ''
  if (s?.approverUserId) {
    master.approverChoice = `user:${s.approverUserId}`
    master.approverName = ''
  } else if (s?.approverName) {
    master.approverChoice = FREE_TEXT
    master.approverName = s.approverName
  } else {
    master.approverChoice = ''
    master.approverName = ''
  }
  masterDirty.value = false
}

watch(
  () => props.elementId,
  () => {
    showCreateForm.value = false
    editingCriterionId.value = null
    showNewCriterion.value = false
    syncMasterFromStore()
  },
)

// Do not clobber local edits when a SignalR update for this synchronization point arrives.
watch(sp, () => {
  if (!masterDirty.value) syncMasterFromStore()
}, { immediate: true })

const approverUserMissing = computed(
  () =>
    !!sp.value?.approverUserId &&
    !members.value.some((m) => m.userId === sp.value?.approverUserId),
)

const masterValidationError = computed(() => {
  if (!master.sourcePlateauElementId || !master.targetPlateauElementId) {
    return 'Bitte Ausgangs- und Zielplateau wählen.'
  }
  if (master.sourcePlateauElementId === master.targetPlateauElementId) {
    return 'Ausgangs- und Zielplateau müssen unterschiedlich sein.'
  }
  return null
})

function startCreate() {
  syncMasterFromStore()
  showCreateForm.value = true
}

function cancelMaster() {
  showCreateForm.value = false
  syncMasterFromStore()
}

async function saveMaster() {
  if (masterValidationError.value || savingMaster.value) return
  savingMaster.value = true
  const isNew = !sp.value
  try {
    const choice = master.approverChoice
    const pendingTitle = props.pendingTitle?.trim()
    await workspace.saveSynchronizationPoint(props.elementId, {
      sourcePlateauElementId: master.sourcePlateauElementId,
      targetPlateauElementId: master.targetPlateauElementId,
      targetDate: master.targetDate || null,
      approverUserId: choice.startsWith('user:') ? choice.slice(5) : null,
      approverName: choice === FREE_TEXT ? master.approverName.trim() || null : null,
      title: pendingTitle && pendingTitle !== element.value?.title ? pendingTitle : null,
    })
    masterDirty.value = false
    showCreateForm.value = false
    syncMasterFromStore()
    toast.success(isNew ? 'Als Synchronisationspunkt gekennzeichnet.' : 'Synchronisationspunkt gespeichert.')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Synchronisationspunkt konnte nicht gespeichert werden.')
  } finally {
    savingMaster.value = false
  }
}

async function removeMarking() {
  if (!sp.value) return
  const ok = window.confirm(
    `Kennzeichnung als Synchronisationspunkt inkl. ${totalCount.value} Abnahmekriterien aufheben? Das Implementation Event selbst bleibt erhalten.`,
  )
  if (!ok) return
  try {
    await workspace.removeSynchronizationPoint(props.elementId)
    showCreateForm.value = false
    syncMasterFromStore()
    toast.success('Kennzeichnung aufgehoben.')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Kennzeichnung konnte nicht aufgehoben werden.')
  }
}

// ---------------------------------------------------------------------------
// Acceptance criteria
// ---------------------------------------------------------------------------
interface CriterionForm {
  condition: string
  responsibleChoice: string
  responsibleName: string
  deliverableElementId: string
  acceptanceNote: string
}

const emptyCriterionForm = (): CriterionForm => ({
  condition: '',
  responsibleChoice: '',
  responsibleName: '',
  deliverableElementId: '',
  acceptanceNote: '',
})

const showNewCriterion = ref(false)
const newCriterion = reactive<CriterionForm>(emptyCriterionForm())
const editingCriterionId = ref<string | null>(null)
const editCriterion = reactive<CriterionForm>(emptyCriterionForm())
const busyCriterionId = ref<string | null>(null)

function toResponsibility(form: CriterionForm) {
  const c = form.responsibleChoice
  return {
    responsibleTeamId: c.startsWith('team:') ? c.slice(5) : null,
    responsibleUserId: c.startsWith('user:') ? c.slice(5) : null,
    responsibleName: c === FREE_TEXT ? form.responsibleName.trim() || null : null,
  }
}

function openNewCriterion() {
  Object.assign(newCriterion, emptyCriterionForm())
  showNewCriterion.value = true
}

async function submitNewCriterion() {
  if (!newCriterion.condition.trim() || busyCriterionId.value) return
  busyCriterionId.value = 'new'
  try {
    await workspace.addSynchronizationPointCriterion(props.elementId, {
      condition: newCriterion.condition.trim(),
      ...toResponsibility(newCriterion),
      deliverableElementId: newCriterion.deliverableElementId || null,
      acceptanceNote: newCriterion.acceptanceNote.trim() || null,
    })
    showNewCriterion.value = false
    toast.success('Abnahmekriterium hinzugefügt.')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Kriterium konnte nicht gespeichert werden.')
  } finally {
    busyCriterionId.value = null
  }
}

function startEditCriterion(c: SynchronizationPointCriterionDto) {
  editingCriterionId.value = c.id
  Object.assign(editCriterion, {
    condition: c.condition,
    responsibleChoice: c.responsibleTeamId
      ? `team:${c.responsibleTeamId}`
      : c.responsibleUserId
        ? `user:${c.responsibleUserId}`
        : c.responsibleName
          ? FREE_TEXT
          : '',
    responsibleName: c.responsibleName,
    deliverableElementId: c.deliverableElementId ?? '',
    acceptanceNote: c.acceptanceNote,
  })
}

async function submitEditCriterion(c: SynchronizationPointCriterionDto) {
  if (!editCriterion.condition.trim() || busyCriterionId.value) return
  busyCriterionId.value = c.id
  try {
    await workspace.patchSynchronizationPointCriterion(props.elementId, c.id, {
      condition: editCriterion.condition.trim(),
      ...toResponsibility(editCriterion),
      deliverableElementId: editCriterion.deliverableElementId || null,
      acceptanceNote: editCriterion.acceptanceNote.trim() || null,
    })
    editingCriterionId.value = null
    toast.success('Abnahmekriterium gespeichert.')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Kriterium konnte nicht gespeichert werden.')
  } finally {
    busyCriterionId.value = null
  }
}

async function toggleFulfilled(c: SynchronizationPointCriterionDto) {
  if (busyCriterionId.value) return
  busyCriterionId.value = c.id
  try {
    await workspace.setSynchronizationPointCriterionFulfilled(props.elementId, c.id, !c.isFulfilled)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Status konnte nicht gespeichert werden.')
  } finally {
    busyCriterionId.value = null
  }
}

async function removeCriterion(c: SynchronizationPointCriterionDto) {
  if (!window.confirm(`Abnahmekriterium „${c.condition}“ entfernen?`)) return
  busyCriterionId.value = c.id
  try {
    await workspace.deleteSynchronizationPointCriterion(props.elementId, c.id)
    if (editingCriterionId.value === c.id) editingCriterionId.value = null
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Kriterium konnte nicht entfernt werden.')
  } finally {
    busyCriterionId.value = null
  }
}
</script>

<template>
  <div id="synchronization-point-section" class="section sync-section">
    <div class="section-head">
      <span class="section-title">
        <Flag :size="13" />
        Synchronisationspunkt
      </span>
      <span v-if="sp" class="sync-progress" :class="{ done: totalCount > 0 && fulfilledCount === totalCount }">
        {{ fulfilledCount }} / {{ totalCount }} erfüllt
      </span>
    </div>

    <!-- Not marked yet -->
    <template v-if="!sp && !showCreateForm">
      <div class="empty-hint">
        Dieses Implementation Event ist noch nicht als Synchronisationspunkt eines Plateauwechsels
        gekennzeichnet.
      </div>
      <template v-if="canEditMaster">
        <div v-if="plateaus.length < 2" class="sync-hint">
          Für einen Plateauwechsel werden mindestens zwei ArchiMate-Plateaus im Workspace benötigt.
        </div>
        <button v-else type="button" class="btn btn-xs btn-secondary" @click="startCreate">
          <Flag :size="12" /> Als Synchronisationspunkt kennzeichnen
        </button>
      </template>
    </template>

    <!-- Banner for an existing synchronization point -->
    <div v-if="sp" class="sync-banner">
      <button type="button" class="plateau-link" @click="focusElement(sp.sourcePlateauElementId)">
        {{ titleOf(sp.sourcePlateauElementId, sp.sourcePlateauTitle) }}
      </button>
      <ArrowRight :size="14" class="sync-arrow" />
      <button type="button" class="plateau-link" @click="focusElement(sp.targetPlateauElementId)">
        {{ titleOf(sp.targetPlateauElementId, sp.targetPlateauTitle) }}
      </button>
      <div class="sync-meta">
        <span v-if="sp.targetDate"><CalendarClock :size="12" /> Soll: {{ formatDate(sp.targetDate) }}</span>
        <span v-if="approverLabel(sp)"><UserCheck :size="12" /> Abnahme: {{ approverLabel(sp) }}</span>
      </div>
    </div>

    <!-- Master data form -->
    <form
      v-if="sp || showCreateForm"
      class="sync-form"
      @submit.prevent="saveMaster"
    >
      <fieldset :disabled="!canEditMaster || savingMaster" class="inspector-fieldset">
        <div class="sync-grid">
          <div class="form-group">
            <label class="form-label" :for="`sp-src-${elementId}`">Ausgangsplateau *</label>
            <select
              :id="`sp-src-${elementId}`"
              v-model="master.sourcePlateauElementId"
              class="form-select"
              required
              @change="masterDirty = true"
            >
              <option value="" disabled>Plateau wählen …</option>
              <option v-for="p in plateaus" :key="p.id" :value="p.id" :title="p.packagePath">
                {{ p.title }}
              </option>
            </select>
          </div>
          <div class="form-group">
            <label class="form-label" :for="`sp-tgt-${elementId}`">Zielplateau *</label>
            <select
              :id="`sp-tgt-${elementId}`"
              v-model="master.targetPlateauElementId"
              class="form-select"
              required
              @change="masterDirty = true"
            >
              <option value="" disabled>Plateau wählen …</option>
              <option
                v-for="p in plateaus"
                :key="p.id"
                :value="p.id"
                :title="p.packagePath"
                :disabled="p.id === master.sourcePlateauElementId"
              >
                {{ p.title }}
              </option>
            </select>
          </div>
        </div>

        <div class="sync-grid">
          <div class="form-group">
            <label class="form-label" :for="`sp-date-${elementId}`">Solltermin</label>
            <input
              :id="`sp-date-${elementId}`"
              v-model="master.targetDate"
              type="date"
              class="form-input"
              @input="masterDirty = true"
            />
          </div>
          <div class="form-group">
            <label class="form-label" :for="`sp-appr-${elementId}`">Abnahmeverantwortliche Person</label>
            <select
              :id="`sp-appr-${elementId}`"
              v-model="master.approverChoice"
              class="form-select"
              @change="masterDirty = true"
            >
              <option value="">– keine –</option>
              <option v-if="approverUserMissing && sp" :value="`user:${sp.approverUserId}`">
                {{ sp.approverUserDisplayName ?? 'Unbekannt' }}
              </option>
              <optgroup v-if="members.length > 0" label="Workspace-Mitglieder">
                <option v-for="m in members" :key="m.userId" :value="`user:${m.userId}`">
                  {{ m.displayName }}
                </option>
              </optgroup>
              <option :value="FREE_TEXT">Freitext …</option>
            </select>
          </div>
        </div>
        <div v-if="master.approverChoice === FREE_TEXT" class="form-group">
          <input
            v-model="master.approverName"
            type="text"
            class="form-input"
            maxlength="200"
            placeholder="Name der abnahmeverantwortlichen Person"
            @input="masterDirty = true"
          />
        </div>

        <div v-if="masterValidationError && (masterDirty || showCreateForm)" class="sync-error">
          {{ masterValidationError }}
        </div>
      </fieldset>

      <div v-if="canEditMaster" class="sync-actions">
        <button
          v-if="!sp || masterDirty"
          type="submit"
          class="btn btn-xs btn-primary"
          :disabled="!!masterValidationError || savingMaster"
        >
          {{ sp ? 'Speichern' : 'Synchronisationspunkt speichern' }}
        </button>
        <button
          v-if="!sp || masterDirty"
          type="button"
          class="btn btn-xs btn-ghost"
          @click="cancelMaster"
        >
          Abbrechen
        </button>
        <button v-if="sp" type="button" class="btn btn-xs btn-ghost danger-text" @click="removeMarking">
          <Trash2 :size="12" /> Kennzeichnung aufheben
        </button>
      </div>
      <div v-else-if="sp && workspace.canEdit" class="sync-hint">
        Stammdaten werden von der zuständigen Abteilung gepflegt – Abnahmekriterien kannst du dennoch
        ergänzen und bestätigen.
      </div>
    </form>

    <!-- Acceptance criteria -->
    <div v-if="sp" class="criteria">
      <div class="criteria-head">
        <span class="criteria-title">Abnahmekriterien</span>
        <button
          v-if="canEditCriteria && !showNewCriterion"
          type="button"
          class="btn btn-xs btn-secondary"
          @click="openNewCriterion"
        >
          <Plus :size="12" /> Kriterium
        </button>
      </div>

      <div v-if="sp.criteria.length === 0 && !showNewCriterion" class="empty-hint">
        Noch keine Abnahmekriterien erfasst.
      </div>

      <ul class="criteria-list">
        <SynchronizationCriterionRow
          v-for="c in sp.criteria"
          :key="c.id"
          :criterion="c"
          :can-confirm="canEditCriteria"
          :can-manage="canEditCriteria"
          :busy="busyCriterionId === c.id"
          :editing="editingCriterionId === c.id"
          @toggle="toggleFulfilled"
          @edit="startEditCriterion"
          @remove="removeCriterion"
          @open-deliverable="focusElement"
        >
          <form class="criterion-form" @submit.prevent="submitEditCriterion(c)">
            <div class="form-group">
              <label class="form-label">Prüfbare Bedingung *</label>
              <textarea v-model="editCriterion.condition" class="form-textarea" rows="2" maxlength="1000" required />
            </div>
            <div class="form-group">
              <label class="form-label">Verantwortliches Team oder Person</label>
              <select v-model="editCriterion.responsibleChoice" class="form-select">
                <option value="">– keine –</option>
                <optgroup v-if="teams.length > 0" label="Workspace-Teams">
                  <option v-for="t in teams" :key="t.id" :value="`team:${t.id}`">{{ t.name }}</option>
                </optgroup>
                <optgroup v-if="members.length > 0" label="Workspace-Mitglieder">
                  <option v-for="m in members" :key="m.userId" :value="`user:${m.userId}`">{{ m.displayName }}</option>
                </optgroup>
                <option
                  v-if="c.responsibleUserId && !members.some((m) => m.userId === c.responsibleUserId)"
                  :value="`user:${c.responsibleUserId}`"
                >
                  {{ c.responsibleUserDisplayName ?? 'Unbekannt' }}
                </option>
                <option :value="FREE_TEXT">Freitext …</option>
              </select>
              <input
                v-if="editCriterion.responsibleChoice === FREE_TEXT"
                v-model="editCriterion.responsibleName"
                type="text"
                class="form-input sync-subinput"
                maxlength="200"
                placeholder="Team oder Person"
              />
            </div>
            <div class="form-group">
              <label class="form-label">Verweis auf Deliverable</label>
              <select v-model="editCriterion.deliverableElementId" class="form-select">
                <option value="">– kein Deliverable –</option>
                <option v-for="d in deliverables" :key="d.id" :value="d.id" :title="d.packagePath">{{ d.title }}</option>
              </select>
            </div>
            <div class="form-group">
              <label class="form-label">Abnahmenotiz</label>
              <textarea v-model="editCriterion.acceptanceNote" class="form-textarea" rows="2" maxlength="2000" />
            </div>
            <div class="sync-actions">
              <button type="submit" class="btn btn-xs btn-primary" :disabled="!editCriterion.condition.trim() || busyCriterionId === c.id">
                Speichern
              </button>
              <button type="button" class="btn btn-xs btn-ghost" @click="editingCriterionId = null">
                <X :size="12" /> Abbrechen
              </button>
            </div>
          </form>
        </SynchronizationCriterionRow>
      </ul>

      <form v-if="showNewCriterion" class="criterion-form new" @submit.prevent="submitNewCriterion">
        <div class="form-group">
          <label class="form-label">Prüfbare Bedingung *</label>
          <textarea
            v-model="newCriterion.condition"
            class="form-textarea"
            rows="2"
            maxlength="1000"
            placeholder="z. B. Betriebsübernahme bestätigt"
            required
          />
        </div>
        <div class="form-group">
          <label class="form-label">Verantwortliches Team oder Person</label>
          <select v-model="newCriterion.responsibleChoice" class="form-select">
            <option value="">– keine –</option>
            <optgroup v-if="teams.length > 0" label="Workspace-Teams">
              <option v-for="t in teams" :key="t.id" :value="`team:${t.id}`">{{ t.name }}</option>
            </optgroup>
            <optgroup v-if="members.length > 0" label="Workspace-Mitglieder">
              <option v-for="m in members" :key="m.userId" :value="`user:${m.userId}`">{{ m.displayName }}</option>
            </optgroup>
            <option :value="FREE_TEXT">Freitext …</option>
          </select>
          <input
            v-if="newCriterion.responsibleChoice === FREE_TEXT"
            v-model="newCriterion.responsibleName"
            type="text"
            class="form-input sync-subinput"
            maxlength="200"
            placeholder="Team oder Person"
          />
        </div>
        <div class="form-group">
          <label class="form-label">Verweis auf Deliverable</label>
          <select v-model="newCriterion.deliverableElementId" class="form-select">
            <option value="">– kein Deliverable –</option>
            <option v-for="d in deliverables" :key="d.id" :value="d.id" :title="d.packagePath">{{ d.title }}</option>
          </select>
        </div>
        <div class="form-group">
          <label class="form-label">Abnahmenotiz</label>
          <textarea v-model="newCriterion.acceptanceNote" class="form-textarea" rows="2" maxlength="2000" />
        </div>
        <div class="sync-actions">
          <button
            type="submit"
            class="btn btn-xs btn-primary"
            :disabled="!newCriterion.condition.trim() || busyCriterionId === 'new'"
          >
            Kriterium hinzufügen
          </button>
          <button type="button" class="btn btn-xs btn-ghost" @click="showNewCriterion = false">
            Abbrechen
          </button>
        </div>
      </form>
    </div>
  </div>
</template>

<style scoped>
.sync-section {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.sync-progress {
  font-size: 11px;
  font-weight: 600;
  padding: 1px 8px;
  border-radius: 999px;
  background: var(--warning-soft);
  color: var(--warning);
}

.sync-progress.done {
  background: var(--success-soft);
  color: var(--success);
}

.sync-banner {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 6px;
  padding: 8px 10px;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--bg-subtle);
}

.sync-arrow {
  color: var(--text-muted);
}

.plateau-link {
  border: none;
  background: none;
  padding: 0;
  font: inherit;
  font-weight: 600;
  color: var(--accent);
  cursor: pointer;
  display: inline-flex;
  align-items: center;
  gap: 3px;
}

.plateau-link:hover {
  text-decoration: underline;
}

.sync-meta {
  flex-basis: 100%;
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
  font-size: 11px;
  color: var(--text-secondary);
}

.sync-meta span {
  display: inline-flex;
  align-items: center;
  gap: 4px;
}

.sync-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 8px;
}

.sync-hint {
  font-size: 11px;
  color: var(--text-muted);
}

.sync-error {
  font-size: 11px;
  color: var(--danger);
  margin-bottom: 6px;
}

.sync-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  align-items: center;
}

.sync-subinput {
  margin-top: 6px;
}

.danger-text {
  color: var(--danger);
}

.criteria {
  display: flex;
  flex-direction: column;
  gap: 6px;
  border-top: 1px solid var(--border);
  padding-top: 8px;
}

.criteria-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
}

.criteria-title {
  font-size: 12px;
  font-weight: 600;
  color: var(--text-secondary);
}

.criteria-list {
  list-style: none;
  margin: 0;
  padding: 0;
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.criterion-form {
  display: flex;
  flex-direction: column;
}

.criterion-form.new {
  border: 1px dashed var(--border-strong);
  border-radius: 8px;
  padding: 8px;
}
</style>
