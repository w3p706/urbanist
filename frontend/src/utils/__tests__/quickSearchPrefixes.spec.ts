import { describe, expect, it } from 'vitest'
import { ELEMENT_TYPE_META } from '@/types/models'
import {
  DEFAULT_PLACEHOLDER,
  SPECIAL_PREFIXES,
  TYPE_FILTERS,
  chipLabelFor,
  dissolvedChipText,
  parseQuickSearchInput,
  placeholderFor,
  typeFilterByLetter,
  typeFilterForElementType,
} from '@/utils/quickSearchPrefixes'

describe('type filter table', () => {
  it('defines 17 filters', () => {
    expect(TYPE_FILTERS).toHaveLength(17)
  })

  it('only names element types that exist', () => {
    for (const filter of TYPE_FILTERS) {
      expect(filter.types.length, filter.key).toBeGreaterThan(0)
      for (const type of filter.types) {
        expect(ELEMENT_TYPE_META[type], `${filter.key}: ${type}`).toBeDefined()
      }
    }
  })

  it('uses every letter and alias at most once, and never a special character', () => {
    const letters = TYPE_FILTERS.flatMap((f) => (f.alias ? [f.key, f.alias] : [f.key]))
    expect(new Set(letters).size).toBe(letters.length)
    for (const letter of letters) {
      expect(letter).toMatch(/^[a-z]$/)
      expect(SPECIAL_PREFIXES[letter]).toBeUndefined()
    }
  })

  it('assigns no element type to two filters', () => {
    const seen = new Map<string, string>()
    for (const filter of TYPE_FILTERS) {
      for (const type of filter.types) {
        expect(seen.get(type), `${type} in ${filter.key} and ${seen.get(type)}`).toBeUndefined()
        seen.set(type, filter.key)
      }
    }
  })

  it('covers the types of all notations with one letter (p: process, task, activity)', () => {
    const p = typeFilterByLetter('p')!
    expect(p.types).toContain('ArchiMate_BusinessProcess')
    expect(p.types).toContain('BPMN_UserTask')
    expect(p.types).toContain('UML_Activity')
  })

  it('limits `a` to application components', () => {
    expect(typeFilterByLetter('a')!.types).toEqual(['ArchiMate_ApplicationComponent'])
  })

  it('finds the filter of an element type (letter on the badge)', () => {
    expect(typeFilterForElementType('ArchiMate_ApplicationComponent')?.key).toBe('a')
    expect(typeFilterForElementType('BPMN_Pool')?.key).toBe('l')
    expect(typeFilterForElementType('BPMN_ExclusiveGateway')).toBeUndefined()
  })
})

describe('parseQuickSearchInput', () => {
  it('treats input without prefix as plain search', () => {
    expect(parseQuickSearchInput('crm')).toEqual({ mode: 'search', filter: null, text: 'crm' })
    expect(parseQuickSearchInput('')).toEqual({ mode: 'search', filter: null, text: '' })
  })

  it('turns a lowercase letter plus space into a type filter', () => {
    const parsed = parseQuickSearchInput('a crm')
    expect(parsed.mode).toBe('type')
    expect(parsed.filter?.key).toBe('a')
    expect(parsed.text).toBe('crm')
  })

  it('opens the filter with an empty text for the letter and a space', () => {
    const parsed = parseQuickSearchInput('c ')
    expect(parsed.mode).toBe('type')
    expect(parsed.filter?.key).toBe('c')
    expect(parsed.text).toBe('')
  })

  it('trims blanks after the prefix', () => {
    expect(parseQuickSearchInput('p   order').text).toBe('order')
    expect(parseQuickSearchInput('>   export').text).toBe('export')
  })

  it('resolves the alias to the same filter', () => {
    expect(parseQuickSearchInput('z strategie').filter?.key).toBe('g')
  })

  it('needs the space: a lone letter stays text', () => {
    expect(parseQuickSearchInput('a')).toEqual({ mode: 'search', filter: null, text: 'a' })
    expect(parseQuickSearchInput('acme')).toEqual({ mode: 'search', filter: null, text: 'acme' })
  })

  it('only reacts to lowercase letters', () => {
    expect(parseQuickSearchInput('A Team')).toEqual({ mode: 'search', filter: null, text: 'A Team' })
  })

  it('keeps unknown letters as text', () => {
    expect(parseQuickSearchInput('x foo')).toEqual({ mode: 'search', filter: null, text: 'x foo' })
    expect(parseQuickSearchInput('b foo').mode).toBe('search')
  })

  it('does not combine a filter with a mode', () => {
    const parsed = parseQuickSearchInput('a #x')
    expect(parsed.mode).toBe('type')
    expect(parsed.text).toBe('#x')
  })

  it('switches mode with a special character at once', () => {
    expect(parseQuickSearchInput('#kontext')).toEqual({ mode: 'views', filter: null, text: 'kontext' })
    expect(parseQuickSearchInput('/strategie')).toEqual({ mode: 'packages', filter: null, text: 'strategie' })
    expect(parseQuickSearchInput('> export')).toEqual({ mode: 'actions', filter: null, text: 'export' })
    expect(parseQuickSearchInput('?')).toEqual({ mode: 'help', filter: null, text: '' })
  })

  it('ignores special characters that are not at the start', () => {
    expect(parseQuickSearchInput('A > B')).toEqual({ mode: 'search', filter: null, text: 'A > B' })
    expect(parseQuickSearchInput('what?').mode).toBe('search')
  })

  it('treats pasted text like typed text', () => {
    expect(parseQuickSearchInput('a crm').filter?.key).toBe('a')
  })
})

describe('chip helpers', () => {
  it('leaves the letter of a filter as text when the chip is taken back, nothing for a mode', () => {
    expect(dissolvedChipText(parseQuickSearchInput('a crm'))).toBe('a')
    expect(dissolvedChipText(parseQuickSearchInput('z x'))).toBe('g')
    expect(dissolvedChipText(parseQuickSearchInput('#x'))).toBe('')
  })

  it('names placeholder and chip per mode', () => {
    const filter = typeFilterByLetter('a')!
    expect(placeholderFor('search', null)).toBe(DEFAULT_PLACEHOLDER)
    expect(placeholderFor('type', filter)).toBe('Applikationen suchen …')
    expect(placeholderFor('views', null)).toBe('Views suchen …')
    expect(placeholderFor('packages', null)).toBe('Packages suchen …')
    expect(placeholderFor('actions', null)).toBe('Aktion ausführen …')
    expect(placeholderFor('help', null)).toBe('Kürzel wählen …')
    expect(chipLabelFor('search', null)).toBeNull()
    expect(chipLabelFor('type', filter)).toBe('Applikation')
    expect(chipLabelFor('actions', null)).toBe('Aktionen')
  })
})
