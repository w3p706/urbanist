/**
 * Label text and collision-aware label placement for the application portfolio matrix.
 */

export const MATRIX_LABEL_MAX_CHARS = 24
const CHAR_WIDTH = 6.3 // approx. width of one 11.5px Inter semibold glyph in SVG user units
const LABEL_HEIGHT = 14

/**
 * Human-readable short label: the element title (trailing parenthetical qualifiers removed) truncated with an ellipsis.
 * The alias is only used when the title is empty, because aliases are often technical IDs (e.g. "A-02").
 */
export function matrixPointLabel(title: string, alias: string, maxChars = MATRIX_LABEL_MAX_CHARS): string {
  const base = (title ?? '').replace(/\s*\([^()]*\)\s*$/, '').trim() || (title ?? '').trim()
  if (!base) return (alias ?? '').trim()
  return base.length > maxChars ? `${base.slice(0, maxChars - 1).trimEnd()}…` : base
}

export interface MatrixLabelPoint {
  cx: number
  cy: number
  r: number
  label: string
}

export interface MatrixLabelBounds {
  left: number
  right: number
  top: number
  bottom: number
}

export interface PlacedMatrixLabel {
  x: number
  y: number
}

interface Box {
  x: number
  y: number
  w: number
  h: number
}

function overlapArea(a: Box, b: Box): number {
  const ox = Math.min(a.x + a.w / 2, b.x + b.w / 2) - Math.max(a.x - a.w / 2, b.x - b.w / 2)
  const oy = Math.min(a.y + a.h / 2, b.y + b.h / 2) - Math.max(a.y - a.h / 2, b.y - b.h / 2)
  return ox > 0 && oy > 0 ? ox * oy : 0
}

/**
 * Places one label per point. Candidates around each bubble are scored against already placed labels and all bubbles;
 * the first collision-free candidate wins, otherwise the one with the smallest total overlap.
 * Returned positions are text anchor points (text-anchor="middle", baseline at y).
 */
export function placeMatrixLabels(points: MatrixLabelPoint[], bounds: MatrixLabelBounds): PlacedMatrixLabel[] {
  const bubbles: Box[] = points.map((p) => ({ x: p.cx, y: p.cy, w: p.r * 2, h: p.r * 2 }))
  const placed: Box[] = []
  const result: PlacedMatrixLabel[] = new Array(points.length)

  // Place labels of larger bubbles first; they have the fewest good spots.
  const order = points.map((_, i) => i).sort((a, b) => points[b].r - points[a].r)

  for (const i of order) {
    const p = points[i]
    const w = Math.max(24, p.label.length * CHAR_WIDTH)
    const gap = 4
    const below = p.cy + p.r + LABEL_HEIGHT
    const above = p.cy - p.r - gap
    const side = p.cy + 4
    const candidates: Array<{ x: number; y: number }> = [
      { x: p.cx, y: below },
      { x: p.cx, y: above },
      { x: p.cx + p.r + w / 2 + gap, y: side },
      { x: p.cx - p.r - w / 2 - gap, y: side },
      { x: p.cx + p.r + w / 2, y: below },
      { x: p.cx - p.r - w / 2, y: below },
      { x: p.cx + p.r + w / 2, y: above },
      { x: p.cx - p.r - w / 2, y: above },
      { x: p.cx, y: below + LABEL_HEIGHT },
      { x: p.cx, y: above - LABEL_HEIGHT },
    ]

    let best: { pos: PlacedMatrixLabel; box: Box; score: number } | null = null
    for (const c of candidates) {
      const x = Math.max(bounds.left + w / 2 + 2, Math.min(bounds.right - w / 2 - 2, c.x))
      const y = Math.max(bounds.top + LABEL_HEIGHT, Math.min(bounds.bottom - 4, c.y))
      // text baseline -> box centre
      const box: Box = { x, y: y - LABEL_HEIGHT / 2 + 3, w, h: LABEL_HEIGHT }
      let score = 0
      for (const b of placed) score += overlapArea(box, b)
      for (const b of bubbles) score += overlapArea(box, b) * 0.6
      if (!best || score < best.score) best = { pos: { x, y }, box, score }
      if (score === 0) break
    }
    result[i] = best!.pos
    placed.push(best!.box)
  }
  return result
}
