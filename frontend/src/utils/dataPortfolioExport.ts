import type {
  CrudCellDto,
  DataObjectPortfolioItemDto,
  InformationFlowEdgeDto,
  InformationFlowNodeDto,
  InformationFlowSummaryDto,
} from '@/types/models'
import {
  buildCrudLookup,
  cellKey,
  crudCellText,
  dataHeatLegend,
  dataHeatTone,
  isWriterCell,
  type DataHeatTone,
} from '@/utils/dataPortfolio'
import type { DataHeatOverlay } from '@/utils/portfolioFilters'
import {
  PDF_PAGE_A3_LANDSCAPE,
  PDF_PAGE_A4_LANDSCAPE,
  buildSinglePageLandscapePdf,
  dataUrlToUint8Array,
  sanitizeFileName,
  triggerDownload,
} from '@/utils/portfolioExport'

const FONT = "'Inter', -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif"
/** Path of the Lucide "zap" icon (24 × 24 viewBox), marks fragile point-to-point couplings. */
const LUCIDE_ZAP_PATH =
  'M4 14a1 1 0 0 1-.78-1.63l9.9-10.2a.5.5 0 0 1 .86.46l-1.92 6.02A1 1 0 0 0 13 10h7a1 1 0 0 1 .78 1.63l-9.9 10.2a.5.5 0 0 1-.86-.46l1.92-6.02A1 1 0 0 0 11 14z'
const BOLT_ICON_SIZE = 10

function truncate(ctx: CanvasRenderingContext2D, text: string, maxWidth: number): string {
  if (ctx.measureText(text).width <= maxWidth) return text
  let end = text.length
  while (end > 1 && ctx.measureText(text.slice(0, end) + '…').width > maxWidth) end--
  return text.slice(0, end) + '…'
}

function roundRect(ctx: CanvasRenderingContext2D, x: number, y: number, w: number, h: number, r: number) {
  ctx.beginPath()
  ctx.moveTo(x + r, y)
  ctx.arcTo(x + w, y, x + w, y + h, r)
  ctx.arcTo(x + w, y + h, x, y + h, r)
  ctx.arcTo(x, y + h, x, y, r)
  ctx.arcTo(x, y, x + w, y, r)
  ctx.closePath()
}

function newCanvas(width: number, height: number) {
  const scale = 2
  const canvas = document.createElement('canvas')
  canvas.width = width * scale
  canvas.height = height * scale
  const ctx = canvas.getContext('2d')!
  ctx.scale(scale, scale)
  ctx.fillStyle = '#ffffff'
  ctx.fillRect(0, 0, width, height)
  return { canvas, ctx }
}

function drawHeader(ctx: CanvasRenderingContext2D, width: number, title: string, meta: string) {
  const headerH = 62
  ctx.fillStyle = '#f8fafc'
  ctx.fillRect(0, 0, width, headerH)
  ctx.strokeStyle = '#e2e8f0'
  ctx.beginPath()
  ctx.moveTo(0, headerH - 0.5)
  ctx.lineTo(width, headerH - 0.5)
  ctx.stroke()
  ctx.textBaseline = 'middle'
  ctx.fillStyle = '#0f172a'
  ctx.font = `700 17px ${FONT}`
  ctx.fillText(title, 24, 22)
  ctx.fillStyle = '#475569'
  ctx.font = `500 11.5px ${FONT}`
  ctx.fillText(meta, 24, 43)
  const dateStr = new Date().toLocaleDateString('de-CH', { year: 'numeric', month: '2-digit', day: '2-digit' })
  ctx.textAlign = 'right'
  ctx.fillText(`Exportiert am ${dateStr}`, width - 24, 22)
  ctx.textAlign = 'left'
  return headerH
}

async function finish(canvas: HTMLCanvasElement, format: 'png' | 'pdf', base: string, wide: boolean): Promise<string> {
  if (format === 'png') {
    const blob = await new Promise<Blob>((resolve, reject) =>
      canvas.toBlob((res) => (res ? resolve(res) : reject(new Error('PNG-Export fehlgeschlagen.'))), 'image/png'),
    )
    const file = `${base}.png`
    triggerDownload(blob, file)
    return file
  }
  const jpegBytes = dataUrlToUint8Array(canvas.toDataURL('image/jpeg', 0.92))
  const pdf = buildSinglePageLandscapePdf(jpegBytes, canvas.width, canvas.height, wide ? PDF_PAGE_A3_LANDSCAPE : PDF_PAGE_A4_LANDSCAPE)
  const file = `${base}.pdf`
  triggerDownload(pdf, file)
  return file
}

function drawLegend(ctx: CanvasRenderingContext2D, legend: readonly DataHeatTone[], x: number, y: number) {
  ctx.font = `600 10.5px ${FONT}`
  let cx = x
  for (const entry of legend) {
    ctx.fillStyle = entry.bg
    ctx.fillRect(cx, y - 6, 12, 12)
    ctx.strokeStyle = entry.fg
    ctx.strokeRect(cx + 0.5, y - 5.5, 11, 11)
    ctx.fillStyle = '#334155'
    ctx.fillText(entry.label, cx + 17, y)
    cx += 17 + ctx.measureText(entry.label).width + 16
  }
}

export interface DataLandscapeExportOptions {
  format: 'png' | 'pdf'
  projectName: string
  overlay: DataHeatOverlay
  overlayLabel: string
  items: readonly DataObjectPortfolioItemDto[]
}

/** Landscape heatmap: tiles of the objects grouped by package, coloured by the chosen overlay. */
export async function exportDataLandscape(options: DataLandscapeExportOptions): Promise<string> {
  const groups = new Map<string, DataObjectPortfolioItemDto[]>()
  for (const item of options.items) {
    const key = item.packagePath || 'Ohne Package'
    const list = groups.get(key) ?? []
    list.push(item)
    groups.set(key, list)
  }
  const ordered = [...groups.entries()].sort(([a], [b]) => a.localeCompare(b, 'de'))

  const width = 1280
  const padding = 24
  const cols = 5
  const gap = 10
  const tileW = (width - padding * 2 - (cols - 1) * gap) / cols
  const tileH = 54
  const sectionHeadH = 28

  let height = 62 + padding + 28
  for (const [, list] of ordered) {
    height += sectionHeadH + Math.ceil(list.length / cols) * (tileH + gap) + 10
  }
  height = Math.max(360, height + padding)

  const { canvas, ctx } = newCanvas(width, height)
  drawHeader(
    ctx,
    width,
    `Datenlandkarte – ${options.projectName}`,
    `Ansicht: ${options.overlayLabel} · ${options.items.length} Objekte`,
  )
  drawLegend(ctx, dataHeatLegend(options.overlay), padding, 62 + 20)

  let y = 62 + 28 + padding / 2
  for (const [path, list] of ordered) {
    ctx.fillStyle = '#0f172a'
    ctx.font = `700 12px ${FONT}`
    ctx.textBaseline = 'middle'
    ctx.fillText(truncate(ctx, path, width - padding * 2), padding, y + sectionHeadH / 2 - 4)
    y += sectionHeadH
    list
      .slice()
      .sort((a, b) => a.title.localeCompare(b.title, 'de'))
      .forEach((item, i) => {
        const col = i % cols
        const row = Math.floor(i / cols)
        const x = padding + col * (tileW + gap)
        const ty = y + row * (tileH + gap)
        const tone = dataHeatTone(item, options.overlay)
        roundRect(ctx, x, ty, tileW, tileH, 8)
        ctx.fillStyle = tone.bg
        ctx.fill()
        ctx.strokeStyle = tone.fg
        ctx.globalAlpha = 0.35
        ctx.stroke()
        ctx.globalAlpha = 1
        ctx.fillStyle = '#0f172a'
        ctx.font = `600 12px ${FONT}`
        ctx.fillText(truncate(ctx, item.title, tileW - 16), x + 8, ty + 18)
        ctx.fillStyle = tone.fg
        ctx.font = `500 10.5px ${FONT}`
        ctx.fillText(truncate(ctx, tone.label, tileW - 16), x + 8, ty + 36)
      })
    y += Math.ceil(list.length / cols) * (tileH + gap) + 10
  }

  const base = `${sanitizeFileName(options.projectName)}-datenlandkarte`
  return finish(canvas, options.format, base, false)
}

export interface CrudMatrixExportOptions {
  format: 'png' | 'pdf'
  projectName: string
  axisLabel: string
  rows: ReadonlyArray<Pick<DataObjectPortfolioItemDto, 'elementId' | 'title'>>
  columns: ReadonlyArray<{ elementId: string; title: string; isRetiring?: boolean }>
  cells: readonly CrudCellDto[]
}

/** CRUD matrix: objects as rows, accessors as columns, flags in the cells (`*` = system of record). */
export async function exportCrudMatrix(options: CrudMatrixExportOptions): Promise<string> {
  const lookup = buildCrudLookup(options.cells)
  const rowLabelW = 240
  const headH = 130
  const cellW = 44
  const cellH = 28
  const padding = 24
  const width = Math.max(900, padding * 2 + rowLabelW + options.columns.length * cellW)
  const height = 62 + 20 + headH + options.rows.length * cellH + padding + 30

  const { canvas, ctx } = newCanvas(width, height)
  drawHeader(
    ctx,
    width,
    `CRUD-Matrix – ${options.projectName}`,
    `Achse: ${options.axisLabel} · ${options.rows.length} Objekte × ${options.columns.length} Spalten · * = führende Quelle`,
  )

  const top = 62 + 20
  ctx.textBaseline = 'middle'
  options.columns.forEach((col, i) => {
    const x = padding + rowLabelW + i * cellW + cellW / 2
    ctx.save()
    ctx.translate(x, top + headH - 6)
    ctx.rotate(-Math.PI / 3)
    ctx.fillStyle = col.isRetiring ? '#8f2622' : '#334155'
    ctx.font = `600 10.5px ${FONT}`
    ctx.fillText(truncate(ctx, col.title, headH * 1.1), 0, 0)
    ctx.restore()
  })

  options.rows.forEach((row, r) => {
    const y = top + headH + r * cellH
    if (r % 2 === 0) {
      ctx.fillStyle = '#f8fafc'
      ctx.fillRect(padding, y, rowLabelW + options.columns.length * cellW, cellH)
    }
    ctx.fillStyle = '#0f172a'
    ctx.font = `600 11.5px ${FONT}`
    ctx.fillText(truncate(ctx, row.title, rowLabelW - 12), padding + 6, y + cellH / 2)
    options.columns.forEach((col, c) => {
      const cell = lookup.get(cellKey(row.elementId, col.elementId))
      if (!cell) return
      const x = padding + rowLabelW + c * cellW
      ctx.fillStyle = isWriterCell(cell) ? '#fff3db' : '#e3effa'
      roundRect(ctx, x + 4, y + 4, cellW - 8, cellH - 8, 5)
      ctx.fill()
      ctx.fillStyle = '#0f172a'
      ctx.font = `700 11px ${FONT}`
      ctx.textAlign = 'center'
      ctx.fillText(crudCellText(cell) + (cell.isSystemOfRecord ? '*' : ''), x + cellW / 2, y + cellH / 2)
      ctx.textAlign = 'left'
    })
  })

  const base = `${sanitizeFileName(options.projectName)}-crud-matrix`
  return finish(canvas, options.format, base, width > 1100)
}

export interface InformationFlowLayoutBox {
  x: number
  y: number
  width: number
  height: number
}

export interface InformationFlowExportOptions {
  format: 'png' | 'pdf'
  projectName: string
  layoutLabel: string
  filterLabel: string
  nodes: readonly InformationFlowNodeDto[]
  edges: readonly InformationFlowEdgeDto[]
  summary: InformationFlowSummaryDto
  positions: ReadonlyMap<string, InformationFlowLayoutBox>
}

function edgeEndpoints(
  src: InformationFlowLayoutBox,
  tgt: InformationFlowLayoutBox,
  offsetSign: number,
): { sx: number; sy: number; tx: number; ty: number; mx: number; my: number } {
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

  const intersect = (box: InformationFlowLayoutBox, dirX: number, dirY: number) => {
    const cx = box.x + box.width / 2
    const cy = box.y + box.height / 2
    const hw = box.width / 2
    const hh = box.height / 2
    const txScale = Math.abs(dirX) > 1e-6 ? hw / Math.abs(dirX) : Number.POSITIVE_INFINITY
    const tyScale = Math.abs(dirY) > 1e-6 ? hh / Math.abs(dirY) : Number.POSITIVE_INFINITY
    const t = Math.min(txScale, tyScale)
    return { x: cx + dirX * t, y: cy + dirY * t }
  }

  const start = intersect(src, ux, uy)
  const end = intersect(tgt, -ux, -uy)
  const sx = start.x + px * shift
  const sy = start.y + py * shift
  const tx = end.x + px * shift
  const ty = end.y + py * shift
  const mx = (sx + tx) / 2 + px * shift * 0.75
  const my = (sy + ty) / 2 + py * shift * 0.75
  return { sx, sy, tx, ty, mx, my }
}

/** Information flow graph export (PNG & single-page landscape PDF with legend and KPI footer). */
export async function exportInformationFlow(options: InformationFlowExportOptions): Promise<string> {
  const padding = 32
  const headerH = 62
  const footerH = 68

  let minX = Number.POSITIVE_INFINITY
  let minY = Number.POSITIVE_INFINITY
  let maxX = Number.NEGATIVE_INFINITY
  let maxY = Number.NEGATIVE_INFINITY

  for (const node of options.nodes) {
    const box = options.positions.get(node.elementId)
    if (!box) continue
    minX = Math.min(minX, box.x)
    minY = Math.min(minY, box.y)
    maxX = Math.max(maxX, box.x + box.width)
    maxY = Math.max(maxY, box.y + box.height)
  }

  if (!Number.isFinite(minX)) {
    minX = 0
    minY = 0
    maxX = 800
    maxY = 360
  }

  const graphW = Math.max(820, maxX - minX + padding * 2)
  const graphH = Math.max(380, maxY - minY + padding * 2)
  const width = Math.max(1060, Math.ceil(graphW))
  const height = Math.ceil(headerH + graphH + footerH)

  const offsetX = padding - minX + (width - graphW) / 2
  const offsetY = headerH + padding - minY

  const shifted = new Map<string, InformationFlowLayoutBox>()
  for (const node of options.nodes) {
    const box = options.positions.get(node.elementId)
    if (!box) continue
    shifted.set(node.elementId, {
      x: box.x + offsetX,
      y: box.y + offsetY,
      width: box.width,
      height: box.height,
    })
  }

  const { canvas, ctx } = newCanvas(width, height)
  drawHeader(
    ctx,
    width,
    `Informationsfluss – ${options.projectName}`,
    `Layout: ${options.layoutLabel}${options.filterLabel ? ` · Filter: ${options.filterLabel}` : ''} · ${options.nodes.length} Applikationen · ${options.edges.length} Flüsse`,
  )

  const edgePairs = new Set(options.edges.map((e) => `${e.sourceElementId}->${e.targetElementId}`))

  // Draw edges first
  for (const edge of options.edges) {
    const src = shifted.get(edge.sourceElementId)
    const tgt = shifted.get(edge.targetElementId)
    if (!src || !tgt) continue

    const hasReverse = edgePairs.has(`${edge.targetElementId}->${edge.sourceElementId}`)
    const offsetSign = hasReverse ? (edge.sourceElementId < edge.targetElementId ? 1 : -1) : 0
    const { sx, sy, tx, ty, mx, my } = edgeEndpoints(src, tgt, offsetSign)

    const isError = edge.isFragileP2p && edge.p2pSeverity === 'Error'
    const isWarn = edge.isFragileP2p && edge.p2pSeverity === 'Warning'
    const isDecoupled =
      edge.couplingType === 'ViaPlatform' ||
      edge.couplingType === 'ViaService' ||
      edge.couplingType === 'ViaInterface'

    const stroke = isError ? '#b91c1c' : isWarn ? '#b45309' : isDecoupled ? '#0f766e' : '#64748b'
    ctx.save()
    ctx.strokeStyle = stroke
    ctx.lineWidth = edge.isFragileP2p ? 2.2 : 1.7
    if (edge.couplingType === 'DerivedFromCrud') {
      ctx.setLineDash([6, 4])
    }
    ctx.beginPath()
    ctx.moveTo(sx, sy)
    ctx.quadraticCurveTo(mx, my, tx, ty)
    ctx.stroke()
    ctx.setLineDash([])

    // Arrowhead
    const angle = Math.atan2(ty - my, tx - mx)
    const headLen = 8
    ctx.fillStyle = stroke
    ctx.beginPath()
    ctx.moveTo(tx, ty)
    ctx.lineTo(tx - headLen * Math.cos(angle - Math.PI / 6), ty - headLen * Math.sin(angle - Math.PI / 6))
    ctx.lineTo(tx - headLen * Math.cos(angle + Math.PI / 6), ty - headLen * Math.sin(angle + Math.PI / 6))
    ctx.closePath()
    ctx.fill()

    // Edge label (up to 2 object chips + +N + fragile bolt)
    const lx = (sx + 2 * mx + tx) / 4
    const ly = (sy + 2 * my + ty) / 4
    const chipNames = edge.exchangedObjects.slice(0, 2).map((o) => truncate(ctx, o.title, 110))
    const extraCount = Math.max(0, edge.exchangedObjects.length - 2)
    const parts: string[] = []
    if (chipNames.length > 0) parts.push(chipNames.join(', '))
    if (extraCount > 0) parts.push(`+${extraCount}`)
    const label = parts.join(' ')
    const showBolt = edge.isFragileP2p && typeof Path2D !== 'undefined'
    if (showBolt || label) {
      ctx.font = `600 10px ${FONT}`
      const tw = label ? ctx.measureText(label).width : 0
      const iconW = showBolt ? BOLT_ICON_SIZE : 0
      const gap = showBolt && label ? 4 : 0
      const contentW = iconW + gap + tw
      const pw = contentW + 12
      const ph = 18
      roundRect(ctx, lx - pw / 2, ly - ph / 2, pw, ph, 9)
      ctx.fillStyle = isError ? '#fef2f2' : isWarn ? '#fffbeb' : '#ffffff'
      ctx.fill()
      ctx.strokeStyle = stroke
      ctx.lineWidth = 1
      ctx.stroke()
      const textColor = isError ? '#991b1b' : isWarn ? '#92400e' : '#1e293b'
      const startX = lx - contentW / 2
      if (showBolt) {
        // Same Lucide "zap" icon as in the app, drawn as a vector path instead of an emoji glyph.
        ctx.save()
        ctx.translate(startX, ly - BOLT_ICON_SIZE / 2)
        ctx.scale(BOLT_ICON_SIZE / 24, BOLT_ICON_SIZE / 24)
        ctx.strokeStyle = textColor
        ctx.lineWidth = 2.4
        ctx.lineCap = 'round'
        ctx.lineJoin = 'round'
        ctx.stroke(new Path2D(LUCIDE_ZAP_PATH))
        ctx.restore()
      }
      if (label) {
        ctx.fillStyle = textColor
        ctx.textAlign = 'left'
        ctx.textBaseline = 'middle'
        ctx.fillText(label, startX + iconW + gap, ly)
      }
    }
    ctx.restore()
  }

  // Draw nodes
  for (const node of options.nodes) {
    const box = shifted.get(node.elementId)
    if (!box) continue

    const isHiddenHub = node.hubClassification === 'HiddenHub'
    const isHiddenErr = isHiddenHub && node.hubSeverity === 'Error'
    const isDeclaredHub = node.hubClassification === 'DeclaredHub'

    const bg = isHiddenErr
      ? '#fef2f2'
      : isHiddenHub
        ? '#fffbeb'
        : isDeclaredHub
          ? '#eef2ff'
          : '#ffffff'
    const border = isHiddenErr
      ? '#b91c1c'
      : isHiddenHub
        ? '#b45309'
        : isDeclaredHub
          ? '#4338ca'
          : '#cbd5e1'

    ctx.save()
    roundRect(ctx, box.x, box.y, box.width, box.height, 10)
    ctx.fillStyle = bg
    ctx.fill()
    ctx.strokeStyle = border
    ctx.lineWidth = isHiddenHub || isDeclaredHub ? 2 : 1.25
    if (isHiddenHub || node.isExternalWorkspace) {
      ctx.setLineDash([6, 3])
    }
    ctx.stroke()
    ctx.setLineDash([])

    if (isHiddenHub) {
      roundRect(ctx, box.x - 3, box.y - 3, box.width + 6, box.height + 6, 12)
      ctx.strokeStyle = border
      ctx.lineWidth = 1
      ctx.setLineDash([4, 3])
      ctx.stroke()
      ctx.setLineDash([])
    }

    ctx.textAlign = 'left'
    ctx.textBaseline = 'middle'
    ctx.fillStyle = '#0f172a'
    ctx.font = `700 12px ${FONT}`
    ctx.fillText(truncate(ctx, node.title, box.width - 20), box.x + 10, box.y + 20)

    const sub = node.isExternalWorkspace
      ? node.workspaceName
      : node.applicationCategory || node.lifecycleStatus || ''
    if (sub) {
      ctx.fillStyle = '#475569'
      ctx.font = `500 10px ${FONT}`
      ctx.fillText(truncate(ctx, sub, box.width - 20), box.x + 10, box.y + 37)
    }

    ctx.fillStyle = '#64748b'
    ctx.font = `600 10px ${FONT}`
    const partnerTxt = `↘ ${node.incomingFlowCount}  ↗ ${node.outgoingFlowCount}`
    ctx.fillText(partnerTxt, box.x + 10, box.y + box.height - 14)

    if (isHiddenHub || isDeclaredHub) {
      const badgeText = isHiddenHub ? 'Versteckter Hub' : 'Plattform'
      ctx.font = `700 9.5px ${FONT}`
      const bw = ctx.measureText(badgeText).width + 10
      const bx = box.x + box.width - bw - 8
      const by = box.y + box.height - 22
      roundRect(ctx, bx, by, bw, 16, 4)
      ctx.fillStyle = isHiddenErr ? '#fee2e2' : isHiddenHub ? '#fef3c7' : '#e0e7ff'
      ctx.fill()
      ctx.fillStyle = border
      ctx.textAlign = 'center'
      ctx.fillText(badgeText, bx + bw / 2, by + 8)
    }
    ctx.restore()
  }

  // Footer with legend and KPI summary
  const fy = height - footerH
  ctx.fillStyle = '#f8fafc'
  ctx.fillRect(0, fy, width, footerH)
  ctx.strokeStyle = '#e2e8f0'
  ctx.beginPath()
  ctx.moveTo(0, fy + 0.5)
  ctx.lineTo(width, fy + 0.5)
  ctx.stroke()

  ctx.textBaseline = 'middle'
  ctx.textAlign = 'left'
  ctx.font = `600 10.5px ${FONT}`
  const legendEntries: Array<{ label: string; color: string; dashed?: boolean }> = [
    { label: 'Entkoppelt (Plattform / Service / Interface)', color: '#0f766e' },
    { label: 'Direkt P2P / Fragil', color: '#b45309' },
    { label: 'CRUD-abgeleitet', color: '#64748b', dashed: true },
    { label: 'Versteckter Hub', color: '#b91c1c', dashed: true },
    { label: 'Plattform', color: '#4338ca' },
  ]
  let lx = 24
  const ly1 = fy + 21
  for (const entry of legendEntries) {
    ctx.strokeStyle = entry.color
    ctx.lineWidth = 2.5
    if (entry.dashed) ctx.setLineDash([4, 3])
    ctx.beginPath()
    ctx.moveTo(lx, ly1)
    ctx.lineTo(lx + 16, ly1)
    ctx.stroke()
    ctx.setLineDash([])
    ctx.fillStyle = '#334155'
    ctx.fillText(entry.label, lx + 22, ly1)
    lx += 22 + ctx.measureText(entry.label).width + 18
  }

  ctx.fillStyle = '#475569'
  ctx.font = `500 10.5px ${FONT}`
  const kpiLine = `Kennzahlen: ${options.summary.applicationCount} Applikationen · ${options.summary.edgeCount} Flüsse · ${options.summary.hiddenHubCount} versteckte Hubs · ${options.summary.fragileP2pCount} fragile P2P · Entkopplungsgrad ${options.summary.decouplingRatioPercent} %`
  ctx.fillText(kpiLine, 24, fy + 46)

  const base = `${sanitizeFileName(options.projectName)}-informationsfluss`
  return finish(canvas, options.format, base, options.nodes.length > 14 || width > 1350)
}
