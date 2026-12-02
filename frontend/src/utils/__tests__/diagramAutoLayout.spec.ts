import { describe, expect, it } from 'vitest'
import { computeRowAlignedLayout } from '@/utils/diagramAutoLayout'

describe('computeRowAlignedLayout', () => {
  it('returns empty output for an empty node list', () => {
    expect(computeRowAlignedLayout([], [])).toEqual({
      rowCount: 0,
      nodes: [],
      edges: [],
    })
  })

  it('groups rows within 40px Y tolerance, sorts by X, centers narrower rows, and sets orthogonal handles', () => {
    // Row 0 (1 node, y=55) -> centered above Row 1 (3 nodes, y=200..225)
    // Row 2 (2 nodes, y=410..420) -> centered below Row 1
    const nodes = [
      { nodeId: 'r0-a', x: 500, y: 55, width: 220, height: 98 },
      { nodeId: 'r1-b', x: 320, y: 220, width: 220, height: 98 },
      { nodeId: 'r1-a', x: 80, y: 200, width: 220, height: 98 },
      { nodeId: 'r1-c', x: 640, y: 215, width: 220, height: 98 },
      { nodeId: 'r2-b', x: 450, y: 420, width: 220, height: 98 },
      { nodeId: 'r2-a', x: 120, y: 410, width: 220, height: 98 },
    ]

    const edges = [
      // Downward cross-row
      { edgeId: 'e-down', sourceNodeId: 'r0-a', targetNodeId: 'r1-b' },
      // Upward cross-row
      { edgeId: 'e-up', sourceNodeId: 'r2-a', targetNodeId: 'r1-a' },
      // Same-row left-to-right
      { edgeId: 'e-lr', sourceNodeId: 'r1-a', targetNodeId: 'r1-b' },
      // Same-row right-to-left
      { edgeId: 'e-rl', sourceNodeId: 'r2-b', targetNodeId: 'r2-a' },
      // Self-loop and unknown node must be skipped
      { edgeId: 'e-self', sourceNodeId: 'r1-a', targetNodeId: 'r1-a' },
      { edgeId: 'e-child', sourceNodeId: 'r1-a', targetNodeId: 'nested-child' },
    ]

    const res = computeRowAlignedLayout(nodes, edges)
    expect(res.rowCount).toBe(3)

    const byId = new Map(res.nodes.map((n) => [n.nodeId, n]))
    // Widest row has 3 nodes: step = 220 + 90 = 310
    // Row 0 offset = (3 - 1) * 310 / 2 = 310 -> x = 40 + 310 = 350, y = 40
    expect(byId.get('r0-a')).toEqual({ nodeId: 'r0-a', x: 350, y: 40, width: 220, height: 98 })
    // Row 1: x = 40, 350, 660; y = 40 + 98 + 130 = 268
    expect(byId.get('r1-a')).toEqual({ nodeId: 'r1-a', x: 40, y: 268, width: 220, height: 98 })
    expect(byId.get('r1-b')).toEqual({ nodeId: 'r1-b', x: 350, y: 268, width: 220, height: 98 })
    expect(byId.get('r1-c')).toEqual({ nodeId: 'r1-c', x: 660, y: 268, width: 220, height: 98 })
    // Row 2 offset = (3 - 2) * 310 / 2 = 155 -> x = 195, 505; y = 40 + 2 * 228 = 496
    expect(byId.get('r2-a')).toEqual({ nodeId: 'r2-a', x: 195, y: 496, width: 220, height: 98 })
    expect(byId.get('r2-b')).toEqual({ nodeId: 'r2-b', x: 505, y: 496, width: 220, height: 98 })

    expect(res.edges).toEqual([
      { edgeId: 'e-down', sourceHandle: 'bottom', targetHandle: 'top' },
      { edgeId: 'e-up', sourceHandle: 'top', targetHandle: 'bottom' },
      { edgeId: 'e-lr', sourceHandle: 'right', targetHandle: 'left' },
      { edgeId: 'e-rl', sourceHandle: 'left', targetHandle: 'right' },
    ])
  })

  it('respects variable/measured node dimensions and vertically centers shorter nodes in a row', () => {
    const nodes = [
      { nodeId: 'wide', x: 10, y: 20, width: 320, height: 160 },
      { nodeId: 'short', x: 400, y: 30, width: 180, height: 80 },
      { nodeId: 'below', x: 20, y: 240, width: 260, height: 110 },
    ]

    const res = computeRowAlignedLayout(nodes, [
      { edgeId: 'e1', sourceNodeId: 'wide', targetNodeId: 'below' },
    ])

    expect(res.rowCount).toBe(2)
    const byId = new Map(res.nodes.map((n) => [n.nodeId, n]))
    const wide = byId.get('wide')!
    const short = byId.get('short')!
    const below = byId.get('below')!

    // Row 0 total width: 320 + 90 + 180 = 590, max height = 160
    expect(wide).toEqual({ nodeId: 'wide', x: 40, y: 40, width: 320, height: 160 })
    // Short node vertically centered in 160px row: 40 + (160 - 80) / 2 = 80
    expect(short).toEqual({ nodeId: 'short', x: 450, y: 80, width: 180, height: 80 })
    // Row 1 centered against 590px widest row: 40 + (590 - 260) / 2 = 205; y = 40 + 160 + 130 = 330
    expect(below).toEqual({ nodeId: 'below', x: 205, y: 330, width: 260, height: 110 })
    expect(res.edges).toEqual([{ edgeId: 'e1', sourceHandle: 'bottom', targetHandle: 'top' }])
  })
})
