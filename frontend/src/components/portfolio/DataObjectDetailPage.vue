<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { AlertTriangle, CheckCircle2 } from 'lucide-vue-next'
import DataLineagePanel from '@/components/portfolio/DataLineagePanel.vue'
import { useToastStore } from '@/stores/toast'
import { useWorkspaceStore } from '@/stores/workspace'
import {
  ALL_DATA_CLASSIFICATIONS,
  ALL_DATA_GRANULARITIES,
  ALL_DATA_LEGAL_BASES,
  ALL_DATA_RESIDENCIES,
  DATA_CLASSIFICATION_LABELS,
  DATA_GRANULARITY_LABELS,
  DATA_LEGAL_BASIS_LABELS,
  DATA_RESIDENCY_LABELS,
  PROTECTION_LEVEL_LABELS,
  type DataClassification,
  type DataGranularity,
  type DataLegalBasis,
  type DataObjectPortfolioItemDto,
  type DataResidency,
  type PatchDataGovernanceRequest,
  type ProtectionLevel,
} from '@/types/models'
import { formatDataMissingField, formatRetention } from '@/utils/dataPortfolio'
import type { DataPanelTab } from '@/utils/elementDetailTabs'

/**
 * Portfolio panel of a business/data object inside the element detail view: "Zusammenhänge" shows the realization chain
 * and the accessors ("Herkunft & Nutzung"), "Schutz & Aufbewahrung" maintains classification, personal data,
 * retention, residency, protection level, steward and system of record. The detail view owns the tab bar and the one
 * save bar; this panel exposes its draft state for it.
 */
const props = defineProps<{
  elementId: string
  tab: DataPanelTab
}>()

const emit = defineEmits<{
  'show-in-model': [elementId: string]
}>()

const workspace = useWorkspaceStore()
const toast = useToastStore()

const activeTab = computed(() => props.tab)
const item = computed<DataObjectPortfolioItemDto | null>(() => workspace.getDataItemForElement(props.elementId))

/** Catalog references are maintained in the catalog: locally only the system of record can be set. */
const canEditCore = computed(() => Boolean(item.value?.canEdit && !item.value.isCatalogReference))
const canEditSor = computed(() => Boolean(item.value?.canEdit))
const canEditSteward = computed(() => Boolean(item.value?.canAssignSteward && !item.value.isCatalogReference))

const applicationOptions = computed(() => workspace.applicationComponents)

// ─── Drafts ─────────────────────────────────────────────────────────────────────────────────────

type Tri = '' | 'true' | 'false'
type RetentionUnit = 'months' | 'years'

const granularityDraft = ref<DataGranularity | ''>('')
const classificationDraft = ref<DataClassification | ''>('')
const personalDraft = ref<Tri>('')
const sensitiveDraft = ref<Tri>('')
const sensitiveCategoryDraft = ref('')
const legalBasisDraft = ref<DataLegalBasis | ''>('')
const retentionValueDraft = ref<number | null>(null)
const retentionUnitDraft = ref<RetentionUnit>('years')
const retentionTriggerDraft = ref('')
const deletionDraft = ref('')
const residencyDraft = ref<DataResidency | ''>('')
const confidentialityDraft = ref<ProtectionLevel | ''>('')
const integrityDraft = ref<ProtectionLevel | ''>('')
const availabilityDraft = ref<ProtectionLevel | ''>('')
const stewardDraft = ref('')
const sorDraft = ref('')
const noteDraft = ref('')
const saving = ref(false)
/** The object the drafts were last synced from – dirty state and PATCH are computed against it, not against live updates. */
const baseline = ref<DataObjectPortfolioItemDto | null>(null)

const PROTECTION_LEVELS: ProtectionLevel[] = ['Normal', 'High', 'VeryHigh']

function toTri(v: boolean | null | undefined): Tri {
  return v === null || v === undefined ? '' : v ? 'true' : 'false'
}

function syncDrafts(src: DataObjectPortfolioItemDto | null) {
  if (!src) return
  baseline.value = src
  granularityDraft.value = src.granularity ?? ''
  classificationDraft.value = src.classification ?? ''
  personalDraft.value = toTri(src.containsPersonalData)
  sensitiveDraft.value = toTri(src.isSensitive)
  sensitiveCategoryDraft.value = src.sensitiveCategory ?? ''
  legalBasisDraft.value = src.legalBasis ?? ''
  const months = src.retentionMonths
  if (months === null || months === undefined) {
    retentionValueDraft.value = null
    retentionUnitDraft.value = 'years'
  } else if (months > 0 && months % 12 === 0) {
    retentionValueDraft.value = months / 12
    retentionUnitDraft.value = 'years'
  } else {
    retentionValueDraft.value = months
    retentionUnitDraft.value = 'months'
  }
  retentionTriggerDraft.value = src.retentionTrigger ?? ''
  deletionDraft.value = src.deletionMechanism ?? ''
  residencyDraft.value = src.residency ?? ''
  confidentialityDraft.value = src.confidentiality ?? ''
  integrityDraft.value = src.integrity ?? ''
  availabilityDraft.value = src.availability ?? ''
  stewardDraft.value = src.stewardUserId ?? ''
  sorDraft.value = src.systemOfRecordElementId ?? ''
  noteDraft.value = ''
}

const retentionMonthsDraft = computed<number | null>(() => {
  const v = retentionValueDraft.value
  if (v === null || v === undefined || Number.isNaN(v)) return null
  return retentionUnitDraft.value === 'years' ? Math.round(v * 12) : Math.round(v)
})

const retentionInvalid = computed(() => {
  const m = retentionMonthsDraft.value
  return m !== null && (m < 0 || m > 1200)
})

/** Only the fields that differ from the loaded object go into the PATCH (omitted = unchanged). */
const patch = computed<PatchDataGovernanceRequest>(() => {
  const src = baseline.value
  const out: PatchDataGovernanceRequest = {}
  if (!src) return out
  const triToBool = (t: Tri): boolean | null => (t === '' ? null : t === 'true')
  const text = (s: string): string | null => s.trim() || null

  if (canEditCore.value) {
    if ((granularityDraft.value || null) !== (src.granularity ?? null)) out.granularity = granularityDraft.value || null
    if ((classificationDraft.value || null) !== (src.classification ?? null)) out.classification = classificationDraft.value || null
    if (triToBool(personalDraft.value) !== (src.containsPersonalData ?? null)) out.containsPersonalData = triToBool(personalDraft.value)
    if (triToBool(sensitiveDraft.value) !== (src.isSensitive ?? null)) out.isSensitive = triToBool(sensitiveDraft.value)
    if (text(sensitiveCategoryDraft.value) !== (src.sensitiveCategory ?? null)) out.sensitiveCategory = text(sensitiveCategoryDraft.value)
    if ((legalBasisDraft.value || null) !== (src.legalBasis ?? null)) out.legalBasis = legalBasisDraft.value || null
    if (retentionMonthsDraft.value !== (src.retentionMonths ?? null)) out.retentionMonths = retentionMonthsDraft.value
    if (text(retentionTriggerDraft.value) !== (src.retentionTrigger ?? null)) out.retentionTrigger = text(retentionTriggerDraft.value)
    if (text(deletionDraft.value) !== (src.deletionMechanism ?? null)) out.deletionMechanism = text(deletionDraft.value)
    if ((residencyDraft.value || null) !== (src.residency ?? null)) out.residency = residencyDraft.value || null
    if ((confidentialityDraft.value || null) !== (src.confidentiality ?? null)) out.confidentiality = confidentialityDraft.value || null
    if ((integrityDraft.value || null) !== (src.integrity ?? null)) out.integrity = integrityDraft.value || null
    if ((availabilityDraft.value || null) !== (src.availability ?? null)) out.availability = availabilityDraft.value || null
  }
  if (canEditSteward.value && (stewardDraft.value || null) !== (src.stewardUserId ?? null)) {
    out.stewardUserId = stewardDraft.value || null
  }
  if (canEditSor.value && (sorDraft.value || null) !== (src.systemOfRecordElementId ?? null)) {
    out.systemOfRecordElementId = sorDraft.value || null
  }
  return out
})

const dirty = computed(() => Object.keys(patch.value).length > 0)

watch(
  item,
  (val) => {
    if (!val) return
    // Another object (prev/next) always replaces the drafts; live updates of the same object never overwrite local edits.
    if (baseline.value?.elementId !== val.elementId || !dirty.value) syncDrafts(val)
  },
  { immediate: true },
)

async function save(): Promise<boolean> {
  if (!item.value || !dirty.value || saving.value || retentionInvalid.value) return false
  saving.value = true
  try {
    const payload: PatchDataGovernanceRequest = { ...patch.value, justification: noteDraft.value.trim() || null }
    const updated = await workspace.patchDataGovernance(item.value.elementId, payload)
    syncDrafts(updated)
    toast.success(`Datenangaben von „${updated.title}“ gespeichert.`)
    return true
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Datenangaben konnten nicht gespeichert werden.')
    return false
  } finally {
    saving.value = false
  }
}

function discard() {
  syncDrafts(item.value)
}

const dirtyTabs = computed<Record<DataPanelTab, boolean>>(() => ({ lineage: false, compliance: dirty.value }))

defineExpose({
  hasUnsaved: dirty,
  dirtyTabs,
  saveAllDirty: save,
  discardAll: discard,
  noteDraft,
  saveBlocked: retentionInvalid,
})

const retentionPreview = computed(() => formatRetention(retentionMonthsDraft.value))
</script>

<template>
  <div class="data-detail">
    <div class="detail-main">
      <div v-if="workspace.dataPortfolioLoading && !item" class="empty-detail">Objekt wird geladen …</div>
      <div v-else-if="!item" class="empty-detail">Das Objekt ist im Workspace nicht vorhanden oder kein Business Object bzw. Data Object.</div>

      <div v-else class="detail-scroll">
        <div v-if="item.missingFields.length > 0" class="needs-banner" role="status">
          <AlertTriangle :size="15" />
          <div>
            <strong>Pflegebedarf:</strong>
            {{ item.missingFields.map(formatDataMissingField).join(' · ') }}
          </div>
        </div>

        <DataLineagePanel
          v-if="activeTab === 'lineage'"
          :item="item"
          @show-in-model="emit('show-in-model', $event)"
        />

        <form v-else class="compliance" @submit.prevent>
          <div v-if="item.isCatalogReference" class="readonly-banner">
            Dieses Objekt stammt aus dem Katalog. Lokal kannst du nur das führende System festlegen, alle weiteren Angaben pflegt der Herausgeber.
          </div>
          <div v-else-if="!item.canEdit" class="readonly-banner">
            Du hast für dieses Objekt nur Leserechte. Änderungen sind Editoren des Packages oder dem Owner vorbehalten.
          </div>

          <section class="card">
            <h3>Klassifikation</h3>
            <div class="grid">
              <label class="field">
                <span>Granularität</span>
                <select v-model="granularityDraft" :disabled="!canEditCore">
                  <option value="">Offen</option>
                  <option v-for="g in ALL_DATA_GRANULARITIES" :key="g" :value="g">{{ DATA_GRANULARITY_LABELS[g] }}</option>
                </select>
              </label>
              <label class="field">
                <span>Klassifikation</span>
                <select v-model="classificationDraft" :disabled="!canEditCore">
                  <option value="">Offen</option>
                  <option v-for="c in ALL_DATA_CLASSIFICATIONS" :key="c" :value="c">{{ DATA_CLASSIFICATION_LABELS[c] }}</option>
                </select>
              </label>
              <label class="field">
                <span>Datenhaltung</span>
                <select v-model="residencyDraft" :disabled="!canEditCore">
                  <option value="">Offen</option>
                  <option v-for="r in ALL_DATA_RESIDENCIES" :key="r" :value="r">{{ DATA_RESIDENCY_LABELS[r] }}</option>
                </select>
              </label>
            </div>
          </section>

          <section class="card">
            <h3>Personendaten (DSG / DSGVO)</h3>
            <div class="grid">
              <label class="field">
                <span>Enthält Personendaten</span>
                <select v-model="personalDraft" :disabled="!canEditCore">
                  <option value="">Offen</option>
                  <option value="true">Ja</option>
                  <option value="false">Nein</option>
                </select>
              </label>
              <template v-if="personalDraft === 'true'">
                <label class="field">
                  <span>Besonders schützenswert</span>
                  <select v-model="sensitiveDraft" :disabled="!canEditCore">
                    <option value="">Offen</option>
                    <option value="true">Ja</option>
                    <option value="false">Nein</option>
                  </select>
                </label>
                <label v-if="sensitiveDraft === 'true'" class="field">
                  <span>Kategorie</span>
                  <input v-model="sensitiveCategoryDraft" type="text" maxlength="200" :disabled="!canEditCore" placeholder="z. B. Gesundheitsdaten" />
                </label>
                <label class="field">
                  <span>Rechtsgrundlage</span>
                  <select v-model="legalBasisDraft" :disabled="!canEditCore">
                    <option value="">Offen</option>
                    <option v-for="b in ALL_DATA_LEGAL_BASES" :key="b" :value="b">{{ DATA_LEGAL_BASIS_LABELS[b] }}</option>
                  </select>
                </label>
              </template>
            </div>
          </section>

          <section class="card">
            <h3>Aufbewahrung &amp; Löschung</h3>
            <div class="grid">
              <label class="field">
                <span>Aufbewahrungsfrist</span>
                <div class="inline">
                  <input
                    v-model.number="retentionValueDraft"
                    type="number"
                    min="0"
                    :max="retentionUnitDraft === 'years' ? 100 : 1200"
                    :disabled="!canEditCore"
                    :aria-invalid="retentionInvalid"
                  />
                  <select v-model="retentionUnitDraft" :disabled="!canEditCore" aria-label="Einheit">
                    <option value="years">Jahre</option>
                    <option value="months">Monate</option>
                  </select>
                </div>
                <small :class="{ error: retentionInvalid }">
                  {{ retentionInvalid ? 'Die Frist muss zwischen 0 und 1200 Monaten liegen.' : retentionPreview }}
                </small>
              </label>
              <label class="field">
                <span>Fristauslöser</span>
                <input v-model="retentionTriggerDraft" type="text" maxlength="200" :disabled="!canEditCore" placeholder="z. B. Vertragsende" />
              </label>
              <label class="field wide">
                <span>Löschmechanismus</span>
                <input v-model="deletionDraft" type="text" maxlength="500" :disabled="!canEditCore" placeholder="z. B. Nächtlicher Löschjob im System" />
              </label>
            </div>
          </section>

          <section class="card">
            <h3>Schutzbedarf</h3>
            <div class="grid">
              <label class="field">
                <span>Vertraulichkeit</span>
                <select v-model="confidentialityDraft" :disabled="!canEditCore">
                  <option value="">Offen</option>
                  <option v-for="l in PROTECTION_LEVELS" :key="l" :value="l">{{ PROTECTION_LEVEL_LABELS[l] }}</option>
                </select>
              </label>
              <label class="field">
                <span>Integrität</span>
                <select v-model="integrityDraft" :disabled="!canEditCore">
                  <option value="">Offen</option>
                  <option v-for="l in PROTECTION_LEVELS" :key="l" :value="l">{{ PROTECTION_LEVEL_LABELS[l] }}</option>
                </select>
              </label>
              <label class="field">
                <span>Verfügbarkeit</span>
                <select v-model="availabilityDraft" :disabled="!canEditCore">
                  <option value="">Offen</option>
                  <option v-for="l in PROTECTION_LEVELS" :key="l" :value="l">{{ PROTECTION_LEVEL_LABELS[l] }}</option>
                </select>
              </label>
            </div>
          </section>

          <section class="card">
            <h3>Verantwortung &amp; führendes System</h3>
            <div class="grid">
              <label class="field">
                <span>Steward</span>
                <select v-model="stewardDraft" :disabled="!canEditSteward">
                  <option value="">Offen</option>
                  <option v-if="stewardDraft && !workspace.assignableOwners.some((o) => o.userId === stewardDraft)" :value="stewardDraft">
                    {{ item.stewardDisplayName || 'Unbekannte Person' }}
                  </option>
                  <option v-for="o in workspace.assignableOwners" :key="o.userId" :value="o.userId">{{ o.displayName }}</option>
                </select>
                <small v-if="!canEditSteward && !item.isCatalogReference">Den Steward legen Owner und Package-Verantwortliche fest.</small>
              </label>
              <label class="field">
                <span>Führendes System</span>
                <select v-model="sorDraft" :disabled="!canEditSor">
                  <option value="">Aus den Zugriffen ableiten</option>
                  <option v-for="a in applicationOptions" :key="a.id" :value="a.id">{{ a.title }}</option>
                </select>
              </label>
            </div>
          </section>

          <div v-if="(canEditCore || canEditSor) && !dirty && item.missingFields.length === 0" class="actions">
            <span class="ok-text"><CheckCircle2 :size="14" /> Alle Angaben sind vollständig.</span>
          </div>
        </form>
      </div>
    </div>
  </div>
</template>

<style scoped>
.data-detail {
  flex: 1;
  min-height: 0;
  display: flex;
  background: var(--bg-app);
}

.detail-main {
  flex: 1;
  min-width: 0;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

.empty-detail {
  padding: 48px 20px;
  text-align: center;
  color: var(--text-secondary);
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

.needs-banner,
.readonly-banner {
  display: flex;
  align-items: flex-start;
  gap: 8px;
  padding: 10px 12px;
  border-radius: var(--radius-md);
  font-size: 12.5px;
}

.needs-banner {
  background: #fff3db;
  border: 1px solid #e0a944;
  color: #6b4108;
}

.readonly-banner {
  background: #e5eef9;
  border: 1px solid #96b8de;
  color: #1f4978;
}

.compliance {
  display: flex;
  flex-direction: column;
  gap: 14px;
  max-width: 920px;
}

.card {
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  padding: 14px 16px;
}

.card h3 {
  margin: 0 0 10px;
  font-size: 13px;
  font-weight: 700;
  color: var(--text-primary);
}

.grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(230px, 1fr));
  gap: 12px;
}

.field {
  display: flex;
  flex-direction: column;
  gap: 4px;
  font-size: 12px;
  color: var(--text-secondary);
}

.field.wide {
  grid-column: 1 / -1;
}

.field select,
.field input {
  padding: 6px 8px;
  border: 1px solid var(--border);
  border-radius: 7px;
  background: var(--bg-elevated);
  color: var(--text-primary);
  font-size: 13px;
}

.field select:disabled,
.field input:disabled {
  opacity: 0.65;
  cursor: not-allowed;
}

.field small {
  font-size: 11.5px;
  color: var(--text-tertiary);
}

.field small.error {
  color: #b91c1c;
}

.inline {
  display: flex;
  gap: 6px;
}

.inline input {
  flex: 1;
  min-width: 0;
}

.actions {
  display: flex;
  align-items: center;
  gap: 8px;
}

.ok-text {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  color: #1f5e3b;
  font-size: 12px;
}
</style>
