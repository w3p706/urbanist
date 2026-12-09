import { getAllowedRelationshipTypes, isJunctionContainment, isJunctionType } from '@/data/archimate32'
import type { ModelElementDto, ModelRelationshipDto, RelationshipType } from '@/types/models'

type GraphElement = Pick<ModelElementDto, 'id' | 'elementType'>
type GraphEdge = Pick<ModelRelationshipDto, 'sourceElementId' | 'targetElementId' | 'relationshipType'>

type ElementEdge = GraphEdge & { sourceElementId: string; targetElementId: string }

function hasElementEndpoints<T extends GraphEdge>(edge: T): edge is T & ElementEdge {
  return edge.sourceElementId !== null && edge.targetElementId !== null
}

export function getAllowedRelationshipTypesInGraph(
  sourceId: string,
  targetId: string,
  elements: ReadonlyMap<string, GraphElement>,
  relationships: readonly (GraphEdge & Pick<ModelRelationshipDto, 'id'>)[],
  excludedId?: string,
): RelationshipType[] {
  const typeOf = (id: string) => elements.get(id)?.elementType
  const sourceType = typeOf(sourceId)
  const targetType = typeOf(targetId)
  if (!sourceType || !targetType) return []

  const allowed = getAllowedRelationshipTypes(sourceType, targetType)
  if (!isJunctionType(sourceType) && !isJunctionType(targetType)) return allowed

  const isJunction = (id: string) => isJunctionType(typeOf(id))
  const adjacent = new Map<string, ElementEdge[]>()
  const add = (id: string, edge: ElementEdge) => {
    if (!isJunction(id)) return
    const edges = adjacent.get(id)
    if (edges) edges.push(edge)
    else adjacent.set(id, [edge])
  }

  for (const edge of relationships) {
    if (edge.id === excludedId || !hasElementEndpoints(edge)) continue
    const source = typeOf(edge.sourceElementId)
    const target = typeOf(edge.targetElementId)
    if (!source || !target || isJunctionContainment(source, target, edge.relationshipType)) continue
    add(edge.sourceElementId, edge)
    add(edge.targetElementId, edge)
  }

  const component = new Set([sourceId, targetId].filter(isJunction))
  const edges = new Set<ElementEdge>()
  for (const junction of component) {
    for (const edge of adjacent.get(junction) ?? []) {
      edges.add(edge)
      if (isJunction(edge.sourceElementId)) component.add(edge.sourceElementId)
      if (isJunction(edge.targetElementId)) component.add(edge.targetElementId)
    }
  }

  const candidate = { sourceElementId: sourceId, targetElementId: targetId }
  return allowed.filter((type) => {
    if (isJunctionContainment(sourceType, targetType, type)) return true
    if ([...edges].some((edge) => edge.relationshipType !== type)) return false

    const chain = [...edges, candidate]
    const outgoing = new Map<string, string[]>()
    for (const edge of chain) {
      const targets = outgoing.get(edge.sourceElementId)
      if (targets) targets.push(edge.targetElementId)
      else outgoing.set(edge.sourceElementId, [edge.targetElementId])
    }

    for (const source of outgoing.keys()) {
      if (isJunction(source)) continue
      const reached = new Set(outgoing.get(source))
      for (const target of reached) {
        if (isJunction(target)) {
          for (const next of outgoing.get(target) ?? []) reached.add(next)
        } else if (!getAllowedRelationshipTypes(typeOf(source), typeOf(target)).includes(type)) {
          return false
        }
      }
    }
    return true
  })
}

export function getIncompleteJunctionIds(
  elements: ReadonlyMap<string, GraphElement>,
  relationships: readonly GraphEdge[],
): Set<string> {
  const incoming = new Set<string>()
  const outgoing = new Set<string>()
  for (const edge of relationships) {
    if (!hasElementEndpoints(edge)) continue
    const source = elements.get(edge.sourceElementId)?.elementType
    const target = elements.get(edge.targetElementId)?.elementType
    if (!source || !target || isJunctionContainment(source, target, edge.relationshipType)) continue
    incoming.add(edge.targetElementId)
    outgoing.add(edge.sourceElementId)
  }
  return new Set([...elements.values()].filter(element =>
    isJunctionType(element.elementType) && (!incoming.has(element.id) || !outgoing.has(element.id)),
  ).map(element => element.id))
}
