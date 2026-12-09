<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import ELK, { type ElkExtendedEdge, type ElkNode } from 'elkjs/lib/elk.bundled.js'
import {
  AlertTriangle,
  ArrowRight,
  BookmarkPlus,
  ClockAlert,
  Crosshair,
  ExternalLink,
  Focus,
  Info,
  Layers,
  Lock,
  Maximize2,
  Network,
  PanelRightClose,
  PanelRightOpen,
  Search,
  Settings2,
  UserRound,
  X,
  XCircle,
  Zap,
  ZoomIn,
  ZoomOut,
} from 'lucide-vue-next'
import { api } from '@/services/api'
import { dataExportSource } from '@/composables/portfolioExportBridge'
import { usePortfolioFilters } from '@/composables/usePortfolioFilters'
import { usePortfolioNavigation } from '@/composables/usePortfolioNavigation'
import { useToastStore } from '@/stores/toast'
import { useWorkspaceStore } from '@/stores/workspace'
import {
  DATA_CLASSIFICATION_LABELS,
  dataLevelOf,
  type InformationFlowEdgeDto,
  type InformationFlowFindingDto,
  type InformationFlowNodeDto,
  type InformationFlowResponseDto,
  type InformationFlowSummaryDto,
} from '@/types/models'
import {
  INFORMATION_FLOW_COUPLING_LABELS,
  INFORMATION_FLOW_HUB_LABELS,
  INFORMATION_FLOW_P2P_REASON_LABELS,
  INFORMATION_FLOW_SEVERITY_LABELS,
  INFORMATION_FLOW_SOURCE_LABELS,
  edgeMatchesObjectFilters,
  exportInformationFlowAsCsv,
} from '@/utils/dataPortfolio'
import { exportInformationFlow, type InformationFlowLayoutBox } from '@/utils/dataPortfolioExport'
import type {
  InformationFlowDiagFilter,
  InformationFlowLayoutMode,
  InformationFlowSourceFilter,
} from '@/utils/portfolioFilters'

const emit = defineEmits<{
  'open-impact': [elementId: string]
  'show-in-model': [elementId: string]
}>()

const elk = new ELK()
const router = useRouter()
const workspace = useWorkspaceStore()
const toast = useToastStore()
const filters = usePortfolioFilters()
const nav = usePortfolioNavigation()

const NODE_W = 216
const NODE_H = 74

const SOURCE_OPTIONS: ReadonlyArray<{ key: InformationFlowSourceFilter; label: string }> = [
  { key: 'flow', label: 'Explizite Flows' },
  { key: 'iface', label: 'Schnittstellen & Services' },
  { key: 'crud', label: 'CRUD-abgeleitet' },
]

const DIAG_OPTIONS: ReadonlyArray<{ key: InformationFlowDiagFilter; label: string }> = [
  { key: 'all', label: 'Alle' },
  { key: 'hubs', label: 'Nur versteckte Hubs' },
  { key: 'p2p', label: 'Nur fragile P2P' },
  { key: 'risks', label: 'Nur mit Risiken' },
]

const LAYOUT_OPTIONS: ReadonlyArray<{ key: InformationFlowLayoutMode; label: string }> = [
  { key: 'lr', label: 'Links → Rechts' },
  { key: 'hub', label: 'Hub-zentriert' },
]

// ─── Server data & live SignalR refresh ─────────────────────────────────────────────────────────

const flowData = ref<InformationFlowResponseDto | null>(null)
const loading = ref(false)
const loadError = ref<string | null>(null)
let fetchSeq = 0
let signalrDebounceTimer: ReturnType<typeof setTimeout> | null = null

// Session-local threshold & UI state
const minHubPartners = ref(4)
const minHubBetweenness = ref(0.15)
const showThresholdPopover = ref(false)
const hideIsolated = ref(false)
const onlySearchNeighbors = ref(false)
const focusHops = ref<1 | 2>(1)
const showFindingsDrawer = ref(true)
const showMiniMap = ref(true)

const selectedEdgeKey = ref<string | null>(null)
const selectedExternalNodeId = ref<string | null>(null)

// Save-as-View dialog state
const showSaveModal = ref(false)
const saveViewName = ref('')
const saveTargetPackageId = ref('')
const saveScope = ref<'filtered' | 'all'>('filtered')
const saveIncludeIntermediates = ref(true)
const savingView = ref(false)
const saveViewError = ref<string | null>(null)

// Layout & SVG viewport pan/zoom state
const positions = ref<Map<string, InformationFlowLayoutBox>>(new Map())
const layoutComputing = ref(false)
const svgWrapRef = ref<HTMLElement | null>(null)
const panX = ref(40)
const panY = ref(40)
const zoom = ref(1)
const isPanning = ref(false)
let panStartX = 0
let panStartY = 0
let panOriginX = 0
let panOriginY = 0
let hasFitOnce = false

async function fetchFlow(keepViewport = true) {
  const pid = workspace.project?.id
  if (!pid) return
  const seq = ++fetchSeq
  loading.value = true
  loadError.value = null
  try {
    const st = filters.state.value
    const dto = await api.getInformationFlow(pid, {
      includeFlow: st.ifsrc.includes('flow'),
      includeInterfacesAndServices: st.ifsrc.includes('iface'),
      includeCrudDerived: st.ifsrc.includes('crud'),
      includeCollaborations: true,
      onlyActiveLifecycle: st.iflife,
      includeLinkedWorkspaces: st.iflinked,
      minHubPartners: minHubPartners.value,
      minHubBetweenness: minHubBetweenness.value,
    })
    if (seq !== fetchSeq || workspace.project?.id !== pid) return
    flowData.value = dto
    if (st.focus && !dto.nodes.some((n) => n.elementId === st.focus)) {
      filters.update({ focus: null })
    }
    if (!keepViewport) hasFitOnce = false
  } catch (err) {
    if (seq === fetchSeq) {
      loadError.value = err instanceof Error ? err.message : 'Informationsfluss konnte nicht geladen werden.'
    }
  } finally {
    if (seq === fetchSeq) loading.value = false
  }
}

function scheduleRefresh() {
  if (signalrDebounceTimer) clearTimeout(signalrDebounceTimer)
  signalrDebounceTimer = setTimeout(() => {
    signalrDebounceTimer = null
    void fetchFlow(true)
  }, 400)
}

watch(
  () => [
    workspace.project?.id,
    filters.state.value.ifsrc.join(','),
    filters.state.value.iflife,
    filters.state.value.iflinked,
    minHubPartners.value,
    minHubBetweenness.value,
  ],
  () => {
    void fetchFlow(hasFitOnce)
  },
  { immediate: true },
)

watch(
  () => workspace.informationFlowRevision,
  (rev, prev) => {
    if (rev !== prev && rev > 0) {
      scheduleRefresh()
    }
  },
)

// ─── Filtering & ego-network focus ──────────────────────────────────────────────────────────────

function matchesDepartmentNode(node: InformationFlowNodeDto): boolean {
  if (node.isExternalWorkspace) return true
  const deptFilter = workspace.departmentFilter
  if (deptFilter === 'all') return true
  const owner = workspace.getEffectivePackageOwner(node.packageId)
  if (deptFilter === 'mine') return !owner.teamId || workspace.editableTeamIdSet.has(owner.teamId)
  return owner.teamId === deptFilter
}

function nodeMatchesSearch(node: InformationFlowNodeDto, q: string): boolean {
  if (!q) return true
  const hay = [
    node.title,
    node.alias,
    node.packagePath,
    node.applicationCategory ?? '',
    node.organizationalUnit ?? '',
    node.workspaceName,
  ]
    .join(' ')
    .toLowerCase()
  return hay.includes(q)
}

function edgeMatchesSearch(edge: InformationFlowEdgeDto, q: string): boolean {
  if (!q) return true
  const hay = [
    ...edge.exchangedObjects.map((o) => o.title),
    ...edge.mediatedVia.map((m) => m.title),
  ]
    .join(' ')
    .toLowerCase()
  return hay.includes(q)
}

const rawNodesById = computed(() => {
  const map = new Map<string, InformationFlowNodeDto>()
  for (const n of flowData.value?.nodes ?? []) {
    map.set(n.elementId, n)
  }
  return map
})

const filteredGraph = computed(() => {
  const data = flowData.value
  if (!data) {
    return {
      nodes: [] as InformationFlowNodeDto[],
      edges: [] as InformationFlowEdgeDto[],
      matchedNodeIds: new Set<string>(),
      matchedEdgeKeys: new Set<string>(),
    }
  }

  const st = filters.state.value
  const deptAllowedNodeIds = new Set(data.nodes.filter(matchesDepartmentNode).map((n) => n.elementId))

  // 1. Filter edges by department + object-level filters
  let edges = data.edges.filter(
    (e) =>
      deptAllowedNodeIds.has(e.sourceElementId) &&
      deptAllowedNodeIds.has(e.targetElementId) &&
      edgeMatchesObjectFilters(e, st),
  )

  // 2. Diagnostic filter
  if (st.ifdiag === 'hubs') {
    const hiddenHubIds = new Set(
      data.nodes
        .filter((n) => deptAllowedNodeIds.has(n.elementId) && n.hubClassification === 'HiddenHub')
        .map((n) => n.elementId),
    )
    edges = edges.filter((e) => hiddenHubIds.has(e.sourceElementId) || hiddenHubIds.has(e.targetElementId))
  } else if (st.ifdiag === 'p2p') {
    edges = edges.filter((e) => e.isFragileP2p)
  } else if (st.ifdiag === 'risks') {
    const hiddenHubIds = new Set(
      data.nodes
        .filter((n) => deptAllowedNodeIds.has(n.elementId) && n.hubClassification === 'HiddenHub')
        .map((n) => n.elementId),
    )
    edges = edges.filter(
      (e) =>
        e.isFragileP2p ||
        hiddenHubIds.has(e.sourceElementId) ||
        hiddenHubIds.has(e.targetElementId) ||
        e.exchangedObjects.some((o) => o.hasConflicts),
    )
  }

  // 3. Determine base nodes
  let nodeIds = new Set<string>()
  if (st.ifdiag === 'hubs') {
    for (const n of data.nodes) {
      if (deptAllowedNodeIds.has(n.elementId) && n.hubClassification === 'HiddenHub') {
        nodeIds.add(n.elementId)
      }
    }
    for (const e of edges) {
      nodeIds.add(e.sourceElementId)
      nodeIds.add(e.targetElementId)
    }
  } else if (st.ifdiag === 'p2p') {
    for (const e of edges) {
      nodeIds.add(e.sourceElementId)
      nodeIds.add(e.targetElementId)
    }
  } else if (st.ifdiag === 'risks') {
    for (const n of data.nodes) {
      if (deptAllowedNodeIds.has(n.elementId) && n.hubClassification === 'HiddenHub') {
        nodeIds.add(n.elementId)
      }
    }
    for (const e of edges) {
      nodeIds.add(e.sourceElementId)
      nodeIds.add(e.targetElementId)
    }
  } else {
    for (const n of data.nodes) {
      if (deptAllowedNodeIds.has(n.elementId)) nodeIds.add(n.elementId)
    }
  }

  // 4. Ego-network focus (1 or 2 hops)
  if (st.focus && deptAllowedNodeIds.has(st.focus)) {
    const reached = new Set<string>([st.focus])
    let frontier = new Set<string>([st.focus])
    for (let h = 0; h < focusHops.value; h++) {
      const next = new Set<string>()
      for (const e of edges) {
        if (frontier.has(e.sourceElementId) && !reached.has(e.targetElementId)) {
          reached.add(e.targetElementId)
          next.add(e.targetElementId)
        }
        if (frontier.has(e.targetElementId) && !reached.has(e.sourceElementId)) {
          reached.add(e.sourceElementId)
          next.add(e.sourceElementId)
        }
      }
      frontier = next
      if (frontier.size === 0) break
    }
    nodeIds = reached
    edges = edges.filter((e) => reached.has(e.sourceElementId) && reached.has(e.targetElementId))
  }

  // 5. Search matching
  const q = st.q.trim().toLowerCase()
  const matchedNodeIds = new Set<string>()
  const matchedEdgeKeys = new Set<string>()

  if (q) {
    for (const n of data.nodes) {
      if (nodeIds.has(n.elementId) && nodeMatchesSearch(n, q)) {
        matchedNodeIds.add(n.elementId)
      }
    }
    for (const e of edges) {
      if (edgeMatchesSearch(e, q) || matchedNodeIds.has(e.sourceElementId) || matchedNodeIds.has(e.targetElementId)) {
        matchedEdgeKeys.add(e.edgeKey)
      }
    }

    if (onlySearchNeighbors.value) {
      const searchScope = new Set<string>(matchedNodeIds)
      for (const e of edges) {
        if (edgeMatchesSearch(e, q)) {
          searchScope.add(e.sourceElementId)
          searchScope.add(e.targetElementId)
        } else if (matchedNodeIds.has(e.sourceElementId) || matchedNodeIds.has(e.targetElementId)) {
          searchScope.add(e.sourceElementId)
          searchScope.add(e.targetElementId)
        }
      }
      nodeIds = searchScope
      edges = edges.filter((e) => searchScope.has(e.sourceElementId) && searchScope.has(e.targetElementId))
    }
  }

  // 6. Hide isolated nodes if requested (or when object-level filter is active and user hides isolated)
  const connectedIds = new Set<string>()
  for (const e of edges) {
    connectedIds.add(e.sourceElementId)
    connectedIds.add(e.targetElementId)
  }
  if (hideIsolated.value) {
    nodeIds = new Set([...nodeIds].filter((id) => connectedIds.has(id) || id === st.focus))
  }

  const nodes = data.nodes.filter((n) => nodeIds.has(n.elementId))
  return { nodes, edges, matchedNodeIds, matchedEdgeKeys }
})

const visibleNodes = computed(() => filteredGraph.value.nodes)
const visibleEdges = computed(() => filteredGraph.value.edges)
const visibleNodeById = computed(() => new Map(visibleNodes.value.map((n) => [n.elementId, n])))

const visibleFindings = computed<InformationFlowFindingDto[]>(() => {
  const data = flowData.value
  if (!data) return []
  const nodeSet = new Set(visibleNodes.value.map((n) => n.elementId))
  const edgeSet = new Set(visibleEdges.value.map((e) => `${e.sourceElementId}->${e.targetElementId}`))
  return data.findings.filter((f) => {
    if (f.targetKind === 'Node' && f.elementId) return nodeSet.has(f.elementId)
    if (f.targetKind === 'Edge' && f.sourceElementId && f.targetElementId) {
      return edgeSet.has(`${f.sourceElementId}->${f.targetElementId}`)
    }
    return true
  })
})

const summary = computed<InformationFlowSummaryDto>(() => {
  return (
    flowData.value?.summary ?? {
      applicationCount: 0,
      edgeCount: 0,
      exchangedObjectCount: 0,
      declaredHubCount: 0,
      hiddenHubCount: 0,
      fragileP2pCount: 0,
      p2pEdgeCount: 0,
      p2pRatioPercent: 0,
      decouplingRatioPercent: 0,
    }
  )
})

const showLargeModelBanner = computed(() => (flowData.value?.nodes.length ?? 0) > 60)

const focusNode = computed(() => {
  const id = filters.state.value.focus
  return id ? rawNodesById.value.get(id) ?? null : null
})

const selectedEdge = computed(() =>
  selectedEdgeKey.value ? visibleEdges.value.find((e) => e.edgeKey === selectedEdgeKey.value) ?? null : null,
)

const selectedExternalNode = computed(() =>
  selectedExternalNodeId.value
    ? visibleNodeById.value.get(selectedExternalNodeId.value) ?? null
    : null,
)

// ─── Layout calculation (ELK LR & Hub-centered) ─────────────────────────────────────────────────

function computeHubCenteredPositions(
  nodes: readonly InformationFlowNodeDto[],
  edges: readonly InformationFlowEdgeDto[],
): Map<string, InformationFlowLayoutBox> {
  const map = new Map<string, InformationFlowLayoutBox>()
  if (nodes.length === 0) return map

  const hubs = nodes
    .filter((n) => n.hubClassification === 'HiddenHub' || n.hubClassification === 'DeclaredHub')
    .sort((a, b) => b.distinctPartnerCount - a.distinctPartnerCount || a.title.localeCompare(b.title, 'de'))

  const hubIdSet = new Set(hubs.map((h) => h.elementId))
  const others = nodes
    .filter((n) => !hubIdSet.has(n.elementId))
    .sort((a, b) => b.distinctPartnerCount - a.distinctPartnerCount || a.title.localeCompare(b.title, 'de'))

  const centerX = 640
  const centerY = 440

  // Inner core: hubs
  if (hubs.length === 1) {
    map.set(hubs[0].elementId, {
      x: centerX - NODE_W / 2,
      y: centerY - NODE_H / 2,
      width: NODE_W,
      height: NODE_H,
    })
  } else if (hubs.length > 1) {
    const innerRadius = Math.max(170, (hubs.length * (NODE_W + 40)) / (2 * Math.PI))
    hubs.forEach((h, i) => {
      const angle = (2 * Math.PI * i) / hubs.length - Math.PI / 2
      map.set(h.elementId, {
        x: Math.round(centerX + innerRadius * Math.cos(angle) - NODE_W / 2),
        y: Math.round(centerY + innerRadius * Math.sin(angle) - NODE_H / 2),
        width: NODE_W,
        height: NODE_H,
      })
    })
  }

  // Group non-hub nodes into inner-ring (connected to hubs) and outer-ring (rest)
  const hubPartners = new Set<string>()
  for (const e of edges) {
    if (hubIdSet.has(e.sourceElementId)) hubPartners.add(e.targetElementId)
    if (hubIdSet.has(e.targetElementId)) hubPartners.add(e.sourceElementId)
  }

  const ring1 = hubs.length > 0 ? others.filter((n) => hubPartners.has(n.elementId)) : others
  const ring2 = hubs.length > 0 ? others.filter((n) => !hubPartners.has(n.elementId)) : []

  const placeRing = (ringNodes: InformationFlowNodeDto[], baseRadius: number) => {
    if (ringNodes.length === 0) return
    const minCircumference = ringNodes.length * (NODE_W + 48)
    const radius = Math.max(baseRadius, minCircumference / (2 * Math.PI))
    ringNodes.forEach((n, i) => {
      const angle = (2 * Math.PI * i) / ringNodes.length - Math.PI / 2
      map.set(n.elementId, {
        x: Math.round(centerX + radius * Math.cos(angle) - NODE_W / 2),
        y: Math.round(centerY + radius * Math.sin(angle) - NODE_H / 2),
        width: NODE_W,
        height: NODE_H,
      })
    })
  }

  const ring1Radius = hubs.length > 1 ? Math.max(430, (hubs.length * (NODE_W + 40)) / (2 * Math.PI) + 270) : 340
  placeRing(ring1, ring1Radius)
  placeRing(ring2, ring1Radius + (ring1.length > 0 ? 230 : 0))

  return map
}

async function computeLayout() {
  const nodes = visibleNodes.value
  const edges = visibleEdges.value
  if (nodes.length === 0) {
    positions.value = new Map()
    return
  }

  layoutComputing.value = true
  try {
    if (filters.state.value.iflayout === 'hub') {
      positions.value = computeHubCenteredPositions(nodes, edges)
      if (!hasFitOnce) {
        await nextTick()
        fitToViewport()
        hasFitOnce = true
      }
      return
    }

    const elkNodes: ElkNode[] = nodes.map((n) => ({
      id: n.elementId,
      width: NODE_W,
      height: NODE_H,
    }))
    const nodeIdSet = new Set(nodes.map((n) => n.elementId))
    const elkEdges: ElkExtendedEdge[] = edges
      .filter((e) => nodeIdSet.has(e.sourceElementId) && nodeIdSet.has(e.targetElementId) && e.sourceElementId !== e.targetElementId)
      .map((e) => ({
        id: e.edgeKey,
        sources: [e.sourceElementId],
        targets: [e.targetElementId],
      }))

    const graph: ElkNode = {
      id: 'information-flow-root',
      layoutOptions: {
        'elk.algorithm': 'layered',
        'elk.direction': 'RIGHT',
        'elk.layered.spacing.nodeNodeBetweenLayers': '160',
        'elk.spacing.nodeNode': '60',
        'elk.spacing.componentComponent': '80',
        'elk.layered.nodePlacement.strategy': 'BRANDES_KOEPF',
      },
      children: elkNodes,
      edges: elkEdges,
    }

    const nextMap = new Map<string, InformationFlowLayoutBox>()
    try {
      const laid = await elk.layout(graph)
      for (const child of laid.children ?? []) {
        nextMap.set(child.id, {
          x: Math.round(child.x ?? 0),
          y: Math.round(child.y ?? 0),
          width: NODE_W,
          height: NODE_H,
        })
      }
    } catch {
      const cols = Math.max(2, Math.ceil(Math.sqrt(nodes.length)))
      nodes.forEach((n, idx) => {
        nextMap.set(n.elementId, {
          x: (idx % cols) * (NODE_W + 90),
          y: Math.floor(idx / cols) * (NODE_H + 70),
          width: NODE_W,
          height: NODE_H,
        })
      })
    }
    positions.value = nextMap
    if (!hasFitOnce) {
      await nextTick()
      fitToViewport()
      hasFitOnce = true
    }
  } finally {
    layoutComputing.value = false
  }
}

watch(
  () => [visibleNodes.value, visibleEdges.value, filters.state.value.iflayout] as const,
  () => {
    void computeLayout()
  },
  { immediate: true },
)

// ─── Rendered edge paths (bidirectional spread + arrowheads) ─────────────────────────────────────

interface RenderedEdge {
  edge: InformationFlowEdgeDto
  d: string
  labelX: number
  labelY: number
  stroke: string
  dashed: boolean
  isFragileError: boolean
  isFragileWarn: boolean
  dimmed: boolean
}

function intersectBox(box: InformationFlowLayoutBox, dirX: number, dirY: number) {
  const cx = box.x + box.width / 2
  const cy = box.y + box.height / 2
  const hw = box.width / 2
  const hh = box.height / 2
  const tx = Math.abs(dirX) > 1e-6 ? hw / Math.abs(dirX) : Number.POSITIVE_INFINITY
  const ty = Math.abs(dirY) > 1e-6 ? hh / Math.abs(dirY) : Number.POSITIVE_INFINITY
  const t = Math.min(tx, ty)
  return { x: cx + dirX * t, y: cy + dirY * t }
}

const renderedEdges = computed<RenderedEdge[]>(() => {
  const pos = positions.value
  const pairSet = new Set(visibleEdges.value.map((e) => `${e.sourceElementId}->${e.targetElementId}`))
  const q = filters.state.value.q.trim().toLowerCase()
  const matched = filteredGraph.value.matchedEdgeKeys

  const out: RenderedEdge[] = []
  for (const edge of visibleEdges.value) {
    const src = pos.get(edge.sourceElementId)
    const tgt = pos.get(edge.targetElementId)
    if (!src || !tgt) continue

    const hasReverse = pairSet.has(`${edge.targetElementId}->${edge.sourceElementId}`)
    const offsetSign = hasReverse ? (edge.sourceElementId < edge.targetElementId ? 1 : -1) : 0

    const scx = src.x + src.width / 2
    const scy = src.y + src.height / 2
    const tcx = tgt.x + tgt.width / 2
    const tcy = tgt.y + tgt.height / 2
    const dx = tcx - scx
    const dy = tcy - scy
    const len = Math.hypot(dx, dy) || 1
    const ux = dx / len
    const uy = dy / len
    const px = -uy
    const py = ux
    const shift = offsetSign * 14

    const start = intersectBox(src, ux, uy)
    const end = intersectBox(tgt, -ux, -uy)
    const sx = start.x + px * shift
    const sy = start.y + py * shift
    const tx = end.x + px * shift
    const ty = end.y + py * shift
    const cx = (sx + tx) / 2 + px * shift * 0.85
    const cy = (sy + ty) / 2 + py * shift * 0.85

    const isFragileError = edge.isFragileP2p && edge.p2pSeverity === 'Error'
    const isFragileWarn = edge.isFragileP2p && edge.p2pSeverity === 'Warning'
    const isDecoupled =
      edge.couplingType === 'ViaPlatform' ||
      edge.couplingType === 'ViaService' ||
      edge.couplingType === 'ViaInterface'
    const stroke = isFragileError
      ? '#b91c1c'
      : isFragileWarn
        ? '#b45309'
        : isDecoupled
          ? '#0f766e'
          : '#64748b'

    out.push({
      edge,
      d: `M ${sx.toFixed(1)} ${sy.toFixed(1)} Q ${cx.toFixed(1)} ${cy.toFixed(1)} ${tx.toFixed(1)} ${ty.toFixed(1)}`,
      labelX: (sx + 2 * cx + tx) / 4,
      labelY: (sy + 2 * cy + ty) / 4,
      stroke,
      dashed: edge.couplingType === 'DerivedFromCrud',
      isFragileError,
      isFragileWarn,
      dimmed: Boolean(q && !onlySearchNeighbors.value && !matched.has(edge.edgeKey)),
    })
  }
  return out
})

const graphBounds = computed(() => {
  let minX = Number.POSITIVE_INFINITY
  let minY = Number.POSITIVE_INFINITY
  let maxX = Number.NEGATIVE_INFINITY
  let maxY = Number.NEGATIVE_INFINITY
  for (const box of positions.value.values()) {
    minX = Math.min(minX, box.x)
    minY = Math.min(minY, box.y)
    maxX = Math.max(maxX, box.x + box.width)
    maxY = Math.max(maxY, box.y + box.height)
  }
  if (!Number.isFinite(minX)) return { minX: 0, minY: 0, width: 800, height: 500 }
  return {
    minX: minX - 60,
    minY: minY - 60,
    width: Math.max(400, maxX - minX + 120),
    height: Math.max(300, maxY - minY + 120),
  }
})

// ─── Pan & Zoom controls ────────────────────────────────────────────────────────────────────────

function fitToViewport() {
  const el = svgWrapRef.value
  if (!el) return
  const vw = el.clientWidth || 900
  const vh = el.clientHeight || 560
  const b = graphBounds.value
  const scale = Math.min(1.15, Math.max(0.28, Math.min(vw / b.width, vh / b.height) * 0.92))
  zoom.value = Number(scale.toFixed(2))
  panX.value = Math.round((vw - b.width * scale) / 2 - b.minX * scale)
  panY.value = Math.round((vh - b.height * scale) / 2 - b.minY * scale)
}

function zoomBy(factor: number) {
  const el = svgWrapRef.value
  const cx = (el?.clientWidth ?? 800) / 2
  const cy = (el?.clientHeight ?? 500) / 2
  const prevZoom = zoom.value
  const nextZoom = Math.min(2.2, Math.max(0.25, Number((prevZoom * factor).toFixed(2))))
  if (nextZoom === prevZoom) return
  panX.value = cx - ((cx - panX.value) / prevZoom) * nextZoom
  panY.value = cy - ((cy - panY.value) / prevZoom) * nextZoom
  zoom.value = nextZoom
}

function onWheel(e: WheelEvent) {
  const el = svgWrapRef.value
  if (!el) return
  const rect = el.getBoundingClientRect()
  const mx = e.clientX - rect.left
  const my = e.clientY - rect.top
  const factor = e.deltaY < 0 ? 1.1 : 0.9
  const prevZoom = zoom.value
  const nextZoom = Math.min(2.2, Math.max(0.25, Number((prevZoom * factor).toFixed(2))))
  if (nextZoom === prevZoom) return
  panX.value = mx - ((mx - panX.value) / prevZoom) * nextZoom
  panY.value = my - ((my - panY.value) / prevZoom) * nextZoom
  zoom.value = nextZoom
}

function startPan(e: PointerEvent) {
  if (e.button !== 0) return
  const target = e.target as HTMLElement | null
  if (target?.closest('[data-interactive="true"]')) return
  isPanning.value = true
  panStartX = e.clientX
  panStartY = e.clientY
  panOriginX = panX.value
  panOriginY = panY.value
  ;(e.currentTarget as HTMLElement)?.setPointerCapture?.(e.pointerId)
}

function movePan(e: PointerEvent) {
  if (!isPanning.value) return
  panX.value = panOriginX + (e.clientX - panStartX)
  panY.value = panOriginY + (e.clientY - panStartY)
}

function endPan() {
  isPanning.value = false
}

function centerOnPoint(gx: number, gy: number) {
  const el = svgWrapRef.value
  if (!el) return
  panX.value = Math.round(el.clientWidth / 2 - gx * zoom.value)
  panY.value = Math.round(el.clientHeight / 2 - gy * zoom.value)
}

function centerOnNode(elementId: string) {
  const box = positions.value.get(elementId)
  if (!box) return
  centerOnPoint(box.x + box.width / 2, box.y + box.height / 2)
}

// ─── Node, Edge & Finding Interactions ──────────────────────────────────────────────────────────

function selectNode(node: InformationFlowNodeDto) {
  selectedEdgeKey.value = null
  if (node.isExternalWorkspace) {
    selectedExternalNodeId.value = node.elementId
    return
  }
  selectedExternalNodeId.value = null
  workspace.selectElement(node.elementId, null)
}

function selectEdge(edge: InformationFlowEdgeDto) {
  selectedExternalNodeId.value = null
  selectedEdgeKey.value = edge.edgeKey
  if (edge.relationshipIds.length === 1) {
    const relId = edge.relationshipIds[0]
    if (workspace.relationshipById.has(relId)) {
      workspace.selectRelationship(relId)
    }
  }
}

function focusElement(elementId: string) {
  hasFitOnce = false
  filters.update({ focus: elementId })
}

function clearFocus() {
  hasFitOnce = false
  filters.update({ focus: null })
}

function openExternalWorkspaceNode(node: InformationFlowNodeDto) {
  void router.push({
    name: 'project-portfolio-application',
    params: { projectId: node.workspaceId, elementId: node.elementId },
  })
}

function selectFinding(finding: InformationFlowFindingDto) {
  if (finding.targetKind === 'Node' && finding.elementId) {
    const node = visibleNodeById.value.get(finding.elementId)
    if (node) {
      selectNode(node)
      centerOnNode(node.elementId)
    }
    return
  }
  if (finding.targetKind === 'Edge' && finding.sourceElementId && finding.targetElementId) {
    const edge = visibleEdges.value.find(
      (e) => e.sourceElementId === finding.sourceElementId && e.targetElementId === finding.targetElementId,
    )
    if (edge) {
      selectEdge(edge)
      const s = positions.value.get(edge.sourceElementId)
      const t = positions.value.get(edge.targetElementId)
      if (s && t) {
        centerOnPoint((s.x + s.width / 2 + t.x + t.width / 2) / 2, (s.y + s.height / 2 + t.y + t.height / 2) / 2)
      }
    }
    return
  }
  if (finding.targetKind === 'DataObject' && finding.affectedObjectIds && finding.affectedObjectIds.length > 0) {
    nav.openDataObject(finding.affectedObjectIds[0])
  }
}

function toggleSource(src: InformationFlowSourceFilter) {
  const current = filters.state.value.ifsrc
  const next = current.includes(src) ? current.filter((s) => s !== src) : [...current, src]
  filters.update({ ifsrc: next })
}

function toggleDiag(diag: InformationFlowDiagFilter) {
  hasFitOnce = false
  filters.update({ ifdiag: filters.state.value.ifdiag === diag ? 'all' : diag })
}

function onKeyDown(e: KeyboardEvent) {
  if (e.key === 'Escape') {
    if (showSaveModal.value) {
      showSaveModal.value = false
      return
    }
    if (showThresholdPopover.value) {
      showThresholdPopover.value = false
      return
    }
    if (selectedEdgeKey.value || selectedExternalNodeId.value) {
      selectedEdgeKey.value = null
      selectedExternalNodeId.value = null
      return
    }
    if (filters.state.value.focus) {
      clearFocus()
    }
  }
}

// ─── Save as DiagramView (IF-08) ────────────────────────────────────────────────────────────────

// The saved view is an ArchiMate application view, so only packages of ArchiMate (or Mixed) models qualify.
const editablePackages = computed(() =>
  workspace.packages
    .filter((pkg) => workspace.canEditPackage(pkg.id))
    .filter((pkg) => {
      const notation = workspace.getModelRootForPackage(pkg.id)?.notation
      return notation === 'ArchiMate' || notation === 'Mixed'
    })
    .map((pkg) => ({ id: pkg.id, label: workspace.getPackagePathLabel(pkg.id) }))
    .sort((a, b) => a.label.localeCompare(b.label, 'de')),
)

/** Preselects the package that already holds the most application views; falls back to the first package. */
function defaultSaveTargetPackageId(): string {
  const allowed = new Set(editablePackages.value.map((pkg) => pkg.id))
  const counts = new Map<string, number>()
  for (const view of workspace.views) {
    if (view.viewType === 'ArchiMateApplication' && allowed.has(view.packageId)) {
      counts.set(view.packageId, (counts.get(view.packageId) ?? 0) + 1)
    }
  }
  let best = ''
  let bestCount = 0
  for (const pkg of editablePackages.value) {
    const count = counts.get(pkg.id) ?? 0
    if (count > bestCount) {
      best = pkg.id
      bestCount = count
    }
  }
  return best || editablePackages.value[0]?.id || ''
}

function openSaveViewModal() {
  if (!workspace.canEdit) return
  const todayStr = new Date().toLocaleDateString('de-CH', { year: 'numeric', month: '2-digit', day: '2-digit' })
  saveViewName.value = focusNode.value
    ? `Informationsfluss: ${focusNode.value.title} (${todayStr})`
    : `Informationsfluss (${todayStr})`
  saveTargetPackageId.value = defaultSaveTargetPackageId()
  saveScope.value = 'filtered'
  saveIncludeIntermediates.value = true
  saveViewError.value = null
  showSaveModal.value = true
}

const externalVisibleCount = computed(() => visibleNodes.value.filter((n) => n.isExternalWorkspace).length)

async function confirmSaveView() {
  if (!saveViewName.value.trim() || !saveTargetPackageId.value || savingView.value) return
  savingView.value = true
  saveViewError.value = null
  try {
    const st = filters.state.value
    const res = await workspace.saveInformationFlowView({
      name: saveViewName.value.trim(),
      targetPackageId: saveTargetPackageId.value,
      includeIntermediates: saveIncludeIntermediates.value,
      includeFlow: st.ifsrc.includes('flow'),
      includeInterfacesAndServices: st.ifsrc.includes('iface'),
      includeCrudDerived: st.ifsrc.includes('crud'),
      includeCollaborations: true,
      onlyActiveLifecycle: st.iflife,
      focusElementId: saveScope.value === 'filtered' ? st.focus : null,
      hops: focusHops.value,
      filterElementIds: saveScope.value === 'filtered' ? visibleNodes.value.map((n) => n.elementId) : null,
    })
    showSaveModal.value = false
    const pid = workspace.project?.id
    toast.success(
      `View „${res.view.name}“ gespeichert (${res.placedNodeCount} Darstellungen, ${res.placedEdgeCount} Beziehungen).`,
      pid
        ? {
            label: 'View im Modell öffnen',
            onClick: async () => {
              await workspace.setActiveView(res.view.id)
              await router.push({ name: 'workspace', params: { projectId: pid } })
            },
          }
        : undefined,
    )
    if (res.warnings.length > 0) {
      toast.info(res.warnings.join(' '))
    }
  } catch (err) {
    saveViewError.value = err instanceof Error ? err.message : 'View konnte nicht gespeichert werden.'
  } finally {
    savingView.value = false
  }
}

// ─── Export registration (IF-12) ────────────────────────────────────────────────────────────────

function buildActiveFilterLabel(): string {
  const st = filters.state.value
  const parts: string[] = []
  if (st.ifdiag !== 'all') parts.push(DIAG_OPTIONS.find((d) => d.key === st.ifdiag)?.label ?? st.ifdiag)
  if (st.iflife) parts.push('Nur aktive Applikationen')
  if (st.iflinked) parts.push('Verknüpfte Workspaces')
  if (focusNode.value) parts.push(`Fokus: ${focusNode.value.title} (${focusHops.value} Hop)`)
  if (st.q.trim()) parts.push(`Suche: „${st.q.trim()}“`)
  return parts.join(' · ')
}

onMounted(() => {
  window.addEventListener('keydown', onKeyDown)
  dataExportSource.value = {
    kind: 'flow',
    label: 'Informationsfluss',
    exportImage: async (format) => {
      const projectName = workspace.project?.name || 'Workspace'
      const layoutLabel = LAYOUT_OPTIONS.find((l) => l.key === filters.state.value.iflayout)?.label ?? 'Links → Rechts'
      return exportInformationFlow({
        format,
        projectName,
        layoutLabel,
        filterLabel: buildActiveFilterLabel(),
        nodes: visibleNodes.value,
        edges: visibleEdges.value,
        summary: summary.value,
        positions: positions.value,
      })
    },
    exportCsv: () =>
      exportInformationFlowAsCsv(
        visibleEdges.value,
        visibleNodeById.value,
        workspace.project?.name || 'Workspace',
      ),
  }
})

onBeforeUnmount(() => {
  window.removeEventListener('keydown', onKeyDown)
  if (signalrDebounceTimer) clearTimeout(signalrDebounceTimer)
  if (dataExportSource.value?.kind === 'flow') dataExportSource.value = null
})
</script>

<template>
  <div class="if-root">
    <!-- Secondary flow-specific control bar (IF-04, IF-07, IF-08) -->
    <div class="if-controls">
      <div class="if-group" role="group" aria-label="Datenfluss-Quellen">
        <span class="if-group-label">Quellen:</span>
        <button
          v-for="opt in SOURCE_OPTIONS"
          :key="opt.key"
          type="button"
          class="if-pill"
          :class="{ active: filters.state.value.ifsrc.includes(opt.key) }"
          :aria-pressed="filters.state.value.ifsrc.includes(opt.key)"
          @click="toggleSource(opt.key)"
        >
          {{ opt.label }}
        </button>
      </div>

      <div class="if-group" role="group" aria-label="Diagnose-Filter">
        <button
          v-for="opt in DIAG_OPTIONS"
          :key="opt.key"
          type="button"
          class="if-pill"
          :class="{ active: filters.state.value.ifdiag === opt.key }"
          :aria-pressed="filters.state.value.ifdiag === opt.key"
          @click="filters.update({ ifdiag: opt.key }); hasFitOnce = false"
        >
          {{ opt.label }}
        </button>
      </div>

      <div class="if-group">
        <button
          type="button"
          class="if-pill"
          :class="{ active: filters.state.value.iflife }"
          :aria-pressed="filters.state.value.iflife"
          @click="filters.update({ iflife: !filters.state.value.iflife })"
        >
          Nur aktive Applikationen
        </button>
        <button
          type="button"
          class="if-pill"
          :class="{ active: filters.state.value.iflinked }"
          :aria-pressed="filters.state.value.iflinked"
          @click="filters.update({ iflinked: !filters.state.value.iflinked })"
        >
          Verknüpfte Workspaces
        </button>
        <button
          type="button"
          class="if-pill"
          :class="{ active: hideIsolated }"
          :aria-pressed="hideIsolated"
          @click="hideIsolated = !hideIsolated"
        >
          Isolierte ausblenden
        </button>
        <button
          v-if="filters.state.value.q.trim()"
          type="button"
          class="if-pill"
          :class="{ active: onlySearchNeighbors }"
          :aria-pressed="onlySearchNeighbors"
          @click="onlySearchNeighbors = !onlySearchNeighbors"
        >
          <Search :size="12" />
          Nur Treffer + Nachbarn
        </button>
      </div>

      <div class="if-actions-right">
        <div class="if-layout-group" role="group" aria-label="Layout">
          <button
            v-for="opt in LAYOUT_OPTIONS"
            :key="opt.key"
            type="button"
            class="if-layout-btn"
            :class="{ active: filters.state.value.iflayout === opt.key }"
            :aria-pressed="filters.state.value.iflayout === opt.key"
            @click="filters.update({ iflayout: opt.key }); hasFitOnce = false"
          >
            {{ opt.label }}
          </button>
        </div>

        <div class="if-popover-wrap">
          <button
            type="button"
            class="if-icon-btn"
            title="Schwellenwerte für Hub-Erkennung anpassen"
            aria-label="Schwellenwerte anpassen"
            :aria-expanded="showThresholdPopover"
            @click="showThresholdPopover = !showThresholdPopover"
          >
            <Settings2 :size="14" />
          </button>
          <div v-if="showThresholdPopover" class="if-popover" role="dialog" aria-label="Schwellenwerte">
            <div class="if-popover-title">Schwellenwerte (Session)</div>
            <label class="if-popover-field">
              <span>Mindest-Partnerzahl: <strong>{{ minHubPartners }}</strong></span>
              <input v-model.number="minHubPartners" type="range" min="2" max="20" step="1" />
            </label>
            <label class="if-popover-field">
              <span>Betweenness-Grenze: <strong>{{ minHubBetweenness.toFixed(2) }}</strong></span>
              <input v-model.number="minHubBetweenness" type="range" min="0.05" max="1" step="0.05" />
            </label>
            <div class="if-popover-foot">
              <button
                type="button"
                class="btn btn-xs btn-ghost"
                @click="minHubPartners = 4; minHubBetweenness = 0.15"
              >
                Standard (4 / 0.15)
              </button>
              <button type="button" class="btn btn-xs btn-primary" @click="showThresholdPopover = false">
                Fertig
              </button>
            </div>
          </div>
        </div>

        <button
          v-if="workspace.canEdit"
          type="button"
          class="btn btn-primary btn-sm"
          :disabled="visibleNodes.length === 0 || editablePackages.length === 0"
          title="Aktuelle Grafik als bearbeitbare ArchiMate-View im Bereich Modell speichern"
          @click="openSaveViewModal"
        >
          <BookmarkPlus :size="14" />
          Als View im Modell speichern
        </button>
      </div>
    </div>

    <!-- Scalability banner (> 60 apps, IF-15) -->
    <div v-if="showLargeModelBanner" class="if-scale-banner" role="status">
      <Info :size="14" />
      <span>
        Grosses Modell ({{ flowData?.nodes.length }} Applikationen): Für bessere Übersicht kannst du den Ausschnitt eingrenzen.
      </span>
      <button
        type="button"
        class="btn btn-xs btn-secondary"
        @click="filters.update({ ifdiag: 'risks' }); hasFitOnce = false"
      >
        Auf Risiken &amp; Hubs fokussieren
      </button>
      <button type="button" class="btn btn-xs btn-secondary" @click="hideIsolated = true">
        Isolierte Applikationen ausblenden
      </button>
    </div>

    <!-- Ego-network focus banner (IF-04) -->
    <div v-if="focusNode" class="if-focus-banner">
      <Focus :size="14" />
      <span>
        Fokus auf <strong>{{ focusNode.title }}</strong>
      </span>
      <div class="if-hop-switch" role="group" aria-label="Fokus-Tiefe">
        <button
          type="button"
          class="if-hop-btn"
          :class="{ active: focusHops === 1 }"
          @click="focusHops = 1; hasFitOnce = false"
        >
          1 Hop
        </button>
        <button
          type="button"
          class="if-hop-btn"
          :class="{ active: focusHops === 2 }"
          @click="focusHops = 2; hasFitOnce = false"
        >
          2 Hops
        </button>
      </div>
      <button type="button" class="btn btn-xs btn-secondary" @click="clearFocus">
        <X :size="12" />
        Fokus beenden
      </button>
    </div>

    <!-- KPI Header Bar (IF-05) -->
    <div class="if-kpi-bar">
      <button
        type="button"
        class="if-kpi-tile"
        :class="{ active: filters.state.value.ifdiag === 'all' }"
        @click="filters.update({ ifdiag: 'all' }); hasFitOnce = false"
      >
        <Network :size="15" class="kpi-ico" />
        <div>
          <div class="kpi-val">{{ visibleNodes.length }} Applikationen · {{ visibleEdges.length }} Flüsse</div>
          <div class="kpi-sub">Gesamt im Workspace: {{ summary.applicationCount }} / {{ summary.edgeCount }}</div>
        </div>
      </button>

      <button
        type="button"
        class="if-kpi-tile warn"
        :class="{ active: filters.state.value.ifdiag === 'hubs' }"
        @click="toggleDiag('hubs')"
      >
        <AlertTriangle :size="15" class="kpi-ico warn" />
        <div>
          <div class="kpi-val">{{ summary.hiddenHubCount }} Versteckte Hubs</div>
          <div class="kpi-sub">{{ summary.declaredHubCount }} deklarierte Plattform(en)</div>
        </div>
      </button>

      <button
        type="button"
        class="if-kpi-tile danger"
        :class="{ active: filters.state.value.ifdiag === 'p2p' }"
        @click="toggleDiag('p2p')"
      >
        <Zap :size="15" class="kpi-ico danger" />
        <div>
          <div class="kpi-val">{{ summary.fragileP2pCount }} Fragile Punkt-zu-Punkt</div>
          <div class="kpi-sub">{{ summary.p2pEdgeCount }} Direktkopplungen ({{ summary.p2pRatioPercent }} %)</div>
        </div>
      </button>

      <div class="if-kpi-tile static">
        <Layers :size="15" class="kpi-ico ok" />
        <div>
          <div class="kpi-val">Entkopplung: {{ summary.decouplingRatioPercent }} %</div>
          <div class="kpi-sub">über Plattform, Service oder Interface</div>
        </div>
      </div>

      <button
        type="button"
        class="if-drawer-toggle"
        :aria-expanded="showFindingsDrawer"
        @click="showFindingsDrawer = !showFindingsDrawer"
      >
        <component :is="showFindingsDrawer ? PanelRightClose : PanelRightOpen" :size="15" />
        Befunde &amp; Risiken ({{ visibleFindings.length }})
      </button>
    </div>

    <!-- Main workspace: SVG graph + collapsible findings drawer -->
    <div class="if-main">
      <div class="if-canvas-col">
        <div v-if="loading && !flowData" class="if-empty">Informationsfluss wird berechnet …</div>
        <div v-else-if="loadError" class="if-empty if-err">{{ loadError }}</div>
        <div v-else-if="visibleNodes.length === 0" class="if-empty">
          Keine Applikationen oder Flüsse für die aktuellen Filter gefunden.
        </div>

        <div
          v-else
          ref="svgWrapRef"
          class="if-svg-wrap"
          :class="{ panning: isPanning }"
          @pointerdown="startPan"
          @pointermove="movePan"
          @pointerup="endPan"
          @pointercancel="endPan"
          @wheel.prevent="onWheel"
        >
          <div v-if="layoutComputing || loading" class="if-layout-badge">Layout wird aktualisiert …</div>

          <svg class="if-svg" role="img" aria-label="Informationsflussgrafik">
            <defs>
              <marker id="if-arrow-teal" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse">
                <path d="M 0 1 L 10 5 L 0 9 z" fill="#0f766e" />
              </marker>
              <marker id="if-arrow-slate" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse">
                <path d="M 0 1 L 10 5 L 0 9 z" fill="#64748b" />
              </marker>
              <marker id="if-arrow-warn" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse">
                <path d="M 0 1 L 10 5 L 0 9 z" fill="#b45309" />
              </marker>
              <marker id="if-arrow-err" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse">
                <path d="M 0 1 L 10 5 L 0 9 z" fill="#b91c1c" />
              </marker>
            </defs>

            <g :transform="`translate(${panX}, ${panY}) scale(${zoom})`">
              <!-- Edges -->
              <g
                v-for="item in renderedEdges"
                :key="item.edge.edgeKey"
                data-interactive="true"
                class="if-edge-group"
                :class="{
                  selected: selectedEdgeKey === item.edge.edgeKey,
                  dimmed: item.dimmed,
                }"
                tabindex="0"
                role="button"
                :aria-label="`Fluss von ${visibleNodeById.get(item.edge.sourceElementId)?.title ?? ''} nach ${visibleNodeById.get(item.edge.targetElementId)?.title ?? ''}`"
                @click="selectEdge(item.edge)"
                @keydown.enter.prevent="selectEdge(item.edge)"
              >
                <title>
                  {{
                    `${INFORMATION_FLOW_COUPLING_LABELS[item.edge.couplingType]} · Quellen: ${item.edge.sources.map((s) => INFORMATION_FLOW_SOURCE_LABELS[s]).join(', ')}${item.edge.exchangedObjects.length > 0 ? `\nObjekte: ${item.edge.exchangedObjects.map((o) => o.title).join(', ')}` : ''}`
                  }}
                </title>
                <!-- Wide invisible hit target -->
                <path :d="item.d" fill="none" stroke="transparent" stroke-width="14" />
                <path
                  :d="item.d"
                  fill="none"
                  :stroke="item.stroke"
                  :stroke-width="selectedEdgeKey === item.edge.edgeKey ? 3 : item.edge.isFragileP2p ? 2.2 : 1.7"
                  :stroke-dasharray="item.dashed ? '6 4' : undefined"
                  :marker-end="
                    item.isFragileError
                      ? 'url(#if-arrow-err)'
                      : item.isFragileWarn
                        ? 'url(#if-arrow-warn)'
                        : item.stroke === '#0f766e'
                          ? 'url(#if-arrow-teal)'
                          : 'url(#if-arrow-slate)'
                  "
                />
                <g v-if="item.edge.exchangedObjects.length > 0 || item.edge.isFragileP2p" :transform="`translate(${item.labelX}, ${item.labelY})`">
                  <foreignObject x="-120" y="-13" width="240" height="26" style="overflow: visible">
                    <div class="if-edge-label-wrap">
                      <span
                        v-if="item.edge.isFragileP2p"
                        class="if-edge-bolt"
                        :class="item.isFragileError ? 'err' : 'warn'"
                        title="Fragile Punkt-zu-Punkt-Kopplung"
                      >
                        <Zap :size="11" />
                      </span>
                      <span
                        v-for="obj in item.edge.exchangedObjects.slice(0, 2)"
                        :key="obj.elementId"
                        class="if-obj-chip"
                        :class="{ sensitive: obj.containsPersonalData || obj.classification === 'Confidential' || obj.classification === 'Secret' }"
                      >
                        <UserRound v-if="obj.containsPersonalData" :size="10" />
                        <Lock v-else-if="obj.classification === 'Confidential' || obj.classification === 'Secret'" :size="10" />
                        {{ obj.title }}
                      </span>
                      <span v-if="item.edge.exchangedObjects.length > 2" class="if-obj-more">
                        +{{ item.edge.exchangedObjects.length - 2 }}
                      </span>
                    </div>
                  </foreignObject>
                </g>
              </g>

              <!-- Nodes -->
              <g
                v-for="node in visibleNodes"
                :key="node.elementId"
                data-interactive="true"
                :transform="`translate(${positions.get(node.elementId)?.x ?? 0}, ${positions.get(node.elementId)?.y ?? 0})`"
                class="if-node-group"
                :class="{
                  dimmed: Boolean(
                    filters.state.value.q.trim() &&
                      !onlySearchNeighbors &&
                      !filteredGraph.matchedNodeIds.has(node.elementId) &&
                      !visibleEdges.some(
                        (e) =>
                          filteredGraph.matchedEdgeKeys.has(e.edgeKey) &&
                          (e.sourceElementId === node.elementId || e.targetElementId === node.elementId),
                      ),
                  ),
                }"
                tabindex="0"
                role="button"
                :aria-label="`${node.title}, ${INFORMATION_FLOW_HUB_LABELS[node.hubClassification]}, ${node.incomingFlowCount} eingehend, ${node.outgoingFlowCount} ausgehend`"
                @click="selectNode(node)"
                @dblclick="focusElement(node.elementId)"
                @keydown.enter.prevent="selectNode(node)"
              >
                <foreignObject :width="NODE_W" :height="NODE_H" style="overflow: visible">
                  <div
                    class="if-node-card"
                    :class="[
                      `hub-${node.hubClassification.toLowerCase()}`,
                      `sev-${node.hubSeverity.toLowerCase()}`,
                      {
                        external: node.isExternalWorkspace,
                        selected:
                          workspace.selectedElementId === node.elementId ||
                          selectedExternalNodeId === node.elementId,
                        focused: filters.state.value.focus === node.elementId,
                      },
                    ]"
                  >
                    <div class="if-node-head">
                      <AlertTriangle
                        v-if="node.hubClassification === 'HiddenHub'"
                        :size="13"
                        class="node-ico hub-warn"
                        aria-label="Versteckter Integrations-Hub"
                      />
                      <Layers
                        v-else-if="node.hubClassification === 'DeclaredHub'"
                        :size="13"
                        class="node-ico hub-plat"
                        aria-label="Deklarierte Integrationsplattform"
                      />
                      <span class="if-node-title" :title="node.title">{{ node.title }}</span>
                      <ClockAlert
                        v-if="node.effectiveRecommendation === 'Retire' || node.lifecycleStatus === 'Retired'"
                        :size="12"
                        class="node-ico retiring"
                        title="Auslaufende Applikation (Retire / EoL)"
                      />
                    </div>
                    <div class="if-node-sub">
                      <span v-if="node.isExternalWorkspace" class="if-ext-badge">{{ node.workspaceName }}</span>
                      <span v-else class="if-sub-text">{{ node.applicationCategory || node.lifecycleStatus || 'Applikation' }}</span>
                    </div>
                    <div class="if-node-foot">
                      <span class="if-partners" title="Eingehende / ausgehende Partner">
                        ↘ {{ node.incomingFlowCount }} &nbsp;↗ {{ node.outgoingFlowCount }}
                      </span>
                      <span
                        v-if="node.hubClassification === 'HiddenHub'"
                        class="if-hub-badge"
                        :class="node.hubSeverity === 'Error' ? 'err' : 'warn'"
                      >
                        Versteckter Hub
                      </span>
                      <span v-else-if="node.hubClassification === 'DeclaredHub'" class="if-hub-badge plat">
                        Plattform
                      </span>
                      <span v-else-if="node.hubClassification === 'HighFanInSink'" class="if-hub-badge info">
                        Datensenke
                      </span>
                      <span v-else-if="node.hubClassification === 'HighFanOutSource'" class="if-hub-badge info">
                        Datenquelle
                      </span>
                    </div>
                  </div>
                </foreignObject>
              </g>
            </g>
          </svg>

          <!-- Zoom Controls -->
          <div class="if-zoom-controls">
            <button type="button" class="if-zoom-btn" title="Vergrössern" aria-label="Vergrössern" @click="zoomBy(1.18)">
              <ZoomIn :size="14" />
            </button>
            <button type="button" class="if-zoom-btn" title="Verkleinern" aria-label="Verkleinern" @click="zoomBy(0.84)">
              <ZoomOut :size="14" />
            </button>
            <button type="button" class="if-zoom-btn" title="Ansicht einpassen" aria-label="Ansicht einpassen" @click="fitToViewport">
              <Maximize2 :size="14" />
            </button>
            <span class="if-zoom-pct">{{ Math.round(zoom * 100) }} %</span>
            <button
              type="button"
              class="if-zoom-btn"
              :class="{ active: showMiniMap }"
              title="Übersichtskarte umschalten"
              aria-label="Übersichtskarte umschalten"
              @click="showMiniMap = !showMiniMap"
            >
              <Crosshair :size="14" />
            </button>
          </div>

          <!-- Optional MiniMap -->
          <svg
            v-if="showMiniMap && visibleNodes.length > 0"
            class="if-minimap"
            :viewBox="`${graphBounds.minX} ${graphBounds.minY} ${graphBounds.width} ${graphBounds.height}`"
            aria-hidden="true"
          >
            <rect
              v-for="node in visibleNodes"
              :key="`mm-${node.elementId}`"
              :x="positions.get(node.elementId)?.x ?? 0"
              :y="positions.get(node.elementId)?.y ?? 0"
              :width="NODE_W"
              :height="NODE_H"
              rx="10"
              :fill="
                node.hubClassification === 'HiddenHub'
                  ? '#f59e0b'
                  : node.hubClassification === 'DeclaredHub'
                    ? '#4f46e5'
                    : '#94a3b8'
              "
              opacity="0.7"
            />
          </svg>

          <!-- Legend strip -->
          <div class="if-legend" aria-label="Legende">
            <span><span class="leg-line teal" /> Entkoppelt (Plattform / Service / Interface)</span>
            <span><span class="leg-line warn" /> Direkt P2P / Fragil</span>
            <span><span class="leg-line dashed" /> CRUD-abgeleitet</span>
            <span><span class="leg-box hub" /> Versteckter Hub</span>
            <span><span class="leg-box plat" /> Plattform</span>
          </div>
        </div>

        <!-- Edge Detail Card (IF-06) -->
        <div v-if="selectedEdge" class="if-detail-card" role="region" aria-label="Details zum Informationsfluss">
          <div class="if-detail-head">
            <div class="if-detail-title">
              <button
                type="button"
                class="if-link-btn"
                @click="nav.openApplication(selectedEdge.sourceElementId)"
              >
                {{ visibleNodeById.get(selectedEdge.sourceElementId)?.title ?? selectedEdge.sourceElementId }}
              </button>
              <ArrowRight :size="14" />
              <button
                type="button"
                class="if-link-btn"
                @click="nav.openApplication(selectedEdge.targetElementId)"
              >
                {{ visibleNodeById.get(selectedEdge.targetElementId)?.title ?? selectedEdge.targetElementId }}
              </button>
              <span class="if-coupling-pill">{{ INFORMATION_FLOW_COUPLING_LABELS[selectedEdge.couplingType] }}</span>
              <span
                v-if="selectedEdge.isFragileP2p"
                class="if-risk-pill"
                :class="selectedEdge.p2pSeverity === 'Error' ? 'err' : 'warn'"
              >
                <Zap :size="11" /> Fragile P2P ({{ INFORMATION_FLOW_SEVERITY_LABELS[selectedEdge.p2pSeverity] }})
              </span>
            </div>
            <div class="if-detail-actions">
              <button type="button" class="btn btn-xs btn-secondary" @click="emit('show-in-model', selectedEdge.sourceElementId)">
                <ExternalLink :size="11" /> Im Modell zeigen
              </button>
              <button type="button" class="btn btn-xs btn-secondary" @click="emit('open-impact', selectedEdge.sourceElementId)">
                Auswirkung (Quelle)
              </button>
              <button type="button" class="icon-btn" title="Details schliessen" aria-label="Details schliessen" @click="selectedEdgeKey = null">
                <X :size="14" />
              </button>
            </div>
          </div>

          <div class="if-detail-grid">
            <div>
              <div class="if-detail-label">Quellen ({{ selectedEdge.relationshipCount }} Beziehungen)</div>
              <div class="if-chip-row">
                <span v-for="s in selectedEdge.sources" :key="s" class="if-meta-chip">
                  {{ INFORMATION_FLOW_SOURCE_LABELS[s] }}
                </span>
                <span v-for="m in selectedEdge.mediatedVia" :key="m.elementId" class="if-meta-chip med">
                  {{ m.title }}
                </span>
              </div>
            </div>

            <div>
              <div class="if-detail-label">Ausgetauschte Geschäfts- &amp; Datenobjekte ({{ selectedEdge.exchangedObjects.length }})</div>
              <div v-if="selectedEdge.exchangedObjects.length === 0" class="if-muted">
                Keine zugeordneten Objekte.
                <template v-if="selectedEdge.titleMatchHints?.length">
                  Möglicher Titel-Hinweis: {{ selectedEdge.titleMatchHints.join(', ') }}.
                </template>
              </div>
              <div v-else class="if-chip-row">
                <button
                  v-for="obj in selectedEdge.exchangedObjects"
                  :key="obj.elementId"
                  type="button"
                  class="if-obj-link-chip"
                  @click="nav.openDataObject(obj.elementId)"
                >
                  <span class="if-obj-lvl">{{ dataLevelOf(obj.elementType) }}</span>
                  <span>{{ obj.title }}</span>
                  <span v-if="obj.classification" class="if-obj-sub">{{ DATA_CLASSIFICATION_LABELS[obj.classification] }}</span>
                  <UserRound v-if="obj.containsPersonalData" :size="11" aria-label="Personendaten" />
                  <AlertTriangle v-if="obj.hasConflicts" :size="11" class="warn-ico" aria-label="Konflikt" />
                </button>
              </div>
            </div>

            <div v-if="selectedEdge.p2pReasons.length > 0">
              <div class="if-detail-label">Erkannte Risikofaktoren</div>
              <div class="if-chip-row">
                <span v-for="code in selectedEdge.p2pReasons" :key="code" class="if-risk-chip">
                  {{ INFORMATION_FLOW_P2P_REASON_LABELS[code] ?? code }}
                </span>
              </div>
            </div>
          </div>
        </div>

        <!-- External Workspace Node Card (IF-09) -->
        <div v-else-if="selectedExternalNode" class="if-detail-card" role="region" aria-label="Externe Applikation">
          <div class="if-detail-head">
            <div class="if-detail-title">
              <strong>{{ selectedExternalNode.title }}</strong>
              <span class="if-ext-badge">{{ selectedExternalNode.workspaceName }}</span>
            </div>
            <div class="if-detail-actions">
              <button type="button" class="btn btn-xs btn-primary" @click="openExternalWorkspaceNode(selectedExternalNode)">
                <ExternalLink :size="11" /> In fremdem Workspace öffnen
              </button>
              <button type="button" class="btn btn-xs btn-secondary" @click="focusElement(selectedExternalNode.elementId)">
                <Focus :size="11" /> Fokussieren
              </button>
              <button type="button" class="icon-btn" title="Schliessen" @click="selectedExternalNodeId = null">
                <X :size="14" />
              </button>
            </div>
          </div>
        </div>
      </div>

      <!-- Collapsible Findings Drawer (IF-05) -->
      <aside v-if="showFindingsDrawer" class="if-findings-drawer" aria-label="Befunde und Risiken">
        <div class="if-drawer-head">
          <span>Befunde &amp; Risiken ({{ visibleFindings.length }})</span>
          <button type="button" class="icon-btn" title="Ausblenden" aria-label="Befunde ausblenden" @click="showFindingsDrawer = false">
            <X :size="14" />
          </button>
        </div>

        <div v-if="visibleFindings.length === 0" class="if-drawer-empty">
          Keine versteckten Hubs, fragilen Punkt-zu-Punkt-Kopplungen oder Schreibkonflikte im aktuellen Ausschnitt.
        </div>

        <div v-else class="if-findings-list">
          <article
            v-for="(f, idx) in visibleFindings"
            :key="`${f.code}-${idx}`"
            class="if-finding-card"
            :class="`sev-${f.severity.toLowerCase()}`"
          >
            <div class="if-finding-head">
              <XCircle v-if="f.severity === 'Error'" :size="14" class="sev-ico err" />
              <AlertTriangle v-else-if="f.severity === 'Warning'" :size="14" class="sev-ico warn" />
              <Info v-else :size="14" class="sev-ico info" />
              <span class="if-finding-title">{{ f.title }}</span>
            </div>
            <p class="if-finding-msg">{{ f.message }}</p>
            <p class="if-finding-rec">{{ f.recommendation }}</p>
            <div class="if-finding-actions">
              <button
                v-if="f.targetKind === 'Node' && f.elementId"
                type="button"
                class="btn btn-xs btn-secondary"
                @click="selectFinding(f); focusElement(f.elementId!)"
              >
                <Focus :size="11" /> Fokussieren
              </button>
              <button
                v-if="f.targetKind === 'Node' && f.elementId"
                type="button"
                class="btn btn-xs btn-secondary"
                @click="emit('open-impact', f.elementId!)"
              >
                Auswirkung
              </button>
              <button
                v-if="f.targetKind === 'Edge'"
                type="button"
                class="btn btn-xs btn-secondary"
                @click="selectFinding(f)"
              >
                Kante wählen
              </button>
              <button
                v-if="f.targetKind === 'DataObject'"
                type="button"
                class="btn btn-xs btn-secondary"
                @click="filters.update({ dview: 'list', conflicts: true })"
              >
                Konflikte prüfen
              </button>
            </div>
          </article>
        </div>
      </aside>
    </div>

    <!-- Modal: Als View im Modell speichern (IF-08) -->
    <div v-if="showSaveModal" class="if-modal-backdrop" @click.self="showSaveModal = false">
      <div class="if-modal" role="dialog" aria-modal="true" aria-labelledby="if-save-modal-title">
        <div class="if-modal-head">
          <h3 id="if-save-modal-title">Informationsfluss als View im Modell speichern</h3>
          <button type="button" class="icon-btn" aria-label="Schliessen" @click="showSaveModal = false">
            <X :size="15" />
          </button>
        </div>

        <form class="if-modal-body" @submit.prevent="confirmSaveView">
          <label class="if-field">
            <span>View-Name *</span>
            <input v-model="saveViewName" type="text" maxlength="200" required class="if-input" />
          </label>

          <label class="if-field">
            <span>Ziel-Package *</span>
            <select v-model="saveTargetPackageId" required class="if-input">
              <option v-for="pkg in editablePackages" :key="pkg.id" :value="pkg.id">
                {{ pkg.label }}
              </option>
            </select>
          </label>

          <fieldset class="if-fieldset">
            <legend>Umfang</legend>
            <label class="if-radio">
              <input v-model="saveScope" type="radio" value="filtered" />
              <span>Aktuell gefilterter Ausschnitt ({{ visibleNodes.length - externalVisibleCount }} Applikationen)</span>
            </label>
            <label class="if-radio">
              <input v-model="saveScope" type="radio" value="all" />
              <span>Gesamter Workspace</span>
            </label>
          </fieldset>

          <label class="if-check">
            <input v-model="saveIncludeIntermediates" type="checkbox" />
            <span>Schnittstellen, Services &amp; Datenobjekte als eigene Knoten mit einzeichnen</span>
          </label>

          <p class="if-modal-note">
            Es werden ausschliesslich bestehende Elemente und Beziehungen in einer neuen ArchiMate-View platziert; es entstehen keine neuen semantischen Elemente. Bei rein CRUD-abgeleiteten Kopplungen werden die zugehörigen Datenobjekte automatisch platziert.
          </p>

          <p v-if="externalVisibleCount > 0" class="if-modal-warn">
            Hinweis: {{ externalVisibleCount }} Applikation(en) aus verknüpften Workspaces werden beim Speichern ausgelassen, da eine View nur Elemente des eigenen Workspace darstellen kann.
          </p>

          <div v-if="saveViewError" class="if-modal-err">{{ saveViewError }}</div>

          <div class="if-modal-foot">
            <button type="button" class="btn btn-secondary btn-sm" @click="showSaveModal = false">Abbrechen</button>
            <button type="submit" class="btn btn-primary btn-sm" :disabled="savingView || !saveViewName.trim() || !saveTargetPackageId">
              {{ savingView ? 'Speichert …' : 'View anlegen' }}
            </button>
          </div>
        </form>
      </div>
    </div>
  </div>
</template>

<style scoped>
.if-root {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
  background: var(--bg-app);
}

.if-controls {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 8px 12px;
  padding: 8px 20px;
  border-bottom: 1px solid var(--border);
  background: var(--bg-surface);
}

.if-group {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 6px;
}

.if-group-label {
  font-size: 11.5px;
  font-weight: 600;
  color: var(--text-tertiary);
}

.if-pill {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  padding: 4px 9px;
  border: 1px solid var(--border);
  border-radius: 999px;
  background: var(--bg-elevated);
  color: var(--text-secondary);
  font-size: 11.5px;
  font-weight: 500;
  cursor: pointer;
}

.if-pill.active {
  background: var(--accent-soft);
  border-color: var(--accent);
  color: var(--accent);
  font-weight: 600;
}

.if-actions-right {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-left: auto;
}

.if-layout-group {
  display: inline-flex;
  border: 1px solid var(--border);
  border-radius: 7px;
  background: var(--bg-elevated);
  padding: 2px;
  gap: 2px;
}

.if-layout-btn {
  border: none;
  background: transparent;
  padding: 4px 8px;
  border-radius: 5px;
  font-size: 11.5px;
  font-weight: 500;
  color: var(--text-secondary);
  cursor: pointer;
}

.if-layout-btn.active {
  background: var(--accent);
  color: #fff;
}

.if-popover-wrap {
  position: relative;
}

.if-icon-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 28px;
  height: 28px;
  border: 1px solid var(--border);
  border-radius: 7px;
  background: var(--bg-elevated);
  color: var(--text-secondary);
  cursor: pointer;
}

.if-popover {
  position: absolute;
  top: 34px;
  right: 0;
  z-index: 30;
  width: 240px;
  padding: 12px;
  border: 1px solid var(--border);
  border-radius: 10px;
  background: var(--bg-elevated);
  box-shadow: var(--shadow-lg, 0 12px 28px rgba(15, 23, 42, 0.14));
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.if-popover-title {
  font-size: 12px;
  font-weight: 700;
  color: var(--text-primary);
}

.if-popover-field {
  display: flex;
  flex-direction: column;
  gap: 4px;
  font-size: 11.5px;
  color: var(--text-secondary);
}

.if-popover-foot {
  display: flex;
  justify-content: space-between;
  gap: 8px;
}

.if-scale-banner,
.if-focus-banner {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 10px;
  padding: 7px 20px;
  font-size: 12px;
  border-bottom: 1px solid var(--border);
}

.if-scale-banner {
  background: #fffbeb;
  color: #78350f;
}

.if-focus-banner {
  background: var(--accent-soft);
  color: var(--text-primary);
}

.if-hop-switch {
  display: inline-flex;
  border: 1px solid var(--border);
  border-radius: 6px;
  overflow: hidden;
}

.if-hop-btn {
  border: none;
  background: var(--bg-elevated);
  padding: 2px 8px;
  font-size: 11.5px;
  color: var(--text-secondary);
  cursor: pointer;
}

.if-hop-btn.active {
  background: var(--accent);
  color: #fff;
  font-weight: 600;
}

.if-kpi-bar {
  display: flex;
  align-items: stretch;
  flex-wrap: wrap;
  gap: 10px;
  padding: 10px 20px;
  border-bottom: 1px solid var(--border);
  background: var(--bg-elevated);
}

.if-kpi-tile {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 7px 12px;
  border: 1px solid var(--border);
  border-radius: 9px;
  background: var(--bg-surface);
  text-align: left;
  cursor: pointer;
}

.if-kpi-tile.static {
  cursor: default;
}

.if-kpi-tile.active {
  border-color: var(--accent);
  background: var(--accent-soft);
}

.kpi-ico {
  color: var(--accent);
  flex-shrink: 0;
}
.kpi-ico.warn {
  color: #b45309;
}
.kpi-ico.danger {
  color: #b91c1c;
}
.kpi-ico.ok {
  color: #0f766e;
}

.kpi-val {
  font-size: 12.5px;
  font-weight: 700;
  color: var(--text-primary);
}

.kpi-sub {
  font-size: 11px;
  color: var(--text-tertiary);
}

.if-drawer-toggle {
  margin-left: auto;
  display: inline-flex;
  align-items: center;
  gap: 6px;
  padding: 7px 12px;
  border: 1px solid var(--border);
  border-radius: 9px;
  background: var(--bg-surface);
  color: var(--text-primary);
  font-size: 12px;
  font-weight: 600;
  cursor: pointer;
}

.if-main {
  display: flex;
  flex: 1;
  min-height: 460px;
  overflow: hidden;
}

.if-canvas-col {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-width: 0;
  min-height: 0;
}

.if-svg-wrap {
  position: relative;
  flex: 1;
  min-height: 400px;
  background: radial-gradient(circle, rgba(148, 163, 184, 0.16) 1px, transparent 1px) 0 0 / 20px 20px;
  overflow: hidden;
  cursor: grab;
  user-select: none;
}

.if-svg-wrap.panning {
  cursor: grabbing;
}

.if-svg {
  width: 100%;
  height: 100%;
  display: block;
}

.if-layout-badge {
  position: absolute;
  top: 12px;
  left: 12px;
  z-index: 5;
  padding: 4px 10px;
  border-radius: 999px;
  background: var(--bg-elevated);
  border: 1px solid var(--border);
  font-size: 11.5px;
  color: var(--text-secondary);
}

.if-edge-group {
  cursor: pointer;
  transition: opacity 0.15s ease;
}

.if-edge-group.dimmed,
.if-node-group.dimmed {
  opacity: 0.28;
}

.if-edge-label-wrap {
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 4px;
  pointer-events: none;
}

.if-edge-bolt {
  display: inline-flex;
  align-items: center;
  padding: 1px 5px;
  border-radius: 999px;
  font-size: 10px;
  font-weight: 700;
  border: 1px solid;
}

.if-edge-bolt.warn {
  background: #fffbeb;
  border-color: #b45309;
  color: #92400e;
}

.if-edge-bolt.err {
  background: #fef2f2;
  border-color: #b91c1c;
  color: #991b1b;
}

.if-obj-chip {
  display: inline-flex;
  align-items: center;
  gap: 3px;
  max-width: 110px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  padding: 2px 7px;
  border-radius: 999px;
  background: #ffffff;
  border: 1px solid #cbd5e1;
  color: #1e293b;
  font-size: 10px;
  font-weight: 600;
  box-shadow: 0 1px 2px rgba(15, 23, 42, 0.08);
}

.if-obj-chip.sensitive {
  border-color: #b45309;
  background: #fffbeb;
  color: #78350f;
}

.if-obj-more {
  padding: 2px 6px;
  border-radius: 999px;
  background: #e2e8f0;
  color: #334155;
  font-size: 10px;
  font-weight: 700;
}

.if-node-group {
  cursor: pointer;
  transition: opacity 0.15s ease;
}

.if-node-card {
  width: 100%;
  height: 100%;
  box-sizing: border-box;
  border-radius: 10px;
  border: 1.5px solid #cbd5e1;
  background: #ffffff;
  padding: 8px 10px;
  display: flex;
  flex-direction: column;
  justify-content: space-between;
  box-shadow: 0 2px 6px rgba(15, 23, 42, 0.06);
}

.if-node-card.hub-hiddenhub.sev-warning {
  background: #fffbeb;
  border: 2px dashed #b45309;
  outline: 2px dashed rgba(180, 83, 9, 0.45);
  outline-offset: 2px;
}

.if-node-card.hub-hiddenhub.sev-error {
  background: #fef2f2;
  border: 2px dashed #b91c1c;
  outline: 2px dashed rgba(185, 28, 28, 0.45);
  outline-offset: 2px;
}

.if-node-card.hub-declaredhub {
  background: #eef2ff;
  border: 2px solid #4338ca;
}

.if-node-card.external {
  border-style: dashed;
}

.if-node-card.selected {
  box-shadow: 0 0 0 2px var(--accent), 0 4px 12px rgba(15, 23, 42, 0.14);
}

.if-node-card.focused {
  box-shadow: 0 0 0 3px #0f766e, 0 4px 12px rgba(15, 23, 42, 0.18);
}

.if-node-head {
  display: flex;
  align-items: center;
  gap: 5px;
  min-width: 0;
}

.if-node-title {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  font-size: 12px;
  font-weight: 700;
  color: #0f172a;
}

.node-ico {
  flex-shrink: 0;
}
.node-ico.hub-warn {
  color: #b45309;
}
.node-ico.hub-plat {
  color: #4338ca;
}
.node-ico.retiring {
  color: #b91c1c;
}

.if-node-sub {
  font-size: 10.5px;
  color: #475569;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.if-ext-badge {
  display: inline-block;
  padding: 1px 6px;
  border-radius: 4px;
  background: #e2e8f0;
  color: #334155;
  font-size: 10px;
  font-weight: 600;
}

.if-node-foot {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
}

.if-partners {
  font-size: 10.5px;
  font-weight: 600;
  color: #475569;
}

.if-hub-badge {
  padding: 1px 6px;
  border-radius: 4px;
  font-size: 9.5px;
  font-weight: 700;
}

.if-hub-badge.warn {
  background: #fef3c7;
  color: #92400e;
}
.if-hub-badge.err {
  background: #fee2e2;
  color: #991b1b;
}
.if-hub-badge.plat {
  background: #e0e7ff;
  color: #3730a3;
}
.if-hub-badge.info {
  background: #f1f5f9;
  color: #334155;
}

.if-zoom-controls {
  position: absolute;
  left: 14px;
  bottom: 44px;
  display: flex;
  align-items: center;
  gap: 4px;
  padding: 4px;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--bg-elevated);
  box-shadow: var(--shadow-sm);
}

.if-zoom-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 26px;
  height: 26px;
  border: none;
  border-radius: 6px;
  background: transparent;
  color: var(--text-secondary);
  cursor: pointer;
}

.if-zoom-btn:hover,
.if-zoom-btn.active {
  background: var(--accent-soft);
  color: var(--accent);
}

.if-zoom-pct {
  font-size: 11px;
  font-weight: 600;
  color: var(--text-secondary);
  padding: 0 4px;
}

.if-minimap {
  position: absolute;
  right: 14px;
  bottom: 44px;
  width: 148px;
  height: 92px;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: rgba(255, 255, 255, 0.92);
  box-shadow: var(--shadow-sm);
  pointer-events: none;
}

.if-legend {
  position: absolute;
  left: 14px;
  bottom: 10px;
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 12px;
  padding: 4px 10px;
  border: 1px solid var(--border);
  border-radius: 7px;
  background: rgba(255, 255, 255, 0.92);
  font-size: 11px;
  color: #334155;
}

.if-legend > span {
  display: inline-flex;
  align-items: center;
  gap: 5px;
}

.leg-line {
  width: 16px;
  height: 0;
  border-top: 2.5px solid;
}
.leg-line.teal {
  border-color: #0f766e;
}
.leg-line.warn {
  border-color: #b45309;
}
.leg-line.dashed {
  border-color: #64748b;
  border-top-style: dashed;
}

.leg-box {
  width: 12px;
  height: 12px;
  border-radius: 3px;
}
.leg-box.hub {
  background: #fffbeb;
  border: 1.5px dashed #b45309;
}
.leg-box.plat {
  background: #eef2ff;
  border: 1.5px solid #4338ca;
}

.if-detail-card {
  border-top: 1px solid var(--border);
  background: var(--bg-elevated);
  padding: 12px 18px;
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.if-detail-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 8px;
}

.if-detail-title {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px;
  font-size: 13px;
}

.if-link-btn {
  border: none;
  background: transparent;
  padding: 0;
  font: inherit;
  font-weight: 700;
  color: var(--accent);
  cursor: pointer;
}

.if-link-btn:hover {
  text-decoration: underline;
}

.if-coupling-pill,
.if-risk-pill {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  padding: 2px 8px;
  border-radius: 999px;
  font-size: 11px;
  font-weight: 600;
}

.if-coupling-pill {
  background: var(--bg-surface);
  border: 1px solid var(--border);
  color: var(--text-secondary);
}

.if-risk-pill.warn {
  background: #fffbeb;
  color: #92400e;
  border: 1px solid #f59e0b;
}

.if-risk-pill.err {
  background: #fef2f2;
  color: #991b1b;
  border: 1px solid #ef4444;
}

.if-detail-actions {
  display: flex;
  align-items: center;
  gap: 6px;
}

.if-detail-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(220px, 1fr));
  gap: 12px;
}

.if-detail-label {
  font-size: 11px;
  font-weight: 600;
  color: var(--text-tertiary);
  margin-bottom: 4px;
}

.if-chip-row {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}

.if-meta-chip {
  padding: 2px 8px;
  border-radius: 6px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  font-size: 11.5px;
  color: var(--text-secondary);
}

.if-meta-chip.med {
  border-color: #0f766e;
  color: #0f766e;
}

.if-obj-link-chip {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  padding: 3px 8px;
  border-radius: 6px;
  border: 1px solid var(--border);
  background: var(--bg-surface);
  color: var(--text-primary);
  font-size: 11.5px;
  font-weight: 500;
  cursor: pointer;
}

.if-obj-link-chip:hover {
  border-color: var(--accent);
}

.if-obj-lvl {
  font-size: 10px;
  font-weight: 700;
  color: var(--accent);
}

.if-obj-sub {
  font-size: 10.5px;
  color: var(--text-tertiary);
}

.if-risk-chip {
  padding: 2px 8px;
  border-radius: 6px;
  background: #fef2f2;
  border: 1px solid #fecaca;
  color: #991b1b;
  font-size: 11px;
}

.if-muted {
  font-size: 11.5px;
  color: var(--text-tertiary);
}

.warn-ico {
  color: #b45309;
}

.if-findings-drawer {
  width: 310px;
  flex-shrink: 0;
  border-left: 1px solid var(--border);
  background: var(--bg-elevated);
  display: flex;
  flex-direction: column;
  min-height: 0;
}

.if-drawer-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 10px 14px;
  border-bottom: 1px solid var(--border);
  font-size: 12.5px;
  font-weight: 700;
  color: var(--text-primary);
}

.if-drawer-empty {
  padding: 24px 16px;
  font-size: 12px;
  color: var(--text-tertiary);
  text-align: center;
}

.if-findings-list {
  flex: 1;
  overflow-y: auto;
  padding: 10px;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.if-finding-card {
  padding: 10px;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--bg-surface);
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.if-finding-card.sev-error {
  border-left: 3px solid #b91c1c;
}
.if-finding-card.sev-warning {
  border-left: 3px solid #b45309;
}
.if-finding-card.sev-info {
  border-left: 3px solid #0369a1;
}

.if-finding-head {
  display: flex;
  align-items: center;
  gap: 6px;
}

.sev-ico.err {
  color: #b91c1c;
}
.sev-ico.warn {
  color: #b45309;
}
.sev-ico.info {
  color: #0369a1;
}

.if-finding-title {
  font-size: 12px;
  font-weight: 700;
  color: var(--text-primary);
}

.if-finding-msg {
  margin: 0;
  font-size: 11.5px;
  color: var(--text-secondary);
}

.if-finding-rec {
  margin: 0;
  font-size: 11px;
  color: var(--text-tertiary);
}

.if-finding-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}

.if-empty {
  flex: 1;
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 40px 20px;
  font-size: 13px;
  color: var(--text-secondary);
  text-align: center;
}

.if-err {
  color: #b91c1c;
}

.if-modal-backdrop {
  position: fixed;
  inset: 0;
  z-index: 60;
  background: rgba(15, 23, 42, 0.45);
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 16px;
}

.if-modal {
  width: 100%;
  max-width: 480px;
  border-radius: 12px;
  border: 1px solid var(--border);
  background: var(--bg-elevated);
  box-shadow: 0 20px 44px rgba(15, 23, 42, 0.22);
  overflow: hidden;
}

.if-modal-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 14px 18px;
  border-bottom: 1px solid var(--border);
}

.if-modal-head h3 {
  margin: 0;
  font-size: 14.5px;
  font-weight: 700;
}

.if-modal-body {
  padding: 16px 18px;
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.if-field {
  display: flex;
  flex-direction: column;
  gap: 5px;
  font-size: 12px;
  font-weight: 600;
  color: var(--text-secondary);
}

.if-input {
  padding: 7px 10px;
  border: 1px solid var(--border);
  border-radius: 7px;
  background: var(--bg-surface);
  color: var(--text-primary);
  font-size: 12.5px;
}

.if-fieldset {
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 8px 12px;
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.if-fieldset legend {
  font-size: 11.5px;
  font-weight: 600;
  color: var(--text-secondary);
  padding: 0 4px;
}

.if-radio,
.if-check {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: 12px;
  color: var(--text-primary);
}

.if-modal-note {
  margin: 0;
  font-size: 11.5px;
  color: var(--text-tertiary);
}

.if-modal-warn {
  margin: 0;
  padding: 8px 10px;
  border-radius: 7px;
  background: #fffbeb;
  color: #92400e;
  font-size: 11.5px;
}

.if-modal-err {
  padding: 8px 10px;
  border-radius: 7px;
  background: #fef2f2;
  color: #991b1b;
  font-size: 12px;
}

.if-modal-foot {
  display: flex;
  justify-content: flex-end;
  gap: 8px;
  margin-top: 4px;
}
</style>
