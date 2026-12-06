<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { AlertTriangle, ArrowDown, ArrowUp, CheckCircle2, MoreHorizontal } from 'lucide-vue-next'
import ShellMenu from '@/components/shell/ShellMenu.vue'
import { usePortfolioFilters } from '@/composables/usePortfolioFilters'
import { usePortfolioNavigation } from '@/composables/usePortfolioNavigation'
import { useToastStore } from '@/stores/toast'
import { useWorkspaceStore } from '@/stores/workspace'
import {
  CAPABILITY_COVERAGE_LABELS,
  CAPABILITY_DECISION_LABELS,
  CAPABILITY_DIFFERENTIATION_LABELS,
  CAPABILITY_DOMAIN_ROLE_LABELS,
  CAPABILITY_PACE_LAYER_LABELS,
  CAPABILITY_SOURCING_LABELS,
  type CapabilityPortfolioItemDto,
} from '@/types/models'
import { capabilityDecisionInPlateau, formatCapabilityMissingField } from '@/utils/capabilityPortfolio'
import { formatPortfolioCurrency } from '@/utils/portfolioCalculator'

const emit = defineEmits<{
  'open-impact': [elementId: string]
  'show-in-model': [elementId: string]
}>()

const workspace = useWorkspaceStore()
const filters = usePortfolioFilters()
const nav = usePortfolioNavigation()
const toast = useToastStore()

type ColumnPreset = 'assessment' | 'coverage' | 'classification' | 'needs'

const PRESET_LABELS: Record<ColumnPreset, string> = {
  assessment: 'Bewertung & Reifegrad',
  coverage: 'IT-Abdeckung & Kosten',
  classification: 'Klassifikation & Verantwortung',
  needs: 'Pflegebedarf',
}

const preset = ref<ColumnPreset>('assessment')
const sortKey = ref<string>('title')
const sortDir = ref<'asc' | 'desc'>('asc')
const scrollRef = ref<HTMLElement | null>(null)
const reviewingId = ref<string | null>(null)

const currencyCode = computed(() => workspace.portfolioConfig?.currencyCode ?? 'CHF')

function toggleSort(key: string) {
  if (sortKey.value === key) {
    sortDir.value = sortDir.value === 'asc' ? 'desc' : 'asc'
  } else {
    sortKey.value = key
    sortDir.value = 'asc'
  }
}

const sortedRows = computed(() => {
  const list = filters.filteredCapabilities.value.slice()
  const dir = sortDir.value === 'asc' ? 1 : -1
  list.sort((a, b) => {
    const compareNullableNum = (va: number | null | undefined, vb: number | null | undefined) => {
      if (va == null && vb == null) return 0
      if (va == null) return 1
      if (vb == null) return -1
      return (va - vb) * dir
    }
    const compareText = (va: string | null | undefined, vb: string | null | undefined) =>
      (va ?? '').localeCompare(vb ?? '', 'de') * dir

    switch (sortKey.value) {
      case 'level':
        return (a.level - b.level) * dir || a.title.localeCompare(b.title, 'de')
      case 'domain':
        return compareText(a.effectiveDomainRole, b.effectiveDomainRole)
      case 'importance':
        return compareNullableNum(a.strategicImportance, b.strategicImportance)
      case 'currentMaturity':
        return compareNullableNum(a.currentMaturity, b.currentMaturity)
      case 'targetMaturity':
        return compareNullableNum(a.targetMaturity, b.targetMaturity)
      case 'gap':
        return compareNullableNum(a.maturityGap, b.maturityGap)
      case 'techHealth':
        return compareNullableNum(a.effectiveTechnologyMaturity, b.effectiveTechnologyMaturity)
      case 'coverage':
        return (a.activeApplicationCount - b.activeApplicationCount) * dir
      case 'cost':
        return compareNullableNum(a.rollupAnnualCost, b.rollupAnnualCost)
      case 'owner':
        return compareText(a.ownerDisplayName, b.ownerDisplayName)
      case 'needs':
        return (a.missingFields.length - b.missingFields.length) * dir
      default:
        return compareText(a.title, b.title)
    }
  })
  return list
})

function coverageBadgeClass(status: CapabilityPortfolioItemDto['coverageStatus']): string {
  switch (status) {
    case 'WhiteSpot':
      return 'pill muted'
    case 'Covered':
      return 'pill ok'
    case 'Overlap':
      return 'pill warn'
    case 'Redundant':
      return 'pill danger'
  }
}

function decisionLabel(row: CapabilityPortfolioItemDto): string {
  const d = capabilityDecisionInPlateau(row, filters.plateauId.value)
  return d ? CAPABILITY_DECISION_LABELS[d] : '–'
}

function formatDate(iso: string | null | undefined): string {
  if (!iso) return 'Offen'
  const d = new Date(iso)
  return Number.isNaN(d.getTime()) ? iso : d.toLocaleDateString('de-CH', { year: 'numeric', month: '2-digit', day: '2-digit' })
}

async function markReviewed(row: CapabilityPortfolioItemDto, close: () => void) {
  close()
  if (reviewingId.value) return
  reviewingId.value = row.elementId
  try {
    await workspace.confirmElementReview(row.elementId)
    toast.success(`Review für «${row.title}» bestätigt`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Review konnte nicht bestätigt werden.')
  } finally {
    reviewingId.value = null
  }
}

function runAction(action: 'open' | 'impact' | 'model', row: CapabilityPortfolioItemDto, close: () => void) {
  close()
  if (action === 'open') nav.openCapability(row.elementId)
  else if (action === 'impact') emit('open-impact', row.elementId)
  else emit('show-in-model', row.elementId)
}

function onScroll() {
  if (scrollRef.value) {
    workspace.areaState.portfolio.listScroll.capabilities = scrollRef.value.scrollTop
  }
}

onMounted(() => {
  if (scrollRef.value && workspace.areaState.portfolio.listScroll.capabilities > 0) {
    scrollRef.value.scrollTop = workspace.areaState.portfolio.listScroll.capabilities
  }
})
</script>

<template>
  <div class="cap-list-root">
    <!-- Preset Bar -->
    <div class="cap-list-toolbar">
      <div class="cap-preset-group" role="group" aria-label="Spaltenset">
        <button
          v-for="(label, key) in PRESET_LABELS"
          :key="key"
          type="button"
          class="cap-preset-btn"
          :class="{ active: preset === key }"
          @click="preset = key as ColumnPreset"
        >
          {{ label }}
        </button>
      </div>
      <span class="cap-row-counter">{{ sortedRows.length }} Capabilities</span>
    </div>

    <!-- Table -->
    <div ref="scrollRef" class="cap-table-scroll" @scroll.passive="onScroll">
      <table class="cap-table">
        <thead>
          <tr>
            <th class="cap-sticky-col cap-th-sort" @click="toggleSort('title')">
              <span>Capability</span>
              <ArrowUp v-if="sortKey === 'title' && sortDir === 'asc'" :size="12" />
              <ArrowDown v-else-if="sortKey === 'title' && sortDir === 'desc'" :size="12" />
            </th>
            <th class="cap-th-sort" @click="toggleSort('level')">Ebene</th>

            <template v-if="preset === 'assessment'">
              <th class="cap-th-sort" @click="toggleSort('domain')">Domänengruppe</th>
              <th class="cap-th-sort num" @click="toggleSort('importance')">Wichtigkeit</th>
              <th class="cap-th-sort num" @click="toggleSort('currentMaturity')">Ist-Reifegrad</th>
              <th class="cap-th-sort num" @click="toggleSort('targetMaturity')">Soll-Reifegrad</th>
              <th class="cap-th-sort num" @click="toggleSort('gap')">Lücke</th>
              <th class="cap-th-sort num" @click="toggleSort('techHealth')">Tech-Gesundheit</th>
              <th>Entscheid</th>
            </template>

            <template v-else-if="preset === 'coverage'">
              <th class="cap-th-sort" @click="toggleSort('coverage')">IT-Abdeckung</th>
              <th class="cap-th-sort num" @click="toggleSort('coverage')">Applikationen</th>
              <th class="cap-th-sort num" @click="toggleSort('cost')">Roll-up Kosten</th>
              <th class="num">Risiko-Apps</th>
              <th>Wertströme</th>
              <th>Entscheid</th>
            </template>

            <template v-else-if="preset === 'classification'">
              <th class="cap-th-sort" @click="toggleSort('domain')">Domänengruppe</th>
              <th>Differenzierung</th>
              <th>Pace Layer</th>
              <th>Sourcing</th>
              <th class="cap-th-sort" @click="toggleSort('owner')">Owner</th>
              <th>Review</th>
            </template>

            <template v-else>
              <th class="cap-th-sort" @click="toggleSort('domain')">Domänengruppe</th>
              <th class="cap-th-sort" @click="toggleSort('owner')">Owner</th>
              <th>Review</th>
              <th class="cap-th-sort" @click="toggleSort('needs')">Pflegebedarf</th>
            </template>

            <th class="cap-sticky-action">Aktionen</th>
          </tr>
        </thead>

        <tbody>
          <tr v-if="sortedRows.length === 0">
            <td colspan="12" class="cap-empty-cell">Keine Capabilities gefunden.</td>
          </tr>

          <tr
            v-for="row in sortedRows"
            :key="row.elementId"
            :class="{ selected: workspace.selectedElementId === row.elementId }"
            @click="workspace.selectElement(row.elementId, null)"
            @dblclick="nav.openCapability(row.elementId)"
          >
            <td class="cap-sticky-col cap-title-cell">
              <div class="cap-cell-main">
                <button type="button" class="cap-name-link" @click.stop="nav.openCapability(row.elementId)">
                  {{ row.title }}
                </button>
                <span v-if="row.isCatalogReference" class="cap-tag">Katalog</span>
              </div>
              <div v-if="row.parentCapabilityTitle" class="cap-cell-sub">
                über {{ row.parentCapabilityTitle }}
              </div>
            </td>

            <td><span class="cap-lvl-pill">L{{ row.level }}</span></td>

            <template v-if="preset === 'assessment'">
              <td>{{ row.effectiveDomainRole ? CAPABILITY_DOMAIN_ROLE_LABELS[row.effectiveDomainRole] : '–' }}</td>
              <td class="num">{{ row.strategicImportance ? `${row.strategicImportance} / 5` : '–' }}</td>
              <td class="num">{{ row.currentMaturity != null ? row.currentMaturity.toFixed(1) : '–' }}</td>
              <td class="num">{{ row.targetMaturity != null ? row.targetMaturity.toFixed(1) : '–' }}</td>
              <td class="num">
                <span v-if="row.maturityGap != null" :class="{ 'gap-warn': row.maturityGap >= 1.5 }">
                  {{ row.maturityGap >= 0 ? `+${row.maturityGap.toFixed(1)}` : row.maturityGap.toFixed(1) }}
                </span>
                <span v-else>–</span>
              </td>
              <td class="num">{{ row.effectiveTechnologyMaturity != null ? row.effectiveTechnologyMaturity.toFixed(1) : '–' }}</td>
              <td>{{ decisionLabel(row) }}</td>
            </template>

            <template v-else-if="preset === 'coverage'">
              <td>
                <span :class="coverageBadgeClass(row.coverageStatus)">
                  {{ CAPABILITY_COVERAGE_LABELS[row.coverageStatus] }}
                </span>
              </td>
              <td class="num">{{ row.activeApplicationCount }}</td>
              <td class="num">{{ formatPortfolioCurrency(row.rollupAnnualCost, currencyCode) }}</td>
              <td class="num">
                <span :class="{ 'gap-warn': row.riskApplicationCount > 0 }">{{ row.riskApplicationCount }}</span>
              </td>
              <td>
                <span v-if="row.valueStreams.length === 0" class="muted">–</span>
                <span v-else>{{ row.valueStreams.map((v) => v.title).join(', ') }}</span>
              </td>
              <td>{{ decisionLabel(row) }}</td>
            </template>

            <template v-else-if="preset === 'classification'">
              <td>{{ row.effectiveDomainRole ? CAPABILITY_DOMAIN_ROLE_LABELS[row.effectiveDomainRole] : '–' }}</td>
              <td>{{ row.differentiation ? CAPABILITY_DIFFERENTIATION_LABELS[row.differentiation] : '–' }}</td>
              <td>{{ row.paceLayer ? CAPABILITY_PACE_LAYER_LABELS[row.paceLayer] : '–' }}</td>
              <td>{{ row.sourcingStrategy ? CAPABILITY_SOURCING_LABELS[row.sourcingStrategy] : '–' }}</td>
              <td>{{ row.ownerDisplayName || '–' }}</td>
              <td>{{ formatDate(row.lastReviewedAt) }}</td>
            </template>

            <template v-else>
              <td>{{ row.effectiveDomainRole ? CAPABILITY_DOMAIN_ROLE_LABELS[row.effectiveDomainRole] : '–' }}</td>
              <td>{{ row.ownerDisplayName || 'Ohne Owner' }}</td>
              <td>{{ formatDate(row.lastReviewedAt) }}</td>
              <td>
                <div class="cap-needs-cell">
                  <span v-if="row.missingFields.length === 0 && !row.howNamingHint" class="ok-text">
                    <CheckCircle2 :size="13" /> Vollständig
                  </span>
                  <template v-else>
                    <span v-for="m in row.missingFields" :key="m" class="missing-chip">
                      {{ formatCapabilityMissingField(m) }}
                    </span>
                    <span v-if="row.howNamingHint" class="missing-chip warn" :title="row.howNamingHint">
                      <AlertTriangle :size="11" /> Namenshinweis
                    </span>
                  </template>
                </div>
              </td>
            </template>

            <td class="cap-sticky-action" @click.stop>
              <ShellMenu :label="`Aktionen für ${row.title}`" align="right" trigger-class="row-menu-trigger" floating>
                <template #trigger><MoreHorizontal :size="15" /></template>
                <template #default="{ close }">
                  <button type="button" role="menuitem" class="shell-menu-item" @click="runAction('open', row, close)">
                    Steckbrief öffnen
                  </button>
                  <button type="button" role="menuitem" class="shell-menu-item" @click="runAction('impact', row, close)">
                    Auswirkung anzeigen
                  </button>
                  <button type="button" role="menuitem" class="shell-menu-item" @click="runAction('model', row, close)">
                    Im Modell zeigen
                  </button>
                  <button
                    v-if="row.canEdit"
                    type="button"
                    role="menuitem"
                    class="shell-menu-item"
                    :disabled="reviewingId === row.elementId"
                    @click="markReviewed(row, close)"
                  >
                    Als geprüft markieren
                  </button>
                </template>
              </ShellMenu>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
  </div>
</template>

<style scoped>
.cap-list-root {
  display: flex;
  flex-direction: column;
  gap: 10px;
  padding: 14px 20px 24px;
}

.cap-list-toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  flex-wrap: wrap;
}

.cap-preset-group {
  display: inline-flex;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 2px;
  gap: 2px;
  flex-wrap: wrap;
}

.cap-preset-btn {
  border: none;
  background: transparent;
  padding: 5px 11px;
  border-radius: 6px;
  font-size: 12px;
  font-weight: 500;
  color: var(--text-secondary);
  cursor: pointer;
}

.cap-preset-btn.active {
  background: var(--accent);
  color: #fff;
}

.cap-row-counter {
  font-size: 12px;
  color: var(--text-tertiary);
}

.cap-table-scroll {
  overflow: auto;
  border: 1px solid var(--border);
  border-radius: 10px;
  background: var(--bg-elevated);
  max-height: calc(100vh - 235px);
}

.cap-table {
  width: 100%;
  border-collapse: separate;
  border-spacing: 0;
  font-size: 12.5px;
}

.cap-table th {
  position: sticky;
  top: 0;
  z-index: 2;
  background: var(--bg-surface);
  border-bottom: 1px solid var(--border);
  padding: 9px 12px;
  text-align: left;
  font-weight: 600;
  color: var(--text-secondary);
  white-space: nowrap;
}

.cap-table th.num,
.cap-table td.num {
  text-align: right;
  font-variant-numeric: tabular-nums;
}

.cap-th-sort {
  cursor: pointer;
  user-select: none;
}

.cap-th-sort span {
  vertical-align: middle;
  margin-right: 4px;
}

.cap-sticky-col {
  position: sticky;
  left: 0;
  z-index: 1;
  background: var(--bg-elevated);
  min-width: 240px;
  max-width: 300px;
  border-right: 1px solid var(--border);
}

.cap-table thead .cap-sticky-col {
  z-index: 4;
  background: var(--bg-surface);
}

.cap-sticky-action {
  position: sticky;
  right: 0;
  z-index: 1;
  background: var(--bg-elevated);
  width: 64px;
  text-align: center;
  border-left: 1px solid var(--border);
}

.cap-table thead .cap-sticky-action {
  z-index: 4;
  background: var(--bg-surface);
}

.cap-table td {
  padding: 8px 12px;
  border-bottom: 1px solid var(--border);
  vertical-align: middle;
}

.cap-table tbody tr:hover td {
  background: var(--bg-surface);
}

.cap-table tbody tr.selected td {
  background: rgba(59, 130, 246, 0.08);
}

.cap-cell-main {
  display: flex;
  align-items: center;
  gap: 6px;
}

.cap-name-link {
  border: none;
  background: transparent;
  padding: 0;
  font: inherit;
  font-weight: 600;
  color: var(--text-primary);
  cursor: pointer;
  text-align: left;
}

.cap-name-link:hover {
  color: var(--accent);
  text-decoration: underline;
}

.cap-tag {
  font-size: 10px;
  font-weight: 600;
  padding: 1px 5px;
  border-radius: 4px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  color: var(--text-secondary);
}

.cap-cell-sub {
  font-size: 11px;
  color: var(--text-tertiary);
}

.cap-lvl-pill {
  font-size: 11px;
  font-weight: 700;
  padding: 2px 6px;
  border-radius: 4px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
}

.pill {
  display: inline-block;
  padding: 2px 8px;
  border-radius: 999px;
  font-size: 11px;
  font-weight: 600;
}

.pill.ok {
  background: #e4f2e9;
  color: #1f5e3b;
}

.pill.warn {
  background: #fff3db;
  color: #7d4c0c;
}

.pill.danger {
  background: #fae7e6;
  color: #8f2622;
}

.pill.muted {
  background: #f1f5f9;
  color: #475569;
}

.gap-warn {
  color: #b91c1c;
  font-weight: 700;
}

.muted {
  color: var(--text-tertiary);
}

.cap-needs-cell {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
}

.ok-text {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  color: #1f5e3b;
  font-size: 11.5px;
}

.missing-chip {
  display: inline-flex;
  align-items: center;
  gap: 3px;
  padding: 1px 6px;
  border-radius: 4px;
  background: #fef3c7;
  color: #92400e;
  font-size: 11px;
}

.missing-chip.warn {
  background: #fae7e6;
  color: #8f2622;
}

.cap-empty-cell {
  text-align: center;
  padding: 36px;
  color: var(--text-tertiary);
}
</style>
