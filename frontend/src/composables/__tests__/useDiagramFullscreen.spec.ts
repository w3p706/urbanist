import { beforeEach, describe, expect, it, vi } from 'vitest'
import { useDiagramFullscreen } from '../useDiagramFullscreen'

function fakeDocument() {
  const listeners = new Map<string, () => void>()
  const doc = {
    fullscreenElement: null as unknown,
    documentElement: {
      requestFullscreen: vi.fn(async () => {
        doc.fullscreenElement = doc.documentElement
      }),
    },
    exitFullscreen: vi.fn(async () => {
      doc.fullscreenElement = null
    }),
    addEventListener: (type: string, fn: () => void) => listeners.set(type, fn),
    removeEventListener: (type: string) => listeners.delete(type),
  }
  return { doc, listeners, asDocument: doc as unknown as Document }
}

describe('useDiagramFullscreen', () => {
  let ctx: ReturnType<typeof fakeDocument>
  beforeEach(() => {
    ctx = fakeDocument()
  })

  it('enters focus mode with browser fullscreen and leaves both again', async () => {
    const api = useDiagramFullscreen(ctx.asDocument)
    await api.toggle()
    expect(api.active.value).toBe(true)
    expect(ctx.doc.documentElement.requestFullscreen).toHaveBeenCalled()
    await api.toggle()
    expect(api.active.value).toBe(false)
    expect(ctx.doc.exitFullscreen).toHaveBeenCalled()
  })

  it('can enter focus mode without browser fullscreen (deep link)', async () => {
    const api = useDiagramFullscreen(ctx.asDocument)
    await api.enter(false)
    expect(api.active.value).toBe(true)
    expect(ctx.doc.documentElement.requestFullscreen).not.toHaveBeenCalled()
  })

  it('keeps focus mode when the browser denies fullscreen', async () => {
    ctx.doc.documentElement.requestFullscreen = vi.fn(async () => {
      throw new Error('denied')
    })
    const api = useDiagramFullscreen(ctx.asDocument)
    await api.enter()
    expect(api.active.value).toBe(true)
  })

  it('leaves focus mode when the browser leaves fullscreen (Esc)', async () => {
    const api = useDiagramFullscreen(ctx.asDocument)
    await api.enter()
    ctx.doc.fullscreenElement = null
    ctx.listeners.get('fullscreenchange')?.()
    expect(api.active.value).toBe(false)
  })
})
