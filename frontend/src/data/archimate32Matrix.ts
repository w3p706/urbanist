// Generated from ArchiMate 3.2 relationship rules (Archi relationships.xml, MIT License).
// Source: ArchiMate 3.2 Specification Appendix B (Normative Relationship Tables).

export const ARCHIMATE_CONCEPTS = [
  'ApplicationCollaboration',
  'ApplicationComponent',
  'ApplicationEvent',
  'ApplicationFunction',
  'ApplicationInteraction',
  'ApplicationInterface',
  'ApplicationProcess',
  'ApplicationService',
  'Artifact',
  'Assessment',
  'BusinessActor',
  'BusinessCollaboration',
  'BusinessEvent',
  'BusinessFunction',
  'BusinessInteraction',
  'BusinessInterface',
  'BusinessObject',
  'BusinessProcess',
  'BusinessRole',
  'BusinessService',
  'Capability',
  'CommunicationNetwork',
  'Constraint',
  'Contract',
  'CourseOfAction',
  'DataObject',
  'Deliverable',
  'Device',
  'DistributionNetwork',
  'Driver',
  'Equipment',
  'Facility',
  'Gap',
  'Goal',
  'Grouping',
  'ImplementationEvent',
  'Location',
  'Material',
  'Meaning',
  'Node',
  'Outcome',
  'Path',
  'Plateau',
  'Principle',
  'Product',
  'Representation',
  'Requirement',
  'Resource',
  'Stakeholder',
  'SystemSoftware',
  'TechnologyCollaboration',
  'TechnologyEvent',
  'TechnologyFunction',
  'TechnologyInteraction',
  'TechnologyInterface',
  'TechnologyProcess',
  'TechnologyService',
  'Value',
  'ValueStream',
  'WorkPackage',
] as const

export type ArchiMateConcept = (typeof ARCHIMATE_CONCEPTS)[number]

export const ARCHIMATE_CONCEPT_INDEX: Record<string, number> = Object.fromEntries(
  ARCHIMATE_CONCEPTS.map((c, i) => [c, i]),
)

// Compact 60x60 matrix; codes: a=Access, c=Composition, f=Flow, g=Aggregation, i=Assignment,
// n=Influence, o=Association, r=Realization, s=Specialization, t=Triggering, v=Serving
export const ARCHIMATE_RELATIONSHIP_MATRIX: readonly (readonly string[])[] = [
  ['cfgostv','fgortv','fiortv','fiortv','fiortv','cfgortv','fiortv','fiortv','ao','no','fotv','fotv','fortv','fortv','fortv','fortv','ao','fortv','fotv','fortv','or','fotv','nor','ao','or','ao','o','fotv','fotv','no','fotv','fotv','o','nor','acfginorstv','o','fotv','ao','no','fotv','nor','fotv','o','nor','fotv','ao','nor','or','no','fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','no','or','o'], // ApplicationCollaboration
  ['fotv','cfgorstv','fiortv','fiortv','fiortv','cfgortv','fiortv','fiortv','ao','no','fotv','fotv','fortv','fortv','fortv','fortv','ao','fortv','fotv','fortv','or','fotv','nor','ao','or','ao','o','fotv','fotv','no','fotv','fotv','o','nor','acfginorstv','o','fotv','ao','no','fotv','nor','fotv','o','nor','fotv','ao','nor','or','no','fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','no','or','o'], // ApplicationComponent
  ['fotv','fotv','cfgostv','fotv','fotv','fotv','fotv','fotv','ao','no','fotv','fotv','fortv','fotv','fotv','fotv','ao','fotv','fotv','fotv','o','fotv','nor','ao','o','ao','o','fotv','fotv','no','fotv','fotv','o','nor','acfgnorstv','o','fotv','ao','no','fotv','nor','fotv','o','nor','fotv','ao','nor','o','no','fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','no','o','o'], // ApplicationEvent
  ['fotv','fotv','fotv','cfgostv','cfgotv','fotv','cfgotv','fortv','ao','no','fotv','fotv','fotv','fortv','fortv','fotv','ao','fortv','fotv','fortv','or','fotv','nor','ao','or','ao','o','fotv','fotv','no','fotv','fotv','o','nor','acfgnorstv','o','fotv','ao','no','fotv','nor','fotv','o','nor','fotv','ao','nor','o','no','fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','no','or','o'], // ApplicationFunction
  ['fotv','fotv','fotv','cfgotv','cfgostv','fotv','cfgotv','fortv','ao','no','fotv','fotv','fotv','fortv','fortv','fotv','ao','fortv','fotv','fortv','or','fotv','nor','ao','or','ao','o','fotv','fotv','no','fotv','fotv','o','nor','acfgnorstv','o','fotv','ao','no','fotv','nor','fotv','o','nor','fotv','ao','nor','o','no','fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','no','or','o'], // ApplicationInteraction
  ['fotv','fotv','fotv','fotv','fotv','cfgostv','fotv','fiotv','ao','no','fotv','fotv','fotv','fotv','fotv','fortv','ao','fotv','fotv','fortv','or','fotv','nor','ao','or','ao','o','fotv','fotv','no','fotv','fotv','o','nor','acfginorstv','o','fotv','ao','no','fotv','nor','fotv','o','nor','fotv','ao','nor','or','no','fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','no','or','o'], // ApplicationInterface
  ['fotv','fotv','fotv','cfgotv','cfgotv','fotv','cfgostv','fortv','ao','no','fotv','fotv','fotv','fortv','fortv','fotv','ao','fortv','fotv','fortv','or','fotv','nor','ao','or','ao','o','fotv','fotv','no','fotv','fotv','o','nor','acfgnorstv','o','fotv','ao','no','fotv','nor','fotv','o','nor','fotv','ao','nor','o','no','fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','no','or','o'], // ApplicationProcess
  ['fotv','fotv','fotv','fotv','fotv','fotv','fotv','cfgostv','ao','no','fotv','fotv','fotv','fotv','fotv','fotv','ao','fotv','fotv','fortv','or','fotv','nor','ao','or','ao','o','fotv','fotv','no','fotv','fotv','o','nor','acfgnorstv','o','fotv','ao','no','fotv','nor','fotv','o','nor','fotv','ao','nor','o','no','fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','no','or','o'], // ApplicationService
  ['or','or','or','or','or','or','or','or','cgors','no','o','o','or','or','or','or','or','or','o','or','or','o','nor','or','or','or','o','o','o','no','o','o','o','nor','cgnors','o','o','o','no','o','nor','o','o','nor','o','o','nor','or','no','or','o','or','or','or','or','or','or','no','or','o'], // Artifact
  ['o','o','o','o','o','o','o','o','o','cgnos','o','o','o','o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','no','o','o','o','no','cgnos','o','o','o','no','o','no','o','o','no','o','o','no','o','no','o','o','o','o','o','o','o','o','no','o','o'], // Assessment
  ['fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','ao','no','cfgostv','fotv','fiotv','fiotv','fiotv','cfgiotv','ao','fiotv','fiotv','fiortv','or','fotv','nor','ao','or','ao','o','fotv','fotv','no','fotv','fotv','o','nor','acfginorstv','io','fotv','ao','no','fotv','nor','fotv','o','nor','fotv','ao','nor','or','ino','fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','no','or','io'], // BusinessActor
  ['fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','ao','no','fgotv','cfgostv','fiotv','fiotv','fiotv','cfgiotv','ao','fiotv','fgiotv','fiortv','or','fotv','nor','ao','or','ao','o','fotv','fotv','no','fotv','fotv','o','nor','acfginorstv','io','fotv','ao','no','fotv','nor','fotv','o','nor','fotv','ao','nor','or','ino','fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','no','or','io'], // BusinessCollaboration
  ['fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','ao','no','fotv','fotv','cfgostv','fotv','fotv','fotv','ao','fotv','fotv','fotv','o','fotv','nor','ao','o','ao','o','fotv','fotv','no','fotv','fotv','o','nor','acfgnorstv','o','fotv','ao','no','fotv','nor','fotv','o','nor','fotv','ao','nor','o','no','fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','no','o','o'], // BusinessEvent
  ['fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','ao','no','fotv','fotv','fotv','cfgostv','cfgotv','fotv','ao','cfgotv','fotv','fortv','or','fotv','nor','ao','or','ao','o','fotv','fotv','no','fotv','fotv','o','nor','acfgnorstv','o','fotv','ao','no','fotv','nor','fotv','o','nor','fotv','ao','nor','o','no','fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','no','or','o'], // BusinessFunction
  ['fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','ao','no','fotv','fotv','fotv','cfgotv','cfgostv','fotv','ao','cfgotv','fotv','fortv','or','fotv','nor','ao','or','ao','o','fotv','fotv','no','fotv','fotv','o','nor','acfgnorstv','o','fotv','ao','no','fotv','nor','fotv','o','nor','fotv','ao','nor','o','no','fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','no','or','o'], // BusinessInteraction
  ['fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','ao','no','fotv','fotv','fotv','fotv','fotv','cfgostv','ao','fotv','fotv','fiotv','or','fotv','nor','ao','or','ao','o','fotv','fotv','no','fotv','fotv','o','nor','acfginorstv','o','fotv','ao','no','fotv','nor','fotv','o','nor','fotv','ao','nor','or','no','fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','no','or','o'], // BusinessInterface
  ['o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','cgos','o','o','o','or','o','nor','cgos','or','o','o','o','o','no','o','o','o','nor','cgnors','o','o','o','no','o','nor','o','o','nor','o','o','nor','or','no','o','o','o','o','o','o','o','o','no','or','o'], // BusinessObject
  ['fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','ao','no','fotv','fotv','fotv','cfgotv','cfgotv','fotv','ao','cfgostv','fotv','fortv','or','fotv','nor','ao','or','ao','o','fotv','fotv','no','fotv','fotv','o','nor','acfgnorstv','o','fotv','ao','no','fotv','nor','fotv','o','nor','fotv','ao','nor','o','no','fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','no','or','o'], // BusinessProcess
  ['fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','ao','no','fotv','fotv','fiotv','fiotv','fiotv','cfgotv','ao','fiotv','cfgostv','fiortv','or','fotv','nor','ao','or','ao','o','fotv','fotv','no','fotv','fotv','o','nor','acfginorstv','io','fotv','ao','no','fotv','nor','fotv','o','nor','fotv','ao','nor','or','ino','fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','no','or','io'], // BusinessRole
  ['fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','ao','no','fotv','fotv','fotv','fotv','fotv','fotv','ao','fotv','fotv','cfgostv','or','fotv','nor','ao','or','ao','o','fotv','fotv','no','fotv','fotv','o','nor','acfgnorstv','o','fotv','ao','no','fotv','nor','fotv','o','nor','fotv','ao','nor','o','no','fotv','fotv','fotv','fotv','fotv','fotv','fotv','fotv','no','or','o'], // BusinessService
  ['o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','o','o','o','o','cfgostv','o','nor','o','fortv','o','o','o','o','no','o','o','o','nor','cfgnorstv','o','o','o','no','o','nor','o','o','nor','o','o','nor','fotv','no','o','o','o','o','o','o','o','o','no','fotv','o'], // Capability
  ['fortv','fortv','fortv','fortv','fortv','fortv','fortv','fortv','aio','no','fortv','fortv','fortv','fortv','fortv','fortv','ao','fortv','fortv','fortv','or','cfgostv','nor','ao','or','ao','o','fgortv','fotv','no','fortv','fortv','o','nor','acfginorstv','o','fotv','ao','no','fortv','nor','fortv','o','nor','fotv','ao','nor','or','nor','fgiortv','fortv','fiortv','fiortv','fiortv','fgiortv','fiortv','fiortv','no','or','o'], // CommunicationNetwork
  ['o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','o','o','o','o','o','o','cgnos','o','o','o','o','o','o','no','o','o','o','nor','cgnors','o','o','o','no','o','nor','o','o','nor','o','o','cgnos','o','no','o','o','o','o','o','o','o','o','no','o','o'], // Constraint
  ['o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','cgos','o','o','o','or','o','nor','cgos','or','o','o','o','o','no','o','o','o','nor','cgnors','o','o','o','no','o','nor','o','o','nor','o','o','nor','or','no','o','o','o','o','o','o','o','o','no','or','o'], // Contract
  ['o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','o','o','o','o','fotv','o','nor','o','cfgostv','o','o','o','o','no','o','o','o','nor','cfgnorstv','o','o','o','no','o','nor','o','o','nor','o','o','nor','fotv','no','o','o','o','o','o','o','o','o','no','fotv','o'], // CourseOfAction
  ['o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','or','o','o','o','or','o','nor','or','or','cgos','o','o','o','no','o','o','o','nor','cgnors','o','o','o','no','o','nor','o','o','nor','o','o','nor','or','no','o','o','o','o','o','o','o','o','no','or','o'], // DataObject
  ['or','or','or','or','or','or','or','or','or','no','or','or','or','or','or','or','or','or','or','or','or','or','nor','or','or','or','cgos','or','or','no','or','or','o','nor','cgnors','o','or','or','no','or','nor','or','or','nor','or','or','nor','or','nor','or','or','or','or','or','or','or','or','no','or','o'], // Deliverable
  ['fortv','fortv','fortv','fortv','fortv','fortv','fortv','fortv','aio','no','fotv','fotv','fortv','fortv','fortv','fortv','ao','fortv','fotv','fortv','or','fotv','nor','ao','or','ao','o','cfgostv','fotv','no','fotv','fotv','o','nor','acfginorstv','o','fotv','ao','no','fotv','nor','fotv','o','nor','fotv','ao','nor','or','no','cfgiortv','fotv','fiortv','fiortv','fiortv','cfgiortv','fiortv','fiortv','no','or','o'], // Device
  ['fortv','fortv','fortv','fortv','fortv','fortv','fortv','fortv','aio','no','fiortv','fiortv','fiortv','fiortv','fiortv','fiortv','ao','fiortv','fiortv','fiortv','or','fotv','nor','ao','or','ao','o','fgiortv','cfgostv','no','fgiortv','fgiortv','o','nor','acfginorstv','io','fotv','aio','no','fgiortv','nor','fortv','o','nor','fotv','ao','nor','or','inor','fgiortv','fortv','fiortv','fiortv','fiortv','fgiortv','fiortv','fiortv','no','or','io'], // DistributionNetwork
  ['o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','cgnos','o','o','o','no','cgnos','o','o','o','no','o','no','o','o','no','o','o','no','o','no','o','o','o','o','o','o','o','o','no','o','o'], // Driver
  ['fortv','fortv','fortv','fortv','fortv','fortv','fortv','fortv','aio','no','fotv','fotv','fortv','fortv','fortv','fortv','ao','fortv','fotv','fortv','or','fotv','nor','ao','or','ao','o','cfgortv','fotv','no','cfgorstv','fotv','o','nor','acfginorstv','o','fotv','aio','no','fotv','nor','fotv','o','nor','fotv','ao','nor','or','no','cfgiortv','fotv','fiortv','fiortv','fiortv','cfgiortv','fiortv','fiortv','no','or','o'], // Equipment
  ['fortv','fortv','fortv','fortv','fortv','fortv','fortv','fortv','aio','no','fiotv','fiotv','fiortv','fiortv','fiortv','fiortv','ao','fiortv','fiotv','fiortv','or','fotv','nor','ao','or','ao','o','cfgiortv','fotv','no','cfgiortv','cfgiostv','o','nor','acfginorstv','io','fotv','aio','no','cfgiotv','nor','fotv','o','nor','fotv','ao','nor','or','ino','cfgiortv','fotv','fiortv','fiortv','fiortv','cfgiortv','fiortv','fiortv','no','or','io'], // Facility
  ['o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','cgos','o','cgos','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o','o'], // Gap
  ['o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','no','o','o','o','cgnos','cgnos','o','o','o','no','o','no','o','o','no','o','o','no','o','no','o','o','o','o','o','o','o','o','no','o','o'], // Goal
  ['cfgorstv','cfgorstv','cfgiorstv','cfgiorstv','cfgiorstv','cfgorstv','cfgiorstv','cfgiorstv','acgiors','cgnos','cfgiorstv','cfgiorstv','cfgiorstv','cfgiorstv','cfgiorstv','cfgiorstv','acgors','cfgiorstv','cfgiorstv','cfgiorstv','cfgiorstv','cfgorstv','cgnors','acgors','cfgorstv','acgors','acgors','cfgiorstv','cfgorstv','cgnos','cfgiorstv','cfgiorstv','cgos','cgnors','acfginorstv','cfgiost','cfgorstv','acgiors','cgnos','cfgiorstv','cgnors','cfgorstv','cfgorst','cgnors','cfgorstv','acgors','cgnors','cfgorstv','cginors','cfgiorstv','cfgorstv','cfgiorstv','cfgiorstv','cfgiorstv','cfgiorstv','cfgiorstv','cfgiorstv','cgnos','cfgiorstv','cfgiost'], // Grouping
  ['o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','o','o','o','o','o','o','no','o','o','o','ao','o','o','no','o','o','o','no','acfgnost','cfgost','o','o','no','o','no','o','fot','no','o','o','no','o','no','o','o','o','o','o','o','o','o','no','o','fot'], // ImplementationEvent
  ['cfgortv','cfgortv','cfgiortv','cfgiortv','cfgiortv','cfgortv','cfgiortv','cfgiortv','acgio','cgno','cfgiortv','cfgiortv','cfgiortv','cfgiortv','cfgiortv','cfgiortv','acgo','cfgiortv','cfgiortv','cfgiortv','cgor','cfgotv','cgnor','acgo','cgor','acgo','cgo','cfgiortv','cfgotv','cgno','cfgiortv','cfgiortv','cgo','cgnor','acfginorstv','cgio','cfgostv','acgio','cgno','cfgiortv','cgnor','cfgortv','cgo','cgnor','cfgotv','acgo','cgnor','cgor','cginor','cfgiortv','cfgortv','cfgiortv','cfgiortv','cfgiortv','cfgiortv','cfgiortv','cfgiortv','cgno','cgor','cgio'], // Location
  ['or','or','or','or','or','or','or','or','or','no','o','o','or','or','or','or','or','or','o','or','or','o','nor','or','or','or','o','or','o','no','or','o','o','nor','cgnors','o','o','cgors','no','o','nor','o','o','nor','o','o','nor','or','no','or','o','or','or','or','or','or','or','no','or','o'], // Material
  ['o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','no','o','o','o','no','cgnos','o','o','o','cgnos','o','no','o','o','no','o','o','no','o','no','o','o','o','o','o','o','o','o','no','o','o'], // Meaning
  ['fortv','fortv','fortv','fortv','fortv','fortv','fortv','fortv','aio','no','fiotv','fiotv','fiortv','fiortv','fiortv','fiortv','ao','fiortv','fiotv','fiortv','or','fotv','nor','ao','or','ao','o','cfgiortv','fotv','no','cfgiortv','cfgiotv','o','nor','acfginorstv','io','fotv','aio','no','cfgiostv','nor','fotv','o','nor','fotv','ao','nor','or','ino','cfgiortv','fotv','fiortv','fiortv','fiortv','cfgiortv','fiortv','fiortv','no','or','io'], // Node
  ['o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','no','o','o','o','nor','cgnors','o','o','o','no','o','cgnos','o','o','no','o','o','no','o','no','o','o','o','o','o','o','o','o','no','o','o'], // Outcome
  ['fortv','fortv','fortv','fortv','fortv','fortv','fortv','fortv','aio','no','fiotv','fiotv','fiortv','fiortv','fiortv','fiortv','ao','fiortv','fiotv','fiortv','or','fotv','nor','ao','or','ao','o','fgiortv','fotv','no','fgiortv','fgiotv','o','nor','acfginorstv','io','fotv','aio','no','fgiotv','nor','cfgostv','o','nor','fotv','ao','nor','or','ino','fgiortv','fgotv','fiortv','fiortv','fiortv','fgiortv','fiortv','fiortv','no','or','io'], // Path
  ['cgor','cgor','cgor','cgor','cgor','cgor','cgor','cgor','cgor','no','cgor','cgor','cgor','cgor','cgor','cgor','cgor','cgor','cgor','cgor','cgor','cgor','cgnor','cgor','cgor','cgor','ao','cgor','cgor','no','cgor','cgor','o','cgnor','acfginorst','fot','cgor','cgor','no','cgor','cgnor','cgor','cfgost','nor','cgor','cgor','cgnor','cgor','inor','cgor','cgor','cgor','cgor','cgor','cgor','cgor','cgor','no','cgor','fot'], // Plateau
  ['o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','no','o','o','o','nor','cgnors','o','o','o','no','o','nor','o','o','cgnos','o','o','no','o','no','o','o','o','o','o','o','o','o','no','o','o'], // Principle
  ['fortv','fortv','fortv','fortv','fortv','fortv','fortv','cfgortv','acgo','no','fotv','fotv','fortv','fortv','fortv','fortv','acgo','fortv','fotv','cfgortv','or','fotv','nor','acgo','or','acgo','o','fortv','fotv','no','fortv','fotv','o','nor','acfgnorstv','o','fotv','acgo','no','fotv','nor','fotv','o','nor','cfgostv','acgo','nor','or','no','fortv','fotv','fortv','fortv','fortv','fortv','fortv','cfgortv','no','or','o'], // Product
  ['o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','or','o','o','o','or','o','nor','or','or','o','o','o','o','no','o','o','o','nor','cgnors','o','o','o','no','o','nor','o','o','nor','o','cgos','nor','or','no','o','o','o','o','o','o','o','o','no','or','o'], // Representation
  ['o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','o','o','o','o','o','o','cgnos','o','o','o','o','o','o','no','o','o','o','nor','cgnors','o','o','o','no','o','nor','o','o','nor','o','o','cgnos','o','no','o','o','o','o','o','o','o','o','no','o','o'], // Requirement
  ['o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','o','o','o','o','fiotv','o','nor','o','fortv','o','o','o','o','no','o','o','o','nor','cfginorstv','o','o','o','no','o','nor','o','o','nor','o','o','nor','cfgostv','no','o','o','o','o','o','o','o','o','no','fiotv','o'], // Resource
  ['o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','no','o','o','o','no','cgnos','o','o','o','no','o','no','o','o','no','o','o','no','o','cgnos','o','o','o','o','o','o','o','o','no','o','o'], // Stakeholder
  ['fortv','fortv','fortv','fortv','fortv','fortv','fortv','fortv','aio','no','fotv','fotv','fortv','fortv','fortv','fortv','ao','fortv','fotv','fortv','or','fotv','nor','ao','or','ao','o','fotv','fotv','no','fotv','fotv','o','nor','acfginorstv','o','fotv','ao','no','fotv','nor','fotv','o','nor','fotv','ao','nor','or','no','cfgiorstv','fotv','fiortv','fiortv','fiortv','cfgiortv','fiortv','fiortv','no','or','o'], // SystemSoftware
  ['fortv','fortv','fortv','fortv','fortv','fortv','fortv','fortv','aio','no','fiotv','fiotv','fiortv','fiortv','fiortv','fiortv','ao','fiortv','fiotv','fiortv','or','fotv','nor','ao','or','ao','o','fgiortv','fotv','no','fgiortv','fgiotv','o','nor','acfginorstv','io','fotv','aio','no','fgiotv','nor','fotv','o','nor','fotv','ao','nor','or','ino','fgiortv','cfgostv','fiortv','fiortv','fiortv','cfgiortv','fiortv','fiortv','no','or','io'], // TechnologyCollaboration
  ['fotv','fotv','fortv','fotv','fotv','fotv','fotv','fotv','ao','no','fotv','fotv','fortv','fotv','fotv','fotv','ao','fotv','fotv','fotv','o','fotv','nor','ao','o','ao','o','fotv','fotv','no','fotv','fotv','o','nor','acfgnorstv','o','fotv','ao','no','fotv','nor','fotv','o','nor','fotv','ao','nor','o','no','fotv','fotv','cfgostv','fotv','fotv','fotv','fotv','fotv','no','o','o'], // TechnologyEvent
  ['fotv','fotv','fotv','fortv','fortv','fotv','fortv','fortv','ao','no','fotv','fotv','fotv','fortv','fortv','fotv','ao','fortv','fotv','fortv','or','fotv','nor','ao','or','ao','o','fotv','fotv','no','fotv','fotv','o','nor','acfgnorstv','o','fotv','ao','no','fotv','nor','fotv','o','nor','fotv','ao','nor','o','no','fotv','fotv','fotv','cfgostv','cfgotv','fotv','cfgotv','fortv','no','or','o'], // TechnologyFunction
  ['fotv','fotv','fotv','fortv','fortv','fotv','fortv','fortv','ao','no','fotv','fotv','fotv','fortv','fortv','fotv','ao','fortv','fotv','fortv','or','fotv','nor','ao','or','ao','o','fotv','fotv','no','fotv','fotv','o','nor','acfgnorstv','o','fotv','ao','no','fotv','nor','fotv','o','nor','fotv','ao','nor','o','no','fotv','fotv','fotv','cfgotv','cfgostv','fotv','cfgotv','fortv','no','or','o'], // TechnologyInteraction
  ['fotv','fotv','fotv','fotv','fotv','fortv','fotv','fortv','ao','no','fotv','fotv','fotv','fotv','fotv','fortv','ao','fotv','fotv','fortv','or','fotv','nor','ao','or','ao','o','fotv','fotv','no','fotv','fotv','o','nor','acfginorstv','o','fotv','ao','no','fotv','nor','fotv','o','nor','fotv','ao','nor','or','no','fotv','fotv','fotv','fotv','fotv','cfgostv','fotv','fiotv','no','or','o'], // TechnologyInterface
  ['fotv','fotv','fotv','fortv','fortv','fotv','fortv','fortv','ao','no','fotv','fotv','fotv','fortv','fortv','fotv','ao','fortv','fotv','fortv','or','fotv','nor','ao','or','ao','o','fotv','fotv','no','fotv','fotv','o','nor','acfgnorstv','o','fotv','ao','no','fotv','nor','fotv','o','nor','fotv','ao','nor','o','no','fotv','fotv','fotv','cfgotv','cfgotv','fotv','cfgostv','fortv','no','or','o'], // TechnologyProcess
  ['fotv','fotv','fotv','fotv','fotv','fotv','fotv','fortv','ao','no','fotv','fotv','fotv','fotv','fotv','fotv','ao','fotv','fotv','fortv','or','fotv','nor','ao','or','ao','o','fotv','fotv','no','fotv','fotv','o','nor','acfgnorstv','o','fotv','ao','no','fotv','nor','fotv','o','nor','fotv','ao','nor','o','no','fotv','fotv','fotv','fotv','fotv','fotv','fotv','cfgostv','no','or','o'], // TechnologyService
  ['o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','no','o','o','o','no','cgnos','o','o','o','no','o','no','o','o','no','o','o','no','o','no','o','o','o','o','o','o','o','o','cgnos','o','o'], // Value
  ['o','o','o','o','o','o','o','o','o','no','o','o','o','o','o','o','o','o','o','o','fotv','o','nor','o','fortv','o','o','o','o','no','o','o','o','nor','cfgnorstv','o','o','o','no','o','nor','o','o','nor','o','o','nor','fotv','no','o','o','o','o','o','o','o','o','no','cfgostv','o'], // ValueStream
  ['or','or','or','or','or','or','or','or','or','no','or','or','or','or','or','or','or','or','or','or','or','or','nor','or','or','or','aor','or','or','no','or','or','o','nor','acfgnorst','fot','or','or','no','or','nor','or','fort','nor','or','or','nor','or','nor','or','or','or','or','or','or','or','or','no','or','cfgost'], // WorkPackage
]
