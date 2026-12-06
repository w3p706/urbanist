import type { ElementType } from '@/types/models'

/**
 * Prefix syntax of the quick search (`⌘K`). A prefix is only recognised at the start of the input: a lowercase letter
 * followed by a space narrows the search to one group of element types, a special character switches the mode.
 * Everything here is pure so it can be tested without a DOM.
 */

/** One single-letter filter. The letter follows the English ArchiMate name; the German initial is an alias if free. */
export interface TypeFilterDef {
  key: string
  /** German initial that works as a second letter for the same filter (`z Ziel` = `g Goal`). */
  alias?: string
  /** Name of the filter in the help list and in the hint row. */
  name: string
  /** Text of the chip in the input (without the ×). */
  chipLabel: string
  /** Placeholder while the filter is active. */
  placeholder: string
  /** Types of all notations the filter covers. */
  types: readonly ElementType[]
}

export const TYPE_FILTERS: readonly TypeFilterDef[] = [
  {
    key: 'a',
    name: 'Applikation',
    chipLabel: 'Applikation',
    placeholder: 'Applikationen suchen …',
    types: ['ArchiMate_ApplicationComponent'],
  },
  {
    key: 'c',
    name: 'Capability',
    chipLabel: 'Capability',
    placeholder: 'Capabilities suchen …',
    types: ['ArchiMate_Capability'],
  },
  {
    key: 'v',
    name: 'Value Stream',
    chipLabel: 'Value Stream',
    placeholder: 'Value Streams suchen …',
    types: ['ArchiMate_ValueStream'],
  },
  {
    key: 'p',
    name: 'Prozess',
    chipLabel: 'Prozess',
    placeholder: 'Prozesse suchen …',
    types: [
      'ArchiMate_BusinessProcess',
      'ArchiMate_ApplicationProcess',
      'ArchiMate_TechnologyProcess',
      'BPMN_Task',
      'BPMN_UserTask',
      'BPMN_ServiceTask',
      'BPMN_ScriptTask',
      'BPMN_SendTask',
      'BPMN_ReceiveTask',
      'BPMN_ManualTask',
      'BPMN_BusinessRuleTask',
      'BPMN_SubProcess',
      'BPMN_EventSubProcess',
      'BPMN_CallActivity',
      'BPMN_Transaction',
      'UML_Activity',
      'UML_Action',
    ],
  },
  {
    key: 'f',
    name: 'Funktion',
    chipLabel: 'Funktion',
    placeholder: 'Funktionen suchen …',
    types: ['ArchiMate_BusinessFunction', 'ArchiMate_ApplicationFunction', 'ArchiMate_TechnologyFunction'],
  },
  {
    key: 's',
    name: 'Service',
    chipLabel: 'Service',
    placeholder: 'Services suchen …',
    types: ['ArchiMate_BusinessService', 'ArchiMate_ApplicationService', 'ArchiMate_TechnologyService'],
  },
  {
    key: 'i',
    name: 'Schnittstelle',
    chipLabel: 'Schnittstelle',
    placeholder: 'Schnittstellen suchen …',
    types: [
      'ArchiMate_BusinessInterface',
      'ArchiMate_ApplicationInterface',
      'ArchiMate_TechnologyInterface',
      'UML_Interface',
      'UML_Port',
    ],
  },
  {
    key: 'd',
    name: 'Daten',
    chipLabel: 'Daten',
    placeholder: 'Daten suchen …',
    types: [
      'ArchiMate_DataObject',
      'ArchiMate_BusinessObject',
      'ArchiMate_Artifact',
      'BPMN_DataObject',
      'BPMN_DataInput',
      'BPMN_DataOutput',
      'BPMN_DataStore',
      'UML_InformationItem',
      'UML_Object',
    ],
  },
  {
    key: 'r',
    name: 'Rolle und Akteur',
    chipLabel: 'Rolle/Akteur',
    placeholder: 'Rollen und Akteure suchen …',
    types: ['ArchiMate_BusinessActor', 'ArchiMate_BusinessRole', 'ArchiMate_Stakeholder', 'UML_Actor'],
  },
  {
    key: 't',
    name: 'Technologie',
    chipLabel: 'Technologie',
    placeholder: 'Technologie-Elemente suchen …',
    types: [
      'ArchiMate_Node',
      'ArchiMate_Device',
      'ArchiMate_SystemSoftware',
      'ArchiMate_CommunicationNetwork',
      'ArchiMate_Path',
      'UML_Node',
      'UML_Device',
      'UML_ExecutionEnvironment',
    ],
  },
  {
    key: 'e',
    name: 'Event',
    chipLabel: 'Event',
    placeholder: 'Events suchen …',
    types: [
      'ArchiMate_BusinessEvent',
      'ArchiMate_ApplicationEvent',
      'ArchiMate_TechnologyEvent',
      'ArchiMate_ImplementationEvent',
      'BPMN_StartEvent',
      'BPMN_IntermediateCatchEvent',
      'BPMN_IntermediateThrowEvent',
      'BPMN_BoundaryEvent',
      'BPMN_EndEvent',
      'UML_Signal',
    ],
  },
  {
    key: 'g',
    alias: 'z',
    name: 'Goal',
    chipLabel: 'Goal',
    placeholder: 'Goals suchen …',
    types: ['ArchiMate_Goal', 'ArchiMate_Outcome', 'ArchiMate_Driver'],
  },
  {
    key: 'q',
    name: 'Requirement',
    chipLabel: 'Requirement',
    placeholder: 'Requirements suchen …',
    types: ['ArchiMate_Requirement', 'ArchiMate_Constraint', 'ArchiMate_Principle', 'UML_Constraint'],
  },
  {
    key: 'w',
    name: 'Work Package',
    chipLabel: 'Work Package',
    placeholder: 'Work Packages suchen …',
    types: ['ArchiMate_WorkPackage', 'ArchiMate_Deliverable', 'ArchiMate_Plateau', 'ArchiMate_Gap'],
  },
  {
    key: 'l',
    name: 'Lane',
    chipLabel: 'Lane',
    placeholder: 'Lanes suchen …',
    types: ['BPMN_Pool', 'BPMN_Lane', 'UML_ActivityPartition'],
  },
  {
    key: 'k',
    name: 'Klasse',
    chipLabel: 'Klasse',
    placeholder: 'Klassen suchen …',
    types: ['UML_Class', 'UML_AbstractClass', 'UML_Enumeration', 'UML_DataType', 'UML_AssociationClass'],
  },
  {
    key: 'u',
    name: 'Use Case',
    chipLabel: 'Use Case',
    placeholder: 'Use Cases suchen …',
    types: ['UML_UseCase'],
  },
]

export type QuickSearchMode = 'search' | 'type' | 'views' | 'packages' | 'actions' | 'help'

/** Modes that a single special character switches to. */
export const SPECIAL_PREFIXES: Readonly<Record<string, Exclude<QuickSearchMode, 'search' | 'type'>>> = {
  '#': 'views',
  '/': 'packages',
  '>': 'actions',
  '?': 'help',
}

export interface QuickSearchModeInfo {
  mode: QuickSearchMode
  /** Character that selects the mode (null for the plain search). */
  prefix: string | null
  chipLabel: string | null
  placeholder: string
}

export const DEFAULT_PLACEHOLDER = 'Elemente, Views oder Packages suchen …'

export const MODE_INFO: Readonly<Record<Exclude<QuickSearchMode, 'type'>, QuickSearchModeInfo>> = {
  search: { mode: 'search', prefix: null, chipLabel: null, placeholder: DEFAULT_PLACEHOLDER },
  views: { mode: 'views', prefix: '#', chipLabel: 'Views', placeholder: 'Views suchen …' },
  packages: { mode: 'packages', prefix: '/', chipLabel: 'Packages', placeholder: 'Packages suchen …' },
  actions: { mode: 'actions', prefix: '>', chipLabel: 'Aktionen', placeholder: 'Aktion ausführen …' },
  help: { mode: 'help', prefix: '?', chipLabel: 'Hilfe', placeholder: 'Kürzel wählen …' },
}

const FILTER_BY_LETTER: ReadonlyMap<string, TypeFilterDef> = new Map(
  TYPE_FILTERS.flatMap((f) => (f.alias ? [[f.key, f], [f.alias, f]] : [[f.key, f]])) as [string, TypeFilterDef][],
)

export function typeFilterByLetter(letter: string): TypeFilterDef | undefined {
  return FILTER_BY_LETTER.get(letter)
}

const FILTER_BY_TYPE: ReadonlyMap<ElementType, TypeFilterDef> = (() => {
  const map = new Map<ElementType, TypeFilterDef>()
  for (const filter of TYPE_FILTERS) {
    for (const type of filter.types) if (!map.has(type)) map.set(type, filter)
  }
  return map
})()

/** The filter an element type belongs to (for the letter on the type badge), if it has one. */
export function typeFilterForElementType(type: ElementType): TypeFilterDef | undefined {
  return FILTER_BY_TYPE.get(type)
}

export interface ParsedQuickSearch {
  mode: QuickSearchMode
  /** Set for `mode === 'type'`. */
  filter: TypeFilterDef | null
  /** What is left as search text once the prefix is taken off. */
  text: string
}

/**
 * Splits the raw input into mode, filter and search text.
 *  - `a crm`  → type filter «Applikation», text `crm` (the letter needs a following space, only lowercase)
 *  - `#x`, `/x`, `>x`, `?` → mode at once, text after the character (leading blanks trimmed)
 *  - everything else (unknown letters, `A Team`, `A > B`, a letter without space) stays plain search text
 */
export function parseQuickSearchInput(raw: string): ParsedQuickSearch {
  const first = raw.charAt(0)
  const special = SPECIAL_PREFIXES[first]
  if (special) return { mode: special, filter: null, text: raw.slice(1).trimStart() }

  if (/^[a-z]$/.test(first) && raw.charAt(1) === ' ') {
    const filter = typeFilterByLetter(first)
    if (filter) return { mode: 'type', filter, text: raw.slice(2).trimStart() }
  }
  return { mode: 'search', filter: null, text: raw }
}

/** Text that is left in the input when the chip is taken back with ⌫: the letter of a filter, nothing for a mode. */
export function dissolvedChipText(parsed: Pick<ParsedQuickSearch, 'mode' | 'filter'>): string {
  return parsed.mode === 'type' && parsed.filter ? parsed.filter.key : ''
}

export function placeholderFor(mode: QuickSearchMode, filter: TypeFilterDef | null): string {
  if (mode === 'type') return filter?.placeholder ?? DEFAULT_PLACEHOLDER
  return MODE_INFO[mode].placeholder
}

export function chipLabelFor(mode: QuickSearchMode, filter: TypeFilterDef | null): string | null {
  if (mode === 'type') return filter?.chipLabel ?? null
  return MODE_INFO[mode].chipLabel
}
