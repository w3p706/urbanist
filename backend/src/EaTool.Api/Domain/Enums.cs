namespace EaTool.Api.Domain;

public static class ModelNotations
{
    public const string ArchiMate = "ArchiMate";
    public const string Uml = "UML";
    public const string Bpmn = "BPMN";
    public const string Mixed = "Mixed";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        ArchiMate,
        Uml,
        Bpmn,
        Mixed
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

/// <summary>Audience the AI writes for (per-user preference). Fixed list, no free text.</summary>
public static class AiAudiences
{
    public const string Executive = "Executive";
    public const string Business = "Business";
    public const string EnterpriseArchitect = "EnterpriseArchitect";
    public const string SolutionArchitect = "SolutionArchitect";
    public const string ProjectManager = "ProjectManager";

    public const string Default = EnterpriseArchitect;

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        Executive,
        Business,
        EnterpriseArchitect,
        SolutionArchitect,
        ProjectManager
    };

    public static bool IsValid(string? value) => value is not null && All.Contains(value);

    /// <summary>Falls back to the default for unknown or empty values.</summary>
    public static string Normalize(string? value) => IsValid(value) ? value! : Default;
}

public static class ElementTypes
{
    // ArchiMate 3.2 — Strategy Layer (4)
    public const string ArchiMateResource = "ArchiMate_Resource";
    public const string ArchiMateCapability = "ArchiMate_Capability";
    public const string ArchiMateValueStream = "ArchiMate_ValueStream";
    public const string ArchiMateCourseOfAction = "ArchiMate_CourseOfAction";

    // ArchiMate 3.2 — Business Layer (13)
    public const string ArchiMateBusinessActor = "ArchiMate_BusinessActor";
    public const string ArchiMateBusinessRole = "ArchiMate_BusinessRole";
    public const string ArchiMateBusinessCollaboration = "ArchiMate_BusinessCollaboration";
    public const string ArchiMateBusinessInterface = "ArchiMate_BusinessInterface";
    public const string ArchiMateBusinessProcess = "ArchiMate_BusinessProcess";
    public const string ArchiMateBusinessFunction = "ArchiMate_BusinessFunction";
    public const string ArchiMateBusinessInteraction = "ArchiMate_BusinessInteraction";
    public const string ArchiMateBusinessEvent = "ArchiMate_BusinessEvent";
    public const string ArchiMateBusinessService = "ArchiMate_BusinessService";
    public const string ArchiMateBusinessObject = "ArchiMate_BusinessObject";
    public const string ArchiMateContract = "ArchiMate_Contract";
    public const string ArchiMateRepresentation = "ArchiMate_Representation";
    public const string ArchiMateProduct = "ArchiMate_Product";

    // ArchiMate 3.2 — Application Layer (9)
    public const string ArchiMateApplicationComponent = "ArchiMate_ApplicationComponent";
    public const string ArchiMateApplicationCollaboration = "ArchiMate_ApplicationCollaboration";
    public const string ArchiMateApplicationInterface = "ArchiMate_ApplicationInterface";
    public const string ArchiMateApplicationFunction = "ArchiMate_ApplicationFunction";
    public const string ArchiMateApplicationInteraction = "ArchiMate_ApplicationInteraction";
    public const string ArchiMateApplicationProcess = "ArchiMate_ApplicationProcess";
    public const string ArchiMateApplicationEvent = "ArchiMate_ApplicationEvent";
    public const string ArchiMateApplicationService = "ArchiMate_ApplicationService";
    public const string ArchiMateDataObject = "ArchiMate_DataObject";

    // ArchiMate 3.2 — Technology Layer (13)
    public const string ArchiMateNode = "ArchiMate_Node";
    public const string ArchiMateDevice = "ArchiMate_Device";
    public const string ArchiMateSystemSoftware = "ArchiMate_SystemSoftware";
    public const string ArchiMateTechnologyCollaboration = "ArchiMate_TechnologyCollaboration";
    public const string ArchiMateTechnologyInterface = "ArchiMate_TechnologyInterface";
    public const string ArchiMatePath = "ArchiMate_Path";
    public const string ArchiMateCommunicationNetwork = "ArchiMate_CommunicationNetwork";
    public const string ArchiMateTechnologyFunction = "ArchiMate_TechnologyFunction";
    public const string ArchiMateTechnologyProcess = "ArchiMate_TechnologyProcess";
    public const string ArchiMateTechnologyInteraction = "ArchiMate_TechnologyInteraction";
    public const string ArchiMateTechnologyEvent = "ArchiMate_TechnologyEvent";
    public const string ArchiMateTechnologyService = "ArchiMate_TechnologyService";
    public const string ArchiMateArtifact = "ArchiMate_Artifact";

    // ArchiMate 3.2 — Physical Elements (part of Technology Layer in 3.2) (4)
    public const string ArchiMateEquipment = "ArchiMate_Equipment";
    public const string ArchiMateFacility = "ArchiMate_Facility";
    public const string ArchiMateDistributionNetwork = "ArchiMate_DistributionNetwork";
    public const string ArchiMateMaterial = "ArchiMate_Material";

    // ArchiMate 3.2 — Motivation Elements (10)
    public const string ArchiMateStakeholder = "ArchiMate_Stakeholder";
    public const string ArchiMateDriver = "ArchiMate_Driver";
    public const string ArchiMateAssessment = "ArchiMate_Assessment";
    public const string ArchiMateGoal = "ArchiMate_Goal";
    public const string ArchiMateOutcome = "ArchiMate_Outcome";
    public const string ArchiMatePrinciple = "ArchiMate_Principle";
    public const string ArchiMateRequirement = "ArchiMate_Requirement";
    public const string ArchiMateConstraint = "ArchiMate_Constraint";
    public const string ArchiMateMeaning = "ArchiMate_Meaning";
    public const string ArchiMateValue = "ArchiMate_Value";

    // ArchiMate 3.2 — Implementation & Migration Elements (5)
    public const string ArchiMateWorkPackage = "ArchiMate_WorkPackage";
    public const string ArchiMateDeliverable = "ArchiMate_Deliverable";
    public const string ArchiMateImplementationEvent = "ArchiMate_ImplementationEvent";
    public const string ArchiMatePlateau = "ArchiMate_Plateau";
    public const string ArchiMateGap = "ArchiMate_Gap";

    // ArchiMate 3.2 — Composite / Other Elements (2)
    public const string ArchiMateGrouping = "ArchiMate_Grouping";
    public const string ArchiMateAndJunction = "ArchiMate_AndJunction";
    public const string ArchiMateOrJunction = "ArchiMate_OrJunction";

    public static bool IsJunction(string? type) => type is ArchiMateAndJunction or ArchiMateOrJunction;

    public const string ArchiMateLocation = "ArchiMate_Location";

    // UML 2.5.1 — Class & Structure Elements (10)
    public const string UmlClass = "UML_Class";
    public const string UmlAbstractClass = "UML_AbstractClass";
    public const string UmlInterface = "UML_Interface";
    public const string UmlEnumeration = "UML_Enumeration";
    public const string UmlDataType = "UML_DataType";
    public const string UmlPrimitiveType = "UML_PrimitiveType";
    public const string UmlSignal = "UML_Signal";
    public const string UmlAssociationClass = "UML_AssociationClass";
    public const string UmlObject = "UML_Object";
    public const string UmlCollaboration = "UML_Collaboration";

    // UML 2.5.1 — Component & Composite Structure Elements (5)
    public const string UmlComponent = "UML_Component";
    public const string UmlPort = "UML_Port";
    public const string UmlPart = "UML_Part";
    public const string UmlSubsystem = "UML_Subsystem";
    public const string UmlInformationItem = "UML_InformationItem";

    // UML 2.5.1 — Deployment Elements (5)
    public const string UmlNode = "UML_Node";
    public const string UmlDevice = "UML_Device";
    public const string UmlExecutionEnvironment = "UML_ExecutionEnvironment";
    public const string UmlArtifact = "UML_Artifact";
    public const string UmlDeploymentSpecification = "UML_DeploymentSpecification";

    // UML 2.5.1 — Package & Profile Elements (5)
    public const string UmlPackage = "UML_Package";
    public const string UmlModel = "UML_Model";
    public const string UmlProfile = "UML_Profile";
    public const string UmlStereotype = "UML_Stereotype";
    public const string UmlMetaclass = "UML_Metaclass";

    // UML 2.5.1 — Use Case Elements (3)
    public const string UmlActor = "UML_Actor";
    public const string UmlUseCase = "UML_UseCase";
    public const string UmlSystemBoundary = "UML_SystemBoundary";

    // UML 2.5.1 — Activity Elements (9)
    public const string UmlActivity = "UML_Activity";
    public const string UmlAction = "UML_Action";
    public const string UmlInitialNode = "UML_InitialNode";
    public const string UmlActivityFinalNode = "UML_ActivityFinalNode";
    public const string UmlFlowFinalNode = "UML_FlowFinalNode";
    public const string UmlDecisionMergeNode = "UML_DecisionMergeNode";
    public const string UmlForkJoinNode = "UML_ForkJoinNode";
    public const string UmlObjectNode = "UML_ObjectNode";
    public const string UmlActivityPartition = "UML_ActivityPartition";

    // UML 2.5.1 — State Machine Elements (6)
    public const string UmlStateMachine = "UML_StateMachine";
    public const string UmlState = "UML_State";
    public const string UmlInitialPseudostate = "UML_InitialPseudostate";
    public const string UmlFinalState = "UML_FinalState";
    public const string UmlChoicePseudostate = "UML_ChoicePseudostate";
    public const string UmlHistoryPseudostate = "UML_HistoryPseudostate";

    // UML 2.5.1 — Interaction / Sequence / Communication / Timing Elements (7)
    public const string UmlInteraction = "UML_Interaction";
    public const string UmlLifeline = "UML_Lifeline";
    public const string UmlExecutionSpecification = "UML_ExecutionSpecification";
    public const string UmlCombinedFragment = "UML_CombinedFragment";
    public const string UmlInteractionUse = "UML_InteractionUse";
    public const string UmlStateInvariant = "UML_StateInvariant";
    public const string UmlDurationConstraint = "UML_DurationConstraint";

    // UML 2.5.1 — Common / Annotation Elements (2)
    public const string UmlNote = "UML_Note";
    public const string UmlConstraint = "UML_Constraint";

    // BPMN 2.0.2 — Events (5)
    public const string BpmnStartEvent = "BPMN_StartEvent";
    public const string BpmnIntermediateCatchEvent = "BPMN_IntermediateCatchEvent";
    public const string BpmnIntermediateThrowEvent = "BPMN_IntermediateThrowEvent";
    public const string BpmnBoundaryEvent = "BPMN_BoundaryEvent";
    public const string BpmnEndEvent = "BPMN_EndEvent";

    // BPMN 2.0.2 — Activities: Tasks (8)
    public const string BpmnTask = "BPMN_Task";
    public const string BpmnUserTask = "BPMN_UserTask";
    public const string BpmnServiceTask = "BPMN_ServiceTask";
    public const string BpmnScriptTask = "BPMN_ScriptTask";
    public const string BpmnSendTask = "BPMN_SendTask";
    public const string BpmnReceiveTask = "BPMN_ReceiveTask";
    public const string BpmnManualTask = "BPMN_ManualTask";
    public const string BpmnBusinessRuleTask = "BPMN_BusinessRuleTask";

    // BPMN 2.0.2 — Activities: Sub-Processes & Call Activity (4)
    public const string BpmnSubProcess = "BPMN_SubProcess";
    public const string BpmnEventSubProcess = "BPMN_EventSubProcess";
    public const string BpmnTransaction = "BPMN_Transaction";
    public const string BpmnCallActivity = "BPMN_CallActivity";

    // BPMN 2.0.2 — Gateways (5)
    public const string BpmnExclusiveGateway = "BPMN_ExclusiveGateway";
    public const string BpmnParallelGateway = "BPMN_ParallelGateway";
    public const string BpmnInclusiveGateway = "BPMN_InclusiveGateway";
    public const string BpmnEventBasedGateway = "BPMN_EventBasedGateway";
    public const string BpmnComplexGateway = "BPMN_ComplexGateway";

    // BPMN 2.0.2 — Swimlanes / Participants (2)
    public const string BpmnPool = "BPMN_Pool";
    public const string BpmnLane = "BPMN_Lane";

    // BPMN 2.0.2 — Data (4)
    public const string BpmnDataObject = "BPMN_DataObject";
    public const string BpmnDataInput = "BPMN_DataInput";
    public const string BpmnDataOutput = "BPMN_DataOutput";
    public const string BpmnDataStore = "BPMN_DataStore";

    // BPMN 2.0.2 — Artifacts (2)
    public const string BpmnTextAnnotation = "BPMN_TextAnnotation";
    public const string BpmnGroup = "BPMN_Group";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        // Strategy
        ArchiMateResource,
        ArchiMateCapability,
        ArchiMateValueStream,
        ArchiMateCourseOfAction,
        // Business
        ArchiMateBusinessActor,
        ArchiMateBusinessRole,
        ArchiMateBusinessCollaboration,
        ArchiMateBusinessInterface,
        ArchiMateBusinessProcess,
        ArchiMateBusinessFunction,
        ArchiMateBusinessInteraction,
        ArchiMateBusinessEvent,
        ArchiMateBusinessService,
        ArchiMateBusinessObject,
        ArchiMateContract,
        ArchiMateRepresentation,
        ArchiMateProduct,
        // Application
        ArchiMateApplicationComponent,
        ArchiMateApplicationCollaboration,
        ArchiMateApplicationInterface,
        ArchiMateApplicationFunction,
        ArchiMateApplicationInteraction,
        ArchiMateApplicationProcess,
        ArchiMateApplicationEvent,
        ArchiMateApplicationService,
        ArchiMateDataObject,
        // Technology
        ArchiMateNode,
        ArchiMateDevice,
        ArchiMateSystemSoftware,
        ArchiMateTechnologyCollaboration,
        ArchiMateTechnologyInterface,
        ArchiMatePath,
        ArchiMateCommunicationNetwork,
        ArchiMateTechnologyFunction,
        ArchiMateTechnologyProcess,
        ArchiMateTechnologyInteraction,
        ArchiMateTechnologyEvent,
        ArchiMateTechnologyService,
        ArchiMateArtifact,
        // Physical
        ArchiMateEquipment,
        ArchiMateFacility,
        ArchiMateDistributionNetwork,
        ArchiMateMaterial,
        // Motivation
        ArchiMateStakeholder,
        ArchiMateDriver,
        ArchiMateAssessment,
        ArchiMateGoal,
        ArchiMateOutcome,
        ArchiMatePrinciple,
        ArchiMateRequirement,
        ArchiMateConstraint,
        ArchiMateMeaning,
        ArchiMateValue,
        // Implementation & Migration
        ArchiMateWorkPackage,
        ArchiMateDeliverable,
        ArchiMateImplementationEvent,
        ArchiMatePlateau,
        ArchiMateGap,
        // Composite
        ArchiMateGrouping,
        ArchiMateLocation, ArchiMateAndJunction, ArchiMateOrJunction,
        // UML 2.5.1 — Class & Structure
        UmlClass,
        UmlAbstractClass,
        UmlInterface,
        UmlEnumeration,
        UmlDataType,
        UmlPrimitiveType,
        UmlSignal,
        UmlAssociationClass,
        UmlObject,
        UmlCollaboration,
        // UML 2.5.1 — Component & Composite Structure
        UmlComponent,
        UmlPort,
        UmlPart,
        UmlSubsystem,
        UmlInformationItem,
        // UML 2.5.1 — Deployment
        UmlNode,
        UmlDevice,
        UmlExecutionEnvironment,
        UmlArtifact,
        UmlDeploymentSpecification,
        // UML 2.5.1 — Package & Profile
        UmlPackage,
        UmlModel,
        UmlProfile,
        UmlStereotype,
        UmlMetaclass,
        // UML 2.5.1 — Use Case
        UmlActor,
        UmlUseCase,
        UmlSystemBoundary,
        // UML 2.5.1 — Activity
        UmlActivity,
        UmlAction,
        UmlInitialNode,
        UmlActivityFinalNode,
        UmlFlowFinalNode,
        UmlDecisionMergeNode,
        UmlForkJoinNode,
        UmlObjectNode,
        UmlActivityPartition,
        // UML 2.5.1 — State Machine
        UmlStateMachine,
        UmlState,
        UmlInitialPseudostate,
        UmlFinalState,
        UmlChoicePseudostate,
        UmlHistoryPseudostate,
        // UML 2.5.1 — Interaction / Sequence / Communication / Timing
        UmlInteraction,
        UmlLifeline,
        UmlExecutionSpecification,
        UmlCombinedFragment,
        UmlInteractionUse,
        UmlStateInvariant,
        UmlDurationConstraint,
        // UML 2.5.1 — Common / Annotation
        UmlNote,
        UmlConstraint,
        // BPMN 2.0.2 — Events (5)
        BpmnStartEvent,
        BpmnIntermediateCatchEvent,
        BpmnIntermediateThrowEvent,
        BpmnBoundaryEvent,
        BpmnEndEvent,
        // BPMN 2.0.2 — Activities: Tasks (8)
        BpmnTask,
        BpmnUserTask,
        BpmnServiceTask,
        BpmnScriptTask,
        BpmnSendTask,
        BpmnReceiveTask,
        BpmnManualTask,
        BpmnBusinessRuleTask,
        // BPMN 2.0.2 — Activities: Sub-Processes & Call Activity (4)
        BpmnSubProcess,
        BpmnEventSubProcess,
        BpmnTransaction,
        BpmnCallActivity,
        // BPMN 2.0.2 — Gateways (5)
        BpmnExclusiveGateway,
        BpmnParallelGateway,
        BpmnInclusiveGateway,
        BpmnEventBasedGateway,
        BpmnComplexGateway,
        // BPMN 2.0.2 — Swimlanes (2)
        BpmnPool,
        BpmnLane,
        // BPMN 2.0.2 — Data (4)
        BpmnDataObject,
        BpmnDataInput,
        BpmnDataOutput,
        BpmnDataStore,
        // BPMN 2.0.2 — Artifacts (2)
        BpmnTextAnnotation,
        BpmnGroup
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

public static class RelationshipTypes
{
    // ArchiMate 3.2 — All 11 Relationships (Composition, Aggregation, Realization, Association shared with UML)
    public const string Composition = "Composition";
    public const string Aggregation = "Aggregation";
    public const string Assignment = "Assignment";
    public const string Realization = "Realization";
    public const string Serving = "Serving";
    public const string Access = "Access";
    public const string Influence = "Influence";
    public const string Association = "Association";
    public const string Triggering = "Triggering";
    public const string Flow = "Flow";
    public const string Specialization = "Specialization";

    // UML 2.5.1 — Structural, Classifier & Dependency Relationships
    public const string Dependency = "Dependency";
    public const string Trace = "Trace";
    public const string Generalization = "Generalization";
    public const string InterfaceRealization = "InterfaceRealization";
    public const string Usage = "Usage";
    public const string Abstraction = "Abstraction";
    public const string Substitution = "Substitution";
    public const string Connector = "Connector";
    public const string CommunicationPath = "CommunicationPath";
    public const string Deployment = "Deployment";
    public const string Manifestation = "Manifestation";

    // UML 2.5.1 — Package & Profile Relationships
    public const string PackageImport = "PackageImport";
    public const string PackageMerge = "PackageMerge";
    public const string ProfileApplication = "ProfileApplication";
    public const string Extension = "Extension";

    // UML 2.5.1 — Use Case Relationships
    public const string Include = "Include";
    public const string Extend = "Extend";

    // UML 2.5.1 — Activity & State Machine Relationships
    public const string ControlFlow = "ControlFlow";
    public const string ObjectFlow = "ObjectFlow";
    public const string Transition = "Transition";

    // UML 2.5.1 — Interaction / Sequence / Communication Messages
    public const string SyncMessage = "SyncMessage";
    public const string AsyncMessage = "AsyncMessage";
    public const string ReplyMessage = "ReplyMessage";
    public const string CreateMessage = "CreateMessage";
    public const string DestroyMessage = "DestroyMessage";

    // UML 2.5.1 — Common / Annotation
    public const string Anchor = "Anchor";

    // BPMN 2.0.2 — Connecting Objects (Association shared with ArchiMate & UML)
    public const string SequenceFlow = "SequenceFlow";
    public const string MessageFlow = "MessageFlow";
    public const string DataAssociation = "DataAssociation";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        // ArchiMate & Shared
        Composition,
        Aggregation,
        Assignment,
        Realization,
        Serving,
        Access,
        Influence,
        Association,
        Triggering,
        Flow,
        Specialization,
        // UML 2.5.1
        Dependency,
        Trace,
        Generalization,
        InterfaceRealization,
        Usage,
        Abstraction,
        Substitution,
        Connector,
        CommunicationPath,
        Deployment,
        Manifestation,
        PackageImport,
        PackageMerge,
        ProfileApplication,
        Extension,
        Include,
        Extend,
        ControlFlow,
        ObjectFlow,
        Transition,
        SyncMessage,
        AsyncMessage,
        ReplyMessage,
        CreateMessage,
        DestroyMessage,
        Anchor,
        // BPMN 2.0.2
        SequenceFlow,
        MessageFlow,
        DataAssociation
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

public static class AccessTypes
{
    public const string Access = "Access";
    public const string Read = "Read";
    public const string Write = "Write";
    public const string ReadWrite = "ReadWrite";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        Access,
        Read,
        Write,
        ReadWrite
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

public static class ViewTypes
{
    public static bool IsArchiMate(string? value) =>
        value is not null && value.StartsWith("ArchiMate", StringComparison.Ordinal) && Allowed.Contains(value);

    // ArchiMate 3.2 diagram types (7)
    public const string ArchiMateLayered = "ArchiMateLayered";
    public const string ArchiMateApplication = "ArchiMateApplication";
    public const string ArchiMateBusiness = "ArchiMateBusiness";
    public const string ArchiMateTechnology = "ArchiMateTechnology";
    public const string ArchiMateStrategy = "ArchiMateStrategy";
    public const string ArchiMateMotivation = "ArchiMateMotivation";
    public const string ArchiMateImplementationMigration = "ArchiMateImplementationMigration";

    // UML 2.5.1 — All 7 Structure Diagrams (Annex A, Figure A.5)
    public const string UmlClass = "UmlClass";
    public const string UmlObject = "UmlObject";
    public const string UmlComponent = "UmlComponent";
    public const string UmlCompositeStructure = "UmlCompositeStructure";
    public const string UmlDeployment = "UmlDeployment";
    public const string UmlPackage = "UmlPackage";
    public const string UmlProfile = "UmlProfile";

    // UML 2.5.1 — All 7 Behavior Diagrams (Annex A, Figure A.5)
    public const string UmlUseCase = "UmlUseCase";
    public const string UmlActivity = "UmlActivity";
    public const string UmlStateMachine = "UmlStateMachine";
    public const string UmlSequence = "UmlSequence";
    public const string UmlCommunication = "UmlCommunication";
    public const string UmlInteractionOverview = "UmlInteractionOverview";
    public const string UmlTiming = "UmlTiming";

    // BPMN 2.0.2 — Process & Collaboration Diagrams (formal/2013-12-09)
    public const string BpmnProcess = "BpmnProcess";
    public const string BpmnCollaboration = "BpmnCollaboration";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        // ArchiMate 3.2
        ArchiMateLayered,
        ArchiMateApplication,
        ArchiMateBusiness,
        ArchiMateTechnology,
        ArchiMateStrategy,
        ArchiMateMotivation,
        ArchiMateImplementationMigration,
        // UML 2.5.1 Structure (7)
        UmlClass,
        UmlObject,
        UmlComponent,
        UmlCompositeStructure,
        UmlDeployment,
        UmlPackage,
        UmlProfile,
        // UML 2.5.1 Behavior (7)
        UmlUseCase,
        UmlActivity,
        UmlStateMachine,
        UmlSequence,
        UmlCommunication,
        UmlInteractionOverview,
        UmlTiming,
        // BPMN 2.0.2 (2)
        BpmnProcess,
        BpmnCollaboration
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

public static class BpmnEventDefinitions
{
    public const string None = "None";
    public const string Message = "Message";
    public const string Timer = "Timer";
    public const string Error = "Error";
    public const string Escalation = "Escalation";
    public const string Cancel = "Cancel";
    public const string Compensation = "Compensation";
    public const string Conditional = "Conditional";
    public const string Link = "Link";
    public const string Signal = "Signal";
    public const string Terminate = "Terminate";
    public const string Multiple = "Multiple";
    public const string ParallelMultiple = "ParallelMultiple";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        None,
        Message,
        Timer,
        Error,
        Escalation,
        Cancel,
        Compensation,
        Conditional,
        Link,
        Signal,
        Terminate,
        Multiple,
        ParallelMultiple
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

public static class BpmnLoopCharacteristics
{
    public const string None = "None";
    public const string StandardLoop = "StandardLoop";
    public const string MultiInstanceParallel = "MultiInstanceParallel";
    public const string MultiInstanceSequential = "MultiInstanceSequential";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        None,
        StandardLoop,
        MultiInstanceParallel,
        MultiInstanceSequential
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

public static class EdgeHandles
{
    public const string Top = "top";
    public const string Right = "right";
    public const string Bottom = "bottom";
    public const string Left = "left";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        Top,
        Right,
        Bottom,
        Left
    };

    public static bool IsValidOrNull(string? value) => value is null || Allowed.Contains(value);
}

public static class TeamRoles
{
    public const string Editor = "Editor";
    public const string Commenter = "Commenter";
    public const string Viewer = "Viewer";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        Editor,
        Commenter,
        Viewer
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);

    public static bool CanRead(string? role) => IsValid(role);

    public static bool CanComment(string? role) =>
        string.Equals(role, Editor, StringComparison.Ordinal) ||
        string.Equals(role, Commenter, StringComparison.Ordinal);

    public static bool CanEdit(string? role) =>
        string.Equals(role, Editor, StringComparison.Ordinal);

    /// <summary>Anzeigename der Rolle in Texten für Nutzende (Glossar: Bearbeiten / Kommentieren / Lesen).</summary>
    public static string Label(string? role) => role switch
    {
        Editor => "Bearbeiten",
        Commenter => "Kommentieren",
        Viewer => "Lesen",
        _ => role ?? string.Empty
    };

    public static int Rank(string? role) => role switch
    {
        Editor => 3,
        Commenter => 2,
        Viewer => 1,
        _ => 0
    };

    public static string? MinRole(string? roleA, string? roleB)
    {
        var rankA = Rank(roleA);
        var rankB = Rank(roleB);
        if (rankA == 0 || rankB == 0) return null;
        return rankA <= rankB ? roleA : roleB;
    }

    public static string? MaxRole(string? roleA, string? roleB)
    {
        var rankA = Rank(roleA);
        var rankB = Rank(roleB);
        if (rankA == 0 && rankB == 0) return null;
        return rankA >= rankB ? roleA : roleB;
    }
}

public static class ViewStatuses
{
    public const string Draft = "Draft";
    public const string InReview = "InReview";
    public const string Approved = "Approved";
    public const string Deprecated = "Deprecated";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        Draft,
        InReview,
        Approved,
        Deprecated
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

public static class EmailOutboxStatuses
{
    public const string Pending = "Pending";
    public const string Processing = "Processing";
    public const string Sent = "Sent";
    public const string DeadLetter = "DeadLetter";
}

public static class AuthorizationPolicies
{
    public const string SuperAdmin = "SuperAdmin";
}

public static class CommentTargetTypes
{
    public const string View = "View";
    public const string Element = "Element";
    public const string Relationship = "Relationship";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        View,
        Element,
        Relationship
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

public static class CommentNotificationReasons
{
    public const string Mention = "Mention";
    public const string ThreadReply = "ThreadReply";
}

public static class McpScopes
{
    public const string Read = "read";
    public const string Comment = "comment";
    public const string Write = "write";

    public static readonly string[] CanonicalOrder = [Read, Comment, Write];

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        Read,
        Comment,
        Write
    };

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && Allowed.Contains(value.Trim().ToLowerInvariant());

    public static IReadOnlyList<string> Normalize(IEnumerable<string>? scopes)
    {
        var set = new HashSet<string>(StringComparer.Ordinal) { Read };
        if (scopes is not null)
        {
            foreach (var raw in scopes)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var normalized = raw.Trim().ToLowerInvariant();
                if (Allowed.Contains(normalized))
                {
                    set.Add(normalized);
                }
            }
        }

        return CanonicalOrder.Where(set.Contains).ToArray();
    }

    public static IReadOnlyList<string> ParseCsv(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv))
        {
            return [Read];
        }

        return Normalize(csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    public static string ToCsv(IEnumerable<string>? scopes) => string.Join(',', Normalize(scopes));

    public static IReadOnlyList<string> GetMaxAllowedScopesForRole(string? role)
    {
        if (TeamRoles.CanEdit(role))
        {
            return [Read, Comment, Write];
        }

        if (TeamRoles.CanComment(role))
        {
            return [Read, Comment];
        }

        if (TeamRoles.CanRead(role))
        {
            return [Read];
        }

        return Array.Empty<string>();
    }

    public static string? GetHighestRole(IEnumerable<string?> roles)
    {
        string? best = null;
        foreach (var role in roles)
        {
            if (TeamRoles.CanEdit(role))
            {
                return TeamRoles.Editor;
            }

            if (TeamRoles.CanComment(role))
            {
                best = TeamRoles.Commenter;
            }
            else if (TeamRoles.CanRead(role) && best is null)
            {
                best = TeamRoles.Viewer;
            }
        }

        return best;
    }

    public static IReadOnlyList<string> GetCreatableScopesForUserRoles(IEnumerable<string?> roles)
    {
        var highest = GetHighestRole(roles);
        return highest is null ? [Read] : GetMaxAllowedScopesForRole(highest);
    }

    public static IReadOnlyList<string> IntersectWithRole(IEnumerable<string> tokenScopes, string? role)
    {
        var roleMax = GetMaxAllowedScopesForRole(role);
        if (roleMax.Count == 0)
        {
            return Array.Empty<string>();
        }

        var tokenSet = new HashSet<string>(Normalize(tokenScopes), StringComparer.Ordinal);
        return roleMax.Where(tokenSet.Contains).ToArray();
    }
}

public static class PortfolioDimensions
{
    public const string Business = "Business";
    public const string Technical = "Technical";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        Business,
        Technical
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

public static class PortfolioRecommendations
{
    public const string Invest = "Invest";
    public const string Migrate = "Migrate";
    public const string Sustain = "Sustain";
    public const string Retire = "Retire";
    public const string Unclassified = "Unclassified";

    public static readonly IReadOnlySet<string> Assignable = new HashSet<string>(StringComparer.Ordinal)
    {
        Invest,
        Migrate,
        Sustain,
        Retire
    };

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        Invest,
        Migrate,
        Sustain,
        Retire,
        Unclassified
    };

    public static bool IsAssignable(string? value) => value is not null && Assignable.Contains(value);
}

public static class PortfolioCriticalities
{
    public const string VeryLow = "VeryLow";
    public const string Low = "Low";
    public const string Medium = "Medium";
    public const string High = "High";
    public const string VeryHigh = "VeryHigh";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        VeryLow,
        Low,
        Medium,
        High,
        VeryHigh
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

public static class PortfolioLifecycleStatuses
{
    public const string Planned = "Planned";
    public const string Introduction = "Introduction";
    public const string Active = "Active";
    public const string PhaseOut = "PhaseOut";
    public const string Retired = "Retired";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        Planned,
        Introduction,
        Active,
        PhaseOut,
        Retired
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

public static class PortfolioSizeProperties
{
    public const string None = "None";
    public const string AnnualOperatingCost = "AnnualOperatingCost";
    public const string BusinessCriticality = "BusinessCriticality";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        None,
        AnnualOperatingCost,
        BusinessCriticality
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

public static class PortfolioColorProperties
{
    public const string AutoRecommendation = "AutoRecommendation";
    public const string EffectiveRecommendation = "EffectiveRecommendation";
    public const string BusinessCriticality = "BusinessCriticality";
    public const string LifecycleStatus = "LifecycleStatus";
    public const string OrganizationalUnit = "OrganizationalUnit";
    public const string ApplicationCategory = "ApplicationCategory";
    public const string Owner = "Owner";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        AutoRecommendation,
        EffectiveRecommendation,
        BusinessCriticality,
        LifecycleStatus,
        OrganizationalUnit,
        ApplicationCategory,
        Owner
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

public static class PortfolioOptionalProperties
{
    public const string AnnualOperatingCost = "AnnualOperatingCost";
    public const string BusinessCriticality = "BusinessCriticality";
    public const string LifecycleStatus = "LifecycleStatus";
    public const string OrganizationalUnit = "OrganizationalUnit";
    public const string ApplicationCategory = "ApplicationCategory";
    public const string Owner = "Owner";

    public static readonly IReadOnlyList<string> All =
    [
        AnnualOperatingCost,
        BusinessCriticality,
        LifecycleStatus,
        OrganizationalUnit,
        ApplicationCategory,
        Owner
    ];

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(All, StringComparer.Ordinal);

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

public static class PortfolioHistoryChangeTypes
{
    public const string ScoresUpdated = "ScoresUpdated";
    public const string ManualRecommendationUpdated = "ManualRecommendationUpdated";
    public const string MetadataUpdated = "MetadataUpdated";
    public const string ConfigurationUpdated = "ConfigurationUpdated";
    public const string AutoReclassifiedByConfig = "AutoReclassifiedByConfig";
    public const string Imported = "Imported";
    public const string ActivePlateauUpdated = "ActivePlateauUpdated";
    public const string TargetStatusUpdated = "TargetStatusUpdated";
    public const string ExceptionCreated = "ExceptionCreated";
    public const string ExceptionUpdated = "ExceptionUpdated";
    public const string ExceptionClosed = "ExceptionClosed";
    public const string ExceptionDeleted = "ExceptionDeleted";
    public const string TechnologyUpdated = "TechnologyUpdated";
    public const string ModelReviewUpdated = "ModelReviewUpdated";
    public const string SuccessionCreated = "SuccessionCreated";
    public const string SuccessionUpdated = "SuccessionUpdated";
    public const string SuccessionDeleted = "SuccessionDeleted";
    public const string CapabilityAssessmentUpdated = "CapabilityAssessmentUpdated";
    public const string CapabilityPlateauDecisionUpdated = "CapabilityPlateauDecisionUpdated";
    public const string DataGovernanceUpdated = "DataGovernanceUpdated";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        ScoresUpdated,
        ManualRecommendationUpdated,
        MetadataUpdated,
        ConfigurationUpdated,
        AutoReclassifiedByConfig,
        Imported,
        ActivePlateauUpdated,
        TargetStatusUpdated,
        ExceptionCreated,
        ExceptionUpdated,
        ExceptionClosed,
        ExceptionDeleted,
        TechnologyUpdated,
        ModelReviewUpdated,
        SuccessionCreated,
        SuccessionUpdated,
        SuccessionDeleted,
        CapabilityAssessmentUpdated,
        CapabilityPlateauDecisionUpdated,
        DataGovernanceUpdated
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

public static class CapabilityDomainRoles
{
    public const string Strategic = "Strategic";
    public const string Core = "Core";
    public const string Supporting = "Supporting";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        Strategic,
        Core,
        Supporting
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

public static class CapabilityDifferentiations
{
    public const string Differentiating = "Differentiating";
    public const string Competitive = "Competitive";
    public const string Commodity = "Commodity";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        Differentiating,
        Competitive,
        Commodity
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

public static class CapabilityPaceLayers
{
    public const string Innovation = "Innovation";
    public const string Differentiation = "Differentiation";
    public const string SystemOfRecord = "SystemOfRecord";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        Innovation,
        Differentiation,
        SystemOfRecord
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

public static class CapabilitySourcingStrategies
{
    public const string Inhouse = "Inhouse";
    public const string StrategicPartner = "StrategicPartner";
    public const string BuySaaS = "BuySaaS";
    public const string Outsource = "Outsource";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        Inhouse,
        StrategicPartner,
        BuySaaS,
        Outsource
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

public static class CapabilityPlateauDecisions
{
    public const string Start = "Start";
    public const string Improve = "Improve";
    public const string Keep = "Keep";
    public const string Stop = "Stop";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        Start,
        Improve,
        Keep,
        Stop
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

/// <summary>Element types that carry data-governance attributes (Business Object, Data Object).</summary>
public static class DataGovernanceElementTypes
{
    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        ElementTypes.ArchiMateBusinessObject,
        ElementTypes.ArchiMateDataObject
    };

    public static bool IsSupported(string? elementType) => elementType is not null && Allowed.Contains(elementType);
}

public static class DataGranularities
{
    public const string CoreBusinessObject = "CoreBusinessObject";
    public const string BusinessObject = "BusinessObject";
    public const string InformationObject = "InformationObject";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        CoreBusinessObject,
        BusinessObject,
        InformationObject
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

public static class DataClassifications
{
    public const string Public = "Public";
    public const string Internal = "Internal";
    public const string Confidential = "Confidential";
    public const string Secret = "Secret";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        Public,
        Internal,
        Confidential,
        Secret
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

public static class DataLegalBases
{
    public const string Contract = "Contract";
    public const string LegalObligation = "LegalObligation";
    public const string Consent = "Consent";
    public const string LegitimateInterest = "LegitimateInterest";
    public const string VitalInterest = "VitalInterest";
    public const string PublicTask = "PublicTask";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        Contract,
        LegalObligation,
        Consent,
        LegitimateInterest,
        VitalInterest,
        PublicTask
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

public static class DataResidencies
{
    public const string CH = "CH";
    public const string EuEea = "EU_EEA";
    public const string Global = "Global";
    public const string Other = "Other";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        CH,
        EuEea,
        Global,
        Other
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

public static class ProtectionLevels
{
    public const string Normal = "Normal";
    public const string High = "High";
    public const string VeryHigh = "VeryHigh";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        Normal,
        High,
        VeryHigh
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);

    /// <summary>Numeric rank (0..2) used for "max CIA" aggregation; unknown/empty → -1.</summary>
    public static int Rank(string? value) => value switch
    {
        Normal => 0,
        High => 1,
        VeryHigh => 2,
        _ => -1
    };
}

/// <summary>
/// Canonical CRUD flag handling for Access relationships. Flags are stored in the fixed order "CRUD"
/// (any subset, e.g. "CR", "RU"). When no explicit flags are stored, <see cref="Derive"/> falls back
/// to the ArchiMate access type. Delete ("D") is never derived.
/// </summary>
public static class CrudFlags
{
    public const string Order = "CRUD";

    /// <summary>Returns the canonical (ordered, de-duplicated) flag string, or null when invalid.</summary>
    public static string? Normalize(string? value)
    {
        if (value is null) return null;
        var set = new HashSet<char>();
        foreach (var raw in value.Trim())
        {
            var c = char.ToUpperInvariant(raw);
            if (Order.IndexOf(c) < 0) return null;
            set.Add(c);
        }

        return new string(Order.Where(set.Contains).ToArray());
    }

    public static bool IsValid(string? value) => Normalize(value) is not null;

    public static string Derive(string? accessType) => accessType switch
    {
        AccessTypes.Read => "R",
        AccessTypes.Write => "CU",
        AccessTypes.ReadWrite => "CRU",
        _ => string.Empty
    };

    public static string Effective(string? explicitFlags, string? accessType)
    {
        var normalized = Normalize(explicitFlags);
        return string.IsNullOrEmpty(normalized) ? Derive(accessType) : normalized;
    }

    public static bool IsWriter(string flags) => flags.Contains('C') || flags.Contains('U');
}

public static class TechnologyElementTypes
{
    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        ElementTypes.ArchiMateSystemSoftware,
        ElementTypes.ArchiMateNode,
        ElementTypes.ArchiMateTechnologyService
    };

    public static bool IsSupported(string? elementType) => elementType is not null && Allowed.Contains(elementType);
}

/// <summary>
/// Curated governance element types that carry a personal owner (<see cref="ModelElement.OwnerUserId"/>).
/// Fine-grained helper nodes (gateways, events, lifelines, ...) are intentionally excluded.
/// </summary>
public static class OwnerRelevantElementTypes
{
    public const string CategoryApplications = "Applications";
    public const string CategoryTechnologies = "Technologies";
    public const string CategoryCapabilities = "Capabilities";
    public const string CategoryProcesses = "Processes";
    public const string CategoryData = "Data";
    public const string CategoryTransformation = "Transformation";
    public const string CategoryViews = "Views";

    public static readonly IReadOnlyDictionary<string, string> CategoryByType = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [ElementTypes.ArchiMateApplicationComponent] = CategoryApplications,
        [ElementTypes.ArchiMateApplicationService] = CategoryApplications,
        [ElementTypes.ArchiMateApplicationInterface] = CategoryApplications,
        [ElementTypes.UmlComponent] = CategoryApplications,
        [ElementTypes.UmlInterface] = CategoryApplications,

        [ElementTypes.ArchiMateSystemSoftware] = CategoryTechnologies,
        [ElementTypes.ArchiMateNode] = CategoryTechnologies,
        [ElementTypes.ArchiMateTechnologyService] = CategoryTechnologies,
        [ElementTypes.ArchiMateDevice] = CategoryTechnologies,
        [ElementTypes.ArchiMateCommunicationNetwork] = CategoryTechnologies,

        [ElementTypes.ArchiMateCapability] = CategoryCapabilities,
        [ElementTypes.ArchiMateValueStream] = CategoryCapabilities,
        [ElementTypes.ArchiMateCourseOfAction] = CategoryCapabilities,
        [ElementTypes.ArchiMateResource] = CategoryCapabilities,

        [ElementTypes.ArchiMateBusinessProcess] = CategoryProcesses,
        [ElementTypes.ArchiMateBusinessFunction] = CategoryProcesses,
        [ElementTypes.ArchiMateBusinessService] = CategoryProcesses,
        [ElementTypes.BpmnPool] = CategoryProcesses,
        [ElementTypes.BpmnSubProcess] = CategoryProcesses,
        [ElementTypes.BpmnCallActivity] = CategoryProcesses,

        [ElementTypes.ArchiMateDataObject] = CategoryData,
        [ElementTypes.ArchiMateBusinessObject] = CategoryData,
        [ElementTypes.ArchiMateArtifact] = CategoryData,
        [ElementTypes.BpmnDataStore] = CategoryData,
        [ElementTypes.UmlClass] = CategoryData,

        [ElementTypes.ArchiMatePlateau] = CategoryTransformation,
        [ElementTypes.ArchiMateWorkPackage] = CategoryTransformation,
        [ElementTypes.ArchiMateDeliverable] = CategoryTransformation
    };

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(CategoryByType.Keys, StringComparer.Ordinal);

    /// <summary>Array form for EF Core LINQ translation (<c>IN (...)</c>) on all providers.</summary>
    public static readonly string[] AllowedList = CategoryByType.Keys.ToArray();

    public static bool IsSupported(string? elementType) => elementType is not null && Allowed.Contains(elementType);

    public static string? GetCategory(string? elementType) =>
        elementType is not null && CategoryByType.TryGetValue(elementType, out var category) ? category : null;
}

public static class TechnologyStandardStatuses
{
    public const string Approved = "Approved";
    public const string Trial = "Trial";
    public const string Restricted = "Restricted";
    public const string Retired = "Retired";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        Approved,
        Trial,
        Restricted,
        Retired
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

public static class PortfolioTargetStatuses
{
    public const string InTarget = "InTarget";
    public const string Transition = "Transition";
    public const string OutOfTarget = "OutOfTarget";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        InTarget,
        Transition,
        OutOfTarget
    };

    public static bool IsValid(string? value) => value is not null && Allowed.Contains(value);
}

public static class ExceptionLinkElementTypes
{
    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        ElementTypes.ArchiMateConstraint,
        ElementTypes.ArchiMateAssessment
    };

    public static bool IsAllowed(string? elementType) => elementType is not null && Allowed.Contains(elementType);
}

public static class PortfolioDefaults
{
    public const decimal MinScore = 1.0m;
    public const decimal MaxScore = 5.0m;
    public const decimal DefaultThreshold = 3.0m;
    public const int DefaultReviewIntervalMonths = 12;
    public const string DefaultCurrencyCode = "CHF";

    public const string InvestLabel = "Investieren";
    public const string MigrateLabel = "Migrieren";
    public const string SustainLabel = "Weiterbetreiben";
    public const string RetireLabel = "Ausser Betrieb nehmen";

    public const string InvestBgColor = "#e4f2e9";
    public const string InvestPointColor = "#26764d";
    public const string MigrateBgColor = "#fff1d9";
    public const string MigratePointColor = "#a66b1e";
    public const string SustainBgColor = "#e5eef9";
    public const string SustainPointColor = "#386da1";
    public const string RetireBgColor = "#fae7e6";
    public const string RetirePointColor = "#ae4444";

    public sealed record DefaultCriterionSpec(
        string Dimension,
        string Name,
        string Description,
        decimal Weight,
        int SortOrder);

    public static readonly IReadOnlyList<DefaultCriterionSpec> Criteria =
    [
        // Fachliche Eignung (Abschnitt 2.1)
        new(PortfolioDimensions.Business, "Abdeckung fachlicher Anforderungen", "In welchem Umfang deckt die Applikation die fachlichen Anforderungen ab?", 1.0m, 0),
        new(PortfolioDimensions.Business, "Unterstützung der Geschäftsprozesse", "Wie wirksam unterstützt die Applikation die zugrunde liegenden Geschäftsprozesse?", 1.0m, 1),
        new(PortfolioDimensions.Business, "Geschäftlicher Nutzen", "Welchen Beitrag leistet die Applikation zur Wertschöpfung der Organisation?", 1.0m, 2),
        new(PortfolioDimensions.Business, "Benutzerfreundlichkeit", "Wie intuitiv, ergonomisch und effizient ist die Bedienung der Applikation?", 1.0m, 3),
        new(PortfolioDimensions.Business, "Zufriedenheit der Anwenderinnen und Anwender", "Wie zufrieden sind die Nutzerinnen und Nutzer im täglichen Einsatz?", 1.0m, 4),
        new(PortfolioDimensions.Business, "Übereinstimmung mit der Unternehmensstrategie", "Wie gut passt die Applikation zur langfristigen strategischen Ausrichtung?", 1.0m, 5),
        new(PortfolioDimensions.Business, "Zukunftsfähigkeit aus fachlicher Sicht", "Wie gut kann die Applikation zukünftige fachliche Entwicklungen abbilden?", 1.0m, 6),

        // Technische Eignung (Abschnitt 2.2)
        new(PortfolioDimensions.Technical, "Technologische Aktualität", "Wie modern und zukunftssicher ist der eingesetzte Technologie-Stack?", 1.0m, 0),
        new(PortfolioDimensions.Technical, "Wartbarkeit", "Wie einfach und risikoarm lässt sich die Applikation warten und anpassen?", 1.0m, 1),
        new(PortfolioDimensions.Technical, "Informationssicherheit", "Wie gut erfüllt die Applikation Anforderungen an Sicherheit und Datenschutz?", 1.0m, 2),
        new(PortfolioDimensions.Technical, "Stabilität und Verfügbarkeit", "Wie zuverlässig und ausfallsicher läuft die Applikation im Betrieb?", 1.0m, 3),
        new(PortfolioDimensions.Technical, "Integrationsfähigkeit", "Wie gut lässt sich die Applikation über Standardschnittstellen anbinden?", 1.0m, 4),
        new(PortfolioDimensions.Technical, "Skalierbarkeit", "Wie gut skaliert die Applikation bei steigender Last und Datenvolumen?", 1.0m, 5),
        new(PortfolioDimensions.Technical, "Unterstützung durch Hersteller oder Entwicklergemeinschaft", "Wie verlässlich sind Support, Updates und Ökosystem?", 1.0m, 6),
        new(PortfolioDimensions.Technical, "Technische Schulden", "Geringere technische Schulden entsprechen einer höheren Eignung (5 = sehr geringe technische Schulden).", 1.0m, 7),
        new(PortfolioDimensions.Technical, "Einhaltung technischer Standards", "In welchem Umfang entspricht die Applikation den technischen Architekturstandards?", 1.0m, 8)
    ];
}
