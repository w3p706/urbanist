// OMG UML 2.5.1 (formal/2017-12-05) strict relationship validation matrix.
// Derived from normative docs/specs/uml/xmi/UML.xmi metaclass endpoint rules.
namespace EaTool.Api.Domain;

public static class UmlRelationshipMatrix
{
    private const string Prefix = "UML_";

    public static bool IsUmlElement(string? elementType) =>
        elementType is not null && elementType.StartsWith(Prefix, StringComparison.Ordinal);

    // Relationships that support UML association-end multiplicities and role names
    public static readonly IReadOnlySet<string> MultiplicityRelationships = new HashSet<string>(StringComparer.Ordinal)
    {
        RelationshipTypes.Association,
        RelationshipTypes.Aggregation,
        RelationshipTypes.Composition,
        RelationshipTypes.Connector,
        RelationshipTypes.CommunicationPath
    };

    // Ordered list of all UML 2.5.1 relationships
    private static readonly string[] OrderedUmlRelationships =
    [
        RelationshipTypes.Association,
        RelationshipTypes.Aggregation,
        RelationshipTypes.Composition,
        RelationshipTypes.Generalization,
        RelationshipTypes.InterfaceRealization,
        RelationshipTypes.Realization,
        RelationshipTypes.Dependency,
        RelationshipTypes.Usage,
        RelationshipTypes.Abstraction,
        RelationshipTypes.Substitution,
        RelationshipTypes.Trace,
        RelationshipTypes.Connector,
        RelationshipTypes.CommunicationPath,
        RelationshipTypes.Deployment,
        RelationshipTypes.Manifestation,
        RelationshipTypes.PackageImport,
        RelationshipTypes.PackageMerge,
        RelationshipTypes.ProfileApplication,
        RelationshipTypes.Extension,
        RelationshipTypes.Include,
        RelationshipTypes.Extend,
        RelationshipTypes.ControlFlow,
        RelationshipTypes.ObjectFlow,
        RelationshipTypes.Transition,
        RelationshipTypes.SyncMessage,
        RelationshipTypes.AsyncMessage,
        RelationshipTypes.ReplyMessage,
        RelationshipTypes.CreateMessage,
        RelationshipTypes.DestroyMessage,
        RelationshipTypes.Anchor
    ];

    private static readonly HashSet<string> Classifiers =
    [
        ElementTypes.UmlClass,
        ElementTypes.UmlAbstractClass,
        ElementTypes.UmlInterface,
        ElementTypes.UmlEnumeration,
        ElementTypes.UmlDataType,
        ElementTypes.UmlPrimitiveType,
        ElementTypes.UmlSignal,
        ElementTypes.UmlAssociationClass,
        ElementTypes.UmlCollaboration,
        ElementTypes.UmlComponent,
        ElementTypes.UmlSubsystem,
        ElementTypes.UmlInformationItem,
        ElementTypes.UmlNode,
        ElementTypes.UmlDevice,
        ElementTypes.UmlExecutionEnvironment,
        ElementTypes.UmlArtifact,
        ElementTypes.UmlDeploymentSpecification,
        ElementTypes.UmlStereotype,
        ElementTypes.UmlMetaclass,
        ElementTypes.UmlActor,
        ElementTypes.UmlUseCase,
        ElementTypes.UmlActivity,
        ElementTypes.UmlStateMachine,
        ElementTypes.UmlInteraction
    ];

    private static readonly HashSet<string> BehavioredClassifiers =
    [
        ElementTypes.UmlClass,
        ElementTypes.UmlAbstractClass,
        ElementTypes.UmlAssociationClass,
        ElementTypes.UmlCollaboration,
        ElementTypes.UmlComponent,
        ElementTypes.UmlSubsystem,
        ElementTypes.UmlNode,
        ElementTypes.UmlDevice,
        ElementTypes.UmlExecutionEnvironment,
        ElementTypes.UmlArtifact,
        ElementTypes.UmlStereotype,
        ElementTypes.UmlActor,
        ElementTypes.UmlUseCase,
        ElementTypes.UmlActivity,
        ElementTypes.UmlStateMachine,
        ElementTypes.UmlInteraction
    ];

    private static readonly HashSet<string> AssociableElements =
    [
        ..Classifiers,
        ElementTypes.UmlObject,
        ElementTypes.UmlPart,
        ElementTypes.UmlPort,
        ElementTypes.UmlSystemBoundary
    ];

    private static readonly HashSet<string> AggregateWholeElements =
    [
        ..Classifiers,
        ElementTypes.UmlObject,
        ElementTypes.UmlPart,
        ElementTypes.UmlPackage,
        ElementTypes.UmlModel,
        ElementTypes.UmlProfile
    ];

    private static readonly HashSet<string> AggregatePartElements =
    [
        ..Classifiers,
        ElementTypes.UmlObject,
        ElementTypes.UmlPart,
        ElementTypes.UmlPort,
        ElementTypes.UmlPackage,
        ElementTypes.UmlModel,
        ElementTypes.UmlProfile
    ];

    private static readonly HashSet<string> ConnectableElements =
    [
        ElementTypes.UmlPort,
        ElementTypes.UmlPart,
        ElementTypes.UmlComponent,
        ElementTypes.UmlSubsystem,
        ElementTypes.UmlInterface,
        ElementTypes.UmlClass,
        ElementTypes.UmlCollaboration,
        ElementTypes.UmlObject
    ];

    private static readonly HashSet<string> DeployedArtifacts =
    [
        ElementTypes.UmlArtifact,
        ElementTypes.UmlDeploymentSpecification,
        ElementTypes.UmlComponent,
        ElementTypes.UmlObject
    ];

    private static readonly HashSet<string> DeploymentTargets =
    [
        ElementTypes.UmlNode,
        ElementTypes.UmlDevice,
        ElementTypes.UmlExecutionEnvironment,
        ElementTypes.UmlObject,
        ElementTypes.UmlComponent,
        ElementTypes.UmlPart
    ];

    private static readonly HashSet<string> DeploymentNodes =
    [
        ElementTypes.UmlNode,
        ElementTypes.UmlDevice,
        ElementTypes.UmlExecutionEnvironment
    ];

    private static readonly HashSet<string> Packages =
    [
        ElementTypes.UmlPackage,
        ElementTypes.UmlModel,
        ElementTypes.UmlProfile
    ];

    private static readonly HashSet<string> ActivityNodes =
    [
        ElementTypes.UmlActivity,
        ElementTypes.UmlAction,
        ElementTypes.UmlInitialNode,
        ElementTypes.UmlActivityFinalNode,
        ElementTypes.UmlFlowFinalNode,
        ElementTypes.UmlDecisionMergeNode,
        ElementTypes.UmlForkJoinNode,
        ElementTypes.UmlObjectNode,
        ElementTypes.UmlActivityPartition,
        ElementTypes.UmlInteractionUse,
        ElementTypes.UmlInteraction
    ];

    private static readonly HashSet<string> ActivityControlOnlyTargets =
    [
        ElementTypes.UmlActivityFinalNode,
        ElementTypes.UmlFlowFinalNode
    ];

    private static readonly HashSet<string> Vertices =
    [
        ElementTypes.UmlState,
        ElementTypes.UmlInitialPseudostate,
        ElementTypes.UmlFinalState,
        ElementTypes.UmlChoicePseudostate,
        ElementTypes.UmlHistoryPseudostate,
        ElementTypes.UmlStateMachine,
        ElementTypes.UmlStateInvariant
    ];

    private static readonly HashSet<string> InteractionParticipants =
    [
        ElementTypes.UmlLifeline,
        ElementTypes.UmlExecutionSpecification,
        ElementTypes.UmlActor,
        ElementTypes.UmlObject,
        ElementTypes.UmlComponent,
        ElementTypes.UmlClass,
        ElementTypes.UmlCombinedFragment,
        ElementTypes.UmlInteractionUse,
        ElementTypes.UmlInteraction,
        ElementTypes.UmlStateInvariant
    ];

    private static readonly HashSet<string> Annotations =
    [
        ElementTypes.UmlNote,
        ElementTypes.UmlConstraint,
        ElementTypes.UmlDurationConstraint
    ];

    private static readonly HashSet<string> NonNamedControlElements =
    [
        ElementTypes.UmlNote,
        ElementTypes.UmlInitialNode,
        ElementTypes.UmlActivityFinalNode,
        ElementTypes.UmlFlowFinalNode,
        ElementTypes.UmlDecisionMergeNode,
        ElementTypes.UmlForkJoinNode,
        ElementTypes.UmlInitialPseudostate,
        ElementTypes.UmlFinalState,
        ElementTypes.UmlChoicePseudostate,
        ElementTypes.UmlHistoryPseudostate
    ];

    // Compatible generalization families per OMG UML 2.5.1 §9.2.3.2
    private static string? GetGeneralizationFamily(string type) => type switch
    {
        ElementTypes.UmlClass or ElementTypes.UmlAbstractClass or ElementTypes.UmlAssociationClass
            or ElementTypes.UmlComponent or ElementTypes.UmlSubsystem or ElementTypes.UmlCollaboration
            or ElementTypes.UmlActivity or ElementTypes.UmlStateMachine or ElementTypes.UmlInteraction => "ClassLike",
        ElementTypes.UmlInterface => "Interface",
        ElementTypes.UmlDataType or ElementTypes.UmlPrimitiveType or ElementTypes.UmlEnumeration => "DataType",
        ElementTypes.UmlSignal => "Signal",
        ElementTypes.UmlNode or ElementTypes.UmlDevice or ElementTypes.UmlExecutionEnvironment => "Node",
        ElementTypes.UmlArtifact or ElementTypes.UmlDeploymentSpecification => "Artifact",
        ElementTypes.UmlActor => "Actor",
        ElementTypes.UmlUseCase => "UseCase",
        ElementTypes.UmlStereotype => "Stereotype",
        ElementTypes.UmlMetaclass => "Metaclass",
        ElementTypes.UmlInformationItem => "InformationItem",
        _ => null
    };

    private static bool IsNamedElement(string type) =>
        IsUmlElement(type) && !NonNamedControlElements.Contains(type);

    public static bool IsRelationshipAllowed(string sourceType, string targetType, string relationshipType)
    {
        if (!IsUmlElement(sourceType) || !IsUmlElement(targetType))
        {
            return false;
        }

        return relationshipType switch
        {
            // Structural & Classifier
            RelationshipTypes.Association =>
                AssociableElements.Contains(sourceType) && AssociableElements.Contains(targetType),

            RelationshipTypes.Aggregation =>
                AggregateWholeElements.Contains(sourceType) && AggregatePartElements.Contains(targetType),

            RelationshipTypes.Composition =>
                AggregateWholeElements.Contains(sourceType) && AggregatePartElements.Contains(targetType),

            RelationshipTypes.Generalization =>
                GetGeneralizationFamily(sourceType) is { } sf &&
                GetGeneralizationFamily(targetType) is { } tf &&
                (sf == tf || (sf == "Stereotype" && tf == "ClassLike")),

            RelationshipTypes.InterfaceRealization =>
                BehavioredClassifiers.Contains(sourceType) && targetType == ElementTypes.UmlInterface,

            RelationshipTypes.Realization =>
                IsNamedElement(sourceType) && IsNamedElement(targetType),

            RelationshipTypes.Dependency or RelationshipTypes.Usage or RelationshipTypes.Abstraction or RelationshipTypes.Trace =>
                IsNamedElement(sourceType) && IsNamedElement(targetType),

            RelationshipTypes.Substitution =>
                Classifiers.Contains(sourceType) && Classifiers.Contains(targetType),

            RelationshipTypes.Connector =>
                ConnectableElements.Contains(sourceType) && ConnectableElements.Contains(targetType),

            RelationshipTypes.CommunicationPath =>
                DeploymentNodes.Contains(sourceType) && DeploymentNodes.Contains(targetType),

            RelationshipTypes.Deployment =>
                DeployedArtifacts.Contains(sourceType) && DeploymentTargets.Contains(targetType),

            RelationshipTypes.Manifestation =>
                (sourceType == ElementTypes.UmlArtifact || sourceType == ElementTypes.UmlDeploymentSpecification) &&
                IsNamedElement(targetType),

            // Package & Profile
            RelationshipTypes.PackageImport =>
                (Packages.Contains(sourceType) || Classifiers.Contains(sourceType)) && Packages.Contains(targetType),

            RelationshipTypes.PackageMerge =>
                Packages.Contains(sourceType) && Packages.Contains(targetType),

            RelationshipTypes.ProfileApplication =>
                (sourceType == ElementTypes.UmlPackage || sourceType == ElementTypes.UmlModel) &&
                targetType == ElementTypes.UmlProfile,

            RelationshipTypes.Extension =>
                sourceType == ElementTypes.UmlStereotype &&
                (targetType == ElementTypes.UmlMetaclass || targetType == ElementTypes.UmlClass),

            // Use Case
            RelationshipTypes.Include or RelationshipTypes.Extend =>
                sourceType == ElementTypes.UmlUseCase && targetType == ElementTypes.UmlUseCase,

            // Activity (also supports Interaction Overview with InteractionUse/Interaction)
            RelationshipTypes.ControlFlow =>
                ActivityNodes.Contains(sourceType) &&
                ActivityNodes.Contains(targetType) &&
                !ActivityControlOnlyTargets.Contains(sourceType) &&
                targetType != ElementTypes.UmlInitialNode,

            RelationshipTypes.ObjectFlow =>
                ActivityNodes.Contains(sourceType) &&
                ActivityNodes.Contains(targetType) &&
                !ActivityControlOnlyTargets.Contains(sourceType) &&
                targetType != ElementTypes.UmlInitialNode &&
                (sourceType == ElementTypes.UmlObjectNode ||
                 targetType == ElementTypes.UmlObjectNode ||
                 sourceType == ElementTypes.UmlAction ||
                 targetType == ElementTypes.UmlAction ||
                 sourceType == ElementTypes.UmlActivity ||
                 targetType == ElementTypes.UmlActivity),

            // State Machine & Timing
            RelationshipTypes.Transition =>
                Vertices.Contains(sourceType) &&
                Vertices.Contains(targetType) &&
                sourceType != ElementTypes.UmlFinalState &&
                targetType != ElementTypes.UmlInitialPseudostate,

            // Interaction / Sequence / Communication
            RelationshipTypes.SyncMessage or RelationshipTypes.AsyncMessage or RelationshipTypes.ReplyMessage
                or RelationshipTypes.CreateMessage or RelationshipTypes.DestroyMessage =>
                InteractionParticipants.Contains(sourceType) && InteractionParticipants.Contains(targetType),

            // Common / Annotation
            RelationshipTypes.Anchor =>
                Annotations.Contains(sourceType) || Annotations.Contains(targetType),

            // ArchiMate-only relationships are not permitted between two UML elements
            _ => false
        };
    }

    public static IReadOnlyList<string> GetAllowedRelationships(string sourceType, string targetType)
    {
        if (!IsUmlElement(sourceType) || !IsUmlElement(targetType))
        {
            return Array.Empty<string>();
        }

        var allowed = new List<string>();
        foreach (var relType in OrderedUmlRelationships)
        {
            if (IsRelationshipAllowed(sourceType, targetType, relType))
            {
                allowed.Add(relType);
            }
        }
        return allowed;
    }
}
