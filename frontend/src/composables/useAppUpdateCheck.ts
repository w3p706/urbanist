import { getCurrentInstance, onBeforeUnmount, onMounted, watch } from 'vue'
import { buildKey, PRELOAD_ERROR_VERSION, useAppUpdateStore } from '@/stores/appUpdate'
import { APP_COMMIT_SHA, APP_VERSION } from '@/utils/appVersion'

/** Regular check while the tab is visible (REQ-SYS-01 §2.2). */
export const UPDATE_CHECK_INTERVAL_MS = 5 * 60 * 1000
/** Focus / visibility triggers check at most once per minute. */
export const UPDATE_CHECK_FOCUS_THROTTLE_MS = 60 * 1000

export interface AppUpdateCheckOptions {
  currentVersion?: string
  currentCommitSha?: string
  /** Disabled in the Vite dev server, where no `version.json` exists. */
  enabled?: boolean
  fetchImpl?: typeof fetch
  now?: () => number
  doc?: Pick<Document, 'visibilityState' | 'addEventListener' | 'removeEventListener'>
  win?: Pick<Window, 'addEventListener' | 'removeEventListener'>
}

interface VersionFile {
  version: string
  commitSha: string
}

function parseVersionFile(value: unknown): VersionFile | null {
  if (!value || typeof value !== 'object') return null
  const { version, commitSha } = value as Record<string, unknown>
  if (typeof version !== 'string' || version.length === 0) return null
  return { version, commitSha: typeof commitSha === 'string' ? commitSha : '' }
}

/**
 * Detects a newer deployed frontend by polling `/version.json` and reports it to the `appUpdate` store. Network
 * errors, non-200 answers and invalid JSON are ignored silently. Outside a component, call `start()` / `stop()`.
 */
export function useAppUpdateCheck(options: AppUpdateCheckOptions = {}) {
  const store = useAppUpdateStore()
  const currentVersion = options.currentVersion ?? APP_VERSION
  const currentCommitSha = options.currentCommitSha ?? APP_COMMIT_SHA
  const enabled = options.enabled ?? !import.meta.env.DEV
  const doFetch = options.fetchImpl ?? ((input, init) => fetch(input, init))
  const now = options.now ?? (() => Date.now())
  const doc = options.doc ?? (typeof document !== 'undefined' ? document : undefined)
  const win = options.win ?? (typeof window !== 'undefined' ? window : undefined)

  let timer: ReturnType<typeof setInterval> | null = null
  let lastCheckAt = Number.NEGATIVE_INFINITY
  let running = false

  async function check(): Promise<void> {
    if (!enabled) return
    lastCheckAt = now()
    try {
      const response = await doFetch(`/version.json?ts=${lastCheckAt}`, { cache: 'no-store' })
      if (response.status !== 200) return
      const remote = parseVersionFile(await response.json())
      if (!remote) return
      if (remote.version !== currentVersion || remote.commitSha !== currentCommitSha) {
        store.markAvailable(buildKey(remote.version, remote.commitSha))
      }
    } catch {
      // Offline, missing file or invalid JSON: no notice.
    }
  }

  const isVisible = () => !doc || doc.visibilityState === 'visible'

  function checkOnReturn() {
    if (!isVisible()) return
    if (now() - lastCheckAt < UPDATE_CHECK_FOCUS_THROTTLE_MS) return
    void check()
  }

  function onPreloadError() {
    if (!enabled) return
    store.markAvailable(PRELOAD_ERROR_VERSION)
  }

  function start() {
    if (running || !enabled) return
    running = true
    timer = setInterval(() => {
      if (isVisible()) void check()
    }, UPDATE_CHECK_INTERVAL_MS)
    doc?.addEventListener('visibilitychange', checkOnReturn)
    win?.addEventListener('focus', checkOnReturn)
    win?.addEventListener('vite:preloadError', onPreloadError)
  }

  function stop() {
    if (!running) return
    running = false
    if (timer) clearInterval(timer)
    timer = null
    doc?.removeEventListener('visibilitychange', checkOnReturn)
    win?.removeEventListener('focus', checkOnReturn)
    win?.removeEventListener('vite:preloadError', onPreloadError)
  }

  // SignalR reconnect: a deployment restarts the backend, so the connection drops briefly.
  watch(
    () => store.checkRequest,
    () => {
      if (running) void check()
    },
  )

  if (getCurrentInstance()) {
    onMounted(start)
    onBeforeUnmount(stop)
  }

  return { check, start, stop }
}
