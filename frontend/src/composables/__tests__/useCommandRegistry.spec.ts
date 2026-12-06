import { effectScope } from 'vue'
import { afterEach, describe, expect, it } from 'vitest'
import {
  RECENT_COMMANDS_KEY,
  filterCommands,
  listAvailableCommands,
  loadRecentCommandIds,
  registerCommands,
  rememberCommandId,
  useRegisterCommands,
  type CommandAction,
} from '@/composables/useCommandRegistry'

function action(partial: Partial<CommandAction> & { id: string }): CommandAction {
  return {
    label: partial.id,
    keywords: [],
    group: 'View',
    available: () => true,
    run: () => {},
    ...partial,
  }
}

function memoryStorage(initial?: string) {
  const data = new Map<string, string>(initial === undefined ? [] : [[RECENT_COMMANDS_KEY, initial]])
  return {
    getItem: (key: string) => data.get(key) ?? null,
    setItem: (key: string, value: string) => void data.set(key, value),
  }
}

const cleanups: (() => void)[] = []
afterEach(() => {
  while (cleanups.length) cleanups.pop()!()
})

describe('registry', () => {
  it('lists the actions of all providers and hides unavailable ones', () => {
    let canEdit = false
    cleanups.push(
      registerCommands(() => [action({ id: 'a' }), action({ id: 'b', available: () => canEdit })]),
      registerCommands(() => [action({ id: 'c' })]),
    )
    expect(listAvailableCommands().map((a) => a.id)).toEqual(['a', 'c'])
    canEdit = true
    expect(listAvailableCommands().map((a) => a.id)).toEqual(['a', 'b', 'c'])
  })

  it('takes actions back when the provider is unregistered', () => {
    const unregister = registerCommands(() => [action({ id: 'gone' })])
    expect(listAvailableCommands().map((a) => a.id)).toContain('gone')
    unregister()
    expect(listAvailableCommands().map((a) => a.id)).not.toContain('gone')
  })

  it('unregisters with the scope of the component', () => {
    const scope = effectScope()
    scope.run(() => useRegisterCommands(() => [action({ id: 'scoped' })]))
    expect(listAvailableCommands().map((a) => a.id)).toContain('scoped')
    scope.stop()
    expect(listAvailableCommands().map((a) => a.id)).not.toContain('scoped')
  })

  it('keeps one entry per id', () => {
    cleanups.push(
      registerCommands(() => [action({ id: 'x', label: 'first' })]),
      registerCommands(() => [action({ id: 'x', label: 'second' })]),
    )
    const matches = listAvailableCommands().filter((a) => a.id === 'x')
    expect(matches).toHaveLength(1)
    expect(matches[0].label).toBe('second')
  })
})

describe('filterCommands', () => {
  const pdf = action({ id: 'pdf', label: 'Als PDF exportieren', keywords: ['pdf', 'export', 'drucken'] })
  const png = action({ id: 'png', label: 'Als PNG exportieren', keywords: ['png', 'bild', 'export'] })
  const fit = action({ id: 'fit', label: 'Ansicht einpassen', keywords: ['zoom'] })
  const create = action({ id: 'new', label: 'Neues Element …', group: 'Erstellen' })
  const all = [create, fit, png, pdf]

  it('finds an action by label, keyword and synonym', () => {
    expect(filterCommands(all, 'pdf').map((r) => r.action.id)).toEqual(['pdf'])
    expect(filterCommands(all, 'drucken').map((r) => r.action.id)).toEqual(['pdf'])
    expect(filterCommands(all, 'export').map((r) => r.action.id).sort()).toEqual(['pdf', 'png'])
    expect(filterCommands(all, 'zoom').map((r) => r.action.id)).toEqual(['fit'])
  })

  it('needs every word to match', () => {
    expect(filterCommands(all, 'als pdf').map((r) => r.action.id)).toEqual(['pdf'])
    expect(filterCommands(all, 'pdf zoom')).toEqual([])
  })

  it('ignores case and returns nothing for unknown text', () => {
    expect(filterCommands(all, 'PDF')).toHaveLength(1)
    expect(filterCommands(all, 'qqq')).toEqual([])
  })

  it('orders by the groups without text and puts the recent ones first', () => {
    expect(filterCommands(all, '').map((r) => r.action.id)).toEqual(['fit', 'png', 'pdf', 'new'])
    const withRecent = filterCommands(all, '', ['new', 'gone', 'pdf'])
    expect(withRecent.map((r) => r.action.id)).toEqual(['new', 'pdf', 'fit', 'png'])
    expect(withRecent.map((r) => r.recent)).toEqual([true, true, false, false])
  })

  it('does not flag recent ones while text is typed', () => {
    expect(filterCommands(all, 'export', ['pdf']).every((r) => !r.recent)).toBe(true)
  })
})

describe('recently used', () => {
  it('starts empty and survives broken data', () => {
    expect(loadRecentCommandIds(memoryStorage())).toEqual([])
    expect(loadRecentCommandIds(memoryStorage('not json'))).toEqual([])
    expect(loadRecentCommandIds(memoryStorage('{"a":1}'))).toEqual([])
    expect(loadRecentCommandIds(undefined)).toEqual([])
  })

  it('moves a used action to the front without duplicates and keeps five', () => {
    const storage = memoryStorage()
    for (const id of ['a', 'b', 'c', 'd', 'e', 'f']) rememberCommandId(id, storage)
    expect(loadRecentCommandIds(storage)).toEqual(['f', 'e', 'd', 'c', 'b'])
    rememberCommandId('c', storage)
    expect(loadRecentCommandIds(storage)).toEqual(['c', 'f', 'e', 'd', 'b'])
  })
})
