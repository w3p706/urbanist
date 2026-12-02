import type { Router } from 'vue-router'
import { refreshSessionIfNeeded } from '@/services/api'
import { onAuthSessionExpired } from '@/services/authSession'
import { useAuthStore } from '@/stores/auth'
import { useInboxStore } from '@/stores/inbox'
import { useToastStore } from '@/stores/toast'
import { useWorkspaceStore } from '@/stores/workspace'
import { isSafeRedirectPath } from '@/utils/viewShare'

const KEEP_ALIVE_CHECK_INTERVAL_MS = 15 * 60_000
const PROACTIVE_REFRESH_BUFFER_MS = 30 * 60_000

/**
 * Coordinates long-lived browser sessions:
 * 1. Cleanly logs out and redirects to `/login?redirect=…` when the session is unrecoverably expired (HTTP 401).
 * 2. Proactively renews access tokens in the background while the tab stays open.
 * 3. Automatically restores real-time connections when a sleeping tab wakes up or the network comes back online.
 */
export function installSessionLifecycle(router: Router): () => void {
  let handlingExpiry = false

  const unsubscribeExpired = onAuthSessionExpired(() => {
    if (handlingExpiry) return
    handlingExpiry = true

    void (async () => {
      try {
        const auth = useAuthStore()
        const inbox = useInboxStore()
        const workspace = useWorkspaceStore()
        const toast = useToastStore()

        const currentRoute = router.currentRoute.value
        const isPublic = Boolean(currentRoute.meta?.public)
        const redirectPath = currentRoute.fullPath

        await inbox.stop()
        if (workspace.project) {
          await workspace.unloadProject()
        }
        auth.expireSession()

        if (!isPublic) {
          toast.error('Deine Sitzung ist abgelaufen. Bitte melde dich erneut an.')
          await router.push({
            name: 'login',
            query: isSafeRedirectPath(redirectPath) ? { redirect: redirectPath } : undefined,
          })
        }
      } finally {
        handlingExpiry = false
      }
    })()
  })

  async function resumeSessionAndConnections() {
    const auth = useAuthStore()
    if (!auth.token && !auth.refreshToken) return

    const outcome = await refreshSessionIfNeeded(false, PROACTIVE_REFRESH_BUFFER_MS)
    if (outcome === 'unauthorized') return

    const inbox = useInboxStore()
    if (inbox.started) {
      void inbox.ensureConnected().catch(() => {})
    }

    const workspace = useWorkspaceStore()
    if (
      workspace.project &&
      !workspace.loading &&
      !workspace.reconnecting &&
      workspace.connectionStatus === 'disconnected'
    ) {
      void workspace.reconnectCollaboration({ silent: true })
    }
  }

  function onVisibilityChange() {
    if (document.visibilityState === 'visible') {
      void resumeSessionAndConnections()
    }
  }

  function onOnline() {
    void resumeSessionAndConnections()
  }

  const intervalId = setInterval(() => {
    const auth = useAuthStore()
    if (!auth.token && !auth.refreshToken) return
    void refreshSessionIfNeeded(false, PROACTIVE_REFRESH_BUFFER_MS)
  }, KEEP_ALIVE_CHECK_INTERVAL_MS)

  if (typeof document !== 'undefined') {
    document.addEventListener('visibilitychange', onVisibilityChange)
  }
  if (typeof window !== 'undefined') {
    window.addEventListener('online', onOnline)
  }

  return () => {
    unsubscribeExpired()
    clearInterval(intervalId)
    if (typeof document !== 'undefined') {
      document.removeEventListener('visibilitychange', onVisibilityChange)
    }
    if (typeof window !== 'undefined') {
      window.removeEventListener('online', onOnline)
    }
  }
}
