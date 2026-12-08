<script setup lang="ts">
import { computed, nextTick, onMounted, ref, watch } from 'vue'
import { useRoute } from 'vue-router'
import { ChevronDown, Download, MoreHorizontal } from 'lucide-vue-next'
import ShellMenu from '@/components/shell/ShellMenu.vue'
import PortfolioOverview from '@/components/portfolio/PortfolioOverview.vue'
import PortfolioApplicationList from '@/components/portfolio/PortfolioApplicationList.vue'
import PortfolioTechnologyList from '@/components/portfolio/PortfolioTechnologyList.vue'
import PortfolioCapabilitiesSubpage from '@/components/portfolio/PortfolioCapabilitiesSubpage.vue'
import PortfolioDataSubpage from '@/components/portfolio/PortfolioDataSubpage.vue'
import PortfolioElementDetail from '@/components/portfolio/PortfolioElementDetail.vue'
import PortfolioConfigModal from '@/components/portfolio/PortfolioConfigModal.vue'
import PortfolioHistoryModal from '@/components/portfolio/PortfolioHistoryModal.vue'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import { usePortfolioFilters } from '@/composables/usePortfolioFilters'
import { usePortfolioNavigation } from '@/composables/usePortfolioNavigation'
import { capabilityExportSource, dataExportSource, matrixExportSource } from '@/composables/portfolioExportBridge'
import { exportCapabilitiesAsCsv } from '@/utils/capabilityPortfolio'
import {
  exportPortfolioAsCsv,
  exportPortfolioMatrixAsPdf,
  exportPortfolioMatrixAsPng,
  exportTechnologiesAsCsv,
} from '@/utils/portfolioExport'
import {
  PORTFOLIO_ROUTE_NAMES,
  PORTFOLIO_SUBPAGES,
  PORTFOLIO_SUBPAGE_LABELS,
  isPortfolioDetailRoute,
  portfolioSubpageLocation,
  portfolioSubpageOfRoute,
  type PortfolioSubpage,
} from '@/utils/portfolioRoutes'

/**
 * Area "Portfolio" (REQ-IA-08): one page header (title, tabs, "Exportieren ▾", "⋯") for the sub pages Übersicht,
 * Applikationen and Technologien, and the detail pages in the whole work area. Navigate on the left, work in the middle,
 * context on the right – the detail used to be a third column between list and context panel.
 */
const emit = defineEmits<{
  'create-application': []
  'open-impact': [elementId: string]
  'show-in-model': [elementId: string]
}>()

const route = useRoute()
const workspace = useWorkspaceStore()
const toast = useToastStore()
const filters = usePortfolioFilters()
const nav = usePortfolioNavigation()

const subpage = computed<PortfolioSubpage>(() => portfolioSubpageOfRoute(route.name) ?? 'overview')
const isDetail = computed(() => isPortfolioDetailRoute(route.name))
const detailElementId = computed(() => (typeof route.params.elementId === 'string' ? route.params.elementId : ''))

const showConfigModal = ref(false)
const historyModalElementId = ref<string | null | undefined>(undefined) // undefined = closed, null = whole workspace
const exporting = ref(false)

// BN-13: the sub page and the filters survive switching areas
watch(
  subpage,
  (sub) => {
    workspace.areaState.portfolio.lastSubpage = sub
  },
  { immediate: true },
)

onMounted(async () => {
  filters.restoreRemembered()
  try {
    await workspace.ensurePortfolioLoaded()
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Applikationsportfolio konnte nicht geladen werden.')
  }
})

function tabLocation(sub: PortfolioSubpage) {
  return portfolioSubpageLocation(nav.projectId.value, sub, nav.filterQuery.value)
}

const detailKind = computed(() => {
  switch (route.name) {
    case PORTFOLIO_ROUTE_NAMES.application:
      return 'application' as const
    case PORTFOLIO_ROUTE_NAMES.technology:
      return 'technology' as const
    case PORTFOLIO_ROUTE_NAMES.capability:
      return 'capability' as const
    default:
      return 'data' as const
  }
})
const detailTab = computed(() => (typeof route.params.tab === 'string' ? route.params.tab : null))

// ─── Export (PF-03) ─────────────────────────────────────────────────────────────────────────────

const canExportMatrix = computed(() => subpage.value === 'overview' && matrixExportSource.value !== null)
const canExportCapabilityVisual = computed(
  () => subpage.value === 'capabilities' && capabilityExportSource.value !== null,
)
const capabilityVisualLabel = computed(() =>
  capabilityExportSource.value?.kind === 'matrix' ? 'Bebauungsplan' : 'Landkarte',
)

const canExportDataImage = computed(() => subpage.value === 'data' && Boolean(dataExportSource.value?.exportImage))
const dataVisualLabel = computed(() => dataExportSource.value?.label ?? 'Ansicht')

async function exportMatrix(kind: 'png' | 'pdf') {
  if (subpage.value === 'data') {
    const src = dataExportSource.value
    if (!src?.exportImage || exporting.value) {
      toast.error('Bitte zuerst die Landkarte, die CRUD-Matrix oder den Informationsfluss anzeigen.')
      return
    }
    exporting.value = true
    try {
      const file = await src.exportImage(kind)
      toast.success(`${kind.toUpperCase()} exportiert: ${file}`)
    } catch (err) {
      toast.error(err instanceof Error ? err.message : `${kind.toUpperCase()}-Export fehlgeschlagen.`)
    } finally {
      exporting.value = false
    }
    return
  }
  if (subpage.value === 'capabilities') {
    const capSrc = capabilityExportSource.value
    if (!capSrc || exporting.value) {
      toast.error('Bitte zuerst die Capability-Landkarte oder den Bebauungsplan anzeigen.')
      return
    }
    exporting.value = true
    try {
      const file = await capSrc.exportImage(kind)
      toast.success(`${kind.toUpperCase()} exportiert: ${file}`)
    } catch (err) {
      toast.error(err instanceof Error ? err.message : `${kind.toUpperCase()}-Export fehlgeschlagen.`)
    } finally {
      exporting.value = false
    }
    return
  }

  const source = matrixExportSource.value
  const svg = source?.getSvgElement()
  const cfg = workspace.portfolioConfig
  if (!source || !svg || !cfg || exporting.value) {
    toast.error(`Bitte zuerst die Übersicht mit der Matrix anzeigen, um sie als ${kind.toUpperCase()} zu exportieren.`)
    return
  }
  exporting.value = true
  try {
    const options = {
      svgElement: svg,
      projectName: workspace.project?.name || 'Workspace',
      businessThreshold: cfg.businessThreshold,
      technicalThreshold: cfg.technicalThreshold,
      sizeLabel: source.sizeLabel(),
      colorLabel: source.colorLabel(),
      legendItems: source.getLegendItems(),
      classifiedCount: source.classifiedCount(),
      unclassifiedCount: source.unclassifiedCount(),
    }
    const file = kind === 'png' ? await exportPortfolioMatrixAsPng(options) : await exportPortfolioMatrixAsPdf(options)
    toast.success(`${kind.toUpperCase()} exportiert: ${file}`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : `${kind.toUpperCase()}-Export fehlgeschlagen.`)
  } finally {
    exporting.value = false
  }
}

function exportCsv() {
  const cfg = workspace.portfolioConfig
  const projectName = workspace.project?.name || 'Workspace'
  if (subpage.value === 'data') {
    const src = dataExportSource.value
    if (!src) {
      toast.error('Das Datenportfolio ist noch nicht geladen.')
      return
    }
    toast.success(`CSV exportiert: ${src.exportCsv()}`)
    return
  }
  if (subpage.value === 'capabilities') {
    toast.success(
      `CSV exportiert: ${exportCapabilitiesAsCsv(filters.filteredCapabilities.value, cfg?.currencyCode ?? 'CHF', projectName)}`,
    )
    return
  }
  if (subpage.value === 'technologies') {
    toast.success(`CSV exportiert: ${exportTechnologiesAsCsv(filters.sortedTechnologies.value, projectName)}`)
    return
  }
  if (!cfg) return
  toast.success(`CSV exportiert: ${exportPortfolioAsCsv(filters.sortedApplications.value, cfg, projectName)}`)
}

const settingsLocation = computed(() =>
  workspace.project ? { name: 'project-settings', params: { projectId: workspace.project.id, tab: 'portfolio' } } : null,
)

// ─── Scroll position of the overview (PF-46) ────────────────────────────────────────────────────

const bodyRef = ref<HTMLElement | null>(null)

watch(
  () => [subpage.value, workspace.portfolioConfig !== null] as const,
  async ([sub, ready]) => {
    if (sub !== 'overview' || !ready) return
    await nextTick()
    if (bodyRef.value) bodyRef.value.scrollTop = workspace.areaState.portfolio.listScroll.overview
  },
  { immediate: true },
)

function onBodyScroll() {
  if (subpage.value === 'overview' && bodyRef.value) {
    workspace.areaState.portfolio.listScroll.overview = bodyRef.value.scrollTop
  }
}
</script>

<template>
  <main class="portfolio-main" :class="{ 'is-detail': isDetail }">
    <div v-if="workspace.portfolioLoading && !workspace.portfolioConfig" class="portfolio-loading">
      Applikationsportfolio wird geladen …
    </div>

    <template v-else-if="workspace.portfolioConfig">
      <!-- PF-02: one header row, the same on every sub page -->
      <header v-if="!isDetail" class="portfolio-header">
        <div class="header-left">
          <div class="page-title" aria-hidden="true">Portfolio</div>
          <nav class="sub-tabs" aria-label="Unterseiten des Portfolios">
            <router-link
              v-for="sub in PORTFOLIO_SUBPAGES"
              :key="sub"
              class="sub-tab"
              :class="{ active: subpage === sub }"
              :to="tabLocation(sub)"
              :aria-current="subpage === sub ? 'page' : undefined"
            >
              {{ PORTFOLIO_SUBPAGE_LABELS[sub] }}
            </router-link>
          </nav>
        </div>

        <div class="header-right">
          <ShellMenu label="Exportieren" trigger-class="btn btn-secondary btn-sm" align="right">
            <template #trigger>
              <Download :size="13" />
              <span>Exportieren</span>
              <ChevronDown :size="12" />
            </template>
            <template #default="{ close }">
              <template v-if="subpage === 'overview'">
                <button type="button" role="menuitem" class="shell-menu-item" :disabled="!canExportMatrix || exporting" @click="close(); exportMatrix('png')">
                  Matrix als PNG
                </button>
                <button type="button" role="menuitem" class="shell-menu-item" :disabled="!canExportMatrix || exporting" @click="close(); exportMatrix('pdf')">
                  Matrix als PDF
                </button>
              </template>
              <template v-else-if="subpage === 'capabilities'">
                <button
                  type="button"
                  role="menuitem"
                  class="shell-menu-item"
                  :disabled="!canExportCapabilityVisual || exporting"
                  @click="close(); exportMatrix('png')"
                >
                  {{ capabilityVisualLabel }} als PNG
                </button>
                <button
                  type="button"
                  role="menuitem"
                  class="shell-menu-item"
                  :disabled="!canExportCapabilityVisual || exporting"
                  @click="close(); exportMatrix('pdf')"
                >
                  {{ capabilityVisualLabel }} als PDF
                </button>
              </template>
              <template v-else-if="subpage === 'data'">
                <button type="button" role="menuitem" class="shell-menu-item" :disabled="!canExportDataImage || exporting" @click="close(); exportMatrix('png')">
                  {{ dataVisualLabel }} als PNG
                </button>
                <button type="button" role="menuitem" class="shell-menu-item" :disabled="!canExportDataImage || exporting" @click="close(); exportMatrix('pdf')">
                  {{ dataVisualLabel }} als PDF
                </button>
              </template>
              <button type="button" role="menuitem" class="shell-menu-item" @click="close(); exportCsv()">
                {{
                  subpage === 'data'
                    ? dataExportSource?.kind === 'crud'
                      ? 'CRUD-Matrix als CSV'
                      : dataExportSource?.kind === 'flow'
                        ? 'Informationsfluss als CSV'
                        : 'Dateninventar als CSV'
                    : 'Liste als CSV'
                }}
                <span class="shell-menu-item-end">aktuelle Filter</span>
              </button>
            </template>
          </ShellMenu>

          <ShellMenu label="Weitere Aktionen" trigger-class="btn btn-secondary btn-sm menu-dots" align="right">
            <template #trigger><MoreHorizontal :size="15" /></template>
            <template #default="{ close }">
              <button type="button" role="menuitem" class="shell-menu-item" @click="close(); historyModalElementId = null">
                Änderungshistorie des Portfolios …
              </button>
              <router-link
                v-if="workspace.portfolioCanConfigure && settingsLocation"
                role="menuitem"
                class="shell-menu-item"
                :to="settingsLocation"
                @click="close()"
              >
                Bewertungskriterien anpassen
              </router-link>
              <button v-else type="button" role="menuitem" class="shell-menu-item" @click="close(); showConfigModal = true">
                Bewertungskriterien ansehen …
              </button>
            </template>
          </ShellMenu>
        </div>
      </header>

      <!-- Detail pages use the whole work area (PF-40) -->
      <PortfolioElementDetail
        v-if="isDetail"
        :key="`${detailKind}-${detailElementId}`"
        :kind="detailKind"
        :element-id="detailElementId"
        :tab="detailTab"
        @open-impact="emit('open-impact', $event)"
        @show-in-model="emit('show-in-model', $event)"
      />

      <div v-else ref="bodyRef" class="portfolio-body" :class="{ 'is-list': subpage !== 'overview' }" @scroll.passive="onBodyScroll">
        <PortfolioOverview v-if="subpage === 'overview'" @create-application="emit('create-application')" />
        <PortfolioApplicationList
          v-else-if="subpage === 'applications'"
          @open-impact="emit('open-impact', $event)"
          @show-in-model="emit('show-in-model', $event)"
        />
        <PortfolioCapabilitiesSubpage
          v-else-if="subpage === 'capabilities'"
          @open-impact="emit('open-impact', $event)"
          @show-in-model="emit('show-in-model', $event)"
        />
        <PortfolioDataSubpage
          v-else-if="subpage === 'data'"
          @open-impact="emit('open-impact', $event)"
          @show-in-model="emit('show-in-model', $event)"
        />
        <PortfolioTechnologyList
          v-else
          @open-impact="emit('open-impact', $event)"
          @show-in-model="emit('show-in-model', $event)"
        />
      </div>
    </template>

    <PortfolioConfigModal v-if="showConfigModal" @close="showConfigModal = false" />

    <PortfolioHistoryModal
      v-if="historyModalElementId !== undefined"
      :initial-element-id="historyModalElementId"
      @close="historyModalElementId = undefined"
    />
  </main>
</template>

<style scoped>
.portfolio-main {
  flex: 1;
  min-width: 0;
  min-height: 0;
  display: flex;
  flex-direction: column;
  background: var(--bg-app);
  container-type: inline-size;
  container-name: portfolio;
}

.portfolio-loading {
  flex: 1;
  display: flex;
  align-items: center;
  justify-content: center;
  color: var(--text-secondary);
  font-size: 13.5px;
}

.portfolio-header {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 8px 16px;
  padding: 10px 20px;
  border-bottom: 1px solid var(--border);
  background: var(--bg-surface);
  flex-shrink: 0;
}

.header-left,
.header-right {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
}

.header-left {
  gap: 18px;
}

.page-title {
  font-size: 16px;
  font-weight: 700;
  color: var(--text-primary);
}

.sub-tabs {
  display: flex;
  gap: 2px;
}

.sub-tab {
  padding: 6px 12px;
  border-radius: var(--radius-sm);
  color: var(--text-secondary);
  font-size: 13px;
  font-weight: 600;
  text-decoration: none;
}

.sub-tab:hover {
  background: var(--bg-hover);
  color: var(--text-primary);
}

.sub-tab.active {
  background: var(--accent-soft);
  color: var(--accent);
}

.sub-tab:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 1px;
}

.portfolio-body {
  flex: 1;
  min-height: 0;
  min-width: 0;
  overflow-y: auto;
  padding: 14px 20px 24px;
  display: flex;
  flex-direction: column;
}

/* The lists scroll inside their own table, so that the header row of the table stays visible */
.portfolio-body.is-list {
  overflow: hidden;
  padding-bottom: 14px;
}

:deep(.menu-dots) {
  padding-left: 8px;
  padding-right: 8px;
}
</style>
