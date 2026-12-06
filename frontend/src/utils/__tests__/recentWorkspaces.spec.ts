import { beforeEach, describe, expect, it } from 'vitest'

const store = new Map<string, string>()
Object.defineProperty(globalThis, 'localStorage', {
  value: {
    getItem: (key: string) => store.get(key) ?? null,
    setItem: (key: string, value: string) => {
      store.set(key, value)
    },
    removeItem: (key: string) => {
      store.delete(key)
    },
    clear: () => store.clear(),
  },
  configurable: true,
})

import {
  MAX_RECENT_SHOWN,
  loadRecentWorkspaces,
  recentForMenu,
  recentWorkspacesKey,
  recordWorkspaceOpened,
  removeRecentWorkspaces,
  workspacesForMenu,
} from '@/utils/recentWorkspaces'

describe('recentWorkspaces', () => {
  beforeEach(() => store.clear())

  it('shows previously opened workspaces newest first without the current one (A-02)', () => {
    recordWorkspaceOpened('alice', 't1', { id: 'X', name: 'X' }, 1000)
    recordWorkspaceOpened('alice', 't1', { id: 'Y', name: 'Y' }, 2000)
    recordWorkspaceOpened('alice', 't1', { id: 'Z', name: 'Z' }, 3000)

    expect(recentForMenu('alice', 't1', 'Z').map((w) => w.id)).toEqual(['Y', 'X'])
  })

  it('moves a reopened workspace to the top, keeps it once and refreshes its name', () => {
    recordWorkspaceOpened('alice', 't1', { id: 'X', name: 'Alt' }, 1000)
    recordWorkspaceOpened('alice', 't1', { id: 'Y', name: 'Y' }, 2000)
    recordWorkspaceOpened('alice', 't1', { id: 'X', name: 'Neu' }, 3000)

    const list = loadRecentWorkspaces('alice', 't1')
    expect(list.map((w) => w.id)).toEqual(['X', 'Y'])
    expect(list[0].name).toBe('Neu')
  })

  it('limits the menu to five entries', () => {
    expect(MAX_RECENT_SHOWN).toBe(5)
    for (let i = 0; i < 15; i++) recordWorkspaceOpened('alice', 't1', { id: `w${i}`, name: `W${i}` }, i)
    const list = recentForMenu('alice', 't1', null)
    expect(list).toHaveLength(MAX_RECENT_SHOWN)
    expect(list[0].id).toBe('w14')
  })

  it('keeps accounts and tenants apart in the same browser (GL-13)', () => {
    recordWorkspaceOpened('alice', 't1', { id: 'A', name: 'A' })
    recordWorkspaceOpened('bob', 't1', { id: 'B', name: 'B' })
    recordWorkspaceOpened('alice', 't2', { id: 'C', name: 'C' })

    expect(loadRecentWorkspaces('alice', 't1').map((w) => w.id)).toEqual(['A'])
    expect(loadRecentWorkspaces('bob', 't1').map((w) => w.id)).toEqual(['B'])
    expect(loadRecentWorkspaces('alice', 't2').map((w) => w.id)).toEqual(['C'])
    expect(recentWorkspacesKey('alice', 't1')).not.toBe(recentWorkspacesKey('bob', 't1'))
  })

  it('removes workspaces without access or deleted ones', () => {
    recordWorkspaceOpened('alice', 't1', { id: 'X', name: 'X' }, 1)
    recordWorkspaceOpened('alice', 't1', { id: 'Y', name: 'Y' }, 2)

    removeRecentWorkspaces('alice', 't1', ['X'])

    expect(loadRecentWorkspaces('alice', 't1').map((w) => w.id)).toEqual(['Y'])
  })

  it('survives corrupt storage and missing identifiers', () => {
    store.set(recentWorkspacesKey('alice', 't1'), '{not json')
    expect(loadRecentWorkspaces('alice', 't1')).toEqual([])
    store.set(recentWorkspacesKey('alice', 't1'), JSON.stringify([{ id: 1 }, { id: 'ok', name: 'Ok', openedAt: 1 }]))
    expect(loadRecentWorkspaces('alice', 't1').map((w) => w.id)).toEqual(['ok'])
    expect(recordWorkspaceOpened('', 't1', { id: 'X', name: 'X' })).toEqual([])
    expect(loadRecentWorkspaces('alice', '')).toEqual([])
  })
})

describe('workspacesForMenu', () => {
  beforeEach(() => store.clear())

  it('shows all accessible other workspaces when at most five exist even without recent history', () => {
    const all = [
      { id: 'cur', name: 'Aktuell' },
      { id: 'w1', name: 'Alpha' },
      { id: 'w2', name: 'Beta' },
      { id: 'w3', name: 'Gamma' },
    ]
    const res = workspacesForMenu('alice', 't1', 'cur', all)
    expect(res.isRecentSubset).toBe(false)
    expect(res.items.map((w) => w.id)).toEqual(['w1', 'w2', 'w3'])
  })

  it('prioritizes recent workspaces and refreshes their names when at most five others exist', () => {
    recordWorkspaceOpened('alice', 't1', { id: 'w2', name: 'Beta Alt' }, 1000)
    recordWorkspaceOpened('alice', 't1', { id: 'w1', name: 'Alpha Alt' }, 2000)

    const all = [
      { id: 'cur', name: 'Aktuell' },
      { id: 'w1', name: 'Alpha Neu' },
      { id: 'w2', name: 'Beta Neu' },
      { id: 'w3', name: 'Gamma' },
      { id: 'w4', name: 'Delta' },
      { id: 'w5', name: 'Epsilon' },
    ]
    const res = workspacesForMenu('alice', 't1', 'cur', all)
    expect(res.isRecentSubset).toBe(false)
    expect(res.items).toEqual([
      { id: 'w1', name: 'Alpha Neu' },
      { id: 'w2', name: 'Beta Neu' },
      { id: 'w3', name: 'Gamma' },
      { id: 'w4', name: 'Delta' },
      { id: 'w5', name: 'Epsilon' },
    ])
  })

  it('limits to the five most recent workspaces when more than five others exist', () => {
    for (let i = 1; i <= 7; i++) {
      recordWorkspaceOpened('alice', 't1', { id: `w${i}`, name: `W${i}` }, i * 1000)
    }
    const all = [
      { id: 'cur', name: 'Aktuell' },
      ...Array.from({ length: 7 }, (_, i) => ({ id: `w${i + 1}`, name: `W${i + 1}` })),
    ]
    const res = workspacesForMenu('alice', 't1', 'cur', all)
    expect(res.isRecentSubset).toBe(true)
    expect(res.items.map((w) => w.id)).toEqual(['w7', 'w6', 'w5', 'w4', 'w3'])
  })

  it('fills up to five entries with remaining accessible workspaces when fewer than five are in history', () => {
    recordWorkspaceOpened('alice', 't1', { id: 'w6', name: 'W6' }, 1000)
    recordWorkspaceOpened('alice', 't1', { id: 'w2', name: 'W2' }, 2000)

    const all = Array.from({ length: 7 }, (_, i) => ({ id: `w${i + 1}`, name: `W${i + 1}` }))

    const withRecent = workspacesForMenu('alice', 't1', null, all)
    expect(withRecent.isRecentSubset).toBe(true)
    expect(withRecent.items.map((w) => w.id)).toEqual(['w2', 'w6', 'w1', 'w3', 'w4'])

    store.clear()
    const withoutRecent = workspacesForMenu('alice', 't1', null, all)
    expect(withoutRecent.isRecentSubset).toBe(false)
    expect(withoutRecent.items.map((w) => w.id)).toEqual(['w1', 'w2', 'w3', 'w4', 'w5'])
  })

  it('omits recent entries that are no longer in allWorkspaces', () => {
    recordWorkspaceOpened('alice', 't1', { id: 'gone', name: 'Weg' }, 3000)
    recordWorkspaceOpened('alice', 't1', { id: 'w1', name: 'W1' }, 2000)

    const all = [
      { id: 'w1', name: 'W1' },
      { id: 'w2', name: 'W2' },
    ]
    const res = workspacesForMenu('alice', 't1', null, all)
    expect(res.isRecentSubset).toBe(false)
    expect(res.items.map((w) => w.id)).toEqual(['w1', 'w2'])
  })

  it('falls back to up to five recent entries when allWorkspaces is null', () => {
    for (let i = 1; i <= 7; i++) {
      recordWorkspaceOpened('alice', 't1', { id: `w${i}`, name: `W${i}` }, i * 1000)
    }
    const res = workspacesForMenu('alice', 't1', 'w7', null)
    expect(res.isRecentSubset).toBe(true)
    expect(res.items.map((w) => w.id)).toEqual(['w6', 'w5', 'w4', 'w3', 'w2'])
  })
})
