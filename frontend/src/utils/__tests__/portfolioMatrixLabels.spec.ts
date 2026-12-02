import { describe, expect, it } from 'vitest'
import { matrixPointLabel, placeMatrixLabels } from '@/utils/portfolioMatrixLabels'

describe('matrixPointLabel', () => {
  it('prefers the title over a technical alias', () => {
    expect(matrixPointLabel('Avaloq Kernbankensystem', 'A-01')).toBe('Avaloq Kernbankensystem')
  })

  it('drops a trailing parenthetical qualifier and truncates long titles', () => {
    expect(matrixPointLabel('Papsoft papWIN / papCASH (Kernapplikation ERP & POS)', 'APP-01')).toBe('Papsoft papWIN / papCASH')
    const label = matrixPointLabel('Wolters Kluwer OneSumX Regulatory Reporting Suite', '')
    expect(label.length).toBeLessThanOrEqual(24)
    expect(label.endsWith('…')).toBe(true)
  })

  it('falls back to the alias only when the title is empty', () => {
    expect(matrixPointLabel('', 'A-99')).toBe('A-99')
  })
})

describe('placeMatrixLabels', () => {
  const bounds = { left: 90, right: 720, top: 32, bottom: 424 }

  it('keeps labels of nearby points from overlapping each other', () => {
    const points = [
      { cx: 600, cy: 300, r: 9, label: 'MS Dynamics 365 CRM' },
      { cx: 610, cy: 305, r: 9, label: 'SAP S/4HANA Finance' },
      { cx: 595, cy: 312, r: 8, label: 'Abacus HR & Lohn' },
    ]
    const placed = placeMatrixLabels(points, bounds)
    const boxes = placed.map((p, i) => ({ x: p.x, y: p.y, w: points[i].label.length * 6.3 }))
    for (let a = 0; a < boxes.length; a++) {
      for (let b = a + 1; b < boxes.length; b++) {
        const overlapX = Math.abs(boxes[a].x - boxes[b].x) < (boxes[a].w + boxes[b].w) / 2
        const overlapY = Math.abs(boxes[a].y - boxes[b].y) < 14
        expect(overlapX && overlapY).toBe(false)
      }
    }
  })

  it('keeps labels inside the plot area', () => {
    const placed = placeMatrixLabels([{ cx: 715, cy: 40, r: 10, label: 'Kundenportal (Mein Netz)' }], bounds)
    expect(placed[0].x).toBeLessThanOrEqual(720)
    expect(placed[0].y).toBeGreaterThanOrEqual(32)
  })
})
