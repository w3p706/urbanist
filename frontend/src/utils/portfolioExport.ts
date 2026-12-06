import {
  ELEMENT_TYPE_META,
  PORTFOLIO_CRITICALITY_LABELS,
  PORTFOLIO_LIFECYCLE_LABELS,
  PORTFOLIO_MISSING_FIELD_LABELS,
  PORTFOLIO_TARGET_STATUS_LABELS,
  TECHNOLOGY_STANDARD_STATUS_LABELS,
  type ApplicationPortfolioItemDto,
  type PortfolioConfigDto,
  type TechnologyPortfolioItemDto,
} from '@/types/models'
import { formatPortfolioScore, getRecommendationStyle } from '@/utils/portfolioCalculator'

export interface PortfolioMatrixExportOptions {
  svgElement: SVGSVGElement
  projectName: string
  businessThreshold: number
  technicalThreshold: number
  sizeLabel: string
  colorLabel: string
  legendItems?: Array<{ label: string; color: string }>
  classifiedCount: number
  unclassifiedCount: number
}

export function sanitizeFileName(name: string): string {
  const cleaned = name
    .trim()
    .replace(/[<>:"/\\|?*\x00-\x1f]/g, '_')
    .replace(/\s+/g, '-')
    .replace(/-+/g, '-')
    .replace(/^[-_.]+|[-_.]+$/g, '')
  return cleaned || 'applikationsportfolio'
}

export function triggerDownload(blob: Blob, filename: string) {
  const url = URL.createObjectURL(blob)
  const link = document.createElement('a')
  link.href = url
  link.download = filename
  document.body.appendChild(link)
  link.click()
  document.body.removeChild(link)
  window.setTimeout(() => URL.revokeObjectURL(url), 1000)
}

function loadSvgAsImage(svgString: string): Promise<HTMLImageElement> {
  return new Promise((resolve, reject) => {
    const img = new Image()
    img.decoding = 'async'
    img.onload = () => resolve(img)
    img.onerror = () => reject(new Error('Portfoliomatrix konnte nicht als Grafik gerendert werden.'))
    img.src = `data:image/svg+xml;charset=utf-8,${encodeURIComponent(svgString)}`
  })
}

async function renderMatrixToCanvas(
  options: PortfolioMatrixExportOptions,
): Promise<HTMLCanvasElement> {
  const clone = options.svgElement.cloneNode(true) as SVGSVGElement
  clone.setAttribute('xmlns', 'http://www.w3.org/2000/svg')
  const viewBox = clone.getAttribute('viewBox') || '0 0 760 500'
  const vbParts = viewBox.split(/\s+/).map(Number)
  const svgW = vbParts[2] || 760
  const svgH = vbParts[3] || 500
  clone.setAttribute('width', String(svgW))
  clone.setAttribute('height', String(svgH))

  const serializer = new XMLSerializer()
  const svgStr = serializer.serializeToString(clone)
  const img = await loadSvgAsImage(svgStr)

  const padding = 24
  const headerHeight = 64
  const legendItems = options.legendItems ?? []
  const legendHeight = legendItems.length > 0 ? 44 : 0
  const totalCssWidth = svgW + padding * 2
  const totalCssHeight = headerHeight + svgH + legendHeight + padding * 2
  const scale = 2

  const canvas = document.createElement('canvas')
  canvas.width = Math.round(totalCssWidth * scale)
  canvas.height = Math.round(totalCssHeight * scale)
  const ctx = canvas.getContext('2d')
  if (!ctx) {
    throw new Error('Canvas-Kontext konnte nicht initialisiert werden.')
  }

  ctx.scale(scale, scale)
  ctx.fillStyle = '#ffffff'
  ctx.fillRect(0, 0, totalCssWidth, totalCssHeight)

  // Header band
  ctx.fillStyle = '#f8fafc'
  ctx.fillRect(0, 0, totalCssWidth, headerHeight)
  ctx.strokeStyle = '#e2e8f0'
  ctx.lineWidth = 1
  ctx.beginPath()
  ctx.moveTo(0, headerHeight - 0.5)
  ctx.lineTo(totalCssWidth, headerHeight - 0.5)
  ctx.stroke()

  const fontFamily = "'Inter', -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif"
  ctx.fillStyle = '#0f172a'
  ctx.font = `700 16px ${fontFamily}`
  ctx.textBaseline = 'middle'
  ctx.textAlign = 'left'
  ctx.fillText(`Applikationsportfolio – ${options.projectName}`, padding, 22)

  ctx.fillStyle = '#475569'
  ctx.font = `500 11.5px ${fontFamily}`
  const metaText = [
    `Schwellenwerte: Fachlich ${formatPortfolioScore(options.businessThreshold, 1)} / Technisch ${formatPortfolioScore(options.technicalThreshold, 1)}`,
    `Farbe: ${options.colorLabel}`,
    `Grösse: ${options.sizeLabel}`,
    `${options.classifiedCount} klassifiziert · ${options.unclassifiedCount} nicht klassifiziert`,
  ].join(' · ')
  ctx.fillText(metaText, padding, 44)

  const dateStr = new Date().toLocaleDateString('de-CH', {
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
  })
  ctx.fillStyle = '#64748b'
  ctx.font = `500 11px ${fontFamily}`
  ctx.textAlign = 'right'
  ctx.fillText(`Exportiert am ${dateStr}`, totalCssWidth - padding, 22)

  ctx.drawImage(img, padding, headerHeight + padding / 2, svgW, svgH)

  if (legendItems.length > 0) {
    const legendY = headerHeight + svgH + padding + 10
    ctx.textAlign = 'left'
    ctx.textBaseline = 'middle'
    ctx.font = `500 11.5px ${fontFamily}`
    let cursorX = padding
    for (const entry of legendItems) {
      const labelW = ctx.measureText(entry.label).width
      if (cursorX + 18 + labelW > totalCssWidth - padding) break
      ctx.fillStyle = entry.color
      ctx.beginPath()
      ctx.arc(cursorX + 5, legendY, 5, 0, Math.PI * 2)
      ctx.fill()
      ctx.fillStyle = '#334155'
      ctx.fillText(entry.label, cursorX + 14, legendY)
      cursorX += 26 + labelW
    }
  }

  return canvas
}

export function dataUrlToUint8Array(dataUrl: string): Uint8Array {
  const commaIdx = dataUrl.indexOf(',')
  const base64 = commaIdx >= 0 ? dataUrl.slice(commaIdx + 1) : dataUrl
  const binary = atob(base64)
  const bytes = new Uint8Array(binary.length)
  for (let i = 0; i < binary.length; i++) {
    bytes[i] = binary.charCodeAt(i)
  }
  return bytes
}

/** Page sizes in points (landscape). */
export const PDF_PAGE_A4_LANDSCAPE = { width: 841.89, height: 595.28 } as const
export const PDF_PAGE_A3_LANDSCAPE = { width: 1190.55, height: 841.89 } as const

export function buildSinglePageLandscapePdf(
  jpegBytes: Uint8Array,
  imgPxW: number,
  imgPxH: number,
  page: { width: number; height: number } = PDF_PAGE_A4_LANDSCAPE,
): Blob {
  const encoder = new TextEncoder()
  const pageW = page.width
  const pageH = page.height
  const margin = 24
  const availW = pageW - margin * 2
  const availH = pageH - margin * 2
  const fitScale = Math.min(availW / imgPxW, availH / imgPxH)
  const drawW = imgPxW * fitScale
  const drawH = imgPxH * fitScale
  const drawX = (pageW - drawW) / 2
  const drawY = (pageH - drawH) / 2

  const parts: Uint8Array[] = []
  let byteLength = 0
  const pushBytes = (chunk: Uint8Array) => {
    parts.push(chunk)
    byteLength += chunk.length
  }
  const pushText = (text: string) => pushBytes(encoder.encode(text))

  pushText('%PDF-1.4\n%')
  pushBytes(new Uint8Array([0xe2, 0xe3, 0xcf, 0xd3, 0x0a]))

  const offsets: number[] = [0]
  offsets.push(byteLength)
  pushText('1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n')

  offsets.push(byteLength)
  pushText('2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n')

  offsets.push(byteLength)
  pushText(
    `3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 ${pageW.toFixed(2)} ${pageH.toFixed(2)}] /Resources << /XObject << /Im0 4 0 R >> >> /Contents 5 0 R >>\nendobj\n`,
  )

  offsets.push(byteLength)
  pushText(
    `4 0 obj\n<< /Type /XObject /Subtype /Image /Width ${imgPxW} /Height ${imgPxH} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length ${jpegBytes.length} >>\nstream\n`,
  )
  pushBytes(jpegBytes)
  pushText('\nendstream\nendobj\n')

  const contentStream = `q\n${drawW.toFixed(2)} 0 0 ${drawH.toFixed(2)} ${drawX.toFixed(2)} ${drawY.toFixed(2)} cm\n/Im0 Do\nQ\n`
  const contentBytes = encoder.encode(contentStream)
  offsets.push(byteLength)
  pushText(`5 0 obj\n<< /Length ${contentBytes.length} >>\nstream\n`)
  pushBytes(contentBytes)
  pushText('endstream\nendobj\n')

  const xrefOffset = byteLength
  pushText(`xref\n0 ${offsets.length}\n`)
  pushText('0000000000 65535 f \n')
  for (let i = 1; i < offsets.length; i++) {
    pushText(`${String(offsets[i]).padStart(10, '0')} 00000 n \n`)
  }
  pushText(`trailer\n<< /Size ${offsets.length} /Root 1 0 R >>\nstartxref\n${xrefOffset}\n%%EOF\n`)

  return new Blob(parts as BlobPart[], { type: 'application/pdf' })
}

export async function exportPortfolioMatrixAsPng(
  options: PortfolioMatrixExportOptions,
): Promise<string> {
  const canvas = await renderMatrixToCanvas(options)
  const blob = await new Promise<Blob>((resolve, reject) => {
    canvas.toBlob((res) => {
      if (res) resolve(res)
      else reject(new Error('PNG konnte nicht erzeugt werden.'))
    }, 'image/png')
  })
  const filename = `${sanitizeFileName(options.projectName)}-applikationsportfolio.png`
  triggerDownload(blob, filename)
  return filename
}

export async function exportPortfolioMatrixAsPdf(
  options: PortfolioMatrixExportOptions,
): Promise<string> {
  const canvas = await renderMatrixToCanvas(options)
  const jpegDataUrl = canvas.toDataURL('image/jpeg', 0.95)
  const jpegBytes = dataUrlToUint8Array(jpegDataUrl)
  const pdfBlob = buildSinglePageLandscapePdf(jpegBytes, canvas.width, canvas.height)
  const filename = `${sanitizeFileName(options.projectName)}-applikationsportfolio.pdf`
  triggerDownload(pdfBlob, filename)
  return filename
}

function escapeCsvField(value: string | number | null | undefined): string {
  if (value === null || value === undefined) return ''
  const str = String(value)
  if (str.includes(';') || str.includes('"') || str.includes('\n') || str.includes('\r')) {
    return `"${str.replace(/"/g, '""')}"`
  }
  return str
}

export function exportPortfolioAsCsv(
  items: ApplicationPortfolioItemDto[],
  config: PortfolioConfigDto,
  projectName: string,
): string {
  const orderedCriteria = [...config.criteria].sort((a, b) => {
    if (a.dimension !== b.dimension) return a.dimension === 'Business' ? -1 : 1
    return a.sortOrder - b.sortOrder || a.name.localeCompare(b.name)
  })

  const headers = [
    'Applikation',
    'Alias',
    'Package',
    'Fachliche Eignung',
    'Technische Eignung',
    'Automatische Empfehlung',
    'Manuelle Empfehlung',
    'Begründung (Manuell)',
    'Effektive Empfehlung',
    `Jährliche Betriebskosten (${config.currencyCode})`,
    `Anteilige Technologiekosten (${config.currencyCode})`,
    `Total Kosten (${config.currencyCode})`,
    'Geschäftskritikalität',
    'Lebenszyklusstatus',
    'Organisationseinheit',
    'Applikationskategorie',
    'Owner',
    'EoL-Datum',
    'Einführungsdatum',
    'Stilllegungsdatum',
    'Geplanter Beginn der Einführung',
    'Geplanter Produktivstart',
    'Geplanter Beginn des Phase-outs',
    'Geplante Stilllegung',
    'Nachfolgestatus',
    'Wird abgelöst durch',
    'Löst ab',
    'Zielbildstatus (aktives Plateau)',
    'Offene Ausnahmen',
    'Capabilities',
    'Technologien',
    'Letztes Review',
    'Letzte TIME-Bewertung',
    'Nächste Überprüfung',
    ...orderedCriteria.map(
      (c) => `${c.dimension === 'Business' ? 'Fachlich' : 'Technisch'}: ${c.name} (Gewicht ${c.weight})`,
    ),
  ]

  const rows = items.map((item) => {
    const scoreMap = new Map(item.scores.map((s) => [s.criterionId, s.score]))
    return [
      item.title,
      item.alias,
      item.packagePath,
      item.businessScore !== null ? formatPortfolioScore(item.businessScore, 4) : '',
      item.technicalScore !== null ? formatPortfolioScore(item.technicalScore, 4) : '',
      getRecommendationStyle(item.autoRecommendation, config).label,
      item.manualRecommendation ? getRecommendationStyle(item.manualRecommendation, config).label : '',
      item.manualJustification,
      getRecommendationStyle(item.effectiveRecommendation, config).label,
      item.annualOperatingCost !== null ? String(item.annualOperatingCost) : '',
      item.allocatedTechnologyCost != null ? String(item.allocatedTechnologyCost) : '',
      item.totalAnnualCost != null ? String(item.totalAnnualCost) : '',
      item.businessCriticality ? PORTFOLIO_CRITICALITY_LABELS[item.businessCriticality] : '',
      item.lifecycleStatus ? PORTFOLIO_LIFECYCLE_LABELS[item.lifecycleStatus] : '',
      item.organizationalUnit,
      item.applicationCategory,
      item.owner,
      item.endOfLifeDate ?? '',
      item.actualIntroductionDate ?? '',
      item.actualRetirementDate ?? '',
      item.plannedIntroductionStartDate ?? '',
      item.plannedGoLiveDate ?? '',
      item.plannedPhaseOutStartDate ?? '',
      item.plannedRetirementDate ?? '',
      (item.successors?.length ?? 0) > 0
        ? 'Nachfolger zugeordnet'
        : item.retiredWithoutSuccessor
          ? 'Ersatzlose Stilllegung'
          : 'Nachfolge offen',
      (item.successors ?? [])
        .map((s) => (s.scope ? `${s.successorTitle} (${s.scope})` : s.successorTitle))
        .join(', '),
      (item.predecessors ?? [])
        .map((p) => (p.scope ? `${p.predecessorTitle} (${p.scope})` : p.predecessorTitle))
        .join(', '),
      item.activePlateauTargetStatus ? PORTFOLIO_TARGET_STATUS_LABELS[item.activePlateauTargetStatus] : '',
      String((item.exceptions ?? []).filter((e) => e.isOpen).length),
      (item.capabilities ?? []).map((c) => c.title).join(', '),
      (item.technologies ?? []).map((t) => t.title).join(', '),
      item.lastReviewedAt ?? '',
      item.lastAssessedAt ? new Date(item.lastAssessedAt).toLocaleDateString('de-CH') : '',
      item.nextReviewDueAt ? new Date(item.nextReviewDueAt).toLocaleDateString('de-CH') : '',
      ...orderedCriteria.map((c) => {
        const s = scoreMap.get(c.id)
        return s !== undefined ? String(s) : ''
      }),
    ]
  })

  const csvLines = [headers, ...rows].map((row) => row.map(escapeCsvField).join(';'))
  const csvContent = '\uFEFF' + csvLines.join('\r\n')
  const blob = new Blob([csvContent], { type: 'text/csv;charset=utf-8' })
  const filename = `${sanitizeFileName(projectName)}-applikationsportfolio.csv`
  triggerDownload(blob, filename)
  return filename
}

/** CSV of the technology list with the current filters (REQ-IA-08 PF-03). */
export function exportTechnologiesAsCsv(items: TechnologyPortfolioItemDto[], projectName: string): string {
  const headers = [
    'Technologie',
    'Alias',
    'Typ',
    'Package',
    'Standardstatus',
    'Hersteller-Supportende',
    'Jährliche Kosten',
    'Genutzt von Applikationen',
    'Letztes Review',
    'Offene Angaben',
  ]
  const rows = items.map((t) => [
    t.title,
    t.alias,
    ELEMENT_TYPE_META[t.elementType]?.label || t.elementType,
    t.packagePath,
    t.technologyStandardStatus ? TECHNOLOGY_STANDARD_STATUS_LABELS[t.technologyStandardStatus] : '',
    t.vendorSupportEndDate ?? '',
    t.technologyAnnualCost != null ? String(t.technologyAnnualCost) : '',
    t.linkedApplications.map((a) => a.title).join(', '),
    t.lastReviewedAt ?? '',
    t.missingFields.map((f) => PORTFOLIO_MISSING_FIELD_LABELS[f] || f).join(', '),
  ])
  const csvLines = [headers, ...rows].map((row) => row.map(escapeCsvField).join(';'))
  const blob = new Blob(['\uFEFF' + csvLines.join('\r\n')], { type: 'text/csv;charset=utf-8' })
  const filename = `${sanitizeFileName(projectName)}-technologien.csv`
  triggerDownload(blob, filename)
  return filename
}
