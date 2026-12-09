import {
  ARCHIMATE_CONCEPT_INDEX,
  ARCHIMATE_RELATIONSHIP_MATRIX,
  type ArchiMateConcept,
} from '@/data/archimate32Matrix'
import {
  getAllowedUmlRelationshipTypes,
  suggestBestUmlRelationshipType,
} from '@/data/uml251'
import {
  getAllowedBpmnRelationshipTypes,
  suggestBestBpmnRelationshipType,
} from '@/data/bpmn20'
import type { ElementType, RelationshipType } from '@/types/models'

export type ArchiMateLayer =
  | 'strategy'
  | 'business'
  | 'application'
  | 'technology'
  | 'physical'
  | 'motivation'
  | 'implementation'
  | 'composite'

export type ArchiMateAspect =
  | 'active-structure'
  | 'behavior'
  | 'passive-structure'
  | 'motivation'
  | 'composite'

export type ArchiMateShapeVariant =
  | 'structure'
  | 'behavior'
  | 'passive'
  | 'motivation'
  | 'grouping'
  | 'junction'
  | 'event'
  | 'service'

export interface LayerPalette {
  id: ArchiMateLayer
  label: string
  shortLabel: string
  bg: string
  header: string
  border: string
  text: string
  minimap: string
}

export const ARCHIMATE_LAYER_ORDER: ArchiMateLayer[] = [
  'strategy',
  'business',
  'application',
  'technology',
  'physical',
  'motivation',
  'implementation',
  'composite',
]

export const ARCHIMATE_LAYER_META: Record<ArchiMateLayer, LayerPalette> = {
  strategy: {
    id: 'strategy',
    label: 'Strategy',
    shortLabel: 'Strategy',
    bg: '#fef6df',
    header: '#f5deaa',
    border: '#d4a54a',
    text: '#6b470c',
    minimap: '#eab308',
  },
  business: {
    id: 'business',
    label: 'Business',
    shortLabel: 'Business',
    bg: '#fefce6',
    header: '#fdf1a6',
    border: '#d4be2e',
    text: '#5c4e08',
    minimap: '#facc15',
  },
  application: {
    id: 'application',
    label: 'Application',
    shortLabel: 'Application',
    bg: '#effaff',
    header: '#b5e3f5',
    border: '#38bdf8',
    text: '#0c4a6e',
    minimap: '#38bdf8',
  },
  technology: {
    id: 'technology',
    label: 'Technology',
    shortLabel: 'Technology',
    bg: '#f0faf0',
    header: '#c9e7b7',
    border: '#5cb85c',
    text: '#1b5e20',
    minimap: '#4ade80',
  },
  physical: {
    id: 'physical',
    label: 'Physical (Technology)',
    shortLabel: 'Physical',
    bg: '#ebf8f1',
    header: '#b7e4c7',
    border: '#3d9970',
    text: '#14532d',
    minimap: '#34d399',
  },
  motivation: {
    id: 'motivation',
    label: 'Motivation',
    shortLabel: 'Motivation',
    bg: '#f5f3ff',
    header: '#d8ccff',
    border: '#8b7ae8',
    text: '#3b1f7e',
    minimap: '#a78bfa',
  },
  implementation: {
    id: 'implementation',
    label: 'Implementation & Migration',
    shortLabel: 'Impl. & Migr.',
    bg: '#fff1f4',
    header: '#ffd6de',
    border: '#e87990',
    text: '#881337',
    minimap: '#fb7185',
  },
  composite: {
    id: 'composite',
    label: 'Composite / Other',
    shortLabel: 'Composite',
    bg: '#f8fafc',
    header: '#e2e8f0',
    border: '#64748b',
    text: '#334155',
    minimap: '#94a3b8',
  },
}

export interface ArchiMateElementDef {
  type: `ArchiMate_${ArchiMateConcept}`
  concept: ArchiMateConcept
  label: string
  shortLabel: string
  layer: ArchiMateLayer
  aspect: ArchiMateAspect
  shape: ArchiMateShapeVariant
  defaultWidth: number
  defaultHeight: number
}

function def(
  concept: ArchiMateConcept,
  shortLabel: string,
  layer: ArchiMateLayer,
  aspect: ArchiMateAspect,
  shape: ArchiMateShapeVariant,
  defaultWidth = 220,
  defaultHeight = 100,
): ArchiMateElementDef {
  return {
    type: `ArchiMate_${concept}`,
    concept,
    label: `ArchiMate ${shortLabel}`,
    shortLabel,
    layer,
    aspect,
    shape,
    defaultWidth,
    defaultHeight,
  }
}

export const ARCHIMATE_ELEMENT_DEFS: readonly ArchiMateElementDef[] = [
  // Strategy (4)
  def('Resource', 'Resource', 'strategy', 'active-structure', 'structure'),
  def('Capability', 'Capability', 'strategy', 'behavior', 'behavior'),
  def('ValueStream', 'Value Stream', 'strategy', 'behavior', 'behavior'),
  def('CourseOfAction', 'Course of Action', 'strategy', 'behavior', 'behavior'),

  // Business (13)
  def('BusinessActor', 'Business Actor', 'business', 'active-structure', 'structure'),
  def('BusinessRole', 'Business Role', 'business', 'active-structure', 'structure'),
  def('BusinessCollaboration', 'Business Collaboration', 'business', 'active-structure', 'structure'),
  def('BusinessInterface', 'Business Interface', 'business', 'active-structure', 'structure'),
  def('BusinessProcess', 'Business Process', 'business', 'behavior', 'behavior'),
  def('BusinessFunction', 'Business Function', 'business', 'behavior', 'behavior'),
  def('BusinessInteraction', 'Business Interaction', 'business', 'behavior', 'behavior'),
  def('BusinessEvent', 'Business Event', 'business', 'behavior', 'event'),
  def('BusinessService', 'Business Service', 'business', 'behavior', 'service'),
  def('BusinessObject', 'Business Object', 'business', 'passive-structure', 'passive', 220, 100),
  def('Contract', 'Contract', 'business', 'passive-structure', 'passive', 220, 100),
  def('Representation', 'Representation', 'business', 'passive-structure', 'passive', 220, 100),
  def('Product', 'Product', 'business', 'composite', 'passive', 220, 100),

  // Application (9)
  def('ApplicationComponent', 'Application Component', 'application', 'active-structure', 'structure', 240, 100),
  def('ApplicationCollaboration', 'Application Collaboration', 'application', 'active-structure', 'structure', 240, 100),
  def('ApplicationInterface', 'Application Interface', 'application', 'active-structure', 'structure'),
  def('ApplicationFunction', 'Application Function', 'application', 'behavior', 'behavior'),
  def('ApplicationInteraction', 'Application Interaction', 'application', 'behavior', 'behavior'),
  def('ApplicationProcess', 'Application Process', 'application', 'behavior', 'behavior'),
  def('ApplicationEvent', 'Application Event', 'application', 'behavior', 'event'),
  def('ApplicationService', 'Application Service', 'application', 'behavior', 'service'),
  def('DataObject', 'Data Object', 'application', 'passive-structure', 'passive', 220, 100),

  // Technology (13)
  def('Node', 'Node', 'technology', 'active-structure', 'structure', 240, 100),
  def('Device', 'Device', 'technology', 'active-structure', 'structure'),
  def('SystemSoftware', 'System Software', 'technology', 'active-structure', 'structure'),
  def('TechnologyCollaboration', 'Technology Collaboration', 'technology', 'active-structure', 'structure'),
  def('TechnologyInterface', 'Technology Interface', 'technology', 'active-structure', 'structure'),
  def('Path', 'Path', 'technology', 'active-structure', 'structure'),
  def('CommunicationNetwork', 'Communication Network', 'technology', 'active-structure', 'structure'),
  def('TechnologyFunction', 'Technology Function', 'technology', 'behavior', 'behavior'),
  def('TechnologyProcess', 'Technology Process', 'technology', 'behavior', 'behavior'),
  def('TechnologyInteraction', 'Technology Interaction', 'technology', 'behavior', 'behavior'),
  def('TechnologyEvent', 'Technology Event', 'technology', 'behavior', 'event'),
  def('TechnologyService', 'Technology Service', 'technology', 'behavior', 'service'),
  def('Artifact', 'Artifact', 'technology', 'passive-structure', 'passive', 220, 100),

  // Physical (Technology Layer in 3.2) (4)
  def('Equipment', 'Equipment', 'physical', 'active-structure', 'structure'),
  def('Facility', 'Facility', 'physical', 'active-structure', 'structure'),
  def('DistributionNetwork', 'Distribution Network', 'physical', 'active-structure', 'structure'),
  def('Material', 'Material', 'physical', 'passive-structure', 'passive', 220, 100),

  // Motivation (10)
  def('Stakeholder', 'Stakeholder', 'motivation', 'motivation', 'motivation'),
  def('Driver', 'Driver', 'motivation', 'motivation', 'motivation'),
  def('Assessment', 'Assessment', 'motivation', 'motivation', 'motivation'),
  def('Goal', 'Goal', 'motivation', 'motivation', 'motivation'),
  def('Outcome', 'Outcome', 'motivation', 'motivation', 'motivation'),
  def('Principle', 'Principle', 'motivation', 'motivation', 'motivation'),
  def('Requirement', 'Requirement', 'motivation', 'motivation', 'motivation'),
  def('Constraint', 'Constraint', 'motivation', 'motivation', 'motivation'),
  def('Meaning', 'Meaning', 'motivation', 'motivation', 'motivation'),
  def('Value', 'Value', 'motivation', 'motivation', 'motivation'),

  // Implementation & Migration (5) — in 3.2 Plateau & Gap share the pink palette
  def('WorkPackage', 'Work Package', 'implementation', 'behavior', 'behavior'),
  def('Deliverable', 'Deliverable', 'implementation', 'passive-structure', 'passive', 220, 100),
  def('ImplementationEvent', 'Implementation Event', 'implementation', 'behavior', 'event'),
  def('Plateau', 'Plateau', 'implementation', 'composite', 'structure'),
  def('Gap', 'Gap', 'implementation', 'passive-structure', 'passive'),

  // Composite / Other (2)
  def('Grouping', 'Grouping', 'composite', 'composite', 'grouping', 240, 120),
  def('Location', 'Location', 'composite', 'composite', 'structure'),
  def('AndJunction', 'And Junction', 'composite', 'composite', 'junction', 20, 20),
  def('OrJunction', 'Or Junction', 'composite', 'composite', 'junction', 20, 20),
]

export const ARCHIMATE_DEF_BY_TYPE: Partial<Record<ElementType, ArchiMateElementDef>> =
  Object.fromEntries(ARCHIMATE_ELEMENT_DEFS.map((d) => [d.type, d]))

const CODE_TO_REL_ORDER: readonly [string, RelationshipType][] = [
  ['c', 'Composition'],
  ['g', 'Aggregation'],
  ['i', 'Assignment'],
  ['r', 'Realization'],
  ['v', 'Serving'],
  ['a', 'Access'],
  ['n', 'Influence'],
  ['t', 'Triggering'],
  ['f', 'Flow'],
  ['s', 'Specialization'],
  ['o', 'Association'],
]

const ALL_FLEXIBLE_RELATIONSHIPS: RelationshipType[] = [
  'Realization',
  'Serving',
  'Dependency',
  'Trace',
  'Association',
  'Flow',
  'Composition',
  'Aggregation',
  'Assignment',
  'Access',
  'Influence',
  'Triggering',
  'Specialization',
  'Generalization',
  'InterfaceRealization',
  'Usage',
  'Abstraction',
  'Substitution',
  'Connector',
  'CommunicationPath',
  'Deployment',
  'Manifestation',
  'PackageImport',
  'PackageMerge',
  'ProfileApplication',
  'Extension',
  'Include',
  'Extend',
  'ControlFlow',
  'ObjectFlow',
  'Transition',
  'SyncMessage',
  'AsyncMessage',
  'ReplyMessage',
  'CreateMessage',
  'DestroyMessage',
  'Anchor',
  'SequenceFlow',
  'MessageFlow',
  'DataAssociation',
]

export function isJunctionType(type: string | undefined | null): boolean {
  return type === 'ArchiMate_AndJunction' || type === 'ArchiMate_OrJunction'
}

export function isJunctionContainment(source: string, target: string, type: RelationshipType): boolean {
  return isJunctionType(target) &&
    ['ArchiMate_Plateau', 'ArchiMate_Grouping', 'ArchiMate_Location'].includes(source) &&
    (type === 'Aggregation' || type === 'Composition')
}

function extractConcept(type: ElementType): string | null {
  if (isJunctionType(type)) return 'Junction'
  return type.startsWith('ArchiMate_') ? type.slice('ArchiMate_'.length) : null
}

/**
 * Returns the list of allowed relationship types between sourceType and targetType.
 * - ArchiMate <-> ArchiMate: strictly follows ArchiMate 3.2 Appendix B (relationships.xml).
 * - UML <-> UML: strictly follows OMG UML 2.5.1 (UML.xmi).
 * - BPMN <-> BPMN: strictly follows OMG BPMN 2.0.2 (Tables 7.3 & 7.4).
 * - Cross-notation (ArchiMate <-> UML <-> BPMN): all relationship types remain available.
 */
export function getAllowedRelationshipTypes(
  sourceType: ElementType | undefined,
  targetType: ElementType | undefined,
): RelationshipType[] {
  if (!sourceType || !targetType) return ALL_FLEXIBLE_RELATIONSHIPS

  const srcConcept = extractConcept(sourceType)
  const tgtConcept = extractConcept(targetType)

  const touchesJunction = srcConcept === 'Junction' || tgtConcept === 'Junction'
  if (touchesJunction && (!srcConcept || !tgtConcept)) return []

  if (srcConcept && tgtConcept) {
    const srcIdx = ARCHIMATE_CONCEPT_INDEX[srcConcept]
    const tgtIdx = ARCHIMATE_CONCEPT_INDEX[tgtConcept]
    if (srcIdx === undefined || tgtIdx === undefined) {
      return []
    }

    const codes = ARCHIMATE_RELATIONSHIP_MATRIX[srcIdx]?.[tgtIdx] ?? ''
    const result: RelationshipType[] = []
    for (const [code, relType] of CODE_TO_REL_ORDER) {
      if (codes.includes(code) && (!touchesJunction || 'afinortv'.includes(code) ||
          isJunctionContainment(sourceType, targetType, relType))) {
        result.push(relType)
      }
    }
    return result
  }

  if (sourceType.startsWith('UML_') && targetType.startsWith('UML_')) {
    return getAllowedUmlRelationshipTypes(sourceType, targetType)
  }

  if (sourceType.startsWith('BPMN_') && targetType.startsWith('BPMN_')) {
    return getAllowedBpmnRelationshipTypes(sourceType, targetType)
  }

  return ALL_FLEXIBLE_RELATIONSHIPS
}

export function isRelationshipAllowed(
  sourceType: ElementType | undefined,
  targetType: ElementType | undefined,
  relationshipType: RelationshipType,
): boolean {
  return getAllowedRelationshipTypes(sourceType, targetType).includes(relationshipType)
}

/**
 * Suggests the most natural valid relationship type for a given source -> target pair.
 */
export function suggestBestRelationshipType(
  sourceType: ElementType | undefined,
  targetType: ElementType | undefined,
): RelationshipType {
  if (!sourceType || !targetType) return 'Association'

  if (sourceType.startsWith('BPMN_') && targetType.startsWith('BPMN_')) {
    return suggestBestBpmnRelationshipType(sourceType, targetType)
  }

  if (sourceType.startsWith('UML_') && targetType.startsWith('UML_')) {
    return suggestBestUmlRelationshipType(sourceType, targetType)
  }

  const srcConcept = extractConcept(sourceType)
  const tgtConcept = extractConcept(targetType)
  if (!srcConcept || !tgtConcept) {
    return 'Realization'
  }

  const allowed = getAllowedRelationshipTypes(sourceType, targetType)
  if (allowed.length === 0) return 'Association'

  const srcDef = ARCHIMATE_DEF_BY_TYPE[sourceType]
  const tgtDef = ARCHIMATE_DEF_BY_TYPE[targetType]

  // Idiomatic preference order based on ArchiMate 3.2 layer/aspect semantics
  const preferred: RelationshipType[] = []
  if (tgtDef?.aspect === 'passive-structure' && srcDef?.aspect !== 'passive-structure') {
    preferred.push('Access', 'Realization', 'Association')
  } else if (tgtDef?.layer === 'motivation') {
    preferred.push('Realization', 'Influence', 'Association')
  } else if (srcDef?.layer === 'motivation') {
    preferred.push('Influence', 'Realization', 'Association')
  } else if (srcDef?.aspect === 'active-structure' && tgtDef?.aspect === 'behavior') {
    preferred.push('Assignment', 'Realization', 'Serving', 'Flow')
  } else {
    preferred.push('Serving', 'Flow', 'Realization', 'Triggering', 'Assignment', 'Composition', 'Aggregation', 'Association')
  }

  for (const candidate of preferred) {
    if (allowed.includes(candidate)) {
      return candidate
    }
  }

  return allowed[0]
}
