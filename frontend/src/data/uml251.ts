// OMG UML 2.5.1 (formal/2017-12-05) Metamodel Definitions & Strict Relationship Rules.
// Verified against local docs/specs/uml/xmi/UML.xmi, UMLDI.xmi, and uml-2.5.1-specs.txt.
import type { ElementType, RelationshipType } from '@/types/models'

export type UmlCategory =
  | 'class'
  | 'component'
  | 'deployment'
  | 'package'
  | 'usecase'
  | 'activity'
  | 'statemachine'
  | 'interaction'
  | 'common'

export type UmlShapeVariant =
  | 'classifier'     // Standard UML rectangular classifier with optional compartments
  | 'abstract'       // Italic title classifier
  | 'object'         // Underlined instance specification
  | 'oval'           // UseCase / Collaboration ellipse
  | 'actor'          // Stick figure actor
  | 'package'        // Package / Model / Profile folder tab
  | 'cube'           // 3D Node / Device / ExecutionEnvironment
  | 'artifact'       // Folded document corner
  | 'action'         // Rounded stadium/pill Action
  | 'state'          // Rounded State with optional internal behavior compartment
  | 'initial'        // Filled black circle (InitialNode / InitialPseudostate)
  | 'final'          // Bullseye circle (ActivityFinalNode / FinalState)
  | 'flow-final'     // Circle with X (FlowFinalNode)
  | 'diamond'        // Decision/Merge/Choice diamond
  | 'fork-join'      // Thick horizontal bar (Fork/Join)
  | 'history'        // Circle with H (HistoryPseudostate)
  | 'lifeline'       // Sequence/Communication Lifeline header + vertical dashed stem
  | 'execution'      // ExecutionSpecification / Activation bar
  | 'frame'          // Interaction / CombinedFragment / InteractionUse / StateMachine / SystemBoundary frame
  | 'note'           // Dog-eared UML Note / Constraint
  | 'port'           // Compact Port box

export type UmlConcept =
  // Class & Structure (10)
  | 'Class'
  | 'AbstractClass'
  | 'Interface'
  | 'Enumeration'
  | 'DataType'
  | 'PrimitiveType'
  | 'Signal'
  | 'AssociationClass'
  | 'Object'
  | 'Collaboration'
  // Component & Composite Structure (5)
  | 'Component'
  | 'Port'
  | 'Part'
  | 'Subsystem'
  | 'InformationItem'
  // Deployment (5)
  | 'Node'
  | 'Device'
  | 'ExecutionEnvironment'
  | 'Artifact'
  | 'DeploymentSpecification'
  // Package & Profile (5)
  | 'Package'
  | 'Model'
  | 'Profile'
  | 'Stereotype'
  | 'Metaclass'
  // Use Case (3)
  | 'Actor'
  | 'UseCase'
  | 'SystemBoundary'
  // Activity (9)
  | 'Activity'
  | 'Action'
  | 'InitialNode'
  | 'ActivityFinalNode'
  | 'FlowFinalNode'
  | 'DecisionMergeNode'
  | 'ForkJoinNode'
  | 'ObjectNode'
  | 'ActivityPartition'
  // State Machine (6)
  | 'StateMachine'
  | 'State'
  | 'InitialPseudostate'
  | 'FinalState'
  | 'ChoicePseudostate'
  | 'HistoryPseudostate'
  // Interaction / Sequence / Communication / Timing (7)
  | 'Interaction'
  | 'Lifeline'
  | 'ExecutionSpecification'
  | 'CombinedFragment'
  | 'InteractionUse'
  | 'StateInvariant'
  | 'DurationConstraint'
  // Common / Annotation (2)
  | 'Note'
  | 'Constraint'

export type UmlElementType = `UML_${UmlConcept}`

export interface UmlCategoryPalette {
  id: UmlCategory
  label: string
  shortLabel: string
  bg: string
  header: string
  border: string
  text: string
  minimap: string
}

export const UML_CATEGORY_ORDER: UmlCategory[] = [
  'class',
  'component',
  'deployment',
  'package',
  'usecase',
  'activity',
  'statemachine',
  'interaction',
  'common',
]

export const UML_CATEGORY_META: Record<UmlCategory, UmlCategoryPalette> = {
  class: {
    id: 'class',
    label: 'UML Klassen & Struktur',
    shortLabel: 'Klassen',
    bg: '#f8fafc',
    header: '#e0e7ff',
    border: '#4f46e5',
    text: '#312e81',
    minimap: '#6366f1',
  },
  component: {
    id: 'component',
    label: 'UML Komponenten & Komposition',
    shortLabel: 'Komponenten',
    bg: '#faf9ff',
    header: '#ddd6fe',
    border: '#7c3aed',
    text: '#4c1d95',
    minimap: '#8b5cf6',
  },
  deployment: {
    id: 'deployment',
    label: 'UML Verteilung (Deployment)',
    shortLabel: 'Deployment',
    bg: '#f0fdfa',
    header: '#ccfbf1',
    border: '#0d9488',
    text: '#134e4a',
    minimap: '#14b8a6',
  },
  package: {
    id: 'package',
    label: 'UML Packages & Profile',
    shortLabel: 'Packages/Profile',
    bg: '#fffbeb',
    header: '#fde68a',
    border: '#d97706',
    text: '#78350f',
    minimap: '#f59e0b',
  },
  usecase: {
    id: 'usecase',
    label: 'UML Anwendungsfälle (Use Case)',
    shortLabel: 'Use Case',
    bg: '#f0f9ff',
    header: '#bae6fd',
    border: '#0284c7',
    text: '#0c4a6e',
    minimap: '#0ea5e9',
  },
  activity: {
    id: 'activity',
    label: 'UML Aktivitäten',
    shortLabel: 'Aktivität',
    bg: '#f0fdf4',
    header: '#bbf7d0',
    border: '#16a34a',
    text: '#14532d',
    minimap: '#22c55e',
  },
  statemachine: {
    id: 'statemachine',
    label: 'UML Zustandsautomaten',
    shortLabel: 'Zustand',
    bg: '#fff7ed',
    header: '#fed7aa',
    border: '#ea580c',
    text: '#7c2d12',
    minimap: '#f97316',
  },
  interaction: {
    id: 'interaction',
    label: 'UML Interaktion / Sequenz / Timing',
    shortLabel: 'Sequenz/Interakt.',
    bg: '#fdf2f8',
    header: '#fbcfe8',
    border: '#db2777',
    text: '#831843',
    minimap: '#ec4899',
  },
  common: {
    id: 'common',
    label: 'UML Notizen & Constraints',
    shortLabel: 'Notizen',
    bg: '#fefce8',
    header: '#fef08a',
    border: '#ca8a04',
    text: '#713f12',
    minimap: '#eab308',
  },
}

export interface UmlElementDef {
  type: UmlElementType
  concept: UmlConcept
  label: string
  shortLabel: string
  category: UmlCategory
  defaultStereotype: string
  shape: UmlShapeVariant
  defaultWidth: number
  defaultHeight: number
  supportsAttributes?: boolean
  attributesLabel?: string
  supportsOperations?: boolean
  operationsLabel?: string
  frameKeyword?: string
}

function udef(
  concept: UmlConcept,
  shortLabel: string,
  category: UmlCategory,
  defaultStereotype: string,
  shape: UmlShapeVariant,
  opts: {
    w?: number
    h?: number
    attrs?: boolean
    attrsLabel?: string
    ops?: boolean
    opsLabel?: string
    frameKeyword?: string
  } = {},
): UmlElementDef {
  return {
    type: `UML_${concept}`,
    concept,
    label: `UML ${shortLabel}`,
    shortLabel,
    category,
    defaultStereotype,
    shape,
    defaultWidth: opts.w ?? 220,
    defaultHeight: opts.h ?? 100,
    supportsAttributes: opts.attrs,
    attributesLabel: opts.attrsLabel,
    supportsOperations: opts.ops,
    operationsLabel: opts.opsLabel,
    frameKeyword: opts.frameKeyword,
  }
}

export const UML_ELEMENT_DEFS: readonly UmlElementDef[] = [
  // Class & Structure (10)
  udef('Class', 'Class', 'class', '', 'classifier', {
    w: 240,
    h: 120,
    attrs: true,
    attrsLabel: 'Attribute',
    ops: true,
    opsLabel: 'Operationen',
  }),
  udef('AbstractClass', 'Abstract Class', 'class', '«abstract»', 'abstract', {
    w: 240,
    h: 120,
    attrs: true,
    attrsLabel: 'Attribute',
    ops: true,
    opsLabel: 'Operationen',
  }),
  udef('Interface', 'Interface', 'class', '«interface»', 'classifier', {
    w: 220,
    h: 100,
    attrs: true,
    attrsLabel: 'Konstanten / Attribute',
    ops: true,
    opsLabel: 'Operationen',
  }),
  udef('Enumeration', 'Enumeration', 'class', '«enumeration»', 'classifier', {
    w: 220,
    h: 120,
    attrs: true,
    attrsLabel: 'Literale',
  }),
  udef('DataType', 'Data Type', 'class', '«dataType»', 'classifier', {
    w: 220,
    h: 100,
    attrs: true,
    attrsLabel: 'Attribute',
    ops: true,
    opsLabel: 'Operationen',
  }),
  udef('PrimitiveType', 'Primitive Type', 'class', '«primitive»', 'classifier', { w: 200, h: 80 }),
  udef('Signal', 'Signal', 'class', '«signal»', 'classifier', {
    w: 220,
    h: 100,
    attrs: true,
    attrsLabel: 'Parameter / Attribute',
  }),
  udef('AssociationClass', 'Association Class', 'class', '«associationClass»', 'classifier', {
    w: 240,
    h: 120,
    attrs: true,
    attrsLabel: 'Attribute',
    ops: true,
    opsLabel: 'Operationen',
  }),
  udef('Object', 'Object (Instance)', 'class', '', 'object', {
    w: 220,
    h: 100,
    attrs: true,
    attrsLabel: 'Slots (Werte)',
  }),
  udef('Collaboration', 'Collaboration', 'class', '«collaboration»', 'oval', { w: 220, h: 100 }),

  // Component & Composite Structure (5)
  udef('Component', 'Component', 'component', '«component»', 'classifier', {
    w: 240,
    h: 120,
    attrs: true,
    attrsLabel: 'Properties / Ports',
    ops: true,
    opsLabel: 'Schnittstellen / Operationen',
  }),
  udef('Port', 'Port', 'component', '«port»', 'port', { w: 150, h: 72 }),
  udef('Part', 'Part (Property)', 'component', '«part»', 'classifier', {
    w: 220,
    h: 100,
    attrs: true,
    attrsLabel: 'Properties',
  }),
  udef('Subsystem', 'Subsystem', 'component', '«subsystem»', 'classifier', {
    w: 240,
    h: 100,
    attrs: true,
    attrsLabel: 'Properties',
    ops: true,
    opsLabel: 'Operationen',
  }),
  udef('InformationItem', 'Information Item', 'component', '«information»', 'classifier', {
    w: 220,
    h: 100,
  }),

  // Deployment (5)
  udef('Node', 'Node', 'deployment', '«node»', 'cube', { w: 240, h: 100 }),
  udef('Device', 'Device', 'deployment', '«device»', 'cube', { w: 240, h: 100 }),
  udef('ExecutionEnvironment', 'Execution Environment', 'deployment', '«executionEnvironment»', 'cube', {
    w: 240,
    h: 100,
  }),
  udef('Artifact', 'Artifact', 'deployment', '«artifact»', 'artifact', {
    w: 220,
    h: 100,
    attrs: true,
    attrsLabel: 'Properties',
  }),
  udef('DeploymentSpecification', 'Deployment Spec', 'deployment', '«deployment spec»', 'classifier', {
    w: 240,
    h: 100,
    attrs: true,
    attrsLabel: 'Konfigurationsparameter',
  }),

  // Package & Profile (5)
  udef('Package', 'Package', 'package', '', 'package', { w: 220, h: 100 }),
  udef('Model', 'Model', 'package', '«model»', 'package', { w: 220, h: 100 }),
  udef('Profile', 'Profile', 'package', '«profile»', 'package', { w: 220, h: 100 }),
  udef('Stereotype', 'Stereotype', 'package', '«stereotype»', 'classifier', {
    w: 220,
    h: 100,
    attrs: true,
    attrsLabel: 'Tag-Definitionen',
  }),
  udef('Metaclass', 'Metaclass', 'package', '«metaclass»', 'classifier', { w: 220, h: 100 }),

  // Use Case (3)
  udef('Actor', 'Actor', 'usecase', '«actor»', 'actor', { w: 150, h: 118 }),
  udef('UseCase', 'Use Case', 'usecase', '', 'oval', {
    w: 220,
    h: 100,
    attrs: true,
    attrsLabel: 'Extension Points',
  }),
  udef('SystemBoundary', 'System Boundary', 'usecase', '«system»', 'frame', {
    w: 260,
    h: 120,
    frameKeyword: 'subject',
  }),

  // Activity (9)
  udef('Activity', 'Activity', 'activity', '«activity»', 'frame', {
    w: 240,
    h: 100,
    frameKeyword: 'act',
  }),
  udef('Action', 'Action', 'activity', '', 'action', { w: 220, h: 80 }),
  udef('InitialNode', 'Initial Node', 'activity', '', 'initial', { w: 110, h: 74 }),
  udef('ActivityFinalNode', 'Activity Final', 'activity', '', 'final', { w: 116, h: 74 }),
  udef('FlowFinalNode', 'Flow Final', 'activity', '', 'flow-final', { w: 116, h: 74 }),
  udef('DecisionMergeNode', 'Decision / Merge', 'activity', '', 'diamond', { w: 148, h: 92 }),
  udef('ForkJoinNode', 'Fork / Join', 'activity', '', 'fork-join', { w: 170, h: 64 }),
  udef('ObjectNode', 'Object Node', 'activity', '«objectNode»', 'classifier', { w: 220, h: 80 }),
  udef('ActivityPartition', 'Activity Partition', 'activity', '«swimlane»', 'frame', {
    w: 240,
    h: 120,
    frameKeyword: 'partition',
  }),

  // State Machine (6)
  udef('StateMachine', 'State Machine', 'statemachine', '«stateMachine»', 'frame', {
    w: 240,
    h: 100,
    frameKeyword: 'stm',
  }),
  udef('State', 'State', 'statemachine', '', 'state', {
    w: 220,
    h: 100,
    ops: true,
    opsLabel: 'Interne Aktivitäten (entry / do / exit)',
  }),
  udef('InitialPseudostate', 'Initial State', 'statemachine', '', 'initial', { w: 110, h: 74 }),
  udef('FinalState', 'Final State', 'statemachine', '', 'final', { w: 116, h: 74 }),
  udef('ChoicePseudostate', 'Choice / Junction', 'statemachine', '', 'diamond', { w: 148, h: 92 }),
  udef('HistoryPseudostate', 'History State', 'statemachine', '', 'history', { w: 116, h: 74 }),

  // Interaction / Sequence / Communication / Timing (7)
  udef('Interaction', 'Interaction', 'interaction', '«interaction»', 'frame', {
    w: 240,
    h: 108,
    frameKeyword: 'sd',
  }),
  udef('Lifeline', 'Lifeline', 'interaction', '', 'lifeline', { w: 205, h: 170 }),
  udef('ExecutionSpecification', 'Activation (Execution)', 'interaction', '', 'execution', {
    w: 22,
    h: 100,
  }),
  udef('CombinedFragment', 'Combined Fragment', 'interaction', 'alt / opt / loop', 'frame', {
    w: 245,
    h: 114,
    attrs: true,
    attrsLabel: 'Operanden / Guards ([...])',
    frameKeyword: 'alt',
  }),
  udef('InteractionUse', 'Interaction Use', 'interaction', 'ref', 'frame', {
    w: 220,
    h: 96,
    frameKeyword: 'ref',
  }),
  udef('StateInvariant', 'State Invariant / Timing', 'interaction', '«stateInvariant»', 'state', {
    w: 225,
    h: 94,
    attrs: true,
    attrsLabel: 'Zustände / Zeitpunkte',
  }),
  udef('DurationConstraint', 'Duration / Timing Constraint', 'interaction', '{duration}', 'note', {
    w: 220,
    h: 88,
  }),

  // Common / Annotation (2)
  udef('Note', 'Note (Comment)', 'common', '«note»', 'note', { w: 220, h: 100 }),
  udef('Constraint', 'Constraint', 'common', '{constraint}', 'note', { w: 220, h: 100 }),
]

export const UML_DEF_BY_TYPE: Partial<Record<ElementType, UmlElementDef>> = Object.fromEntries(
  UML_ELEMENT_DEFS.map((d) => [d.type, d]),
)

export const UML_MULTIPLICITY_RELATIONSHIPS = new Set<RelationshipType>([
  'Association',
  'Aggregation',
  'Composition',
  'Connector',
  'CommunicationPath',
])

export function supportsUmlMultiplicity(relType: RelationshipType): boolean {
  return UML_MULTIPLICITY_RELATIONSHIPS.has(relType)
}

// =========================================================================
// Strict OMG UML 2.5.1 Relationship Matrix (mirrors UmlRelationshipMatrix.cs)
// =========================================================================

const ORDERED_UML_RELATIONSHIPS: readonly RelationshipType[] = [
  'Association',
  'Aggregation',
  'Composition',
  'Generalization',
  'InterfaceRealization',
  'Realization',
  'Dependency',
  'Usage',
  'Abstraction',
  'Substitution',
  'Trace',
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
]

const CLASSIFIERS = new Set<ElementType>([
  'UML_Class',
  'UML_AbstractClass',
  'UML_Interface',
  'UML_Enumeration',
  'UML_DataType',
  'UML_PrimitiveType',
  'UML_Signal',
  'UML_AssociationClass',
  'UML_Collaboration',
  'UML_Component',
  'UML_Subsystem',
  'UML_InformationItem',
  'UML_Node',
  'UML_Device',
  'UML_ExecutionEnvironment',
  'UML_Artifact',
  'UML_DeploymentSpecification',
  'UML_Stereotype',
  'UML_Metaclass',
  'UML_Actor',
  'UML_UseCase',
  'UML_Activity',
  'UML_StateMachine',
  'UML_Interaction',
])

const BEHAVIORED_CLASSIFIERS = new Set<ElementType>([
  'UML_Class',
  'UML_AbstractClass',
  'UML_AssociationClass',
  'UML_Collaboration',
  'UML_Component',
  'UML_Subsystem',
  'UML_Node',
  'UML_Device',
  'UML_ExecutionEnvironment',
  'UML_Artifact',
  'UML_Stereotype',
  'UML_Actor',
  'UML_UseCase',
  'UML_Activity',
  'UML_StateMachine',
  'UML_Interaction',
])

const ASSOCIABLE_ELEMENTS = new Set<ElementType>([
  ...CLASSIFIERS,
  'UML_Object',
  'UML_Part',
  'UML_Port',
  'UML_SystemBoundary',
])

const AGGREGATE_WHOLE_ELEMENTS = new Set<ElementType>([
  ...CLASSIFIERS,
  'UML_Object',
  'UML_Part',
  'UML_Package',
  'UML_Model',
  'UML_Profile',
])

const AGGREGATE_PART_ELEMENTS = new Set<ElementType>([
  ...CLASSIFIERS,
  'UML_Object',
  'UML_Part',
  'UML_Port',
  'UML_Package',
  'UML_Model',
  'UML_Profile',
])

const CONNECTABLE_ELEMENTS = new Set<ElementType>([
  'UML_Port',
  'UML_Part',
  'UML_Component',
  'UML_Subsystem',
  'UML_Interface',
  'UML_Class',
  'UML_Collaboration',
  'UML_Object',
])

const DEPLOYED_ARTIFACTS = new Set<ElementType>([
  'UML_Artifact',
  'UML_DeploymentSpecification',
  'UML_Component',
  'UML_Object',
])

const DEPLOYMENT_TARGETS = new Set<ElementType>([
  'UML_Node',
  'UML_Device',
  'UML_ExecutionEnvironment',
  'UML_Object',
  'UML_Component',
  'UML_Part',
])

const DEPLOYMENT_NODES = new Set<ElementType>([
  'UML_Node',
  'UML_Device',
  'UML_ExecutionEnvironment',
])

const PACKAGES = new Set<ElementType>(['UML_Package', 'UML_Model', 'UML_Profile'])

const ACTIVITY_NODES = new Set<ElementType>([
  'UML_Activity',
  'UML_Action',
  'UML_InitialNode',
  'UML_ActivityFinalNode',
  'UML_FlowFinalNode',
  'UML_DecisionMergeNode',
  'UML_ForkJoinNode',
  'UML_ObjectNode',
  'UML_ActivityPartition',
  'UML_InteractionUse',
  'UML_Interaction',
])

const ACTIVITY_FINAL_NODES = new Set<ElementType>(['UML_ActivityFinalNode', 'UML_FlowFinalNode'])

const VERTICES = new Set<ElementType>([
  'UML_State',
  'UML_InitialPseudostate',
  'UML_FinalState',
  'UML_ChoicePseudostate',
  'UML_HistoryPseudostate',
  'UML_StateMachine',
  'UML_StateInvariant',
])

const INTERACTION_PARTICIPANTS = new Set<ElementType>([
  'UML_Lifeline',
  'UML_ExecutionSpecification',
  'UML_Actor',
  'UML_Object',
  'UML_Component',
  'UML_Class',
  'UML_CombinedFragment',
  'UML_InteractionUse',
  'UML_Interaction',
  'UML_StateInvariant',
])

const ANNOTATIONS = new Set<ElementType>(['UML_Note', 'UML_Constraint', 'UML_DurationConstraint'])

const NON_NAMED_CONTROL_ELEMENTS = new Set<ElementType>([
  'UML_Note',
  'UML_InitialNode',
  'UML_ActivityFinalNode',
  'UML_FlowFinalNode',
  'UML_DecisionMergeNode',
  'UML_ForkJoinNode',
  'UML_InitialPseudostate',
  'UML_FinalState',
  'UML_ChoicePseudostate',
  'UML_HistoryPseudostate',
])

function getGeneralizationFamily(type: ElementType): string | null {
  switch (type) {
    case 'UML_Class':
    case 'UML_AbstractClass':
    case 'UML_AssociationClass':
    case 'UML_Component':
    case 'UML_Subsystem':
    case 'UML_Collaboration':
    case 'UML_Activity':
    case 'UML_StateMachine':
    case 'UML_Interaction':
      return 'ClassLike'
    case 'UML_Interface':
      return 'Interface'
    case 'UML_DataType':
    case 'UML_PrimitiveType':
    case 'UML_Enumeration':
      return 'DataType'
    case 'UML_Signal':
      return 'Signal'
    case 'UML_Node':
    case 'UML_Device':
    case 'UML_ExecutionEnvironment':
      return 'Node'
    case 'UML_Artifact':
    case 'UML_DeploymentSpecification':
      return 'Artifact'
    case 'UML_Actor':
      return 'Actor'
    case 'UML_UseCase':
      return 'UseCase'
    case 'UML_Stereotype':
      return 'Stereotype'
    case 'UML_Metaclass':
      return 'Metaclass'
    case 'UML_InformationItem':
      return 'InformationItem'
    default:
      return null
  }
}

function isNamedUmlElement(type: ElementType): boolean {
  return type.startsWith('UML_') && !NON_NAMED_CONTROL_ELEMENTS.has(type)
}

export function isUmlRelationshipAllowed(
  sourceType: ElementType,
  targetType: ElementType,
  relType: RelationshipType,
): boolean {
  if (!sourceType.startsWith('UML_') || !targetType.startsWith('UML_')) {
    return false
  }

  switch (relType) {
    case 'Association':
      return ASSOCIABLE_ELEMENTS.has(sourceType) && ASSOCIABLE_ELEMENTS.has(targetType)
    case 'Aggregation':
    case 'Composition':
      return AGGREGATE_WHOLE_ELEMENTS.has(sourceType) && AGGREGATE_PART_ELEMENTS.has(targetType)
    case 'Generalization': {
      const sf = getGeneralizationFamily(sourceType)
      const tf = getGeneralizationFamily(targetType)
      return sf !== null && tf !== null && (sf === tf || (sf === 'Stereotype' && tf === 'ClassLike'))
    }
    case 'InterfaceRealization':
      return BEHAVIORED_CLASSIFIERS.has(sourceType) && targetType === 'UML_Interface'
    case 'Realization':
    case 'Dependency':
    case 'Usage':
    case 'Abstraction':
    case 'Trace':
      return isNamedUmlElement(sourceType) && isNamedUmlElement(targetType)
    case 'Substitution':
      return CLASSIFIERS.has(sourceType) && CLASSIFIERS.has(targetType)
    case 'Connector':
      return CONNECTABLE_ELEMENTS.has(sourceType) && CONNECTABLE_ELEMENTS.has(targetType)
    case 'CommunicationPath':
      return DEPLOYMENT_NODES.has(sourceType) && DEPLOYMENT_NODES.has(targetType)
    case 'Deployment':
      return DEPLOYED_ARTIFACTS.has(sourceType) && DEPLOYMENT_TARGETS.has(targetType)
    case 'Manifestation':
      return (
        (sourceType === 'UML_Artifact' || sourceType === 'UML_DeploymentSpecification') &&
        isNamedUmlElement(targetType)
      )
    case 'PackageImport':
      return (PACKAGES.has(sourceType) || CLASSIFIERS.has(sourceType)) && PACKAGES.has(targetType)
    case 'PackageMerge':
      return PACKAGES.has(sourceType) && PACKAGES.has(targetType)
    case 'ProfileApplication':
      return (sourceType === 'UML_Package' || sourceType === 'UML_Model') && targetType === 'UML_Profile'
    case 'Extension':
      return (
        sourceType === 'UML_Stereotype' &&
        (targetType === 'UML_Metaclass' || targetType === 'UML_Class')
      )
    case 'Include':
    case 'Extend':
      return sourceType === 'UML_UseCase' && targetType === 'UML_UseCase'
    case 'ControlFlow':
      return (
        ACTIVITY_NODES.has(sourceType) &&
        ACTIVITY_NODES.has(targetType) &&
        !ACTIVITY_FINAL_NODES.has(sourceType) &&
        targetType !== 'UML_InitialNode'
      )
    case 'ObjectFlow':
      return (
        ACTIVITY_NODES.has(sourceType) &&
        ACTIVITY_NODES.has(targetType) &&
        !ACTIVITY_FINAL_NODES.has(sourceType) &&
        targetType !== 'UML_InitialNode' &&
        (sourceType === 'UML_ObjectNode' ||
          targetType === 'UML_ObjectNode' ||
          sourceType === 'UML_Action' ||
          targetType === 'UML_Action' ||
          sourceType === 'UML_Activity' ||
          targetType === 'UML_Activity')
      )
    case 'Transition':
      return (
        VERTICES.has(sourceType) &&
        VERTICES.has(targetType) &&
        sourceType !== 'UML_FinalState' &&
        targetType !== 'UML_InitialPseudostate'
      )
    case 'SyncMessage':
    case 'AsyncMessage':
    case 'ReplyMessage':
    case 'CreateMessage':
    case 'DestroyMessage':
      return INTERACTION_PARTICIPANTS.has(sourceType) && INTERACTION_PARTICIPANTS.has(targetType)
    case 'Anchor':
      return ANNOTATIONS.has(sourceType) || ANNOTATIONS.has(targetType)
    default:
      return false
  }
}

export function getAllowedUmlRelationshipTypes(
  sourceType: ElementType,
  targetType: ElementType,
): RelationshipType[] {
  return ORDERED_UML_RELATIONSHIPS.filter((rt) =>
    isUmlRelationshipAllowed(sourceType, targetType, rt),
  )
}

export function suggestBestUmlRelationshipType(
  sourceType: ElementType,
  targetType: ElementType,
): RelationshipType {
  const allowed = getAllowedUmlRelationshipTypes(sourceType, targetType)
  if (allowed.length === 0) return 'Dependency'

  const preferred: RelationshipType[] = []

  if (ANNOTATIONS.has(sourceType) || ANNOTATIONS.has(targetType)) {
    preferred.push('Anchor')
  } else if (sourceType === 'UML_UseCase' && targetType === 'UML_UseCase') {
    preferred.push('Include', 'Extend', 'Generalization')
  } else if (sourceType === 'UML_Actor' && targetType === 'UML_UseCase') {
    preferred.push('Association')
  } else if (sourceType === 'UML_Stereotype' && targetType === 'UML_Metaclass') {
    preferred.push('Extension')
  } else if (targetType === 'UML_Profile') {
    preferred.push('ProfileApplication', 'PackageImport')
  } else if (PACKAGES.has(sourceType) && PACKAGES.has(targetType)) {
    preferred.push('PackageImport', 'PackageMerge', 'Dependency')
  } else if (
    (sourceType === 'UML_Artifact' || sourceType === 'UML_DeploymentSpecification') &&
    DEPLOYMENT_TARGETS.has(targetType)
  ) {
    preferred.push('Deployment', 'Dependency')
  } else if (DEPLOYMENT_NODES.has(sourceType) && DEPLOYMENT_NODES.has(targetType)) {
    preferred.push('CommunicationPath', 'Association')
  } else if (
    (sourceType === 'UML_Lifeline' || sourceType === 'UML_ExecutionSpecification') &&
    (targetType === 'UML_Lifeline' || targetType === 'UML_ExecutionSpecification')
  ) {
    preferred.push('SyncMessage', 'AsyncMessage', 'ReplyMessage')
  } else if (VERTICES.has(sourceType) && VERTICES.has(targetType)) {
    preferred.push('Transition')
  } else if (ACTIVITY_NODES.has(sourceType) && ACTIVITY_NODES.has(targetType)) {
    if (sourceType === 'UML_ObjectNode' || targetType === 'UML_ObjectNode') {
      preferred.push('ObjectFlow', 'ControlFlow')
    } else {
      preferred.push('ControlFlow', 'ObjectFlow')
    }
  } else if (BEHAVIORED_CLASSIFIERS.has(sourceType) && targetType === 'UML_Interface') {
    preferred.push('InterfaceRealization', 'Usage', 'Dependency')
  } else if (sourceType === 'UML_Port' || targetType === 'UML_Port') {
    preferred.push('Connector', 'Association')
  } else if (sourceType === 'UML_Artifact') {
    preferred.push('Manifestation', 'Deployment', 'Dependency')
  } else {
    preferred.push('Association', 'Dependency', 'Generalization', 'Composition', 'Aggregation')
  }

  for (const candidate of preferred) {
    if (allowed.includes(candidate)) return candidate
  }
  return allowed[0]
}
