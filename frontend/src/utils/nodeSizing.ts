import { isJunctionType } from '@/data/archimate32'
import { ELEMENT_TYPE_META, type ElementType } from '@/types/models'

/**
 * Canvas grid used for node positions (top-left corner).
 */
export const NODE_GRID_STEP = 10

/**
 * Size step for freely resizable block shapes. With positions on the 10px grid and
 * sizes in 20px steps, the node centre (and therefore every side-midpoint handle)
 * also lands on the 10px grid, so edges between differently sized shapes can run
 * perfectly straight.
 */
export const FREE_SHAPE_SIZE_STEP = 20

const FIXED_UML_SHAPES = new Set([
  'initial',
  'final',
  'flow-final',
  'diamond',
  'fork-join',
  'history',
  'actor',
  'execution',
  'port',
  'lifeline',
])

/**
 * True for block shapes the user can size freely. Excludes compact notation symbols,
 * everything in UML sequence/interaction diagrams (lifelines, activations, fragments
 * laid out against lifelines) and BPMN pools/lanes, whose sizes depend on each other.
 */
export function usesFreeShapeSizeStep(elementType: ElementType | string | null | undefined): boolean {
  if (isJunctionType(elementType)) return false
  if (!elementType) return false
  const meta = ELEMENT_TYPE_META[elementType as ElementType]
  if (!meta) return false
  switch (meta.notation) {
    case 'ArchiMate':
      return true
    case 'UML':
      if (meta.umlCategory === 'interaction') return false
      return !(meta.umlShape && FIXED_UML_SHAPES.has(meta.umlShape))
    case 'BPMN':
      return Boolean(meta.isResizable) && meta.bpmnShape !== 'pool' && meta.bpmnShape !== 'lane'
    default:
      return false
  }
}

export function nodeSizeStepFor(elementType: ElementType | string | null | undefined): number {
  return usesFreeShapeSizeStep(elementType) ? FREE_SHAPE_SIZE_STEP : NODE_GRID_STEP
}

/**
 * Rounds a node dimension to `step`, never going below `min` (itself rounded up to `step`).
 */
export function snapNodeSize(value: number, min: number, step: number = NODE_GRID_STEP): number {
  const floor = Math.ceil(min / step) * step
  return Math.max(floor, Math.round(value / step) * step)
}
