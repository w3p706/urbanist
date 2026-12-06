<script setup lang="ts">
import { computed } from 'vue'
import { AlertTriangle, ArrowDown, ArrowUp, ExternalLink, Layers } from 'lucide-vue-next'
import { useWorkspaceStore } from '@/stores/workspace'
import { usePortfolioNavigation } from '@/composables/usePortfolioNavigation'
import {
  ELEMENT_TYPE_META,
  PORTFOLIO_LIFECYCLE_LABELS,
  type CapabilityPortfolioItemDto,
  type LinkedModelElementRefDto,
} from '@/types/models'
import { formatPortfolioCurrency, getRecommendationStyle } from '@/utils/portfolioCalculator'

const props = defineProps<{
  item: CapabilityPortfolioItemDto
}>()

const emit = defineEmits<{
  'open-capability': [elementId: string]
  'show-in-model': [elementId: string]
}>()

const workspace = useWorkspaceStore()
const nav = usePortfolioNavigation()

const currencyCode = computed(() => workspace.portfolioConfig?.currencyCode ?? 'CHF')

const childCapabilities = computed(() =>
  props.item.childCapabilityIds
    .map((id) => workspace.getCapabilityItemForElement(id))
    .filter((c): c is CapabilityPortfolioItemDto => Boolean(c)),
)

const hasWhyItems = computed(
  () =>
    props.item.goalsAndOutcomes.length > 0 ||
    props.item.valueStreams.length > 0 ||
    props.item.coursesOfAction.length > 0,
)

const hasHowItems = computed(
  () =>
    props.item.businessProcesses.length > 0 ||
    props.item.applicationServices.length > 0 ||
    props.item.rollupApplications.length > 0 ||
    props.item.dataObjects.length > 0 ||
    props.item.resourcesAndActors.length > 0,
)

function selectRef(elRef: LinkedModelElementRefDto) {
  workspace.selectElement(elRef.elementId, null)
}

function appStyle(rec: CapabilityPortfolioItemDto['rollupApplications'][number]['effectiveRecommendation']) {
  return getRecommendationStyle(rec, workspace.portfolioConfig)
}
</script>

<template>
  <div class="lineage-stack">
    <!-- Tier 1: Warum? (Strategie & Motivation) -->
    <section class="lineage-tier">
      <div class="tier-header">
        <ArrowUp :size="14" />
        <div>
          <h3>Warum? – Strategie &amp; Motivation</h3>
          <p class="tier-sub">Ziele, Outcomes, Wertströme und Stossrichtungen, die auf diese Capability einzahlen.</p>
        </div>
      </div>
      <div v-if="!hasWhyItems" class="tier-empty">
        Keine verknüpften Ziele, Outcomes, Wertströme oder Courses of Action im Modell gefunden.
      </div>
      <div v-else class="lineage-groups">
        <div v-if="item.goalsAndOutcomes.length > 0" class="lineage-group">
          <span class="group-label">Ziele &amp; Outcomes</span>
          <div class="chip-list">
            <button
              v-for="refEl in item.goalsAndOutcomes"
              :key="refEl.elementId"
              type="button"
              class="ref-chip"
              @click="selectRef(refEl)"
            >
              <span class="ref-type">{{ ELEMENT_TYPE_META[refEl.elementType]?.shortLabel || 'Ziel' }}</span>
              <span>{{ refEl.title }}</span>
            </button>
          </div>
        </div>
        <div v-if="item.valueStreams.length > 0" class="lineage-group">
          <span class="group-label">Wertströme</span>
          <div class="chip-list">
            <button
              v-for="refEl in item.valueStreams"
              :key="refEl.elementId"
              type="button"
              class="ref-chip"
              @click="selectRef(refEl)"
            >
              <span class="ref-type">Value Stream</span>
              <span>{{ refEl.title }}</span>
            </button>
          </div>
        </div>
        <div v-if="item.coursesOfAction.length > 0" class="lineage-group">
          <span class="group-label">Courses of Action</span>
          <div class="chip-list">
            <button
              v-for="refEl in item.coursesOfAction"
              :key="refEl.elementId"
              type="button"
              class="ref-chip"
              @click="selectRef(refEl)"
            >
              <span class="ref-type">CoA</span>
              <span>{{ refEl.title }}</span>
            </button>
          </div>
        </div>
      </div>
    </section>

    <!-- Tier 2: Einordnung in der Capability-Hierarchie -->
    <section class="lineage-tier">
      <div class="tier-header">
        <Layers :size="14" />
        <div>
          <h3>Einordnung – Hierarchie (L1–L3)</h3>
          <p class="tier-sub">Übergeordnete Domäne und feingranulare Teil-Capabilities per Composition / Aggregation.</p>
        </div>
      </div>
      <div class="lineage-groups">
        <div class="lineage-group">
          <span class="group-label">Übergeordnet</span>
          <div class="chip-list">
            <button
              v-if="item.parentCapabilityId"
              type="button"
              class="ref-chip"
              @click="emit('open-capability', item.parentCapabilityId)"
            >
              <span class="ref-type">L{{ Math.max(1, item.level - 1) }}</span>
              <span>{{ item.parentCapabilityTitle || 'Übergeordnete Capability' }}</span>
            </button>
            <span v-else class="muted-inline">Wurzel-Capability (Ebene L{{ item.level }})</span>
          </div>
        </div>
        <div class="lineage-group">
          <span class="group-label">Unter-Capabilities ({{ childCapabilities.length }})</span>
          <div v-if="childCapabilities.length > 0" class="chip-list">
            <button
              v-for="child in childCapabilities"
              :key="child.elementId"
              type="button"
              class="ref-chip"
              @click="emit('open-capability', child.elementId)"
            >
              <span class="ref-type">L{{ child.level }}</span>
              <span>{{ child.title }}</span>
              <span class="ref-meta">({{ child.activeApplicationCount }} App)</span>
            </button>
          </div>
          <span v-else class="muted-inline">Keine weiteren Unter-Capabilities – Detailumsetzung über Prozesse &amp; Services.</span>
        </div>
      </div>
    </section>

    <!-- Tier 3: Womit? (Umsetzung & Organisation) -->
    <section class="lineage-tier">
      <div class="tier-header">
        <ArrowDown :size="14" />
        <div>
          <h3>Womit? – Prozesse, Applikationen, Daten &amp; Organisation</h3>
          <p class="tier-sub">
            Aggregiert über diese Capability und alle Unter-Capabilities (dedupliziert pro Applikation).
          </p>
        </div>
      </div>

      <div v-if="!hasHowItems" class="tier-empty">
        White Spot – bisher keine verknüpften Geschäftsprozesse, Services, Applikationen, Datenobjekte oder Akteure.
      </div>
      <div v-else class="lineage-groups">
        <div v-if="item.rollupApplications.length > 0" class="lineage-group">
          <span class="group-label">Realisierende Applikationen ({{ item.rollupApplications.length }})</span>
          <div class="app-cards">
            <div v-for="app in item.rollupApplications" :key="app.elementId" class="app-card">
              <div class="app-card-main">
                <button
                  type="button"
                  class="app-title-link"
                  @click="nav.openApplication(app.elementId)"
                >
                  {{ app.title }}
                  <ExternalLink :size="12" />
                </button>
                <div class="app-badges">
                  <span
                    class="time-badge"
                    :style="{ background: appStyle(app.effectiveRecommendation).bgColor, color: appStyle(app.effectiveRecommendation).pointColor }"
                  >
                    {{ appStyle(app.effectiveRecommendation).label }}
                  </span>
                  <span v-if="app.lifecycleStatus" class="meta-badge">
                    {{ PORTFOLIO_LIFECYCLE_LABELS[app.lifecycleStatus] }}
                  </span>
                  <span v-if="app.hasEolOrTechRisk" class="risk-badge" title="EoL- oder Technologie-Supportrisiko">
                    <AlertTriangle :size="11" /> Risiko
                  </span>
                </div>
              </div>
              <div class="app-card-meta">
                <span>{{ app.organizationalUnit || app.packagePath || '–' }}</span>
                <strong v-if="app.totalAnnualCost !== null && app.totalAnnualCost !== undefined">
                  {{ formatPortfolioCurrency(app.totalAnnualCost, currencyCode) }} / J
                </strong>
              </div>
            </div>
          </div>
        </div>

        <div v-if="item.businessProcesses.length > 0" class="lineage-group">
          <span class="group-label">Geschäftsprozesse &amp; Funktionen</span>
          <div class="chip-list">
            <button
              v-for="refEl in item.businessProcesses"
              :key="refEl.elementId"
              type="button"
              class="ref-chip"
              @click="selectRef(refEl)"
            >
              <span class="ref-type">{{ ELEMENT_TYPE_META[refEl.elementType]?.shortLabel || 'Prozess' }}</span>
              <span>{{ refEl.title }}</span>
            </button>
          </div>
        </div>

        <div v-if="item.applicationServices.length > 0" class="lineage-group">
          <span class="group-label">Application Services</span>
          <div class="chip-list">
            <button
              v-for="refEl in item.applicationServices"
              :key="refEl.elementId"
              type="button"
              class="ref-chip"
              @click="selectRef(refEl)"
            >
              <span class="ref-type">Service</span>
              <span>{{ refEl.title }}</span>
            </button>
          </div>
        </div>

        <div v-if="item.dataObjects.length > 0" class="lineage-group">
          <span class="group-label">Daten- &amp; Geschäftsobjekte</span>
          <div class="chip-list">
            <button
              v-for="refEl in item.dataObjects"
              :key="refEl.elementId"
              type="button"
              class="ref-chip"
              @click="selectRef(refEl)"
            >
              <span class="ref-type">{{ ELEMENT_TYPE_META[refEl.elementType]?.shortLabel || 'Daten' }}</span>
              <span>{{ refEl.title }}</span>
            </button>
          </div>
        </div>

        <div v-if="item.resourcesAndActors.length > 0" class="lineage-group">
          <span class="group-label">Ressourcen, Rollen &amp; Akteure</span>
          <div class="chip-list">
            <button
              v-for="refEl in item.resourcesAndActors"
              :key="refEl.elementId"
              type="button"
              class="ref-chip"
              @click="selectRef(refEl)"
            >
              <span class="ref-type">{{ ELEMENT_TYPE_META[refEl.elementType]?.shortLabel || 'Akteur' }}</span>
              <span>{{ refEl.title }}</span>
            </button>
          </div>
        </div>
      </div>
    </section>
  </div>
</template>

<style scoped>
.lineage-stack {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.lineage-tier {
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  background: var(--bg-surface);
  padding: 14px 16px;
}

.tier-header {
  display: flex;
  align-items: flex-start;
  gap: 8px;
  margin-bottom: 10px;
  color: var(--accent);
}

.tier-header h3 {
  margin: 0;
  font-size: 13.5px;
  font-weight: 650;
  color: var(--text-primary);
}

.tier-sub {
  margin: 2px 0 0;
  font-size: 12px;
  color: var(--text-secondary);
}

.tier-empty {
  font-size: 12.5px;
  color: var(--text-secondary);
  padding: 8px 10px;
  background: var(--bg-app);
  border-radius: var(--radius-sm);
}

.lineage-groups {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.lineage-group {
  display: flex;
  flex-direction: column;
  gap: 5px;
}

.group-label {
  font-size: 11.5px;
  font-weight: 600;
  color: var(--text-secondary);
}

.chip-list {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}

.ref-chip {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  padding: 4px 9px;
  border-radius: var(--radius-sm);
  border: 1px solid var(--border);
  background: var(--bg-app);
  color: var(--text-primary);
  font-size: 12px;
  cursor: pointer;
}

.ref-chip:hover {
  border-color: var(--accent);
  background: var(--bg-hover);
}

.ref-type {
  font-size: 10.5px;
  font-weight: 600;
  color: var(--text-secondary);
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: 4px;
  padding: 1px 5px;
}

.ref-meta {
  font-size: 11px;
  color: var(--text-muted);
}

.muted-inline {
  font-size: 12.5px;
  color: var(--text-secondary);
}

.app-cards {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(260px, 1fr));
  gap: 8px;
}

.app-card {
  border: 1px solid var(--border);
  border-radius: var(--radius-sm);
  padding: 8px 10px;
  background: var(--bg-app);
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.app-card-main {
  display: flex;
  flex-direction: column;
  gap: 5px;
}

.app-title-link {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  background: none;
  border: none;
  padding: 0;
  font-size: 12.5px;
  font-weight: 600;
  color: var(--accent);
  cursor: pointer;
  text-align: left;
}

.app-title-link:hover {
  text-decoration: underline;
}

.app-badges {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
}

.time-badge,
.meta-badge,
.risk-badge {
  display: inline-flex;
  align-items: center;
  gap: 3px;
  font-size: 10.5px;
  font-weight: 600;
  padding: 1px 6px;
  border-radius: 999px;
}

.meta-badge {
  background: var(--bg-surface);
  border: 1px solid var(--border);
  color: var(--text-secondary);
}

.risk-badge {
  background: #fae7e6;
  color: #9e2a24;
}

.app-card-meta {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  font-size: 11.5px;
  color: var(--text-secondary);
}
</style>
