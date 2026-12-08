import { ELEMENT_TYPE_META, isBpmnElement, type ElementType } from '@/types/models'

/**
 * Visual container rules shared by the canvas and the AI draft layout.
 * Mirrors `DiagramContainment.VisualContainerTypes` in
 * `backend/src/EaTool.Api/Domain/DiagramContainment.cs`; keep both lists in sync.
 */

/** Elements whose only purpose is to enclose others (Grouping, UML packages/frames). */
export function isDedicatedContainerElement(elementType: ElementType): boolean {
  if (elementType === 'ArchiMate_Grouping') return true
  const meta = ELEMENT_TYPE_META[elementType]
  return meta?.umlShape === 'package' || meta?.umlShape === 'frame'
}

/** Regular elements that may be enlarged to enclose others (Location, Node, Plateau, …). */
export function isExpandableContainerElement(elementType: ElementType): boolean {
  return (
    elementType === 'ArchiMate_Location' ||
    elementType === 'ArchiMate_Node' ||
    elementType === 'ArchiMate_Plateau' ||
    elementType === 'UML_Node' ||
    elementType === 'UML_Device' ||
    elementType === 'UML_ExecutionEnvironment' ||
    elementType === 'UML_Component' ||
    elementType === 'UML_State'
  )
}

export function isPotentialContainerElement(elementType: ElementType): boolean {
  return isDedicatedContainerElement(elementType) || isExpandableContainerElement(elementType)
}

/** True when `parentType` encloses `childType` purely visually (no ParentNodeId, absolute coordinates). */
export function isVisualContainment(parentType: ElementType, childType: ElementType): boolean {
  return !isBpmnElement(parentType) && !isBpmnElement(childType) && isPotentialContainerElement(parentType)
}
