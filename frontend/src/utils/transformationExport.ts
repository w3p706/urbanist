import {
  ALL_PHASES,
  PHASE_LABELS,
  PHASE_TOKENS,
  axisCells,
  clipSegment,
  describeRange,
  formatDay,
  type LifecyclePhase,
  type RoadmapRow,
  type SuccessionLink,
  type SyncStatus,
  type TimeRange,
} from '@/utils/transformation'
import {
  PDF_PAGE_A3_LANDSCAPE,
  PDF_PAGE_A4_LANDSCAPE,
  buildSinglePageLandscapePdf,
  dataUrlToUint8Array,
  sanitizeFileName,
  triggerDownload,
} from '@/utils/portfolioExport'

/**
 * PNG and PDF export of the roadmap (REQ-IA-06 TR-19): the visible period, all lanes (collapsed ones expanded), legend,
 * workspace name, filters and export date. Drawn directly on a canvas from the same model as the screen, so that the export
 * does not depend on the scroll position or on the size of the window.
 */
export interface RoadmapExportLane {
  label: string
  entries: Array<{ row: RoadmapRow; alsoIn: string[] }>
}

export interface RoadmapExportSyncPoint {
  title: string
  day: number
  status: SyncStatus
}

export interface RoadmapExportInput {
  projectName: string
  range: TimeRange
  lanes: RoadmapExportLane[]
  /** Applications without dates (TR-17): only named. */
  noDates: string[]
  syncPoints: RoadmapExportSyncPoint[]
  links: SuccessionLink[]
  /** Human readable filters, e.g. "Horizont 12 Monate · Fokus Ablösungen · Perspektive Abteilung". */
  filterText: string
  exportedAt: Date
  today: number
}

const SCALE = 2
const PAD = 28
const LABEL_W = 270
const TIMELINE_W = 1180
const ROW_H = 24
const LANE_H = 26
const AXIS_H = 30
const SYNC_H = 34
const HEAD_H = 92
const LEGEND_H = 58
const FONT = "'Inter', -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif"

type Colors = Record<string, string>

function resolveColors(): Colors {
  const style = getComputedStyle(document.documentElement)
  const pick = (name: string, fallback: string) => style.getPropertyValue(name).trim() || fallback
  return {
    surface: pick('--bg-surface', '#ffffff'),
    subtle: pick('--bg-subtle', '#f1f4f9'),
    border: pick('--border', '#dce3ea'),
    text: pick('--text-primary', '#181c20'),
    textSecondary: pick('--text-secondary', '#495663'),
    textMuted: pick('--text-muted', '#64717e'),
    accent: pick('--accent', '#276486'),
    success: pick('--success', '#16a34a'),
    warning: pick('--warning', '#d97706'),
    danger: pick('--danger', '#ba1a1a'),
    purple: pick('--purple', '#7c3aed'),
  }
}

function tokenColor(colors: Colors, token: string): string {
  switch (token) {
    case '--purple':
      return colors.purple
    case '--accent':
      return colors.accent
    case '--success':
      return colors.success
    default:
      return colors.warning
  }
}

function makePattern(ctx: CanvasRenderingContext2D, kind: 'hatch' | 'dots', color: string): CanvasPattern | null {
  const size = 8 * SCALE
  const tile = document.createElement('canvas')
  tile.width = size
  tile.height = size
  const t = tile.getContext('2d')
  if (!t) return null
  t.strokeStyle = color
  t.fillStyle = color
  if (kind === 'hatch') {
    t.lineWidth = 1.6 * SCALE
    t.beginPath()
    t.moveTo(-1, size + 1)
    t.lineTo(size + 1, -1)
    t.moveTo(-1, size * 2 + 1)
    t.lineTo(size * 2 + 1, -1 + size)
    t.moveTo(-1 - size, size + 1)
    t.lineTo(size - 1 + 1, -1 + 1)
    t.stroke()
  } else {
    t.beginPath()
    t.arc(size / 2, size / 2, 1.3 * SCALE, 0, Math.PI * 2)
    t.fill()
  }
  return ctx.createPattern(tile, 'repeat')
}

function truncate(ctx: CanvasRenderingContext2D, text: string, maxWidth: number): string {
  if (ctx.measureText(text).width <= maxWidth) return text
  let lo = 0
  let hi = text.length
  while (lo < hi) {
    const mid = Math.ceil((lo + hi) / 2)
    if (ctx.measureText(`${text.slice(0, mid)}…`).width <= maxWidth) lo = mid
    else hi = mid - 1
  }
  return `${text.slice(0, lo)}…`
}

function diamond(ctx: CanvasRenderingContext2D, x: number, y: number, r: number) {
  ctx.beginPath()
  ctx.moveTo(x, y - r)
  ctx.lineTo(x + r, y)
  ctx.lineTo(x, y + r)
  ctx.lineTo(x - r, y)
  ctx.closePath()
}

export function roadmapExportRowCount(input: RoadmapExportInput): number {
  return input.lanes.reduce((sum, lane) => sum + 1 + lane.entries.length, 0) + (input.noDates.length > 0 ? 1 : 0)
}

function renderRoadmap(input: RoadmapExportInput): HTMLCanvasElement {
  const colors = resolveColors()
  const { range } = input
  const noDatesRows = input.noDates.length > 0 ? 1 + Math.ceil(input.noDates.length / 3) : 0
  const bodyH =
    input.lanes.reduce((sum, lane) => sum + LANE_H + lane.entries.length * ROW_H, 0) + noDatesRows * ROW_H
  const width = PAD * 2 + LABEL_W + TIMELINE_W
  const height = PAD * 2 + HEAD_H + AXIS_H + SYNC_H + bodyH + LEGEND_H

  const canvas = document.createElement('canvas')
  canvas.width = width * SCALE
  canvas.height = height * SCALE
  const ctx = canvas.getContext('2d')
  if (!ctx) throw new Error('Roadmap konnte nicht gezeichnet werden.')
  ctx.scale(SCALE, SCALE)
  // Patterns are created in canvas pixels, so the scaling must not apply to them twice
  const hatch: Record<string, CanvasPattern | null> = {}
  const dots: Record<string, CanvasPattern | null> = {}
  for (const phase of ALL_PHASES) {
    const token = PHASE_TOKENS[phase]
    const color = tokenColor(colors, token.color)
    if (token.pattern === 'hatch') hatch[phase] = makePattern(ctx, 'hatch', color)
    if (token.pattern === 'dots') dots[phase] = makePattern(ctx, 'dots', colors.surface)
  }

  ctx.fillStyle = colors.surface
  ctx.fillRect(0, 0, width, height)
  ctx.textBaseline = 'middle'

  const x0 = PAD + LABEL_W
  const xOf = (day: number) => x0 + ((day - range.start) / (range.end - range.start)) * TIMELINE_W

  // Header: name, period, filters, export date
  let y = PAD
  ctx.fillStyle = colors.text
  ctx.font = `700 20px ${FONT}`
  ctx.fillText(`${input.projectName} – Transformation`, PAD, y + 12)
  ctx.font = `600 13px ${FONT}`
  ctx.fillStyle = colors.textSecondary
  ctx.fillText(`Roadmap · Zeitraum ${describeRange(range)}`, PAD, y + 38)
  ctx.font = `500 12px ${FONT}`
  ctx.fillStyle = colors.textMuted
  ctx.fillText(`Filter: ${input.filterText}`, PAD, y + 58)
  const exported = `Exportiert am ${formatDay(input.today)}, ${input.exportedAt.toLocaleTimeString('de-CH', { hour: '2-digit', minute: '2-digit' })}`
  ctx.textAlign = 'right'
  ctx.fillText(exported, PAD + LABEL_W + TIMELINE_W, y + 12)
  ctx.textAlign = 'left'
  y += HEAD_H

  // Axis
  const axisTop = y
  ctx.fillStyle = colors.subtle
  ctx.fillRect(x0, axisTop, TIMELINE_W, AXIS_H)
  ctx.font = `600 11px ${FONT}`
  for (const cell of axisCells(range)) {
    const cx = xOf(cell.start)
    const cw = xOf(cell.end) - cx
    ctx.strokeStyle = colors.border
    ctx.lineWidth = 1
    ctx.beginPath()
    ctx.moveTo(cx, axisTop)
    ctx.lineTo(cx, axisTop + AXIS_H + SYNC_H + bodyH)
    ctx.stroke()
    ctx.fillStyle = colors.textSecondary
    ctx.fillText(truncate(ctx, cell.label, cw - 8), cx + 5, axisTop + AXIS_H / 2)
  }
  y += AXIS_H

  // Row "Übergänge"
  ctx.font = `700 12px ${FONT}`
  ctx.fillStyle = colors.textSecondary
  ctx.fillText('Übergänge', PAD, y + SYNC_H / 2)
  ctx.font = `500 11px ${FONT}`
  const statusColor: Record<SyncStatus, string> = {
    fulfilled: colors.success,
    open: colors.accent,
    overdue: colors.danger,
  }
  for (const sp of input.syncPoints) {
    if (sp.day < range.start || sp.day >= range.end) continue
    const px = xOf(sp.day)
    ctx.fillStyle = statusColor[sp.status]
    diamond(ctx, px, y + SYNC_H / 2, 7)
    ctx.fill()
    ctx.fillStyle = colors.text
    ctx.fillText(truncate(ctx, sp.title, 150), px + 11, y + SYNC_H / 2)
  }
  y += SYNC_H

  // Lanes and rows
  const rowY = new Map<string, number>()
  for (const lane of input.lanes) {
    ctx.fillStyle = colors.subtle
    ctx.fillRect(PAD, y, LABEL_W + TIMELINE_W, LANE_H)
    ctx.fillStyle = colors.text
    ctx.font = `700 12px ${FONT}`
    ctx.fillText(`${lane.label} (${lane.entries.length})`, PAD + 8, y + LANE_H / 2)
    y += LANE_H

    for (const entry of lane.entries) {
      const { row } = entry
      const midY = y + ROW_H / 2
      if (!rowY.has(row.elementId)) rowY.set(row.elementId, midY)
      ctx.strokeStyle = colors.border
      ctx.lineWidth = 0.5
      ctx.beginPath()
      ctx.moveTo(PAD, y + ROW_H)
      ctx.lineTo(PAD + LABEL_W + TIMELINE_W, y + ROW_H)
      ctx.stroke()

      ctx.font = `500 12px ${FONT}`
      ctx.fillStyle = colors.text
      const suffix = entry.alsoIn.length > 0 ? ` (auch in ${entry.alsoIn.join(', ')})` : ''
      ctx.fillText(truncate(ctx, row.title + suffix, LABEL_W - 16), PAD + 8, midY)

      // Phases
      for (const segment of row.bar.segments) {
        const span = clipSegment(segment, range)
        if (!span) continue
        const sx = xOf(span.start)
        const sw = Math.max(2, xOf(span.end) - sx)
        const token = PHASE_TOKENS[segment.phase]
        const color = tokenColor(colors, token.color)
        const by = y + 6
        const bh = ROW_H - 12
        ctx.globalAlpha = row.bar.light ? 0.3 : segment.phase === 'planned' ? 0.2 : segment.phase === 'introduction' ? 0.6 : 1
        ctx.fillStyle = color
        ctx.fillRect(sx, by, sw, bh)
        ctx.globalAlpha = 1
        if (token.pattern === 'hatch' && hatch[segment.phase]) {
          ctx.save()
          ctx.scale(1 / SCALE, 1 / SCALE)
          ctx.fillStyle = hatch[segment.phase]!
          ctx.fillRect(sx * SCALE, by * SCALE, sw * SCALE, bh * SCALE)
          ctx.restore()
        }
        if (token.pattern === 'dots' && dots[segment.phase]) {
          ctx.save()
          ctx.scale(1 / SCALE, 1 / SCALE)
          ctx.globalAlpha = 0.85
          ctx.fillStyle = dots[segment.phase]!
          ctx.fillRect(sx * SCALE, by * SCALE, sw * SCALE, bh * SCALE)
          ctx.restore()
        }
        // Unknown dates: the bar fades out at the edge
        for (const side of ['left', 'right'] as const) {
          const open = side === 'left' ? span.openLeft : span.openRight
          if (!open) continue
          const fw = Math.min(40, sw)
          const gx = side === 'left' ? sx : sx + sw - fw
          const gradient = ctx.createLinearGradient(gx, 0, gx + fw, 0)
          const solid = 'rgba(255,255,255,0.95)'
          const clear = 'rgba(255,255,255,0)'
          gradient.addColorStop(0, side === 'left' ? solid : clear)
          gradient.addColorStop(1, side === 'left' ? clear : solid)
          ctx.fillStyle = gradient
          ctx.fillRect(gx, by, fw, bh)
        }
      }

      // Planned dates that deviate from the actual ones
      ctx.strokeStyle = colors.text
      ctx.lineWidth = 1.5
      for (const dev of row.bar.deviations) {
        if (dev.planned < range.start || dev.planned >= range.end) continue
        const px = xOf(dev.planned)
        ctx.beginPath()
        ctx.moveTo(px, y + 2)
        ctx.lineTo(px, y + ROW_H - 2)
        ctx.stroke()
      }

      // Fixed dates
      for (const marker of row.markers) {
        if (marker.day < range.start || marker.day >= range.end) continue
        const px = xOf(marker.day)
        const r = marker.highlighted ? 7 : 5.5
        diamond(ctx, px, midY, r)
        if (marker.kind === 'eol') {
          ctx.fillStyle = colors.danger
          ctx.fill()
        } else {
          ctx.fillStyle = colors.surface
          ctx.fill()
          ctx.strokeStyle = marker.highlighted ? colors.danger : colors.text
          ctx.lineWidth = marker.highlighted ? 2.2 : 1.4
          ctx.stroke()
        }
      }
      y += ROW_H
    }
  }

  if (input.noDates.length > 0) {
    ctx.fillStyle = colors.subtle
    ctx.fillRect(PAD, y, LABEL_W + TIMELINE_W, ROW_H)
    ctx.fillStyle = colors.text
    ctx.font = `700 12px ${FONT}`
    ctx.fillText(`Ohne Termine (${input.noDates.length})`, PAD + 8, y + ROW_H / 2)
    y += ROW_H
    ctx.font = `500 12px ${FONT}`
    ctx.fillStyle = colors.textSecondary
    const colW = (LABEL_W + TIMELINE_W) / 3
    input.noDates.forEach((name, index) => {
      const col = index % 3
      const line = Math.floor(index / 3)
      ctx.fillText(truncate(ctx, name, colW - 16), PAD + 8 + col * colW, y + line * ROW_H + ROW_H / 2)
    })
    y += Math.ceil(input.noDates.length / 3) * ROW_H
  }

  // Replacement lines
  ctx.strokeStyle = colors.textSecondary
  ctx.fillStyle = colors.textSecondary
  ctx.lineWidth = 1.2
  ctx.setLineDash([4, 3])
  for (const link of input.links) {
    const fromY = rowY.get(link.predecessorId)
    const toY = rowY.get(link.successorId)
    if (fromY === undefined || toY === undefined) continue
    if ((link.fromDay < range.start && link.toDay < range.start) || (link.fromDay >= range.end && link.toDay >= range.end)) continue
    const clamp = (day: number) => xOf(Math.max(range.start, Math.min(range.end, day)))
    const fx = clamp(link.fromDay)
    const tx = clamp(link.toDay)
    const mid = (fx + tx) / 2
    ctx.beginPath()
    ctx.moveTo(fx, fromY)
    ctx.bezierCurveTo(mid, fromY, mid, toY, tx, toY)
    ctx.stroke()
  }
  ctx.setLineDash([])

  // Today
  if (input.today >= range.start && input.today < range.end) {
    const tx = xOf(input.today)
    ctx.strokeStyle = colors.danger
    ctx.lineWidth = 1.5
    ctx.setLineDash([5, 4])
    ctx.beginPath()
    ctx.moveTo(tx, axisTop)
    ctx.lineTo(tx, y)
    ctx.stroke()
    ctx.setLineDash([])
    ctx.fillStyle = colors.danger
    ctx.font = `600 10px ${FONT}`
    ctx.fillText('heute', tx + 4, axisTop + AXIS_H + SYNC_H - 6)
  }

  // Legend
  y += 22
  ctx.font = `600 11px ${FONT}`
  let lx = PAD
  for (const phase of ALL_PHASES as readonly LifecyclePhase[]) {
    const token = PHASE_TOKENS[phase]
    const color = tokenColor(colors, token.color)
    ctx.globalAlpha = phase === 'planned' ? 0.2 : phase === 'introduction' ? 0.6 : 1
    ctx.fillStyle = color
    ctx.fillRect(lx, y - 6, 22, 12)
    ctx.globalAlpha = 1
    if (token.pattern && (hatch[phase] || dots[phase])) {
      ctx.save()
      ctx.scale(1 / SCALE, 1 / SCALE)
      ctx.fillStyle = (token.pattern === 'hatch' ? hatch[phase] : dots[phase])!
      ctx.fillRect(lx * SCALE, (y - 6) * SCALE, 22 * SCALE, 12 * SCALE)
      ctx.restore()
    }
    ctx.fillStyle = colors.text
    ctx.fillText(PHASE_LABELS[phase], lx + 28, y)
    lx += 28 + ctx.measureText(PHASE_LABELS[phase]).width + 22
  }
  ctx.fillStyle = colors.danger
  diamond(ctx, lx + 6, y, 6)
  ctx.fill()
  ctx.fillStyle = colors.text
  ctx.fillText('End of Life', lx + 18, y)
  lx += 18 + ctx.measureText('End of Life').width + 22
  diamond(ctx, lx + 6, y, 6)
  ctx.strokeStyle = colors.text
  ctx.lineWidth = 1.4
  ctx.stroke()
  ctx.fillText('Hersteller-Supportende', lx + 18, y)
  lx += 18 + ctx.measureText('Hersteller-Supportende').width + 22
  ctx.fillStyle = colors.accent
  diamond(ctx, lx + 6, y, 6)
  ctx.fill()
  ctx.fillStyle = colors.text
  ctx.fillText('Synchronisationspunkt', lx + 18, y)
  lx += 18 + ctx.measureText('Synchronisationspunkt').width + 22
  ctx.strokeStyle = colors.text
  ctx.lineWidth = 1.5
  ctx.beginPath()
  ctx.moveTo(lx, y - 7)
  ctx.lineTo(lx, y + 7)
  ctx.stroke()
  ctx.fillText('Plantermin (weicht ab)', lx + 8, y)
  if (input.links.length > 0) {
    lx += 8 + ctx.measureText('Plantermin (weicht ab)').width + 22
    ctx.strokeStyle = colors.textSecondary
    ctx.fillStyle = colors.textSecondary
    ctx.lineWidth = 1.2
    ctx.setLineDash([4, 3])
    ctx.beginPath()
    ctx.moveTo(lx, y + 4)
    ctx.bezierCurveTo(lx + 9, y + 4, lx + 9, y - 3, lx + 21, y - 3)
    ctx.stroke()
    ctx.setLineDash([])
    ctx.beginPath()
    ctx.moveTo(lx + 28, y - 3)
    ctx.lineTo(lx + 21, y - 6)
    ctx.lineTo(lx + 21, y)
    ctx.closePath()
    ctx.fill()
    ctx.fillStyle = colors.text
    ctx.fillText('Ablösung (Vorgänger → Nachfolger)', lx + 36, y)
  }
  return canvas
}

export async function exportRoadmapAsPng(input: RoadmapExportInput): Promise<string> {
  const canvas = renderRoadmap(input)
  const blob = await new Promise<Blob>((resolve, reject) => {
    canvas.toBlob((res) => (res ? resolve(res) : reject(new Error('PNG konnte nicht erzeugt werden.'))), 'image/png')
  })
  const filename = `${sanitizeFileName(input.projectName)}-roadmap.png`
  triggerDownload(blob, filename)
  return filename
}

/** A4 landscape; A3 for large roadmaps (TR-19). */
export async function exportRoadmapAsPdf(input: RoadmapExportInput): Promise<string> {
  const canvas = renderRoadmap(input)
  const page = roadmapExportRowCount(input) > 36 ? PDF_PAGE_A3_LANDSCAPE : PDF_PAGE_A4_LANDSCAPE
  const jpegBytes = dataUrlToUint8Array(canvas.toDataURL('image/jpeg', 0.95))
  const pdf = buildSinglePageLandscapePdf(jpegBytes, canvas.width, canvas.height, page)
  const filename = `${sanitizeFileName(input.projectName)}-roadmap.pdf`
  triggerDownload(pdf, filename)
  return filename
}
