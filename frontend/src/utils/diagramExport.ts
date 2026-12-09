import type { NodeBounds } from '@/utils/edgeRouting'

export interface DiagramExportOptions {
  flowContainer: HTMLElement
  nodeBounds: NodeBounds[]
  extraPoints?: Array<{ x: number; y: number }>
  viewName: string
  viewTypeLabel?: string
  projectName?: string
}

const EXPORT_PADDING = 56
const MAX_CANVAS_EDGE = 4096

function sanitizeFileName(name: string): string {
  const cleaned = name
    .trim()
    .replace(/[<>:"/\\|?*\x00-\x1f]/g, '_')
    .replace(/\s+/g, '-')
    .replace(/-+/g, '-')
    .replace(/^[-_.]+|[-_.]+$/g, '')
  return cleaned || 'diagramm'
}

function collectDocumentCss(): string {
  const chunks: string[] = []
  for (const sheet of Array.from(document.styleSheets)) {
    try {
      const rules = sheet.cssRules
      if (!rules) continue
      for (const rule of Array.from(rules)) {
        // Skip @import rules (Vite already inlines styles; external @import can block SVG image decoding)
        if (rule.type === CSSRule.IMPORT_RULE) continue
        chunks.push(rule.cssText)
      }
    } catch {
      // Cross-origin stylesheet: ignore safely
    }
  }

  // Export-specific overrides so labels stay above arrows and no interactive chrome leaks through
  chunks.push(`
    .ea-export-root {
      font-family: 'Inter', -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, Oxygen, Ubuntu, sans-serif;
      font-size: 13.5px;
      line-height: 1.45;
      color: #0f172a;
      background: #ffffff;
    }
    .ea-export-root .vue-flow__edge-labels {
      z-index: 30 !important;
      overflow: visible !important;
    }
    .ea-export-root .vue-flow__edges {
      overflow: visible !important;
    }
    .ea-export-root .vue-flow__handle,
    .ea-export-root .ea-waypoint-handle,
    .ea-export-root .ea-waypoint-ghost,
    .ea-export-root .vue-flow__edgeupdater,
    .ea-export-root .bpmn-resize-handle,
    .ea-export-root .ea-resize-handle,
    .ea-export-root .ea-resize-readout,
    .ea-export-root .comment-badge-export-hide {
      display: none !important;
    }
  `)

  return chunks.join('\n')
}

function extractLabelPointsFromViewport(viewport: HTMLElement): Array<{ x: number; y: number }> {
  const pts: Array<{ x: number; y: number }> = []
  const labels = viewport.querySelectorAll<HTMLElement>('.ea-edge-label-stack, .ea-edge-end-label')
  for (const el of Array.from(labels)) {
    const transform = el.style.transform || ''
    // Matches: translate(-50%, -50%) translate(123.4px, 567.8px)
    const matches = [...transform.matchAll(/translate\(\s*(-?\d+(?:\.\d+)?)px\s*,\s*(-?\d+(?:\.\d+)?)px\s*\)/g)]
    const last = matches[matches.length - 1]
    if (!last) continue
    const cx = Number(last[1])
    const cy = Number(last[2])
    if (!Number.isFinite(cx) || !Number.isFinite(cy)) continue
    const halfW = Math.max(40, (el.offsetWidth || 80) / 2)
    const halfH = Math.max(14, (el.offsetHeight || 24) / 2)
    pts.push({ x: cx - halfW, y: cy - halfH })
    pts.push({ x: cx + halfW, y: cy + halfH })
  }
  return pts
}

function computeDiagramBounds(
  nodeBounds: NodeBounds[],
  extraPoints: Array<{ x: number; y: number }>,
): { minX: number; minY: number; width: number; height: number } {
  let minX = Infinity
  let minY = Infinity
  let maxX = -Infinity
  let maxY = -Infinity

  for (const b of nodeBounds) {
    if (b.x < minX) minX = b.x
    if (b.y < minY) minY = b.y
    if (b.x + b.width > maxX) maxX = b.x + b.width
    if (b.y + b.height > maxY) maxY = b.y + b.height
  }

  for (const pt of extraPoints) {
    if (pt.x < minX) minX = pt.x
    if (pt.y < minY) minY = pt.y
    if (pt.x > maxX) maxX = pt.x
    if (pt.y > maxY) maxY = pt.y
  }

  if (!Number.isFinite(minX) || !Number.isFinite(minY)) {
    return { minX: 0, minY: 0, width: 800, height: 500 }
  }

  const width = Math.max(320, Math.ceil(maxX - minX + EXPORT_PADDING * 2))
  const height = Math.max(200, Math.ceil(maxY - minY + EXPORT_PADDING * 2))
  return { minX, minY, width, height }
}

function loadSvgAsImage(svgString: string): Promise<HTMLImageElement> {
  return new Promise((resolve, reject) => {
    const img = new Image()
    img.decoding = 'async'
    img.onload = () => resolve(img)
    img.onerror = () => reject(new Error('View konnte nicht als Grafik gerendert werden.'))
    img.src = `data:image/svg+xml;charset=utf-8,${encodeURIComponent(svgString)}`
  })
}

async function renderDiagramToCanvas(
  options: DiagramExportOptions,
  includeHeader: boolean,
): Promise<HTMLCanvasElement> {
  const transformationPane = options.flowContainer.querySelector<HTMLElement>(
    '.vue-flow__transformationpane',
  )
  if (!transformationPane) {
    throw new Error('Zeichenfläche der aktiven View wurde nicht gefunden.')
  }

  const labelPoints = extractLabelPointsFromViewport(transformationPane)
  const bounds = computeDiagramBounds(options.nodeBounds, [
    ...(options.extraPoints ?? []),
    ...labelPoints,
  ])

  const clone = transformationPane.cloneNode(true) as HTMLElement

  // Strip interactive handles, selection halos, and overlays from clone
  clone
    .querySelectorAll(
      '.vue-flow__handle, .ea-waypoint-handle, .ea-waypoint-ghost, .vue-flow__nodesselection, .vue-flow__edgeupdater, .bpmn-resize-handle, .ea-resize-handle, .ea-resize-readout, .ea-edge-viewpoint-deviation',
    )
    .forEach((el) => el.remove())

  clone.querySelectorAll('.selected, .ea-node-selected, .is-selected, .viewpoint-deviation').forEach((el) => {
    el.classList.remove('selected', 'ea-node-selected', 'is-selected', 'viewpoint-deviation')
  })

  // Reset viewport transform so the full diagram fits cleanly with padding
  const offsetX = Math.round(-bounds.minX + EXPORT_PADDING)
  const offsetY = Math.round(-bounds.minY + EXPORT_PADDING)
  clone.style.position = 'relative'
  clone.style.width = `${bounds.width}px`
  clone.style.height = `${bounds.height}px`
  clone.style.transform = `translate(${offsetX}px, ${offsetY}px) scale(1)`
  clone.style.transformOrigin = '0 0'

  // Ensure edge SVGs do not clip paths or markers
  clone.querySelectorAll<SVGSVGElement>('svg.vue-flow__edges').forEach((svg) => {
    svg.style.overflow = 'visible'
    svg.setAttribute('width', String(bounds.width))
    svg.setAttribute('height', String(bounds.height))
  })

  const svgNs = 'http://www.w3.org/2000/svg'
  const xhtmlNs = 'http://www.w3.org/1999/xhtml'

  const svgRoot = document.createElementNS(svgNs, 'svg')
  svgRoot.setAttribute('xmlns', svgNs)
  svgRoot.setAttribute('width', String(bounds.width))
  svgRoot.setAttribute('height', String(bounds.height))
  svgRoot.setAttribute('viewBox', `0 0 ${bounds.width} ${bounds.height}`)

  const styleEl = document.createElementNS(svgNs, 'style')
  styleEl.textContent = collectDocumentCss()
  svgRoot.appendChild(styleEl)

  const foreignObj = document.createElementNS(svgNs, 'foreignObject')
  foreignObj.setAttribute('x', '0')
  foreignObj.setAttribute('y', '0')
  foreignObj.setAttribute('width', String(bounds.width))
  foreignObj.setAttribute('height', String(bounds.height))

  const htmlRoot = document.createElementNS(xhtmlNs, 'div') as HTMLDivElement
  htmlRoot.setAttribute('xmlns', xhtmlNs)
  htmlRoot.className = 'vue-flow ea-export-root'
  htmlRoot.style.width = `${bounds.width}px`
  htmlRoot.style.height = `${bounds.height}px`
  htmlRoot.style.position = 'relative'
  htmlRoot.style.overflow = 'hidden'
  htmlRoot.style.background = '#ffffff'
  htmlRoot.appendChild(clone)

  foreignObj.appendChild(htmlRoot)
  svgRoot.appendChild(foreignObj)

  const serializer = new XMLSerializer()
  const svgString = serializer.serializeToString(svgRoot)
  const img = await loadSvgAsImage(svgString)

  const headerHeight = includeHeader ? 52 : 0
  const totalCssWidth = bounds.width
  const totalCssHeight = bounds.height + headerHeight
  const maxDim = Math.max(totalCssWidth, totalCssHeight)
  const scale = Math.max(1, Math.min(2, MAX_CANVAS_EDGE / maxDim))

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

  if (includeHeader) {
    ctx.fillStyle = '#f8fafc'
    ctx.fillRect(0, 0, totalCssWidth, headerHeight)

    ctx.strokeStyle = '#e2e8f0'
    ctx.lineWidth = 1
    ctx.beginPath()
    ctx.moveTo(0, headerHeight - 0.5)
    ctx.lineTo(totalCssWidth, headerHeight - 0.5)
    ctx.stroke()

    const fontFamily =
      "'Inter', -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif"

    ctx.fillStyle = '#0f172a'
    ctx.font = `700 15px ${fontFamily}`
    ctx.textBaseline = 'middle'
    ctx.textAlign = 'left'
    ctx.fillText(options.viewName, 18, 20)

    const metaParts: string[] = []
    if (options.projectName) metaParts.push(options.projectName)
    if (options.viewTypeLabel) metaParts.push(options.viewTypeLabel)
    if (metaParts.length > 0) {
      ctx.fillStyle = '#475569'
      ctx.font = `500 11px ${fontFamily}`
      ctx.fillText(metaParts.join(' · '), 18, 38)
    }

    const dateStr = new Date().toLocaleDateString('de-DE', {
      year: 'numeric',
      month: '2-digit',
      day: '2-digit',
    })
    ctx.fillStyle = '#64748b'
    ctx.font = `500 11px ${fontFamily}`
    ctx.textAlign = 'right'
    ctx.fillText(`Exportiert am ${dateStr}`, totalCssWidth - 18, 26)
  }

  ctx.drawImage(img, 0, headerHeight, bounds.width, bounds.height)
  return canvas
}

function triggerDownload(blob: Blob, filename: string) {
  const url = URL.createObjectURL(blob)
  const link = document.createElement('a')
  link.href = url
  link.download = filename
  document.body.appendChild(link)
  link.click()
  document.body.removeChild(link)
  window.setTimeout(() => URL.revokeObjectURL(url), 1000)
}

function dataUrlToUint8Array(dataUrl: string): Uint8Array {
  const commaIdx = dataUrl.indexOf(',')
  const base64 = commaIdx >= 0 ? dataUrl.slice(commaIdx + 1) : dataUrl
  const binary = atob(base64)
  const bytes = new Uint8Array(binary.length)
  for (let i = 0; i < binary.length; i++) {
    bytes[i] = binary.charCodeAt(i)
  }
  return bytes
}

/**
 * Builds a standards-compliant single-page PDF 1.4 document containing the JPEG-encoded diagram image
 * fitted proportionally onto A4 (Landscape or Portrait depending on aspect ratio).
 */
function buildSinglePageImagePdf(
  jpegBytes: Uint8Array,
  imgPxW: number,
  imgPxH: number,
): Blob {
  const encoder = new TextEncoder()
  const isLandscape = imgPxW >= imgPxH
  // A4 dimensions in PDF points (1 pt = 1/72 inch)
  const pageW = isLandscape ? 841.89 : 595.28
  const pageH = isLandscape ? 595.28 : 841.89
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

  // PDF 1.4 Header + binary marker bytes
  pushText('%PDF-1.4\n%')
  pushBytes(new Uint8Array([0xe2, 0xe3, 0xcf, 0xd3, 0x0a]))

  const offsets: number[] = [0]

  // 1 0 obj - Catalog
  offsets.push(byteLength)
  pushText('1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n')

  // 2 0 obj - Pages
  offsets.push(byteLength)
  pushText('2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n')

  // 3 0 obj - Page
  offsets.push(byteLength)
  pushText(
    `3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 ${pageW.toFixed(2)} ${pageH.toFixed(2)}] /Resources << /XObject << /Im0 4 0 R >> >> /Contents 5 0 R >>\nendobj\n`,
  )

  // 4 0 obj - Image XObject (DCTDecode / JPEG)
  offsets.push(byteLength)
  pushText(
    `4 0 obj\n<< /Type /XObject /Subtype /Image /Width ${imgPxW} /Height ${imgPxH} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length ${jpegBytes.length} >>\nstream\n`,
  )
  pushBytes(jpegBytes)
  pushText('\nendstream\nendobj\n')

  // 5 0 obj - Page Content Stream
  const contentStream = `q\n${drawW.toFixed(2)} 0 0 ${drawH.toFixed(2)} ${drawX.toFixed(2)} ${drawY.toFixed(2)} cm\n/Im0 Do\nQ\n`
  const contentBytes = encoder.encode(contentStream)
  offsets.push(byteLength)
  pushText(`5 0 obj\n<< /Length ${contentBytes.length} >>\nstream\n`)
  pushBytes(contentBytes)
  pushText('endstream\nendobj\n')

  // Cross-reference table
  const xrefOffset = byteLength
  pushText(`xref\n0 ${offsets.length}\n`)
  pushText('0000000000 65535 f \n')
  for (let i = 1; i < offsets.length; i++) {
    pushText(`${String(offsets[i]).padStart(10, '0')} 00000 n \n`)
  }

  // Trailer
  pushText(
    `trailer\n<< /Size ${offsets.length} /Root 1 0 R >>\nstartxref\n${xrefOffset}\n%%EOF\n`,
  )

  return new Blob(parts as BlobPart[], { type: 'application/pdf' })
}

export async function exportDiagramAsPng(options: DiagramExportOptions): Promise<string> {
  const canvas = await renderDiagramToCanvas(options, false)
  const blob = await new Promise<Blob>((resolve, reject) => {
    canvas.toBlob((result) => {
      if (result) resolve(result)
      else reject(new Error('PNG konnte nicht erzeugt werden.'))
    }, 'image/png')
  })

  const filename = `${sanitizeFileName(options.viewName)}.png`
  triggerDownload(blob, filename)
  return filename
}

export async function exportDiagramAsPdf(options: DiagramExportOptions): Promise<string> {
  const canvas = await renderDiagramToCanvas(options, true)
  const jpegDataUrl = canvas.toDataURL('image/jpeg', 0.95)
  const jpegBytes = dataUrlToUint8Array(jpegDataUrl)
  const pdfBlob = buildSinglePageImagePdf(jpegBytes, canvas.width, canvas.height)

  const filename = `${sanitizeFileName(options.viewName)}.pdf`
  triggerDownload(pdfBlob, filename)
  return filename
}
