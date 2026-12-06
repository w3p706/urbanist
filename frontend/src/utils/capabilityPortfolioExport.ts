import {
  CAPABILITY_DOMAIN_ROLE_LABELS,
  type CapabilityDomainRole,
  type CapabilityPortfolioItemDto,
} from '@/types/models'
import {
  buildLandscapeMatrixCellApps,
  resolveCapabilityHeatmapTone,
  type LandscapeMatrixColumn,
  type LandscapeMatrixStateMode,
} from '@/utils/capabilityPortfolio'
import type { CapabilityHeatmapOverlay, CapabilityMatrixAxis } from '@/utils/portfolioFilters'
import {
  PDF_PAGE_A3_LANDSCAPE,
  PDF_PAGE_A4_LANDSCAPE,
  buildSinglePageLandscapePdf,
  dataUrlToUint8Array,
  sanitizeFileName,
  triggerDownload,
} from '@/utils/portfolioExport'

const FONT = "'Inter', -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif"

function roundRectPath(ctx: CanvasRenderingContext2D, x: number, y: number, w: number, h: number, r: number) {
  ctx.beginPath()
  ctx.moveTo(x + r, y)
  ctx.lineTo(x + w - r, y)
  ctx.quadraticCurveTo(x + w, y, x + w, y + r)
  ctx.lineTo(x + w, y + h - r)
  ctx.quadraticCurveTo(x + w, y + h, x + w - r, y + h)
  ctx.lineTo(x + r, y + h)
  ctx.quadraticCurveTo(x, y + h, x, y + h - r)
  ctx.lineTo(x, y + r)
  ctx.quadraticCurveTo(x, y, x + r, y)
  ctx.closePath()
}

function truncateText(ctx: CanvasRenderingContext2D, text: string, maxWidth: number): string {
  if (ctx.measureText(text).width <= maxWidth) return text
  let end = text.length
  while (end > 1 && ctx.measureText(text.slice(0, end) + '…').width > maxWidth) end--
  return text.slice(0, end) + '…'
}

export interface CapabilityHeatmapExportOptions {
  format: 'png' | 'pdf'
  projectName: string
  overlayLabel: string
  overlay: CapabilityHeatmapOverlay
  plateauTitle: string | null
  plateauId: string | null
  coverageMode: 'current' | 'target'
  showL3: boolean
  currencyCode: string
  capabilities: readonly CapabilityPortfolioItemDto[]
}

export async function exportCapabilityHeatmap(options: CapabilityHeatmapExportOptions): Promise<string> {
  const bands: Array<{ role: CapabilityDomainRole | 'unassigned'; label: string }> = [
    { role: 'Strategic', label: CAPABILITY_DOMAIN_ROLE_LABELS.Strategic },
    { role: 'Core', label: CAPABILITY_DOMAIN_ROLE_LABELS.Core },
    { role: 'Supporting', label: CAPABILITY_DOMAIN_ROLE_LABELS.Supporting },
    { role: 'unassigned', label: 'Ohne Domänengruppe' },
  ]

  const l1s = options.capabilities.filter((c) => c.level === 1)
  const byParent = new Map<string, CapabilityPortfolioItemDto[]>()
  for (const c of options.capabilities) {
    if (!c.parentCapabilityId) continue
    const list = byParent.get(c.parentCapabilityId) ?? []
    list.push(c)
    byParent.set(c.parentCapabilityId, list)
  }

  const maxCost = options.capabilities.reduce((m, c) => Math.max(m, c.rollupAnnualCost ?? 0), 0)

  const bandLayouts = bands
    .map((band) => {
      const items = l1s.filter((c) =>
        band.role === 'unassigned' ? !c.effectiveDomainRole : c.effectiveDomainRole === band.role,
      )
      return { band, items }
    })
    .filter((b) => b.items.length > 0)

  const width = 1280
  const padding = 24
  const headerH = 68
  const cols = 3
  const colW = (width - padding * 2 - (cols - 1) * 14) / cols

  // Estimate height
  let totalHeight = headerH + padding
  const bandHeights: number[] = []
  for (const b of bandLayouts) {
    const rows = Math.max(1, Math.ceil(b.items.length / cols))
    let maxRowH = 120
    for (const l1 of b.items) {
      const l2s = byParent.get(l1.elementId) ?? []
      const l3Extra = options.showL3
        ? l2s.reduce((acc, l2) => acc + Math.min((byParent.get(l2.elementId) ?? []).length, 4) * 18, 0)
        : 0
      const h = 62 + Math.max(1, l2s.length) * 32 + l3Extra
      if (h > maxRowH) maxRowH = h
    }
    const bandH = 34 + rows * maxRowH + Math.max(0, rows - 1) * 12 + 12
    bandHeights.push(bandH)
    totalHeight += bandH + 16
  }
  totalHeight = Math.max(420, totalHeight + padding)

  const scale = 2
  const canvas = document.createElement('canvas')
  canvas.width = width * scale
  canvas.height = totalHeight * scale
  const ctx = canvas.getContext('2d')!
  ctx.scale(scale, scale)

  ctx.fillStyle = '#ffffff'
  ctx.fillRect(0, 0, width, totalHeight)

  // Header
  ctx.fillStyle = '#f8fafc'
  ctx.fillRect(0, 0, width, headerH)
  ctx.strokeStyle = '#e2e8f0'
  ctx.beginPath()
  ctx.moveTo(0, headerH - 0.5)
  ctx.lineTo(width, headerH - 0.5)
  ctx.stroke()

  ctx.fillStyle = '#0f172a'
  ctx.font = `700 17px ${FONT}`
  ctx.textBaseline = 'middle'
  ctx.fillText(`Capability-Landkarte – ${options.projectName}`, padding, 24)

  ctx.fillStyle = '#475569'
  ctx.font = `500 11.5px ${FONT}`
  const metaParts = [
    `Ansicht: ${options.overlayLabel}`,
    `${options.capabilities.length} Capabilities`,
    options.plateauTitle ? `Zielbild: ${options.plateauTitle}` : null,
  ].filter(Boolean)
  ctx.fillText(metaParts.join(' · '), padding, 46)

  const dateStr = new Date().toLocaleDateString('de-CH', { year: 'numeric', month: '2-digit', day: '2-digit' })
  ctx.textAlign = 'right'
  ctx.fillText(`Exportiert am ${dateStr}`, width - padding, 24)
  ctx.textAlign = 'left'

  let curY = headerH + padding
  bandLayouts.forEach((b, bIdx) => {
    const bandH = bandHeights[bIdx]
    ctx.fillStyle = '#f8fafc'
    ctx.strokeStyle = '#e2e8f0'
    roundRectPath(ctx, padding, curY, width - padding * 2, bandH, 8)
    ctx.fill()
    ctx.stroke()

    ctx.fillStyle = '#334155'
    ctx.font = `700 12px ${FONT}`
    ctx.fillText(b.band.label.toUpperCase(), padding + 14, curY + 18)

    const cardTopStart = curY + 34
    const rowCount = Math.max(1, Math.ceil(b.items.length / cols))
    const cardH = (bandH - 46 - (rowCount - 1) * 12) / rowCount

    b.items.forEach((l1, idx) => {
      const col = idx % cols
      const row = Math.floor(idx / cols)
      const cx = padding + 12 + col * (colW - 8 + 12)
      const cy = cardTopStart + row * (cardH + 12)
      const cw = colW - 8

      const l1Tone = resolveCapabilityHeatmapTone(l1, options.overlay, options.plateauId, options.coverageMode, maxCost)
      ctx.fillStyle = '#ffffff'
      ctx.strokeStyle = l1Tone.border.startsWith('var') ? '#cbd5e1' : l1Tone.border
      roundRectPath(ctx, cx, cy, cw, cardH, 6)
      ctx.fill()
      ctx.stroke()

      ctx.fillStyle = '#0f172a'
      ctx.font = `600 12.5px ${FONT}`
      ctx.fillText(truncateText(ctx, l1.title, cw - 80), cx + 10, cy + 18)

      ctx.fillStyle = '#64748b'
      ctx.font = `500 10.5px ${FONT}`
      const l1Sub = `${l1.activeApplicationCount} App(s) · ${l1.ownerDisplayName || 'Ohne Owner'}`
      ctx.fillText(truncateText(ctx, l1Sub, cw - 20), cx + 10, cy + 34)

      const l2s = byParent.get(l1.elementId) ?? []
      let tileY = cy + 48
      for (const l2 of l2s) {
        if (tileY + 24 > cy + cardH - 6) break
        const tone = resolveCapabilityHeatmapTone(l2, options.overlay, options.plateauId, options.coverageMode, maxCost)
        ctx.fillStyle = tone.bg.startsWith('var') ? '#f1f5f9' : tone.bg
        ctx.strokeStyle = tone.border.startsWith('var') ? '#cbd5e1' : tone.border
        roundRectPath(ctx, cx + 10, tileY, cw - 20, 24, 4)
        ctx.fill()
        ctx.stroke()

        ctx.fillStyle = tone.text.startsWith('var') ? '#1e293b' : tone.text
        ctx.font = `600 11px ${FONT}`
        ctx.fillText(truncateText(ctx, l2.title, cw - 90), cx + 16, tileY + 12)

        ctx.textAlign = 'right'
        ctx.font = `500 10px ${FONT}`
        ctx.fillText(`${l2.activeApplicationCount} App`, cx + cw - 16, tileY + 12)
        ctx.textAlign = 'left'
        tileY += 28
      }
    })

    curY += bandH + 16
  })

  const base = `${sanitizeFileName(options.projectName)}-capability-landkarte`
  if (options.format === 'png') {
    const blob = await new Promise<Blob>((resolve, reject) =>
      canvas.toBlob((res) => (res ? resolve(res) : reject(new Error('PNG-Export fehlgeschlagen.'))), 'image/png'),
    )
    const file = `${base}.png`
    triggerDownload(blob, file)
    return file
  }

  const jpegBytes = dataUrlToUint8Array(canvas.toDataURL('image/jpeg', 0.92))
  const page = width > 1100 ? PDF_PAGE_A3_LANDSCAPE : PDF_PAGE_A4_LANDSCAPE
  const pdf = buildSinglePageLandscapePdf(jpegBytes, canvas.width, canvas.height, page)
  const file = `${base}.pdf`
  triggerDownload(pdf, file)
  return file
}

export interface CapabilityMatrixExportOptions {
  format: 'png' | 'pdf'
  projectName: string
  axis: CapabilityMatrixAxis
  stateMode: LandscapeMatrixStateMode
  plateauId: string | null
  plateauTitle: string | null
  capabilities: readonly CapabilityPortfolioItemDto[]
  columns: readonly LandscapeMatrixColumn[]
}

export async function exportCapabilityMatrix(options: CapabilityMatrixExportOptions): Promise<string> {
  const padding = 24
  const headerH = 68
  const capColW = 240
  const colW = Math.max(140, Math.min(220, Math.floor((1160 - capColW) / Math.max(1, options.columns.length))))
  const width = Math.max(900, padding * 2 + capColW + options.columns.length * colW)
  const rowH = 44
  const tableHeaderH = 34
  const visibleRows = options.capabilities.slice(0, 60)
  const totalHeight = headerH + padding * 2 + tableHeaderH + visibleRows.length * rowH

  const scale = 2
  const canvas = document.createElement('canvas')
  canvas.width = width * scale
  canvas.height = totalHeight * scale
  const ctx = canvas.getContext('2d')!
  ctx.scale(scale, scale)

  ctx.fillStyle = '#ffffff'
  ctx.fillRect(0, 0, width, totalHeight)

  ctx.fillStyle = '#f8fafc'
  ctx.fillRect(0, 0, width, headerH)
  ctx.strokeStyle = '#e2e8f0'
  ctx.beginPath()
  ctx.moveTo(0, headerH - 0.5)
  ctx.lineTo(width, headerH - 0.5)
  ctx.stroke()

  ctx.fillStyle = '#0f172a'
  ctx.font = `700 17px ${FONT}`
  ctx.textBaseline = 'middle'
  ctx.fillText(`Bebauungsplan-Matrix – ${options.projectName}`, padding, 24)

  ctx.fillStyle = '#475569'
  ctx.font = `500 11.5px ${FONT}`
  const axisLabel =
    options.axis === 'org' ? 'Organisation' : options.axis === 'valuestream' ? 'Wertströme' : 'Plateaus'
  const modeLabel =
    options.stateMode === 'current' ? 'Ist-Bestand' : options.stateMode === 'target' ? 'Zielbild' : 'Delta'
  ctx.fillText(
    `Achse: ${axisLabel} · Sicht: ${modeLabel}${options.plateauTitle ? ` · Plateau: ${options.plateauTitle}` : ''}`,
    padding,
    46,
  )

  const tableY = headerH + padding
  ctx.fillStyle = '#f1f5f9'
  ctx.fillRect(padding, tableY, width - padding * 2, tableHeaderH)
  ctx.strokeStyle = '#cbd5e1'
  ctx.strokeRect(padding, tableY, width - padding * 2, tableHeaderH)

  ctx.fillStyle = '#1e293b'
  ctx.font = `700 11.5px ${FONT}`
  ctx.fillText('Capability', padding + 10, tableY + tableHeaderH / 2)
  options.columns.forEach((c, i) => {
    const x = padding + capColW + i * colW
    ctx.fillText(truncateText(ctx, c.label, colW - 14), x + 8, tableY + tableHeaderH / 2)
  })

  visibleRows.forEach((cap, rIdx) => {
    const ry = tableY + tableHeaderH + rIdx * rowH
    ctx.fillStyle = rIdx % 2 === 1 ? '#f8fafc' : '#ffffff'
    ctx.fillRect(padding, ry, width - padding * 2, rowH)
    ctx.strokeStyle = '#e2e8f0'
    ctx.strokeRect(padding, ry, width - padding * 2, rowH)

    ctx.fillStyle = '#0f172a'
    ctx.font = `${cap.level === 1 ? '700' : '500'} 11.5px ${FONT}`
    const indent = (cap.level - 1) * 10
    ctx.fillText(truncateText(ctx, `L${cap.level} ${cap.title}`, capColW - 16 - indent), padding + 8 + indent, ry + rowH / 2)

    options.columns.forEach((col, cIdx) => {
      const cx = padding + capColW + cIdx * colW
      const apps = buildLandscapeMatrixCellApps(cap, col, options.axis, options.stateMode, options.plateauId)
      if (apps.length === 0) return
      const label = apps
        .slice(0, 2)
        .map((a) => `${a.title} (${a.effectiveRecommendation})`)
        .join(', ')
      const extra = apps.length > 2 ? ` +${apps.length - 2}` : ''
      ctx.fillStyle = '#334155'
      ctx.font = `500 10.5px ${FONT}`
      ctx.fillText(truncateText(ctx, label + extra, colW - 14), cx + 8, ry + rowH / 2)
    })
  })

  const base = `${sanitizeFileName(options.projectName)}-bebauungsplan`
  if (options.format === 'png') {
    const blob = await new Promise<Blob>((resolve, reject) =>
      canvas.toBlob((res) => (res ? resolve(res) : reject(new Error('PNG-Export fehlgeschlagen.'))), 'image/png'),
    )
    const file = `${base}.png`
    triggerDownload(blob, file)
    return file
  }

  const jpegBytes = dataUrlToUint8Array(canvas.toDataURL('image/jpeg', 0.92))
  const pdf = buildSinglePageLandscapePdf(jpegBytes, canvas.width, canvas.height, PDF_PAGE_A3_LANDSCAPE)
  const file = `${base}.pdf`
  triggerDownload(pdf, file)
  return file
}
