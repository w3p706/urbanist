import { describe, expect, it } from 'vitest'
import type {
  AiDiagramDraftResponse,
  AiStagedElementDto,
  AiStagedRelationshipDto,
  ElementType,
  RelationshipType,
} from '@/types/models'
import {
  computeAiDraftLayout,
  computeRowAlignedLayout,
  estimateElementSize,
  projectSemanticGridLayout,
} from '@/utils/diagramAutoLayout'

function staged(elementType: ElementType, title = 'X', extra: Partial<AiStagedElementDto> = {}): AiStagedElementDto {
  return {
    refId: 'r',
    isExisting: false,
    alreadyOnTargetView: false,
    suggestedPackageName: 'P',
    elementType,
    title,
    alias: '',
    description: '',
    ...extra,
  }
}

describe('estimateElementSize', () => {
  it('sizes free block shapes in 20px steps (rounded up so content fits)', () => {
    expect(estimateElementSize(staged('ArchiMate_ApplicationComponent'))).toEqual({ width: 280, height: 140 })
    expect(
      estimateElementSize(staged('ArchiMate_ApplicationComponent', 'Ein sehr langer Titel für eine Applikationskomponente')),
    ).toEqual({ width: 280, height: 160 })
    const cls = estimateElementSize(staged('UML_Class', 'Order', { attributes: ['id', 'total', 'status'] }))
    expect(cls.width % 20).toBe(0)
    expect(cls.height % 20).toBe(0)
  })

  it('keeps fixed symbols at their notation size', () => {
    expect(estimateElementSize(staged('BPMN_StartEvent'))).toEqual({ width: 40, height: 40 })
    expect(estimateElementSize(staged('BPMN_Task'))).toEqual({ width: 160, height: 80 })
  })
})

describe('projectSemanticGridLayout', () => {
  it('centres nodes of different real sizes on the same column centre line', () => {
    const solved = projectSemanticGridLayout(
      {
        strategy: 'grid',
        rationale: '',
        placements: [
          { nodeId: 'top', row: 0, col: 0, colSpan: 1 },
          { nodeId: 'bottom', row: 1, col: 0, colSpan: 1 },
        ],
        edgeHandles: [],
      },
      [
        { nodeId: 'top', width: 220, height: 100 },
        { nodeId: 'bottom', width: 260, height: 140 },
      ],
      [{ edgeId: 'e', sourceNodeId: 'top', targetNodeId: 'bottom' }],
      'ArchiMateApplication',
    )
    const byId = new Map(solved.nodes.map((n) => [n.nodeId, n]))
    const top = byId.get('top')!
    const bottom = byId.get('bottom')!
    expect(top.x + top.width / 2).toBe(bottom.x + bottom.width / 2)
    expect((top.x + top.width / 2) % 10).toBe(0)
  })
})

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
    // Widest row has 3 nodes: step = 220 + 90 = 310. Node centres are snapped to the 10px grid,
    // so the odd 98px height puts the top edge 1px off the grid while the centre stays on it.
    // Row 0 offset = (3 - 1) * 310 / 2 = 310 -> x = 40 + 310 = 350; centre y = snap(40 + 49) = 90
    expect(byId.get('r0-a')).toEqual({ nodeId: 'r0-a', x: 350, y: 41, width: 220, height: 98 })
    // Row 1: x = 40, 350, 660; row top = 40 + 98 + 130 = 268 -> centre y = snap(317) = 320
    expect(byId.get('r1-a')).toEqual({ nodeId: 'r1-a', x: 40, y: 271, width: 220, height: 98 })
    expect(byId.get('r1-b')).toEqual({ nodeId: 'r1-b', x: 350, y: 271, width: 220, height: 98 })
    expect(byId.get('r1-c')).toEqual({ nodeId: 'r1-c', x: 660, y: 271, width: 220, height: 98 })
    // Row 2 offset = 155 -> centres snap(305) = 310 and snap(615) = 620; row top 496 -> centre 550
    expect(byId.get('r2-a')).toEqual({ nodeId: 'r2-a', x: 200, y: 501, width: 220, height: 98 })
    expect(byId.get('r2-b')).toEqual({ nodeId: 'r2-b', x: 510, y: 501, width: 220, height: 98 })

    for (const n of res.nodes) {
      expect((n.x + n.width / 2) % 10).toBe(0)
      expect((n.y + n.height / 2) % 10).toBe(0)
    }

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
    // Row 1 centered against 590px widest row: 40 + (590 - 260) / 2 = 205 -> centre snap(335) = 340
    // Row top = 40 + 160 + 130 = 330 -> centre y = snap(385) = 390
    expect(below).toEqual({ nodeId: 'below', x: 210, y: 335, width: 260, height: 110 })
    expect(res.edges).toEqual([{ edgeId: 'e1', sourceHandle: 'bottom', targetHandle: 'top' }])
  })

  it('keeps corners on the grid for nodes with 20px-step sizes', () => {
    const res = computeRowAlignedLayout(
      [
        { nodeId: 'a', x: 13, y: 17, width: 220, height: 100 },
        { nodeId: 'b', x: 300, y: 22, width: 240, height: 140 },
        { nodeId: 'c', x: 40, y: 260, width: 180, height: 80 },
      ],
      [],
    )
    for (const n of res.nodes) {
      expect(n.x % 10).toBe(0)
      expect(n.y % 10).toBe(0)
    }
  })
})

describe('computeAiDraftLayout – visual containers', () => {
  function rel(refId: string, sourceRefId: string, targetRefId: string, relationshipType: RelationshipType): AiStagedRelationshipDto {
    return { refId, isExisting: false, alreadyOnTargetView: false, sourceRefId, targetRefId, relationshipType, name: '', description: '' }
  }

  function draft(elements: AiStagedElementDto[], relationships: AiStagedRelationshipDto[] = []): AiDiagramDraftResponse {
    return {
      mode: 'createView',
      notation: 'ArchiMate',
      proposedViewName: 'Test',
      proposedViewType: 'ArchiMateLayered',
      proposedViewDescription: '',
      elements,
      relationships,
      warnings: [],
      stats: { newElements: elements.length, reusedElements: 0, newRelationships: relationships.length, reusedRelationships: 0, repairAttempts: 0 },
    }
  }

  function inside(
    child: { x: number; y: number; width: number; height: number },
    parent: { x: number; y: number; width: number; height: number },
  ): boolean {
    return (
      child.x >= parent.x &&
      child.y >= parent.y &&
      child.x + child.width <= parent.x + parent.width &&
      child.y + child.height <= parent.y + parent.height
    )
  }

  it('places Grouping members inside the grown Grouping with absolute coordinates', async () => {
    const layout = await computeAiDraftLayout(
      draft(
        [
          staged('ArchiMate_Grouping', 'Kernsysteme', { refId: 'grp' }),
          staged('ArchiMate_ApplicationComponent', 'ERP', { refId: 'erp', parentRefId: 'grp' }),
          staged('ArchiMate_ApplicationComponent', 'CRM', { refId: 'crm', parentRefId: 'grp' }),
          staged('ArchiMate_BusinessProcess', 'Verkauf', { refId: 'proc' }),
        ],
        [rel('e1', 'erp', 'crm', 'Flow'), rel('e2', 'crm', 'proc', 'Serving')],
      ),
      null,
    )

    const grp = layout.nodesByRef.get('grp')!
    const erp = layout.nodesByRef.get('erp')!
    const crm = layout.nodesByRef.get('crm')!
    const proc = layout.nodesByRef.get('proc')!
    expect(inside(erp, grp)).toBe(true)
    expect(inside(crm, grp)).toBe(true)
    expect(inside(proc, grp)).toBe(false)
    for (const n of [grp, erp, crm, proc]) expect(n.parentRefId).toBeNull()
  })

  it('nests Groupings recursively and ignores parentRefId on non-containers', async () => {
    const layout = await computeAiDraftLayout(
      draft([
        staged('ArchiMate_Grouping', 'Aussen', { refId: 'outer' }),
        staged('ArchiMate_Grouping', 'Innen', { refId: 'inner', parentRefId: 'outer' }),
        staged('ArchiMate_ApplicationComponent', 'ERP', { refId: 'erp', parentRefId: 'inner' }),
        staged('ArchiMate_ValueStream', 'Haupt', { refId: 'vs' }),
        staged('ArchiMate_ValueStream', 'Stufe', { refId: 'stage', parentRefId: 'vs' }),
      ]),
      null,
    )

    const outer = layout.nodesByRef.get('outer')!
    const inner = layout.nodesByRef.get('inner')!
    const erp = layout.nodesByRef.get('erp')!
    expect(inside(inner, outer)).toBe(true)
    expect(inside(erp, inner)).toBe(true)
    expect(inside(layout.nodesByRef.get('stage')!, layout.nodesByRef.get('vs')!)).toBe(false)
  })
})
