<script setup lang="ts">
import { computed, ref } from 'vue'
import { X, Plus, Trash2, ArrowUp, ArrowDown, Save, Lock } from 'lucide-vue-next'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import {
  ALL_PORTFOLIO_OPTIONAL_PROPERTIES,
  PORTFOLIO_COLOR_PROPERTY_LABELS,
  PORTFOLIO_OPTIONAL_PROPERTY_LABELS,
  PORTFOLIO_SIZE_PROPERTY_LABELS,
  type PortfolioCategoryStyleDto,
  type PortfolioColorProperty,
  type PortfolioDimension,
  type PortfolioOptionalProperty,
  type PortfolioSizeProperty,
  type UpsertPortfolioCriterionRequest,
} from '@/types/models'

defineProps<{
  /** Rendered inline (tab "Portfolio & Zielbild" of the settings area) instead of as a modal dialog. */
  embedded?: boolean
}>()

const emit = defineEmits<{
  close: []
}>()

const workspace = useWorkspaceStore()
const toast = useToastStore()

const canConfigure = computed(() => workspace.portfolioCanConfigure)
const cfg = workspace.portfolioConfig

interface EditableCriterion {
  localKey: string
  id: string | null
  dimension: PortfolioDimension
  name: string
  description: string
  weight: number
}

let keySeq = 0
function nextKey(): string {
  return `crit-${++keySeq}`
}

const businessThreshold = ref<number>(cfg?.businessThreshold ?? 3.0)
const technicalThreshold = ref<number>(cfg?.technicalThreshold ?? 3.0)
const invest = ref<PortfolioCategoryStyleDto>({
  ...(cfg?.invest ?? { label: 'Investieren', bgColor: '#e4f2e9', pointColor: '#26764d' }),
})
const migrate = ref<PortfolioCategoryStyleDto>({
  ...(cfg?.migrate ?? { label: 'Migrieren', bgColor: '#fff1d9', pointColor: '#a66b1e' }),
})
const sustain = ref<PortfolioCategoryStyleDto>({
  ...(cfg?.sustain ?? { label: 'Weiterbetreiben', bgColor: '#e5eef9', pointColor: '#386da1' }),
})
const retire = ref<PortfolioCategoryStyleDto>({
  ...(cfg?.retire ?? { label: 'Ausser Betrieb nehmen', bgColor: '#fae7e6', pointColor: '#ae4444' }),
})
const defaultSizeProperty = ref<PortfolioSizeProperty>(cfg?.defaultSizeProperty ?? 'None')
const defaultColorProperty = ref<PortfolioColorProperty>(
  cfg?.defaultColorProperty ?? 'EffectiveRecommendation',
)
const visibleProperties = ref<PortfolioOptionalProperty[]>([
  ...(cfg?.visibleProperties ?? ALL_PORTFOLIO_OPTIONAL_PROPERTIES),
])
const currencyCode = ref<string>(cfg?.currencyCode ?? 'CHF')
const reviewIntervalMonths = ref<string | number>(
  cfg?.reviewIntervalMonths ? String(cfg.reviewIntervalMonths) : '',
)
const justification = ref('')
const saving = ref(false)

const criteria = ref<EditableCriterion[]>(
  (cfg?.criteria ?? []).map((c) => ({
    localKey: nextKey(),
    id: c.id,
    dimension: c.dimension,
    name: c.name,
    description: c.description,
    weight: c.weight,
  })),
)

const businessCriteria = computed(() => criteria.value.filter((c) => c.dimension === 'Business'))
const technicalCriteria = computed(() => criteria.value.filter((c) => c.dimension === 'Technical'))

function addCriterion(dimension: PortfolioDimension) {
  if (!canConfigure.value) return
  criteria.value.push({
    localKey: nextKey(),
    id: null,
    dimension,
    name: '',
    description: '',
    weight: 1.0,
  })
}

function removeCriterion(localKey: string) {
  if (!canConfigure.value) return
  criteria.value = criteria.value.filter((c) => c.localKey !== localKey)
}

function moveCriterion(dimension: PortfolioDimension, localKey: string, delta: -1 | 1) {
  if (!canConfigure.value) return
  const sameDim = criteria.value.filter((c) => c.dimension === dimension)
  const idx = sameDim.findIndex((c) => c.localKey === localKey)
  const targetIdx = idx + delta
  if (idx < 0 || targetIdx < 0 || targetIdx >= sameDim.length) return
  const otherDim = criteria.value.filter((c) => c.dimension !== dimension)
  const swapped = [...sameDim]
  const [moved] = swapped.splice(idx, 1)
  swapped.splice(targetIdx, 0, moved)
  criteria.value = dimension === 'Business' ? [...swapped, ...otherDim] : [...otherDim, ...swapped]
}

function toggleVisibleProperty(prop: PortfolioOptionalProperty) {
  if (!canConfigure.value) return
  if (visibleProperties.value.includes(prop)) {
    visibleProperties.value = visibleProperties.value.filter((p) => p !== prop)
  } else {
    visibleProperties.value = [...visibleProperties.value, prop]
  }
}

async function handleSave() {
  if (!canConfigure.value || saving.value) return

  if (
    !Number.isFinite(businessThreshold.value) ||
    businessThreshold.value < 1 ||
    businessThreshold.value > 5 ||
    !Number.isFinite(technicalThreshold.value) ||
    technicalThreshold.value < 1 ||
    technicalThreshold.value > 5
  ) {
    toast.error('Schwellenwerte müssen innerhalb der Bewertungsskala (1,0 bis 5,0) liegen.')
    return
  }

  for (const c of criteria.value) {
    if (!c.name.trim()) {
      toast.error('Jedes Bewertungskriterium benötigt eine Bezeichnung.')
      return
    }
    if (!Number.isFinite(c.weight) || c.weight < 0) {
      toast.error(`Die Gewichtung für „${c.name.trim()}“ darf nicht negativ sein.`)
      return
    }
  }

  let parsedInterval: number | null = null
  const trimmedInterval = String(reviewIntervalMonths.value ?? '').trim()
  if (trimmedInterval !== '') {
    const n = Number(trimmedInterval)
    if (!Number.isInteger(n) || n < 1 || n > 60) {
      toast.error('Das Bewertungsintervall muss eine ganze Zahl zwischen 1 und 60 Monaten sein.')
      return
    }
    parsedInterval = n
  }

  const orderedCriteria: UpsertPortfolioCriterionRequest[] = []
  businessCriteria.value.forEach((c, idx) => {
    orderedCriteria.push({
      id: c.id,
      dimension: 'Business',
      name: c.name.trim(),
      description: c.description.trim(),
      weight: Number(c.weight),
      sortOrder: idx,
    })
  })
  technicalCriteria.value.forEach((c, idx) => {
    orderedCriteria.push({
      id: c.id,
      dimension: 'Technical',
      name: c.name.trim(),
      description: c.description.trim(),
      weight: Number(c.weight),
      sortOrder: idx,
    })
  })

  saving.value = true
  try {
    await workspace.updatePortfolioConfig({
      businessThreshold: Number(businessThreshold.value),
      technicalThreshold: Number(technicalThreshold.value),
      invest: { ...invest.value },
      migrate: { ...migrate.value },
      sustain: { ...sustain.value },
      retire: { ...retire.value },
      defaultSizeProperty: defaultSizeProperty.value,
      defaultColorProperty: defaultColorProperty.value,
      visibleProperties: visibleProperties.value,
      currencyCode: currencyCode.value.trim() || 'CHF',
      reviewIntervalMonths: parsedInterval,
      criteria: orderedCriteria,
      justification: justification.value.trim() || null,
    })
    toast.success('Portfoliokonfiguration gespeichert und Klassifizierungen aktualisiert.')
    emit('close')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Konfiguration konnte nicht gespeichert werden.')
  } finally {
    saving.value = false
  }
}

const sizeOptions = Object.entries(PORTFOLIO_SIZE_PROPERTY_LABELS) as Array<
  [PortfolioSizeProperty, string]
>
const colorOptions = Object.entries(PORTFOLIO_COLOR_PROPERTY_LABELS) as Array<
  [PortfolioColorProperty, string]
>
</script>

<template>
  <div :class="embedded ? 'embedded-host' : 'modal-backdrop'" @click.self="!embedded && emit('close')">
    <div
      class="modal-card config-modal"
      :class="{ 'is-embedded': embedded }"
      :role="embedded ? undefined : 'dialog'"
      :aria-modal="embedded ? undefined : 'true'"
    >
      <div class="modal-header">
        <div>
          <h3 class="modal-title">Konfiguration der Applikationsportfolio-Bewertung</h3>
          <p class="modal-sub">
            Schwellenwerte, Bewertungskriterien, Gewichtungen, Kategorien, Farben und Bewertungsintervall
          </p>
        </div>
        <button v-if="!embedded" class="icon-btn" type="button" title="Schliessen" @click="emit('close')">
          <X :size="16" />
        </button>
      </div>

      <div v-if="!canConfigure" class="readonly-banner">
        <Lock :size="14" />
        Nur Mitglieder des Workspace-Owner-Teams mit der Rolle Bearbeiten können die Bewertungskonfiguration anpassen. Du siehst
        die aktuellen Einstellungen schreibgeschützt.
      </div>

      <div class="modal-body">
        <!-- 1. Schwellenwerte & Bewertungsintervall -->
        <section class="cfg-section">
          <h4 class="cfg-title">Schwellenwerte &amp; Bewertungsintervall</h4>
          <div class="cfg-grid-4">
            <div class="form-group">
              <label class="form-label" for="cfg-biz-th">Schwelle Fachliche Eignung (1–5)</label>
              <input
                id="cfg-biz-th"
                v-model.number="businessThreshold"
                type="number"
                min="1"
                max="5"
                step="0.1"
                class="form-input"
                :disabled="!canConfigure"
              />
            </div>
            <div class="form-group">
              <label class="form-label" for="cfg-tech-th">Schwelle Technische Eignung (1–5)</label>
              <input
                id="cfg-tech-th"
                v-model.number="technicalThreshold"
                type="number"
                min="1"
                max="5"
                step="0.1"
                class="form-input"
                :disabled="!canConfigure"
              />
            </div>
            <div class="form-group">
              <label class="form-label" for="cfg-interval">Bewertungsintervall (Monate)</label>
              <input
                id="cfg-interval"
                v-model="reviewIntervalMonths"
                type="number"
                min="1"
                max="60"
                step="1"
                class="form-input"
                :disabled="!canConfigure"
                placeholder="z. B. 12 (leer = aus)"
              />
            </div>
            <div class="form-group">
              <label class="form-label" for="cfg-curr">Währung (Betriebskosten)</label>
              <input
                id="cfg-curr"
                v-model="currencyCode"
                type="text"
                maxlength="10"
                class="form-input"
                :disabled="!canConfigure"
                placeholder="CHF"
              />
            </div>
          </div>
        </section>

        <!-- 2. Handlungskategorien & Matrixfarben -->
        <section class="cfg-section">
          <h4 class="cfg-title">Bezeichnungen der Handlungskategorien &amp; Farben der Portfoliomatrix</h4>
          <div class="categories-grid">
            <div class="cat-box">
              <span class="cat-role">Fachlich Hoch / Technisch Hoch</span>
              <input
                v-model="invest.label"
                type="text"
                maxlength="80"
                class="form-input"
                :disabled="!canConfigure"
              />
              <div class="color-row">
                <label>Hintergrund <input v-model="invest.bgColor" type="color" :disabled="!canConfigure" /></label>
                <label>Datenpunkt <input v-model="invest.pointColor" type="color" :disabled="!canConfigure" /></label>
              </div>
            </div>

            <div class="cat-box">
              <span class="cat-role">Fachlich Hoch / Technisch Gering</span>
              <input
                v-model="migrate.label"
                type="text"
                maxlength="80"
                class="form-input"
                :disabled="!canConfigure"
              />
              <div class="color-row">
                <label>Hintergrund <input v-model="migrate.bgColor" type="color" :disabled="!canConfigure" /></label>
                <label>Datenpunkt <input v-model="migrate.pointColor" type="color" :disabled="!canConfigure" /></label>
              </div>
            </div>

            <div class="cat-box">
              <span class="cat-role">Fachlich Gering / Technisch Hoch</span>
              <input
                v-model="sustain.label"
                type="text"
                maxlength="80"
                class="form-input"
                :disabled="!canConfigure"
              />
              <div class="color-row">
                <label>Hintergrund <input v-model="sustain.bgColor" type="color" :disabled="!canConfigure" /></label>
                <label>Datenpunkt <input v-model="sustain.pointColor" type="color" :disabled="!canConfigure" /></label>
              </div>
            </div>

            <div class="cat-box">
              <span class="cat-role">Fachlich Gering / Technisch Gering</span>
              <input
                v-model="retire.label"
                type="text"
                maxlength="80"
                class="form-input"
                :disabled="!canConfigure"
              />
              <div class="color-row">
                <label>Hintergrund <input v-model="retire.bgColor" type="color" :disabled="!canConfigure" /></label>
                <label>Datenpunkt <input v-model="retire.pointColor" type="color" :disabled="!canConfigure" /></label>
              </div>
            </div>
          </div>
        </section>

        <!-- 3. Darstellung zusätzlicher Applikationseigenschaften -->
        <section class="cfg-section">
          <h4 class="cfg-title">Darstellung zusätzlicher Applikationseigenschaften</h4>
          <div class="cfg-grid-2">
            <div class="form-group">
              <label class="form-label" for="cfg-size">Standard-Punktgrösse</label>
              <select
                id="cfg-size"
                v-model="defaultSizeProperty"
                class="form-select"
                :disabled="!canConfigure"
              >
                <option v-for="[val, label] in sizeOptions" :key="val" :value="val">{{ label }}</option>
              </select>
            </div>
            <div class="form-group">
              <label class="form-label" for="cfg-color">Standard-Punktfarbe</label>
              <select
                id="cfg-color"
                v-model="defaultColorProperty"
                class="form-select"
                :disabled="!canConfigure"
              >
                <option v-for="[val, label] in colorOptions" :key="val" :value="val">{{ label }}</option>
              </select>
            </div>
          </div>
          <div class="prop-checks">
            <label v-for="prop in ALL_PORTFOLIO_OPTIONAL_PROPERTIES" :key="prop" class="prop-check">
              <input
                type="checkbox"
                :checked="visibleProperties.includes(prop)"
                :disabled="!canConfigure"
                @change="toggleVisibleProperty(prop)"
              />
              <span>{{ PORTFOLIO_OPTIONAL_PROPERTY_LABELS[prop] }}</span>
            </label>
          </div>
        </section>

        <!-- 4. Bewertungskriterien je Dimension -->
        <section class="cfg-section">
          <div class="crit-dim-head">
            <h4 class="cfg-title">Fachliche Bewertungskriterien ({{ businessCriteria.length }})</h4>
            <button
              v-if="canConfigure"
              type="button"
              class="btn btn-xs btn-secondary"
              @click="addCriterion('Business')"
            >
              <Plus :size="12" /> Kriterium hinzufügen
            </button>
          </div>
          <div class="criteria-list">
            <div
              v-for="(c, idx) in businessCriteria"
              :key="c.localKey"
              class="crit-edit-row"
            >
              <input
                v-model="c.name"
                type="text"
                maxlength="200"
                class="form-input crit-name-input"
                placeholder="Bezeichnung *"
                :disabled="!canConfigure"
              />
              <input
                v-model="c.description"
                type="text"
                maxlength="1000"
                class="form-input crit-desc-input"
                placeholder="Optionale Beschreibung / Bewertungsleitfaden"
                :disabled="!canConfigure"
              />
              <input
                v-model.number="c.weight"
                type="number"
                min="0"
                step="0.25"
                class="form-input crit-weight-input"
                title="Gewichtung (>= 0)"
                :disabled="!canConfigure"
              />
              <div v-if="canConfigure" class="crit-row-actions">
                <button
                  type="button"
                  class="icon-btn"
                  :disabled="idx === 0"
                  title="Nach oben"
                  @click="moveCriterion('Business', c.localKey, -1)"
                >
                  <ArrowUp :size="13" />
                </button>
                <button
                  type="button"
                  class="icon-btn"
                  :disabled="idx === businessCriteria.length - 1"
                  title="Nach unten"
                  @click="moveCriterion('Business', c.localKey, 1)"
                >
                  <ArrowDown :size="13" />
                </button>
                <button
                  type="button"
                  class="icon-btn danger-btn"
                  title="Kriterium entfernen"
                  @click="removeCriterion(c.localKey)"
                >
                  <Trash2 :size="13" />
                </button>
              </div>
            </div>
          </div>
        </section>

        <section class="cfg-section">
          <div class="crit-dim-head">
            <h4 class="cfg-title">Technische Bewertungskriterien ({{ technicalCriteria.length }})</h4>
            <button
              v-if="canConfigure"
              type="button"
              class="btn btn-xs btn-secondary"
              @click="addCriterion('Technical')"
            >
              <Plus :size="12" /> Kriterium hinzufügen
            </button>
          </div>
          <div class="criteria-list">
            <div
              v-for="(c, idx) in technicalCriteria"
              :key="c.localKey"
              class="crit-edit-row"
            >
              <input
                v-model="c.name"
                type="text"
                maxlength="200"
                class="form-input crit-name-input"
                placeholder="Bezeichnung *"
                :disabled="!canConfigure"
              />
              <input
                v-model="c.description"
                type="text"
                maxlength="1000"
                class="form-input crit-desc-input"
                placeholder="Optionale Beschreibung / Bewertungsleitfaden"
                :disabled="!canConfigure"
              />
              <input
                v-model.number="c.weight"
                type="number"
                min="0"
                step="0.25"
                class="form-input crit-weight-input"
                title="Gewichtung (>= 0)"
                :disabled="!canConfigure"
              />
              <div v-if="canConfigure" class="crit-row-actions">
                <button
                  type="button"
                  class="icon-btn"
                  :disabled="idx === 0"
                  title="Nach oben"
                  @click="moveCriterion('Technical', c.localKey, -1)"
                >
                  <ArrowUp :size="13" />
                </button>
                <button
                  type="button"
                  class="icon-btn"
                  :disabled="idx === technicalCriteria.length - 1"
                  title="Nach unten"
                  @click="moveCriterion('Technical', c.localKey, 1)"
                >
                  <ArrowDown :size="13" />
                </button>
                <button
                  type="button"
                  class="icon-btn danger-btn"
                  title="Kriterium entfernen"
                  @click="removeCriterion(c.localKey)"
                >
                  <Trash2 :size="13" />
                </button>
              </div>
            </div>
          </div>
        </section>
      </div>

      <div class="modal-footer">
        <input
          v-if="canConfigure"
          v-model="justification"
          type="text"
          maxlength="2000"
          class="form-input footer-note"
          placeholder="Optionale Begründung für die Konfigurationshistorie …"
        />
        <div class="footer-btns">
          <button v-if="!embedded" class="btn btn-secondary" type="button" @click="emit('close')">Schliessen</button>
          <button
            v-if="canConfigure"
            class="btn btn-primary"
            type="button"
            :disabled="saving"
            @click="handleSave"
          >
            <Save :size="14" /> {{ saving ? 'Speichert …' : 'Konfiguration speichern' }}
          </button>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.config-modal {
  width: min(980px, 95vw);
  max-width: none;
  max-height: 92vh;
  background: var(--bg-surface);
  display: flex;
  flex-direction: column;
  padding: 0;
  overflow: hidden;
}

.modal-header {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  padding: 16px 20px 12px;
  border-bottom: 1px solid var(--border);
}

.modal-title {
  margin: 0;
  font-size: 16px;
  font-weight: 700;
}

.modal-sub {
  margin: 2px 0 0;
  font-size: 12px;
  color: var(--text-muted);
}

.readonly-banner {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 9px 20px;
  background: var(--warning-soft);
  color: #92400e;
  font-size: 12px;
  font-weight: 500;
  border-bottom: 1px solid var(--border);
}

.modal-body {
  padding: 16px 20px;
  overflow-y: auto;
  flex: 1;
  display: flex;
  flex-direction: column;
  gap: 18px;
}

.cfg-section {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.cfg-title {
  margin: 0;
  font-size: 13.5px;
  font-weight: 700;
  color: var(--text-primary);
}

.cfg-grid-4 {
  display: grid;
  grid-template-columns: repeat(4, 1fr);
  gap: 10px;
}

.cfg-grid-2 {
  display: grid;
  grid-template-columns: repeat(2, 1fr);
  gap: 10px;
}

.categories-grid {
  display: grid;
  grid-template-columns: repeat(2, 1fr);
  gap: 10px;
}

@media (max-width: 780px) {
  .cfg-grid-4,
  .cfg-grid-2,
  .categories-grid {
    grid-template-columns: 1fr;
  }
}

.cat-box {
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 10px 12px;
  background: var(--bg-subtle);
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.cat-role {
  font-size: 11px;
  font-weight: 600;
  color: var(--text-muted);
}

.color-row {
  display: flex;
  gap: 14px;
  font-size: 12px;
  color: var(--text-secondary);
}

.color-row label {
  display: inline-flex;
  align-items: center;
  gap: 6px;
}

.prop-checks {
  display: flex;
  flex-wrap: wrap;
  gap: 14px;
}

.prop-check {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  font-size: 12.5px;
  color: var(--text-secondary);
}

.crit-dim-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
}

.criteria-list {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.crit-edit-row {
  display: grid;
  grid-template-columns: minmax(180px, 1.3fr) minmax(200px, 1.7fr) 84px auto;
  gap: 6px;
  align-items: center;
}

.crit-weight-input {
  text-align: right;
}

.crit-row-actions {
  display: inline-flex;
  gap: 2px;
}

.danger-btn:hover {
  color: #dc2626;
}

.modal-footer {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 12px 20px;
  border-top: 1px solid var(--border);
  background: var(--bg-subtle);
}

.footer-note {
  flex: 1;
}

.footer-btns {
  display: inline-flex;
  gap: 8px;
}
</style>
