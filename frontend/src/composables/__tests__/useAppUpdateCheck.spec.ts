import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { effectScope, nextTick } from 'vue'

const sessionMock = new Map<string, string>()
Object.defineProperty(globalThis, 'sessionStorage', {
  value: {
    getItem: (key: string) => sessionMock.get(key) ?? null,
    setItem: (key: string, value: string) => void sessionMock.set(key, value),
    removeItem: (key: string) => void sessionMock.delete(key),
    clear: () => sessionMock.clear(),
  },
  configurable: true,
})

vi.mock('@/utils/appVersion', () => ({ APP_VERSION: 'v1.0.1', APP_COMMIT_SHA: 'aaa111' }))

import {
  UPDATE_CHECK_FOCUS_THROTTLE_MS,
  UPDATE_CHECK_INTERVAL_MS,
  useAppUpdateCheck,
} from '@/composables/useAppUpdateCheck'
import { useAppUpdateStore } from '@/stores/appUpdate'

function jsonResponse(body: unknown, status = 200) {
  return { status, json: async () => body } as unknown as Response
}

function fakeTargets() {
  const listeners = new Map<string, Set<() => void>>()
  const target = {
    visibilityState: 'visible' as DocumentVisibilityState,
    addEventListener: (type: string, fn: () => void) => {
      if (!listeners.has(type)) listeners.set(type, new Set())
      listeners.get(type)!.add(fn)
    },
    removeEventListener: (type: string, fn: () => void) => void listeners.get(type)?.delete(fn),
  }
  return {
    target,
    emit: (type: string) => listeners.get(type)?.forEach((fn) => fn()),
    count: (type: string) => listeners.get(type)?.size ?? 0,
  }
}

describe('useAppUpdateCheck', () => {
  let fetchImpl: ReturnType<typeof vi.fn>
  let targets: ReturnType<typeof fakeTargets>
  let scope: ReturnType<typeof effectScope>

  function setup(enabled = true) {
    const store = useAppUpdateStore()
    scope = effectScope()
    const api = scope.run(() =>
      useAppUpdateCheck({
        enabled,
        fetchImpl: fetchImpl as unknown as typeof fetch,
        doc: targets.target as unknown as Document,
        win: targets.target as unknown as Window,
      }),
    )!
    return { store, api }
  }

  beforeEach(() => {
    vi.useFakeTimers()
    vi.setSystemTime(new Date('2026-12-08T10:00:00Z'))
    sessionMock.clear()
    setActivePinia(createPinia())
    fetchImpl = vi.fn()
    targets = fakeTargets()
  })

  afterEach(() => {
    scope?.stop()
    vi.useRealTimers()
  })

  it('requests version.json without caching and reports nothing for the same version', async () => {
    fetchImpl.mockResolvedValue(jsonResponse({ version: 'v1.0.1', commitSha: 'aaa111' }))
    const { store, api } = setup()
    await api.check()
    expect(fetchImpl).toHaveBeenCalledTimes(1)
    const [url, init] = fetchImpl.mock.calls[0]
    expect(url).toMatch(/^\/version\.json\?ts=\d+$/)
    expect(init).toEqual({ cache: 'no-store' })
    expect(store.updateAvailable).toBe(false)
  })

  it('reports a different version', async () => {
    fetchImpl.mockResolvedValue(jsonResponse({ version: 'v1.0.2', commitSha: 'bbb222' }))
    const { store, api } = setup()
    await api.check()
    expect(store.updateAvailable).toBe(true)
    expect(store.noticeVisible).toBe(true)
  })

  it('reports a different commit with the same version', async () => {
    fetchImpl.mockResolvedValue(jsonResponse({ version: 'v1.0.1', commitSha: 'bbb222' }))
    const { store, api } = setup()
    await api.check()
    expect(store.updateAvailable).toBe(true)
  })

  it('ignores network errors, non-200 answers and invalid JSON', async () => {
    const { store, api } = setup()
    fetchImpl.mockRejectedValueOnce(new Error('offline'))
    await api.check()
    fetchImpl.mockResolvedValueOnce(jsonResponse({ version: 'v9', commitSha: 'x' }, 404))
    await api.check()
    fetchImpl.mockResolvedValueOnce({ status: 200, json: async () => Promise.reject(new SyntaxError('bad')) })
    await api.check()
    fetchImpl.mockResolvedValueOnce(jsonResponse({ unexpected: true }))
    await api.check()
    expect(store.updateAvailable).toBe(false)
  })

  it('does nothing when disabled (dev server)', async () => {
    const { store, api } = setup(false)
    api.start()
    await vi.advanceTimersByTimeAsync(UPDATE_CHECK_INTERVAL_MS * 2)
    await api.check()
    expect(fetchImpl).not.toHaveBeenCalled()
    expect(store.updateAvailable).toBe(false)
  })

  it('checks every 5 minutes while the tab is visible and skips hidden tabs', async () => {
    fetchImpl.mockResolvedValue(jsonResponse({ version: 'v1.0.1', commitSha: 'aaa111' }))
    const { api } = setup()
    api.start()
    await vi.advanceTimersByTimeAsync(UPDATE_CHECK_INTERVAL_MS)
    expect(fetchImpl).toHaveBeenCalledTimes(1)
    targets.target.visibilityState = 'hidden'
    await vi.advanceTimersByTimeAsync(UPDATE_CHECK_INTERVAL_MS)
    expect(fetchImpl).toHaveBeenCalledTimes(1)
  })

  it('checks on focus and visibility change, throttled to once per minute', async () => {
    fetchImpl.mockResolvedValue(jsonResponse({ version: 'v1.0.1', commitSha: 'aaa111' }))
    const { api } = setup()
    api.start()
    targets.emit('focus')
    targets.emit('visibilitychange')
    expect(fetchImpl).toHaveBeenCalledTimes(1)

    await vi.advanceTimersByTimeAsync(UPDATE_CHECK_FOCUS_THROTTLE_MS - 1)
    targets.emit('focus')
    expect(fetchImpl).toHaveBeenCalledTimes(1)

    await vi.advanceTimersByTimeAsync(1)
    targets.emit('focus')
    expect(fetchImpl).toHaveBeenCalledTimes(2)
  })

  it('checks immediately after a SignalR reconnect, without throttling', async () => {
    fetchImpl.mockResolvedValue(jsonResponse({ version: 'v1.0.2', commitSha: 'bbb222' }))
    const { store, api } = setup()
    api.start()
    targets.emit('focus')
    expect(fetchImpl).toHaveBeenCalledTimes(1)

    store.requestCheck()
    await nextTick()
    expect(fetchImpl).toHaveBeenCalledTimes(2)
    await vi.waitFor(() => expect(store.updateAvailable).toBe(true))
  })

  it('treats vite:preloadError as a new version', () => {
    const { store, api } = setup()
    api.start()
    targets.emit('vite:preloadError')
    expect(store.updateAvailable).toBe(true)
    expect(store.noticeVisible).toBe(true)
    expect(fetchImpl).not.toHaveBeenCalled()
  })

  it('removes timers and listeners on stop', async () => {
    fetchImpl.mockResolvedValue(jsonResponse({ version: 'v1.0.1', commitSha: 'aaa111' }))
    const { api } = setup()
    api.start()
    expect(targets.count('focus')).toBe(1)
    api.stop()
    expect(targets.count('focus')).toBe(0)
    expect(targets.count('visibilitychange')).toBe(0)
    expect(targets.count('vite:preloadError')).toBe(0)
    await vi.advanceTimersByTimeAsync(UPDATE_CHECK_INTERVAL_MS * 2)
    expect(fetchImpl).not.toHaveBeenCalled()
  })
})
