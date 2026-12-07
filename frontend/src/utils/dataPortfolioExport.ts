import type { CrudCellDto, DataObjectPortfolioItemDto } from '@/types/models'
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
