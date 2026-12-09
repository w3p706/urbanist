import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { effectScope } from 'vue'
import { useResizablePanel } from '@/composables/useResizablePanel'

const KEY = 'test_panel_width'

/** Minimal browser stand-in: the tests run in Node without a DOM. */
function stubBrowser() {
  const store = new Map<string, string>()
  const win = new EventTarget() as EventTarget & { innerWidth: number; localStorage: Storage }
  win.innerWidth = 1600
  win.localStorage = {
    getItem: (k: string) => store.get(k) ?? null,
    setItem: (k: string, v: string) => void store.set(k, v),
  } as Storage
  vi.stubGlobal('window', win)
  vi.stubGlobal('document', { body: { style: {} } })
  return { win, store }
}

function pointer(type: string, clientX = 0): Event {
  return Object.assign(new Event(type), { clientX })
}

function make(handleSide: 'left' | 'right') {
  const scope = effectScope()
  const panel = scope.run(() =>
    useResizablePanel({ storageKey: KEY, defaultWidth: 300, minWidth: 200, maxWidth: 500, maxViewportShare: 1, handleSide }),
  )!
  return { panel, stop: () => scope.stop() }
}

describe('useResizablePanel', () => {
  let env: ReturnType<typeof stubBrowser>

  beforeEach(() => {
    vi.spyOn(console, 'warn').mockImplementation(() => {})
    env = stubBrowser()
  })

  afterEach(() => {
    vi.unstubAllGlobals()
    vi.restoreAllMocks()
  })

  it('starts at the default width and restores a saved width within the limits', () => {
    expect(make('right').panel.width.value).toBe(300)
    env.store.set(KEY, '9999')
    expect(make('right').panel.width.value).toBe(500)
    env.store.set(KEY, '120')
    expect(make('right').panel.width.value).toBe(200)
  })

  it('widens a left-edge panel when the handle on its right is dragged right', () => {
    const { panel, stop } = make('right')
    panel.onPointerDown({ button: 0, clientX: 300, preventDefault() {} } as PointerEvent)
    env.win.dispatchEvent(pointer('pointermove', 360))
    expect(panel.width.value).toBe(360)
    env.win.dispatchEvent(pointer('pointerup'))
    expect(env.store.get(KEY)).toBe('360')
    stop()
  })

  it('widens a right-edge panel when the handle on its left is dragged left', () => {
    const { panel, stop } = make('left')
    panel.onPointerDown({ button: 0, clientX: 800, preventDefault() {} } as PointerEvent)
    env.win.dispatchEvent(pointer('pointermove', 740))
    expect(panel.width.value).toBe(360)
    env.win.dispatchEvent(pointer('pointerup'))
    stop()
  })

  it('never goes beyond the limits while dragging', () => {
    const { panel, stop } = make('right')
    panel.onPointerDown({ button: 0, clientX: 300, preventDefault() {} } as PointerEvent)
    env.win.dispatchEvent(pointer('pointermove', 5000))
    expect(panel.width.value).toBe(500)
    env.win.dispatchEvent(pointer('pointermove', -5000))
    expect(panel.width.value).toBe(200)
    env.win.dispatchEvent(pointer('pointerup'))
    stop()
  })

  it('supports keyboard steps and reset', () => {
    const { panel, stop } = make('right')
    panel.onKeyDown({ key: 'ArrowRight', preventDefault() {} } as KeyboardEvent)
    expect(panel.width.value).toBe(316)
    panel.onKeyDown({ key: 'Home', preventDefault() {} } as KeyboardEvent)
    expect(panel.width.value).toBe(300)
    stop()
  })
})
