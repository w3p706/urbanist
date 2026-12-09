import { computed, ref } from 'vue'
import { defineStore } from 'pinia'
import { APP_COMMIT_SHA, APP_VERSION } from '@/utils/appVersion'

const STORAGE_KEY = 'ea_app_update'

/** Marker for "a part of the UI could not be loaded" – the deployed version itself is unknown then. */
export const PRELOAD_ERROR_VERSION = 'preload-error'

/** Identifies a deployed build; used to tell "already dismissed" from "newer than dismissed". */
export function buildKey(version: string, commitSha: string): string {
  return `${version}+${commitSha}`
}

interface PersistedState {
  /** Build this tab is running; a reload into another build invalidates the stored state. */
  builtFor: string
  latest: string | null
  dismissed: string | null
}

function currentBuildKey(): string {
  return buildKey(APP_VERSION, APP_COMMIT_SHA)
}

function readPersisted(): PersistedState | null {
  try {
    const raw = sessionStorage.getItem(STORAGE_KEY)
    if (!raw) return null
    const parsed = JSON.parse(raw) as Partial<PersistedState>
    if (parsed.builtFor !== currentBuildKey()) return null
    return {
      builtFor: parsed.builtFor,
      latest: typeof parsed.latest === 'string' ? parsed.latest : null,
      dismissed: typeof parsed.dismissed === 'string' ? parsed.dismissed : null,
    }
  } catch {
    return null
  }
}

/**
 * "New version available" state (REQ-SYS-01). Held per tab in `sessionStorage`, so navigating within the app does not
 * show the notice again. The page is never reloaded without the user's click.
 */
export const useAppUpdateStore = defineStore('appUpdate', () => {
  const initial = readPersisted()
  const latestVersion = ref<string | null>(initial?.latest ?? null)
  const dismissedVersion = ref<string | null>(initial?.dismissed ?? null)
  /** Incremented to ask the running update check for an immediate check (e.g. after a SignalR reconnect). */
  const checkRequest = ref(0)

  const updateAvailable = computed(() => latestVersion.value !== null)
  /** The notice shows once per detected version; a newer version than the dismissed one shows it again. */
  const noticeVisible = computed(
    () => latestVersion.value !== null && dismissedVersion.value !== latestVersion.value,
  )
  /** Compact "Aktualisieren" button next to the connection status, after the notice was closed. */
  const buttonVisible = computed(() => updateAvailable.value && !noticeVisible.value)

  function persist() {
    try {
      sessionStorage.setItem(
        STORAGE_KEY,
        JSON.stringify({
          builtFor: currentBuildKey(),
          latest: latestVersion.value,
          dismissed: dismissedVersion.value,
        } satisfies PersistedState),
      )
    } catch {
      // sessionStorage unavailable: state then only lives as long as the store.
    }
  }

  /** Records a newer deployed version. Re-reporting the same version changes nothing. */
  function markAvailable(version: string) {
    if (latestVersion.value === version) return
    latestVersion.value = version
    persist()
  }

  /** "Später" / X: hides the notice for the current version; the button stays. */
  function dismiss() {
    if (latestVersion.value === null) return
    dismissedVersion.value = latestVersion.value
    persist()
  }

  function requestCheck() {
    checkRequest.value++
  }

  /**
   * Runs `beforeReload` (saves pending inspector input like on blur), then reloads. Never called without a user click.
   */
  async function reload(beforeReload?: () => Promise<unknown>) {
    try {
      await beforeReload?.()
    } catch {
      // The inspector keeps its input; the browser's beforeunload warning still applies.
    }
    try {
      sessionStorage.removeItem(STORAGE_KEY)
    } catch {
      // ignore
    }
    window.location.reload()
  }

  return {
    latestVersion,
    dismissedVersion,
    checkRequest,
    updateAvailable,
    noticeVisible,
    buttonVisible,
    markAvailable,
    dismiss,
    requestCheck,
    reload,
  }
})
