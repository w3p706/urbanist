import { onBeforeUnmount, onMounted, ref } from 'vue'

export interface ResizablePanelOptions {
  /** localStorage key that remembers the chosen width across sessions. */
  storageKey: string
  defaultWidth: number
  minWidth: number
  maxWidth: number
  /** Largest share of the window the panel may take (0–1). */
  maxViewportShare: number
  /** Side of the panel the drag handle sits on: `right` for a panel on the left edge, `left` for one on the right. */
  handleSide: 'left' | 'right'
}

const KEY_STEP = 16

/** Drag-to-resize width for a side panel, persisted per browser, with keyboard and double-click reset. */
export function useResizablePanel(options: ResizablePanelOptions) {
  const { storageKey, defaultWidth, minWidth, maxWidth, maxViewportShare, handleSide } = options
  // Dragging the right edge to the right widens the panel; dragging the left edge to the left does.
  const direction = handleSide === 'right' ? 1 : -1

  function currentMax(): number {
    if (typeof window === 'undefined') return maxWidth
    return Math.max(minWidth, Math.min(maxWidth, Math.floor(window.innerWidth * maxViewportShare)))
  }

  function clamp(width: number): number {
    return Math.round(Math.max(minWidth, Math.min(currentMax(), width)))
  }

  function loadInitial(): number {
    try {
      const saved = window.localStorage.getItem(storageKey)
      if (saved) {
        const parsed = Number(saved)
        if (Number.isFinite(parsed)) return clamp(parsed)
      }
    } catch {
      // Ignore storage access errors
    }
    return clamp(defaultWidth)
  }

  const width = ref<number>(loadInitial())
  const isResizing = ref(false)
  let startX = 0
  let startWidth = defaultWidth

  function persist() {
    try {
      window.localStorage.setItem(storageKey, String(width.value))
    } catch {
      // Ignore storage access errors
    }
  }

  function onPointerMove(event: PointerEvent) {
    if (!isResizing.value) return
    width.value = clamp(startWidth + (event.clientX - startX) * direction)
  }

  function stop() {
    if (!isResizing.value) return
    isResizing.value = false
    window.removeEventListener('pointermove', onPointerMove)
    window.removeEventListener('pointerup', stop)
    window.removeEventListener('pointercancel', stop)
    document.body.style.cursor = ''
    document.body.style.userSelect = ''
    persist()
  }

  function onPointerDown(event: PointerEvent) {
    if (event.button !== 0) return
    event.preventDefault()
    isResizing.value = true
    startX = event.clientX
    startWidth = width.value
    document.body.style.cursor = 'col-resize'
    document.body.style.userSelect = 'none'
    window.addEventListener('pointermove', onPointerMove)
    window.addEventListener('pointerup', stop)
    window.addEventListener('pointercancel', stop)
  }

  function reset() {
    width.value = clamp(defaultWidth)
    persist()
  }

  function onKeyDown(event: KeyboardEvent) {
    if (event.key === 'ArrowLeft' || event.key === 'ArrowRight') {
      event.preventDefault()
      const grow = (event.key === 'ArrowRight' ? 1 : -1) * direction
      width.value = clamp(width.value + grow * KEY_STEP)
      persist()
    } else if (event.key === 'Home') {
      event.preventDefault()
      reset()
    }
  }

  function onWindowResize() {
    width.value = clamp(width.value)
  }

  onMounted(() => window.addEventListener('resize', onWindowResize))
  onBeforeUnmount(() => {
    stop()
    window.removeEventListener('resize', onWindowResize)
  })

  return { width, isResizing, minWidth, maxWidth: currentMax, onPointerDown, onKeyDown, reset }
}
