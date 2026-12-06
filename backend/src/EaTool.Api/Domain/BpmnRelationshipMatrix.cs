// OMG BPMN 2.0.2 (formal/2013-12-09 / ISO/IEC 19510:2013) strict metamodel & relationship matrix.
// Verified against local docs/specs/bpmn/bpmn-2.0.2-specs.txt:
//   - Table 7.1 & 7.2 (Basic & Extended Modeling Elements)
//   - Table 7.3 (Sequence Flow Connection Rules)
//   - Table 7.4 (Message Flow Connection Rules)
//   - Tables 10.84–10.93 (Event Types, Triggers & Markers)
namespace EaTool.Api.Domain;

public static class BpmnRelationshipMatrix
{
    private const string Prefix = "BPMN_";

    public static bool IsBpmnElement(string? elementType) =>
        elementType is not null && elementType.StartsWith(Prefix, StringComparison.Ordinal);

    private static readonly string[] OrderedBpmnRelationships =
    [
        RelationshipTypes.SequenceFlow,
        RelationshipTypes.MessageFlow,
        RelationshipTypes.DataAssociation,
        RelationshipTypes.Association
    ];

    public static readonly HashSet<string> EventElements =
    [
        ElementTypes.BpmnStartEvent,
        ElementTypes.BpmnIntermediateCatchEvent,
        ElementTypes.BpmnIntermediateThrowEvent,
        ElementTypes.BpmnBoundaryEvent,
        ElementTypes.BpmnEndEvent
    ];

    public static readonly HashSet<string> TaskElements =
    [
        ElementTypes.BpmnTask,
        ElementTypes.BpmnUserTask,
        ElementTypes.BpmnServiceTask,
        ElementTypes.BpmnScriptTask,
        ElementTypes.BpmnSendTask,
        ElementTypes.BpmnReceiveTask,
        ElementTypes.BpmnManualTask,
        ElementTypes.BpmnBusinessRuleTask
    ];

    public static readonly HashSet<string> SubProcessElements =
    [
        ElementTypes.BpmnSubProcess,
        ElementTypes.BpmnEventSubProcess,
        ElementTypes.BpmnTransaction
    ];

    public static readonly HashSet<string> ActivityElements =
    [
        ..TaskElements,
        ..SubProcessElements,
        ElementTypes.BpmnCallActivity
    ];

    public static readonly HashSet<string> BoundaryHostActivities =
    [
        ..TaskElements,
        ElementTypes.BpmnSubProcess,
        ElementTypes.BpmnTransaction,
        ElementTypes.BpmnCallActivity
    ];

    public static readonly HashSet<string> GatewayElements =
    [
        ElementTypes.BpmnExclusiveGateway,
        ElementTypes.BpmnParallelGateway,
        ElementTypes.BpmnInclusiveGateway,
        ElementTypes.BpmnEventBasedGateway,
        ElementTypes.BpmnComplexGateway
    ];

    public static readonly HashSet<string> DataElements =
    [
        ElementTypes.BpmnDataObject,
        ElementTypes.BpmnDataInput,
        ElementTypes.BpmnDataOutput,
        ElementTypes.BpmnDataStore
    ];

    public static readonly HashSet<string> ArtifactElements =
    [
        ElementTypes.BpmnTextAnnotation,
        ElementTypes.BpmnGroup
    ];

    public static readonly HashSet<string> SwimlaneElements =
    [
        ElementTypes.BpmnPool,
        ElementTypes.BpmnLane
    ];

    // Table 7.3 — Sequence Flow Connection Rules
    private static readonly HashSet<string> SequenceFlowSources =
    [
        ElementTypes.BpmnStartEvent,
        ElementTypes.BpmnIntermediateCatchEvent,
        ElementTypes.BpmnIntermediateThrowEvent,
        ElementTypes.BpmnBoundaryEvent,
        ..TaskElements,
        ElementTypes.BpmnSubProcess,
        ElementTypes.BpmnTransaction,
        ElementTypes.BpmnCallActivity,
        ..GatewayElements
    ];

    private static readonly HashSet<string> SequenceFlowTargets =
    [
        ElementTypes.BpmnIntermediateCatchEvent,
        ElementTypes.BpmnIntermediateThrowEvent,
        ElementTypes.BpmnEndEvent,
        ..TaskElements,
        ElementTypes.BpmnSubProcess,
        ElementTypes.BpmnTransaction,
        ElementTypes.BpmnCallActivity,
        ..GatewayElements
    ];

    // Table 7.4 — Message Flow Connection Rules
    private static readonly HashSet<string> MessageFlowSources =
    [
        ElementTypes.BpmnPool,
        ElementTypes.BpmnTask,
        ElementTypes.BpmnSendTask,
        ElementTypes.BpmnUserTask,
        ElementTypes.BpmnServiceTask,
        ElementTypes.BpmnSubProcess,
        ElementTypes.BpmnTransaction,
        ElementTypes.BpmnCallActivity,
        ElementTypes.BpmnIntermediateThrowEvent,
        ElementTypes.BpmnEndEvent
    ];

    private static readonly HashSet<string> MessageFlowTargets =
    [
        ElementTypes.BpmnPool,
        ElementTypes.BpmnTask,
        ElementTypes.BpmnReceiveTask,
        ElementTypes.BpmnUserTask,
        ElementTypes.BpmnServiceTask,
        ElementTypes.BpmnSubProcess,
        ElementTypes.BpmnTransaction,
        ElementTypes.BpmnCallActivity,
        ElementTypes.BpmnStartEvent,
        ElementTypes.BpmnIntermediateCatchEvent,
        ElementTypes.BpmnBoundaryEvent
    ];

    // Tables 10.84–10.90 — Allowed Event Definitions per Event Element Type
    private static readonly Dictionary<string, HashSet<string>> AllowedEventDefinitions = new(StringComparer.Ordinal)
    {
        [ElementTypes.BpmnStartEvent] =
        [
            BpmnEventDefinitions.None,
            BpmnEventDefinitions.Message,
            BpmnEventDefinitions.Timer,
            BpmnEventDefinitions.Error,
            BpmnEventDefinitions.Escalation,
            BpmnEventDefinitions.Compensation,
            BpmnEventDefinitions.Conditional,
            BpmnEventDefinitions.Signal,
            BpmnEventDefinitions.Multiple,
            BpmnEventDefinitions.ParallelMultiple
        ],
        [ElementTypes.BpmnIntermediateCatchEvent] =
        [
            BpmnEventDefinitions.None,
            BpmnEventDefinitions.Message,
            BpmnEventDefinitions.Timer,
            BpmnEventDefinitions.Conditional,
            BpmnEventDefinitions.Link,
            BpmnEventDefinitions.Signal,
            BpmnEventDefinitions.Multiple,
            BpmnEventDefinitions.ParallelMultiple
        ],
        [ElementTypes.BpmnIntermediateThrowEvent] =
        [
            BpmnEventDefinitions.None,
            BpmnEventDefinitions.Message,
            BpmnEventDefinitions.Escalation,
            BpmnEventDefinitions.Compensation,
            BpmnEventDefinitions.Link,
            BpmnEventDefinitions.Signal,
            BpmnEventDefinitions.Multiple
        ],
        [ElementTypes.BpmnBoundaryEvent] =
        [
            BpmnEventDefinitions.None,
            BpmnEventDefinitions.Message,
            BpmnEventDefinitions.Timer,
            BpmnEventDefinitions.Error,
            BpmnEventDefinitions.Escalation,
            BpmnEventDefinitions.Cancel,
            BpmnEventDefinitions.Compensation,
            BpmnEventDefinitions.Conditional,
            BpmnEventDefinitions.Signal,
            BpmnEventDefinitions.Multiple,
            BpmnEventDefinitions.ParallelMultiple
        ],
        [ElementTypes.BpmnEndEvent] =
        [
            BpmnEventDefinitions.None,
            BpmnEventDefinitions.Message,
            BpmnEventDefinitions.Error,
            BpmnEventDefinitions.Escalation,
            BpmnEventDefinitions.Cancel,
            BpmnEventDefinitions.Compensation,
            BpmnEventDefinitions.Signal,
            BpmnEventDefinitions.Terminate,
            BpmnEventDefinitions.Multiple
        ]
    };

    public static bool IsRelationshipAllowed(string sourceType, string targetType, string relationshipType)
    {
        if (!IsBpmnElement(sourceType) || !IsBpmnElement(targetType))
        {
            return false;
        }

        return relationshipType switch
        {
            RelationshipTypes.SequenceFlow =>
                SequenceFlowSources.Contains(sourceType) && SequenceFlowTargets.Contains(targetType),

            RelationshipTypes.MessageFlow =>
                MessageFlowSources.Contains(sourceType) && MessageFlowTargets.Contains(targetType),

            RelationshipTypes.DataAssociation => IsDataAssociationAllowed(sourceType, targetType),

            RelationshipTypes.Association =>
                ArtifactElements.Contains(sourceType) ||
                ArtifactElements.Contains(targetType) ||
                (sourceType == ElementTypes.BpmnBoundaryEvent && ActivityElements.Contains(targetType)) ||
                (DataElements.Contains(sourceType) && (ActivityElements.Contains(targetType) || EventElements.Contains(targetType))) ||
                (DataElements.Contains(targetType) && (ActivityElements.Contains(sourceType) || EventElements.Contains(sourceType))),

            _ => false
        };
    }

    private static bool IsDataAssociationAllowed(string sourceType, string targetType)
    {
        var srcIsData = DataElements.Contains(sourceType);
        var tgtIsData = DataElements.Contains(targetType);
        if (srcIsData == tgtIsData)
        {
            return false;
        }

        if (srcIsData)
        {
            if (sourceType == ElementTypes.BpmnDataOutput)
            {
                return false;
            }
            return ActivityElements.Contains(targetType) || EventElements.Contains(targetType);
        }

        if (targetType == ElementTypes.BpmnDataInput)
        {
            return false;
        }
        return ActivityElements.Contains(sourceType) || EventElements.Contains(sourceType);
    }

    public static IReadOnlyList<string> GetAllowedRelationships(string sourceType, string targetType)
    {
        if (!IsBpmnElement(sourceType) || !IsBpmnElement(targetType))
        {
            return Array.Empty<string>();
        }

        var allowed = new List<string>();
        foreach (var relType in OrderedBpmnRelationships)
        {
            if (IsRelationshipAllowed(sourceType, targetType, relType))
            {
                allowed.Add(relType);
            }
        }
        return allowed;
    }

    /// <summary>
    /// Validates Parent-Child ViewNode containment rules for BPMN 2.0.2 containers and boundary events.
    /// Non-BPMN or cross-notation nesting remains flexible (e.g., ArchiMate Grouping / UML Package).
    /// </summary>
    public static bool IsValidParentChild(string parentElementType, string childElementType, out string? error)
    {
        error = null;
        if (!IsBpmnElement(parentElementType) || !IsBpmnElement(childElementType))
        {
            return true;
        }

        if (childElementType == ElementTypes.BpmnPool)
        {
            error = "A BPMN Pool cannot be nested inside another BPMN element.";
            return false;
        }

        if (childElementType == ElementTypes.BpmnLane)
        {
            if (parentElementType is ElementTypes.BpmnPool or ElementTypes.BpmnLane)
            {
                return true;
            }
            error = "A BPMN Lane can only be nested inside a BPMN Pool or another BPMN Lane.";
            return false;
        }

        if (childElementType == ElementTypes.BpmnBoundaryEvent)
        {
            if (BoundaryHostActivities.Contains(parentElementType))
            {
                return true;
            }
            error = "A BPMN Boundary Event can only be attached to an Activity (Task, Sub-Process, Transaction, or Call Activity).";
            return false;
        }

        if (parentElementType is ElementTypes.BpmnPool or ElementTypes.BpmnLane)
        {
            return true;
        }

        if (SubProcessElements.Contains(parentElementType))
        {
            return true;
        }

        if (parentElementType == ElementTypes.BpmnGroup)
        {
            return true;
        }

        error = $"BPMN element '{parentElementType}' cannot contain child element '{childElementType}'.";
        return false;
    }

    public static bool ValidateElementProperties(
        string elementType,
        string? eventDefinition,
        bool? isInterrupting,
        string? loopCharacteristic,
        bool? isForCompensation,
        bool? isAdHoc,
        bool? isExpanded,
        bool? isCollection,
        string? dataState,
        out string? error)
    {
        error = null;

        var hasAnyBpmnProp =
            eventDefinition is not null ||
            isInterrupting.HasValue ||
            loopCharacteristic is not null ||
            isForCompensation.HasValue ||
            isAdHoc.HasValue ||
            isExpanded.HasValue ||
            isCollection.HasValue ||
            dataState is not null;

        if (!hasAnyBpmnProp)
        {
            return true;
        }

        if (!IsBpmnElement(elementType))
        {
            error = "BPMN-specific properties are only valid on BPMN elements.";
            return false;
        }

        if (eventDefinition is not null)
        {
            if (!EventElements.Contains(elementType))
            {
                error = "bpmnEventDefinition is only valid for BPMN Event elements.";
                return false;
            }
            if (!BpmnEventDefinitions.IsValid(eventDefinition))
            {
                error = $"Invalid bpmnEventDefinition '{eventDefinition}'. Allowed values: {string.Join(", ", BpmnEventDefinitions.Allowed)}.";
                return false;
            }
            if (!AllowedEventDefinitions[elementType].Contains(eventDefinition))
            {
                error = $"BPMN 2.0.2 does not allow event definition '{eventDefinition}' on '{elementType}'. Allowed: {string.Join(", ", AllowedEventDefinitions[elementType])}.";
                return false;
            }
        }

        if (isInterrupting.HasValue)
        {
            if (elementType is not (ElementTypes.BpmnStartEvent or ElementTypes.BpmnBoundaryEvent))
            {
                error = "bpmnIsInterrupting is only valid for BPMN_StartEvent (Event Sub-Process) and BPMN_BoundaryEvent.";
                return false;
            }
        }

        if (loopCharacteristic is not null)
        {
            if (!ActivityElements.Contains(elementType))
            {
                error = "bpmnLoopCharacteristic is only valid for BPMN Activity elements.";
                return false;
            }
            if (!BpmnLoopCharacteristics.IsValid(loopCharacteristic))
            {
                error = $"Invalid bpmnLoopCharacteristic '{loopCharacteristic}'. Allowed values: {string.Join(", ", BpmnLoopCharacteristics.Allowed)}.";
                return false;
            }
        }

        if (isForCompensation.HasValue && !ActivityElements.Contains(elementType))
        {
            error = "bpmnIsForCompensation is only valid for BPMN Activity elements.";
            return false;
        }

        if (isAdHoc.HasValue && !SubProcessElements.Contains(elementType))
        {
            error = "bpmnIsAdHoc is only valid for BPMN Sub-Process elements.";
            return false;
        }

        if (isExpanded.HasValue &&
            !SubProcessElements.Contains(elementType) &&
            elementType != ElementTypes.BpmnPool)
        {
            error = "bpmnIsExpanded is only valid for BPMN Sub-Process and BPMN_Pool elements.";
            return false;
        }

        if (isCollection.HasValue &&
            elementType is not (ElementTypes.BpmnDataObject or ElementTypes.BpmnDataInput or ElementTypes.BpmnDataOutput))
        {
            error = "bpmnIsCollection is only valid for BPMN DataObject, DataInput, and DataOutput elements.";
            return false;
        }

        if (dataState is not null)
        {
            if (!DataElements.Contains(elementType))
            {
                error = "bpmnDataState is only valid for BPMN Data elements.";
                return false;
            }
            if (dataState.Length > 100)
            {
                error = "bpmnDataState cannot exceed 100 characters.";
                return false;
            }
        }

        return true;
    }

    // Mirrors frontend/src/data/bpmn20.ts. Free BPMN shapes use 20px size steps (see NodeSizing).
    public static (double Width, double Height) GetDefaultNodeSize(string elementType) => elementType switch
    {
        ElementTypes.BpmnStartEvent or ElementTypes.BpmnIntermediateCatchEvent or
        ElementTypes.BpmnIntermediateThrowEvent or ElementTypes.BpmnBoundaryEvent or
        ElementTypes.BpmnEndEvent => (44, 44),

        ElementTypes.BpmnExclusiveGateway or ElementTypes.BpmnParallelGateway or
        ElementTypes.BpmnInclusiveGateway or ElementTypes.BpmnEventBasedGateway or
        ElementTypes.BpmnComplexGateway => (54, 54),

        ElementTypes.BpmnPool => (720, 260),
        ElementTypes.BpmnLane => (680, 130),

        ElementTypes.BpmnSubProcess or ElementTypes.BpmnEventSubProcess or
        ElementTypes.BpmnTransaction => (340, 200),

        ElementTypes.BpmnCallActivity => (180, 80),

        ElementTypes.BpmnDataObject or ElementTypes.BpmnDataInput or
        ElementTypes.BpmnDataOutput => (48, 60),
        ElementTypes.BpmnDataStore => (56, 56),

        ElementTypes.BpmnTextAnnotation => (180, 60),
        ElementTypes.BpmnGroup => (280, 180),

        _ when IsBpmnElement(elementType) => (160, 80),
        _ => (220, 100)
    };
}
