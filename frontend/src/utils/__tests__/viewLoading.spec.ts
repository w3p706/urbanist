import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  VIEW_LOADING_EDGE_THRESHOLD,
  VIEW_LOADING_NODE_THRESHOLD,
  VIEW_UNMOUNT_EDGE_THRESHOLD,
  VIEW_UNMOUNT_NODE_THRESHOLD,
  canYieldToPaint,
  isHeavyView,
  shouldDeferViewSwitch,
  waitForNextPaint,
} from '@/utils/viewLoading'
import type { ViewEdgeDto, ViewNodeDto } from '@/types/models'

function makeNodes(count: number): ViewNodeDto[] {
  return Array.from({ length: count }, (_, idx) => ({
    id: `n-${idx}`,
    viewId: 'v-1',
    elementId: `e-${idx}`,
    parentNodeId: null,
    x: idx * 20,
    y: 0,
    width: 180,
    height: 80,
  }))
}

function makeEdges(count: number): ViewEdgeDto[] {
  return Array.from({ length: count }, (_, idx) => ({
    id: `edge-${idx}`,
    viewId: 'v-1',
    relationshipId: `rel-${idx}`,
    sourceNodeId: 'n-0',
    targetNodeId: 'n-1',
    sourceHandle: null,
    targetHandle: null,
    waypoints: [],
  }))
}

describe('viewLoading', () => {
  const originalWindow = Object.getOwnPropertyDescriptor(globalThis, 'window')

  afterEach(() => {
    if (originalWindow) {
      Object.defineProperty(globalThis, 'window', originalWindow)
    } else {
      delete (globalThis as { window?: unknown }).window
    }
    vi.restoreAllMocks()
  })

  it('detects heavy views at exact node and edge thresholds', () => {
    expect(isHeavyView(null)).toBe(false)
    expect(isHeavyView(undefined)).toBe(false)
    expect(
      isHeavyView({
        nodes: makeNodes(VIEW_LOADING_NODE_THRESHOLD - 1),
        edges: makeEdges(VIEW_LOADING_EDGE_THRESHOLD - 1),
      }),
    ).toBe(false)
    expect(
      isHeavyView({
        nodes: makeNodes(VIEW_LOADING_NODE_THRESHOLD),
        edges: [],
      }),
    ).toBe(true)
    expect(
      isHeavyView({
        nodes: makeNodes(2),
        edges: makeEdges(VIEW_LOADING_EDGE_THRESHOLD),
      }),
    ).toBe(true)
  })

  it('defers switches for heavy target views or very large outgoing views', () => {
    const small = { nodes: makeNodes(5), edges: makeEdges(4) }
    const heavyTarget = { nodes: makeNodes(VIEW_LOADING_NODE_THRESHOLD), edges: [] }
    const hugeNodes = { nodes: makeNodes(VIEW_UNMOUNT_NODE_THRESHOLD), edges: [] }
    const hugeEdges = { nodes: makeNodes(2), edges: makeEdges(VIEW_UNMOUNT_EDGE_THRESHOLD) }

    expect(shouldDeferViewSwitch(small, small)).toBe(false)
    expect(shouldDeferViewSwitch(small, null)).toBe(false)
    expect(shouldDeferViewSwitch(heavyTarget, small)).toBe(true)
    expect(shouldDeferViewSwitch(small, hugeNodes)).toBe(true)
    expect(shouldDeferViewSwitch(small, hugeEdges)).toBe(true)
  })

  it('resolves waitForNextPaint immediately when window.requestAnimationFrame is unavailable', async () => {
    delete (globalThis as { window?: unknown }).window
    expect(canYieldToPaint()).toBe(false)
    await expect(waitForNextPaint()).resolves.toBeUndefined()
  })

  it('waits for two requestAnimationFrame ticks when available', async () => {
    const callbacks: FrameRequestCallback[] = []
    Object.defineProperty(globalThis, 'window', {
      value: {
        requestAnimationFrame: (cb: FrameRequestCallback) => {
          callbacks.push(cb)
          return callbacks.length
        },
      },
      configurable: true,
    })

    expect(canYieldToPaint()).toBe(true)

    let resolved = false
    const pending = waitForNextPaint().then(() => {
      resolved = true
    })

    expect(callbacks).toHaveLength(1)
    expect(resolved).toBe(false)

    callbacks[0](16)
    expect(callbacks).toHaveLength(2)
    expect(resolved).toBe(false)

    callbacks[1](32)
    await pending
    expect(resolved).toBe(true)
  })
})
