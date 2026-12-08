import { describe, expect, it } from 'vitest'
import { formatArchiMateExportToast, formatArchiMateSkipHint } from '@/utils/archimateExport'

describe('archimateExport helpers', () => {
  it('returns null skip hint when no non-ArchiMate entities were skipped', () => {
    expect(formatArchiMateSkipHint({ elements: 0, relationships: 0, views: 0 })).toBeNull()
    expect(
      formatArchiMateExportToast('Workspace', {
        filename: 'gas.archimate.xml',
        skipped: { elements: 0, relationships: 0, views: 0 },
      }),
    ).toBe('Workspace als „gas.archimate.xml“ exportiert.')
  })

  it('formats singular and plural skip counts cleanly', () => {
    expect(formatArchiMateSkipHint({ elements: 1, relationships: 2, views: 1 })).toBe(
      'Nicht-ArchiMate-Inhalte übersprungen: 1 Element, 2 Beziehungen, 1 View.',
    )

    expect(
      formatArchiMateExportToast('Mandant', {
        filename: 'mandant-acme.archimate.xml',
        skipped: { elements: 3, relationships: 0, views: 2 },
      }),
    ).toBe(
      'Mandant als „mandant-acme.archimate.xml“ exportiert. Nicht-ArchiMate-Inhalte übersprungen: 3 Elemente, 2 Views.',
    )
  })
})
