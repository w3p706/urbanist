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

  it('limits the menu to eight entries', () => {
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
