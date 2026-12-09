import { beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'

const sessionMock = new Map<string, string>()
Object.defineProperty(globalThis, 'sessionStorage', {
  value: {
    getItem: (key: string) => sessionMock.get(key) ?? null,
    setItem: (key: string, value: string) => {
      sessionMock.set(key, value)
    },
    removeItem: (key: string) => {
      sessionMock.delete(key)
    },
    clear: () => sessionMock.clear(),
  },
  configurable: true,
})

vi.mock('@/utils/appVersion', () => ({ APP_VERSION: 'v1.0.1', APP_COMMIT_SHA: 'aaa111' }))

import { useAppUpdateStore } from '@/stores/appUpdate'

describe('appUpdate store', () => {
  beforeEach(() => {
    sessionMock.clear()
    setActivePinia(createPinia())
  })

  it('shows nothing until a newer version is reported', () => {
    const store = useAppUpdateStore()
    expect(store.updateAvailable).toBe(false)
    expect(store.noticeVisible).toBe(false)
    expect(store.buttonVisible).toBe(false)
  })

  it('shows the notice for a new version and the button after dismissing', () => {
    const store = useAppUpdateStore()
    store.markAvailable('v1.0.2+bbb222')
    expect(store.noticeVisible).toBe(true)
    expect(store.buttonVisible).toBe(false)

    store.dismiss()
    expect(store.dismissedVersion).toBe('v1.0.2+bbb222')
    expect(store.noticeVisible).toBe(false)
    expect(store.buttonVisible).toBe(true)
  })

  it('does not show the notice again for the same version', () => {
    const store = useAppUpdateStore()
    store.markAvailable('v1.0.2+bbb222')
    store.dismiss()
    store.markAvailable('v1.0.2+bbb222')
    expect(store.noticeVisible).toBe(false)
    expect(store.buttonVisible).toBe(true)
  })

  it('shows the notice again when an even newer version appears', () => {
    const store = useAppUpdateStore()
    store.markAvailable('v1.0.2+bbb222')
    store.dismiss()
    store.markAvailable('v1.0.3+ccc333')
    expect(store.noticeVisible).toBe(true)
    expect(store.buttonVisible).toBe(false)
  })

  it('restores the state from sessionStorage after a navigation with a full page load', () => {
    const first = useAppUpdateStore()
    first.markAvailable('v1.0.2+bbb222')
    first.dismiss()

    setActivePinia(createPinia())
    const second = useAppUpdateStore()
    expect(second.latestVersion).toBe('v1.0.2+bbb222')
    expect(second.buttonVisible).toBe(true)
    expect(second.noticeVisible).toBe(false)
  })

  it('discards stored state that belongs to another build', () => {
    sessionMock.set('ea_app_update', JSON.stringify({ builtFor: 'v0.9.0+old', latest: 'v1.0.2+bbb222', dismissed: null }))
    const store = useAppUpdateStore()
    expect(store.updateAvailable).toBe(false)
  })

  it('ignores corrupt stored state', () => {
    sessionMock.set('ea_app_update', '{not json')
    expect(useAppUpdateStore().updateAvailable).toBe(false)
  })

  it('counts check requests for the update check', () => {
    const store = useAppUpdateStore()
    store.requestCheck()
    store.requestCheck()
    expect(store.checkRequest).toBe(2)
  })

  it('runs the pre-reload hook and reloads only when reload() is called', async () => {
    const reload = vi.fn()
    vi.stubGlobal('window', { location: { reload } })
    const store = useAppUpdateStore()
    store.markAvailable('v1.0.2+bbb222')
    expect(reload).not.toHaveBeenCalled()

    const order: string[] = []
    reload.mockImplementation(() => order.push('reload'))
    await store.reload(async () => {
      order.push('flush')
    })
    expect(order).toEqual(['flush', 'reload'])
    expect(sessionMock.has('ea_app_update')).toBe(false)
    vi.unstubAllGlobals()
  })

  it('still reloads when saving the pending input fails', async () => {
    const reload = vi.fn()
    vi.stubGlobal('window', { location: { reload } })
    await useAppUpdateStore().reload(async () => {
      throw new Error('save failed')
    })
    expect(reload).toHaveBeenCalledTimes(1)
    vi.unstubAllGlobals()
  })
})
