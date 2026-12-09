import { isJunctionType } from '@/data/archimate32'
import {
  isArchiMateElement,
  RELATIONSHIP_TYPE_META,
  type ElementType,
  type ModelElementDto,
  type ModelRelationshipDto,
  type RelationshipType,
} from '@/types/models'

const archiMateRelationshipTypes = new Set<RelationshipType>([
  'Composition', 'Aggregation', 'Assignment', 'Realization', 'Serving', 'Access',
  'Influence', 'Association', 'Triggering', 'Flow', 'Specialization',
])

export function relationshipEndpointTypes(
  elementType: ElementType | undefined,
  relationshipIsSource: boolean,
  isArchiMateRelationship: boolean,
): RelationshipType[] {
  if (!elementType || !isArchiMateElement(elementType) || isJunctionType(elementType) || !isArchiMateRelationship) {
    return []
  }
  if (!relationshipIsSource && ['ArchiMate_Grouping', 'ArchiMate_Location', 'ArchiMate_Plateau'].includes(elementType)) {
    return ['Composition', 'Aggregation', 'Association']
  }
  return ['Association']
}

export function isArchiMateRelationship(
  relationshipId: string,
  relationships: ReadonlyMap<string, ModelRelationshipDto>,
  elements: ReadonlyMap<string, ModelElementDto>,
): boolean {
  const visited = new Set<string>()
  let current: string | null | undefined = relationshipId
  while (current) {
    if (visited.has(current) || visited.size === 16) return false
    visited.add(current)
    const relationship = relationships.get(current)
    if (!relationship || !archiMateRelationshipTypes.has(relationship.relationshipType)) return false
    for (const elementId of [relationship.sourceElementId, relationship.targetElementId]) {
      if (!elementId) continue
      const element = elements.get(elementId)
      if (!element || !isArchiMateElement(element.elementType)) return false
    }
    current = relationship.sourceRelationshipId ?? relationship.targetRelationshipId
  }
  return true
}

export function relationshipEndpointLabel(
  relationship: ModelRelationshipDto | undefined,
  elements: ReadonlyMap<string, ModelElementDto>,
  relationships: ReadonlyMap<string, ModelRelationshipDto>,
  depth = 0,
): string {
  if (!relationship || depth >= 17) return 'Beziehung'
  if (relationship.name) return relationship.name
  const resolve = (elementId: string | null, relationshipId?: string | null): string => {
    if (elementId) return elements.get(elementId)?.title ?? '…'
    return relationshipId
      ? relationshipEndpointLabel(relationships.get(relationshipId), elements, relationships, depth + 1)
      : '…'
  }
  const source = resolve(relationship.sourceElementId, relationship.sourceRelationshipId)
  const target = resolve(relationship.targetElementId, relationship.targetRelationshipId)
  return `${RELATIONSHIP_TYPE_META[relationship.relationshipType].label} (${source} → ${target})`
}

export function relationshipEndLabel(
  elementId: string | null,
  relationshipId: string | null | undefined,
  elements: ReadonlyMap<string, ModelElementDto>,
  relationships: ReadonlyMap<string, ModelRelationshipDto>,
): string {
  if (elementId) return elements.get(elementId)?.title ?? '…'
  return relationshipId ? relationshipEndpointLabel(relationships.get(relationshipId), elements, relationships) : '…'
}
