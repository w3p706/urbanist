import { getCurrentInstance, onBeforeUnmount, onMounted, ref } from 'vue'

/**
 * Focus mode for the diagram: the app hides its chrome (focus) and, where the browser allows it, also requests real
 * browser fullscreen on the whole document. The whole document is used on purpose, so that modals, toasts and menus,
 * which are rendered outside the canvas, stay visible and the diagram remains editable.
 */
export function useDiagramFullscreen(doc: Document = document) {
  const active = ref(false)

  const fullscreenSupported = () => typeof doc.documentElement?.requestFullscreen === 'function'

  async function requestBrowserFullscreen() {
    if (!fullscreenSupported() || doc.fullscreenElement) return
    try {
      await doc.documentElement.requestFullscreen()
      // Chromium: deliver Esc to the page, so it can close dialogs first (holding Esc leaves fullscreen natively)
      void (doc.defaultView?.navigator as Navigator & { keyboard?: { lock?: (keys: string[]) => Promise<void> } })
        ?.keyboard?.lock?.(['Escape'])
        ?.catch(() => {})
    } catch {
      // Denied (e.g. no user gesture): the focus mode still works without browser fullscreen
    }
  }

  async function leaveBrowserFullscreen() {
    ;(doc.defaultView?.navigator as Navigator & { keyboard?: { unlock?: () => void } })?.keyboard?.unlock?.()
    if (!doc.fullscreenElement) return
    try {
      await doc.exitFullscreen()
    } catch {
      // Already left
    }
  }

  /** `withBrowserFullscreen` needs a user gesture; deep links only enter the focus mode. */
  async function enter(withBrowserFullscreen = true) {
    active.value = true
    if (withBrowserFullscreen) await requestBrowserFullscreen()
  }

  async function exit() {
    active.value = false
    await leaveBrowserFullscreen()
  }

  function toggle() {
    return active.value ? exit() : enter()
  }

  // Leaving browser fullscreen with Esc or the browser UI also leaves the focus mode
  function onFullscreenChange() {
    if (!doc.fullscreenElement && active.value) active.value = false
  }

  function attach() {
    doc.addEventListener('fullscreenchange', onFullscreenChange)
  }
  function detach() {
    doc.removeEventListener('fullscreenchange', onFullscreenChange)
    if (doc.fullscreenElement) void leaveBrowserFullscreen()
  }
  if (getCurrentInstance()) {
    onMounted(attach)
    onBeforeUnmount(detach)
  } else {
    attach()
  }

  return { active, enter, exit, toggle, detach }
}
