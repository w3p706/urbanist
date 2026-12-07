import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import type { ApplicationPortfolioItemDto } from '@/types/models'
import { applicationDetailLocation } from '@/utils/portfolioRoutes'
import { dayOfDate, orderPlateaus, type LaneDef, type Perspective } from '@/utils/transformation'

/**
 * Data of the area "Transformation" (REQ-IA-06 NF-01): the already loaded portfolio and synchronization points of the
 * workspace store, no endpoints of their own. Only the area itself passes `{ load: true }` and loads the portfolio once. Live updates (`Portfolio*`, `SynchronizationPoint*`) reach the store and
 * with it every computed value of the area (NF-02).
 */
export function useTransformationData(options: { load?: boolean } = {}) {
  const workspace = useWorkspaceStore()
  const router = useRouter()
  const toast = useToastStore()

  const today = ref(dayOfDate(new Date()))
  let timer: number | null = null

  onMounted(async () => {
    // The day changes while the page stays open
    timer = window.setInterval(() => {
      const day = dayOfDate(new Date())
      if (day !== today.value) today.value = day
    }, 60_000)
    if (!options.load) return
    try {
      await workspace.ensurePortfolioLoaded()
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'Applikationsportfolio konnte nicht geladen werden.')
    }
  })
  onBeforeUnmount(() => {
    if (timer !== null) window.clearInterval(timer)
  })

  const items = computed<ApplicationPortfolioItemDto[]>(() => workspace.portfolioItems)
  /** The store derives provisional items from the model before the portfolio is loaded; wait for the real data. */
  const loading = computed(() => workspace.portfolioConfig === null)
  const projectId = computed(() => workspace.project?.id ?? '')

  /** Order of the plateaus from the chain of synchronization points (TR-05). */
  const orderedPlateaus = computed(() => orderPlateaus(workspace.portfolioPlateaus, workspace.synchronizationPoints))
  const activePlateauId = computed(() => workspace.portfolioConfig?.activePlateauElementId ?? null)

  /** Department = owner team of the package of the application (TR-15). */
  function departmentLanes(item: ApplicationPortfolioItemDto): LaneDef[] {
    const owner = workspace.getEffectivePackageOwner(item.packageId)
    return owner.teamId ? [{ key: owner.teamId, label: owner.teamName ?? 'Unbekannte Abteilung' }] : []
  }

  function capabilityLanes(item: ApplicationPortfolioItemDto): LaneDef[] {
    return (item.capabilities ?? []).map((c) => ({ key: c.elementId, label: c.title }))
  }

  function laneKeysFor(perspective: Perspective) {
    return (item: ApplicationPortfolioItemDto) =>
      perspective === 'capability' ? capabilityLanes(item) : departmentLanes(item)
  }

  function fallbackLane(perspective: Perspective): LaneDef {
    return { key: '__none__', label: perspective === 'capability' ? 'Ohne Capability' : 'Ohne Abteilung' }
  }

  /** TR-03: a click selects the element for the context panel without leaving the area. */
  function selectElement(elementId: string) {
    workspace.selectElement(elementId, null)
  }

  /** "Öffnet": the place where the data is maintained (portfolio detail page). */
  function detailLocation(elementId: string, tab: 'operations' | 'target' | 'assessment' = 'operations') {
    return applicationDetailLocation(projectId.value, elementId, tab)
  }

  function openDetail(elementId: string, tab: 'operations' | 'target' | 'assessment' = 'operations') {
    void router.push(detailLocation(elementId, tab))
  }

  return {
    workspace,
    today,
    items,
    loading,
    projectId,
    orderedPlateaus,
    activePlateauId,
    laneKeysFor,
    fallbackLane,
    selectElement,
    detailLocation,
    openDetail,
  }
}
