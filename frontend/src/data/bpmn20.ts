// OMG BPMN 2.0.2 (formal/2013-12-09 / ISO/IEC 19510:2013) Metamodel Definitions,
// Connection Rules (Table 7.3 & Table 7.4), Event Matrix (Tables 10.84–10.93), and Parent-Child Containment.
import type { ElementType, RelationshipType } from '@/types/models'

export type BpmnCategory =
  | 'events'
  | 'activities'
  | 'gateways'
  | 'swimlanes'
  | 'data'
  | 'artifacts'

export type BpmnShapeVariant =
  | 'event-start'
  | 'event-intermediate-catch'
  | 'event-intermediate-throw'
  | 'event-boundary'
  | 'event-end'
  | 'task'
  | 'subprocess'
  | 'event-subprocess'
  | 'transaction'
  | 'call-activity'
  | 'gateway'
  | 'pool'
  | 'lane'
  | 'data-object'
  | 'data-store'
  | 'annotation'
  | 'group'

export type BpmnEventDefinition =
  | 'None'
  | 'Message'
  | 'Timer'
  | 'Error'
  | 'Escalation'
  | 'Cancel'
  | 'Compensation'
  | 'Conditional'
  | 'Link'
  | 'Signal'
  | 'Terminate'
  | 'Multiple'
  | 'ParallelMultiple'

export type BpmnLoopCharacteristic =
  | 'None'
  | 'StandardLoop'
  | 'MultiInstanceParallel'
  | 'MultiInstanceSequential'

export type BpmnConcept =
  // Events (5)
  | 'StartEvent'
  | 'IntermediateCatchEvent'
  | 'IntermediateThrowEvent'
  | 'BoundaryEvent'
  | 'EndEvent'
  // Activities — Tasks (8)
  | 'Task'
  | 'UserTask'
  | 'ServiceTask'
  | 'ScriptTask'
  | 'SendTask'
  | 'ReceiveTask'
  | 'ManualTask'
  | 'BusinessRuleTask'
  // Activities — Sub-Processes & Call Activity (4)
  | 'SubProcess'
  | 'EventSubProcess'
  | 'Transaction'
  | 'CallActivity'
  // Gateways (5)
  | 'ExclusiveGateway'
  | 'ParallelGateway'
  | 'InclusiveGateway'
  | 'EventBasedGateway'
  | 'ComplexGateway'
  // Swimlanes / Participants (2)
  | 'Pool'
  | 'Lane'
  // Data (4)
  | 'DataObject'
  | 'DataInput'
  | 'DataOutput'
  | 'DataStore'
  // Artifacts (2)
  | 'TextAnnotation'
  | 'Group'

export type BpmnElementType = `BPMN_${BpmnConcept}`

export interface BpmnCategoryPalette {
  id: BpmnCategory
  label: string
  shortLabel: string
  bg: string
  header: string
  border: string
  text: string
  minimap: string
}

export const BPMN_CATEGORY_ORDER: BpmnCategory[] = [
  'events',
  'activities',
  'gateways',
  'swimlanes',
  'data',
  'artifacts',
]

export const BPMN_CATEGORY_META: Record<BpmnCategory, BpmnCategoryPalette> = {
  events: {
    id: 'events',
    label: 'BPMN Events (Ereignisse)',
    shortLabel: 'Events',
    bg: '#f0fdf4',
    header: '#dcfce7',
    border: '#15803d',
    text: '#14532d',
    minimap: '#16a34a',
  },
  activities: {
    id: 'activities',
    label: 'BPMN Activities (Tasks & Sub-Prozesse)',
    shortLabel: 'Activities',
    bg: '#f0f9ff',
    header: '#dbeafe',
    border: '#1d4ed8',
    text: '#1e3a8a',
    minimap: '#2563eb',
  },
  gateways: {
    id: 'gateways',
    label: 'BPMN Gateways (Entscheidungen)',
    shortLabel: 'Gateways',
    bg: '#fffbeb',
    header: '#fef3c7',
    border: '#b45309',
    text: '#78350f',
    minimap: '#d97706',
  },
  swimlanes: {
    id: 'swimlanes',
    label: 'BPMN Swimlanes (Pools & Lanes)',
    shortLabel: 'Pools/Lanes',
    bg: '#f8fafc',
    header: '#e2e8f0',
    border: '#334155',
    text: '#0f172a',
    minimap: '#64748b',
  },
  data: {
    id: 'data',
    label: 'BPMN Data (Datenobjekte & Speicher)',
    shortLabel: 'Daten',
    bg: '#f0fdfa',
    header: '#ccfbf1',
    border: '#0f766e',
    text: '#134e4a',
    minimap: '#0d9488',
  },
  artifacts: {
    id: 'artifacts',
    label: 'BPMN Artifacts (Annotation & Gruppe)',
    shortLabel: 'Artefakte',
    bg: '#fafafa',
    header: '#f1f5f9',
    border: '#475569',
    text: '#334155',
    minimap: '#94a3b8',
  },
}

export interface BpmnElementDef {
  type: BpmnElementType
  concept: BpmnConcept
  label: string
  shortLabel: string
  category: BpmnCategory
  shape: BpmnShapeVariant
  defaultWidth: number
  defaultHeight: number
  isContainer?: boolean
  isResizable?: boolean
}

function bdef(
  concept: BpmnConcept,
  shortLabel: string,
  category: BpmnCategory,
  shape: BpmnShapeVariant,
  defaultWidth: number,
  defaultHeight: number,
  opts: { isContainer?: boolean; isResizable?: boolean } = {},
): BpmnElementDef {
  return {
    type: `BPMN_${concept}`,
    concept,
    label: `BPMN ${shortLabel}`,
    shortLabel,
    category,
    shape,
    defaultWidth,
    defaultHeight,
    isContainer: opts.isContainer,
    isResizable: opts.isResizable,
  }
}

export const BPMN_ELEMENT_DEFS: readonly BpmnElementDef[] = [
  // Events (5)
  bdef('StartEvent', 'Start Event', 'events', 'event-start', 44, 44),
  bdef('IntermediateCatchEvent', 'Intermediate Catch Event', 'events', 'event-intermediate-catch', 44, 44),
  bdef('IntermediateThrowEvent', 'Intermediate Throw Event', 'events', 'event-intermediate-throw', 44, 44),
  bdef('BoundaryEvent', 'Boundary Event', 'events', 'event-boundary', 40, 40),
  bdef('EndEvent', 'End Event', 'events', 'event-end', 44, 44),

  // Activities — Tasks (8)
  bdef('Task', 'Task', 'activities', 'task', 160, 80, { isResizable: true }),
  bdef('UserTask', 'User Task', 'activities', 'task', 160, 80, { isResizable: true }),
  bdef('ServiceTask', 'Service Task', 'activities', 'task', 160, 80, { isResizable: true }),
  bdef('ScriptTask', 'Script Task', 'activities', 'task', 160, 80, { isResizable: true }),
  bdef('SendTask', 'Send Task', 'activities', 'task', 160, 80, { isResizable: true }),
  bdef('ReceiveTask', 'Receive Task', 'activities', 'task', 160, 80, { isResizable: true }),
  bdef('ManualTask', 'Manual Task', 'activities', 'task', 160, 80, { isResizable: true }),
  bdef('BusinessRuleTask', 'Business Rule Task', 'activities', 'task', 160, 80, { isResizable: true }),

  // Activities — Sub-Processes & Call Activity (4)
  bdef('SubProcess', 'Sub-Process', 'activities', 'subprocess', 340, 190, { isContainer: true, isResizable: true }),
  bdef('EventSubProcess', 'Event Sub-Process', 'activities', 'event-subprocess', 340, 190, { isContainer: true, isResizable: true }),
  bdef('Transaction', 'Transaction', 'activities', 'transaction', 340, 190, { isContainer: true, isResizable: true }),
  bdef('CallActivity', 'Call Activity', 'activities', 'call-activity', 170, 84, { isResizable: true }),

  // Gateways (5)
  bdef('ExclusiveGateway', 'Exclusive Gateway (XOR)', 'gateways', 'gateway', 54, 54),
  bdef('ParallelGateway', 'Parallel Gateway (AND)', 'gateways', 'gateway', 54, 54),
  bdef('InclusiveGateway', 'Inclusive Gateway (OR)', 'gateways', 'gateway', 54, 54),
  bdef('EventBasedGateway', 'Event-Based Gateway', 'gateways', 'gateway', 54, 54),
  bdef('ComplexGateway', 'Complex Gateway', 'gateways', 'gateway', 54, 54),

  // Swimlanes (2)
  bdef('Pool', 'Pool (Participant)', 'swimlanes', 'pool', 720, 260, { isContainer: true, isResizable: true }),
  bdef('Lane', 'Lane', 'swimlanes', 'lane', 680, 130, { isContainer: true, isResizable: true }),

  // Data (4)
  bdef('DataObject', 'Data Object', 'data', 'data-object', 48, 60),
  bdef('DataInput', 'Data Input', 'data', 'data-object', 48, 60),
  bdef('DataOutput', 'Data Output', 'data', 'data-object', 48, 60),
  bdef('DataStore', 'Data Store', 'data', 'data-store', 56, 56),

  // Artifacts (2)
  bdef('TextAnnotation', 'Text Annotation', 'artifacts', 'annotation', 170, 68, { isResizable: true }),
  bdef('Group', 'Group', 'artifacts', 'group', 280, 180, { isContainer: true, isResizable: true }),
]

export const BPMN_DEF_BY_TYPE: Partial<Record<ElementType, BpmnElementDef>> = Object.fromEntries(
  BPMN_ELEMENT_DEFS.map((d) => [d.type, d]),
)

export const BPMN_EVENT_DEFINITION_LABELS: Record<BpmnEventDefinition, string> = {
  None: 'Kein Trigger (None)',
  Message: 'Nachricht (Message)',
  Timer: 'Zeit (Timer)',
  Error: 'Fehler (Error)',
  Escalation: 'Eskalation (Escalation)',
  Cancel: 'Abbruch (Cancel)',
  Compensation: 'Kompensation (Compensation)',
  Conditional: 'Bedingung (Conditional)',
  Link: 'Link',
  Signal: 'Signal',
  Terminate: 'Terminierung (Terminate)',
  Multiple: 'Mehrfach (Multiple)',
  ParallelMultiple: 'Parallel Mehrfach (Parallel Multiple)',
}

export const BPMN_LOOP_CHARACTERISTIC_LABELS: Record<BpmnLoopCharacteristic, string> = {
  None: 'Kein Marker',
  StandardLoop: 'Schleife (Standard Loop ↻)',
  MultiInstanceParallel: 'Multi-Instanz Parallel (|||)',
  MultiInstanceSequential: 'Multi-Instanz Sequenziell (≡)',
}

export const ALL_BPMN_LOOP_CHARACTERISTICS: BpmnLoopCharacteristic[] = [
  'None',
  'StandardLoop',
  'MultiInstanceParallel',
  'MultiInstanceSequential',
]

// Tables 10.84–10.90: Allowed Event Definitions per Event Element Type
export const BPMN_ALLOWED_EVENT_DEFINITIONS: Record<string, BpmnEventDefinition[]> = {
  BPMN_StartEvent: [
    'None',
    'Message',
    'Timer',
    'Error',
    'Escalation',
    'Compensation',
    'Conditional',
    'Signal',
    'Multiple',
    'ParallelMultiple',
  ],
  BPMN_IntermediateCatchEvent: [
    'None',
    'Message',
    'Timer',
    'Conditional',
    'Link',
    'Signal',
    'Multiple',
    'ParallelMultiple',
  ],
  BPMN_IntermediateThrowEvent: [
    'None',
    'Message',
    'Escalation',
    'Compensation',
    'Link',
    'Signal',
    'Multiple',
  ],
  BPMN_BoundaryEvent: [
    'None',
    'Message',
    'Timer',
    'Error',
    'Escalation',
    'Cancel',
    'Compensation',
    'Conditional',
    'Signal',
    'Multiple',
    'ParallelMultiple',
  ],
  BPMN_EndEvent: [
    'None',
    'Message',
    'Error',
    'Escalation',
    'Cancel',
    'Compensation',
    'Signal',
    'Terminate',
    'Multiple',
  ],
}

export function getAllowedBpmnEventDefinitions(type: ElementType): BpmnEventDefinition[] {
  return BPMN_ALLOWED_EVENT_DEFINITIONS[type] ?? []
}

// Element classification sets (mirrored from BpmnRelationshipMatrix.cs)
const BPMN_EVENTS = new Set<string>([
  'BPMN_StartEvent',
  'BPMN_IntermediateCatchEvent',
  'BPMN_IntermediateThrowEvent',
  'BPMN_BoundaryEvent',
  'BPMN_EndEvent',
])

const BPMN_TASKS = new Set<string>([
  'BPMN_Task',
  'BPMN_UserTask',
  'BPMN_ServiceTask',
  'BPMN_ScriptTask',
  'BPMN_SendTask',
  'BPMN_ReceiveTask',
  'BPMN_ManualTask',
  'BPMN_BusinessRuleTask',
])

const BPMN_SUBPROCESSES = new Set<string>([
  'BPMN_SubProcess',
  'BPMN_EventSubProcess',
  'BPMN_Transaction',
])

const BPMN_ACTIVITIES = new Set<string>([
  ...BPMN_TASKS,
  ...BPMN_SUBPROCESSES,
  'BPMN_CallActivity',
])

const BPMN_BOUNDARY_HOSTS = new Set<string>([
  ...BPMN_TASKS,
  'BPMN_SubProcess',
  'BPMN_Transaction',
  'BPMN_CallActivity',
])

const BPMN_GATEWAYS = new Set<string>([
  'BPMN_ExclusiveGateway',
  'BPMN_ParallelGateway',
  'BPMN_InclusiveGateway',
  'BPMN_EventBasedGateway',
  'BPMN_ComplexGateway',
])

const BPMN_DATA = new Set<string>([
  'BPMN_DataObject',
  'BPMN_DataInput',
  'BPMN_DataOutput',
  'BPMN_DataStore',
])

const BPMN_ARTIFACTS = new Set<string>(['BPMN_TextAnnotation', 'BPMN_Group'])

// Table 7.3 — Sequence Flow Connection Rules
const SEQUENCE_FLOW_SOURCES = new Set<string>([
  'BPMN_StartEvent',
  'BPMN_IntermediateCatchEvent',
  'BPMN_IntermediateThrowEvent',
  'BPMN_BoundaryEvent',
  ...BPMN_TASKS,
  'BPMN_SubProcess',
  'BPMN_Transaction',
  'BPMN_CallActivity',
  ...BPMN_GATEWAYS,
])

const SEQUENCE_FLOW_TARGETS = new Set<string>([
  'BPMN_IntermediateCatchEvent',
  'BPMN_IntermediateThrowEvent',
  'BPMN_EndEvent',
  ...BPMN_TASKS,
  'BPMN_SubProcess',
  'BPMN_Transaction',
  'BPMN_CallActivity',
  ...BPMN_GATEWAYS,
])

// Table 7.4 — Message Flow Connection Rules
const MESSAGE_FLOW_SOURCES = new Set<string>([
  'BPMN_Pool',
  'BPMN_Task',
  'BPMN_SendTask',
  'BPMN_UserTask',
  'BPMN_ServiceTask',
  'BPMN_SubProcess',
  'BPMN_Transaction',
  'BPMN_CallActivity',
  'BPMN_IntermediateThrowEvent',
  'BPMN_EndEvent',
])

const MESSAGE_FLOW_TARGETS = new Set<string>([
  'BPMN_Pool',
  'BPMN_Task',
  'BPMN_ReceiveTask',
  'BPMN_UserTask',
  'BPMN_ServiceTask',
  'BPMN_SubProcess',
  'BPMN_Transaction',
  'BPMN_CallActivity',
  'BPMN_StartEvent',
  'BPMN_IntermediateCatchEvent',
  'BPMN_BoundaryEvent',
])

const ORDERED_BPMN_RELATIONSHIPS: RelationshipType[] = [
  'SequenceFlow',
  'MessageFlow',
  'DataAssociation',
  'Association',
]

export function isBpmnEventType(type: ElementType): boolean {
  return BPMN_EVENTS.has(type)
}

export function isBpmnActivityType(type: ElementType): boolean {
  return BPMN_ACTIVITIES.has(type)
}

export function isBpmnSubProcessType(type: ElementType): boolean {
  return BPMN_SUBPROCESSES.has(type)
}

export function isBpmnDataType(type: ElementType): boolean {
  return BPMN_DATA.has(type)
}

export function isBpmnBoundaryHostType(type: ElementType): boolean {
  return BPMN_BOUNDARY_HOSTS.has(type)
}

export function isBpmnContainerType(type: ElementType): boolean {
  return Boolean(BPMN_DEF_BY_TYPE[type]?.isContainer)
}

export function isBpmnResizableType(type: ElementType): boolean {
  return Boolean(BPMN_DEF_BY_TYPE[type]?.isResizable)
}

export function canContainBpmnChild(
  parentType: ElementType,
  childType: ElementType,
  parentIsExpanded?: boolean | null,
): boolean {
  if (!parentType.startsWith('BPMN_') || !childType.startsWith('BPMN_')) {
    return true
  }

  if (childType === 'BPMN_Pool') return false

  if (childType === 'BPMN_Lane') {
    if (parentType === 'BPMN_Pool' && parentIsExpanded === false) return false
    return parentType === 'BPMN_Pool' || parentType === 'BPMN_Lane'
  }

  if (childType === 'BPMN_BoundaryEvent') {
    return BPMN_BOUNDARY_HOSTS.has(parentType)
  }

  if (parentType === 'BPMN_Pool') {
    return parentIsExpanded !== false
  }

  if (parentType === 'BPMN_Lane') return true

  if (BPMN_SUBPROCESSES.has(parentType)) {
    return parentIsExpanded !== false
  }

  if (parentType === 'BPMN_Group') return true

  return false
}

export function isBpmnRelationshipAllowed(
  sourceType: ElementType,
  targetType: ElementType,
  relationshipType: RelationshipType,
): boolean {
  if (!sourceType.startsWith('BPMN_') || !targetType.startsWith('BPMN_')) {
    return false
  }

  switch (relationshipType) {
    case 'SequenceFlow':
      return SEQUENCE_FLOW_SOURCES.has(sourceType) && SEQUENCE_FLOW_TARGETS.has(targetType)

    case 'MessageFlow':
      return MESSAGE_FLOW_SOURCES.has(sourceType) && MESSAGE_FLOW_TARGETS.has(targetType)

    case 'DataAssociation': {
      const srcIsData = BPMN_DATA.has(sourceType)
      const tgtIsData = BPMN_DATA.has(targetType)
      if (srcIsData === tgtIsData) return false
      if (srcIsData) {
        if (sourceType === 'BPMN_DataOutput') return false
        return BPMN_ACTIVITIES.has(targetType) || BPMN_EVENTS.has(targetType)
      }
      if (targetType === 'BPMN_DataInput') return false
      return BPMN_ACTIVITIES.has(sourceType) || BPMN_EVENTS.has(sourceType)
    }

    case 'Association':
      return (
        BPMN_ARTIFACTS.has(sourceType) ||
        BPMN_ARTIFACTS.has(targetType) ||
        (sourceType === 'BPMN_BoundaryEvent' && BPMN_ACTIVITIES.has(targetType)) ||
        (BPMN_DATA.has(sourceType) && (BPMN_ACTIVITIES.has(targetType) || BPMN_EVENTS.has(targetType))) ||
        (BPMN_DATA.has(targetType) && (BPMN_ACTIVITIES.has(sourceType) || BPMN_EVENTS.has(sourceType)))
      )

    default:
      return false
  }
}

export function getAllowedBpmnRelationshipTypes(
  sourceType: ElementType,
  targetType: ElementType,
): RelationshipType[] {
  if (!sourceType.startsWith('BPMN_') || !targetType.startsWith('BPMN_')) {
    return []
  }
  return ORDERED_BPMN_RELATIONSHIPS.filter((rt) =>
    isBpmnRelationshipAllowed(sourceType, targetType, rt),
  )
}

export function suggestBestBpmnRelationshipType(
  sourceType: ElementType,
  targetType: ElementType,
): RelationshipType {
  const allowed = getAllowedBpmnRelationshipTypes(sourceType, targetType)
  if (allowed.length === 0) return 'Association'

  if (BPMN_ARTIFACTS.has(sourceType) || BPMN_ARTIFACTS.has(targetType)) {
    return 'Association'
  }
  if (BPMN_DATA.has(sourceType) || BPMN_DATA.has(targetType)) {
    return allowed.includes('DataAssociation') ? 'DataAssociation' : allowed[0]
  }
  if (
    sourceType === 'BPMN_Pool' ||
    targetType === 'BPMN_Pool' ||
    (sourceType === 'BPMN_SendTask' && targetType === 'BPMN_ReceiveTask') ||
    (sourceType === 'BPMN_SendTask' && targetType === 'BPMN_StartEvent') ||
    (sourceType === 'BPMN_EndEvent' && targetType === 'BPMN_StartEvent')
  ) {
    return allowed.includes('MessageFlow') ? 'MessageFlow' : allowed[0]
  }
  if (allowed.includes('SequenceFlow')) {
    return 'SequenceFlow'
  }
  return allowed[0]
}
