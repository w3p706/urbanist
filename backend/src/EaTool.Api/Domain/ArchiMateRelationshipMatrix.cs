// Generated from ArchiMate 3.2 relationship rules (Archi relationships.xml, MIT License).
// Source: ArchiMate 3.2 Specification Appendix B (Normative Relationship Tables).
namespace EaTool.Api.Domain;

public static class ArchiMateRelationshipMatrix
{
    private const string Prefix = "ArchiMate_";

    private static readonly string[] Concepts =
    [
        "ApplicationCollaboration",
        "ApplicationComponent",
        "ApplicationEvent",
        "ApplicationFunction",
        "ApplicationInteraction",
        "ApplicationInterface",
        "ApplicationProcess",
        "ApplicationService",
        "Artifact",
        "Assessment",
        "BusinessActor",
        "BusinessCollaboration",
        "BusinessEvent",
        "BusinessFunction",
        "BusinessInteraction",
        "BusinessInterface",
        "BusinessObject",
        "BusinessProcess",
        "BusinessRole",
        "BusinessService",
        "Capability",
        "CommunicationNetwork",
        "Constraint",
        "Contract",
        "CourseOfAction",
        "DataObject",
        "Deliverable",
        "Device",
        "DistributionNetwork",
        "Driver",
        "Equipment",
        "Facility",
        "Gap",
        "Goal",
        "Grouping",
        "ImplementationEvent",
        "Location",
        "Material",
        "Meaning",
        "Node",
        "Outcome",
        "Path",
        "Plateau",
        "Principle",
        "Product",
        "Representation",
        "Requirement",
        "Resource",
        "Stakeholder",
        "SystemSoftware",
        "TechnologyCollaboration",
        "TechnologyEvent",
        "TechnologyFunction",
        "TechnologyInteraction",
        "TechnologyInterface",
        "TechnologyProcess",
        "TechnologyService",
        "Value",
        "ValueStream",
        "WorkPackage",
        "Junction",
    ];

    private static readonly Dictionary<string, int> ConceptIndex = BuildConceptIndex();

    private static Dictionary<string, int> BuildConceptIndex()
    {
        var map = new Dictionary<string, int>(Concepts.Length, StringComparer.Ordinal);
        for (var i = 0; i < Concepts.Length; i++)
        {
            map[Concepts[i]] = i;
        }
        return map;
    }

    // Compact 60x60 matrix; codes: a=Access, c=Composition, f=Flow, g=Aggregation, i=Assignment,
    // n=Influence, o=Association, r=Realization, s=Specialization, t=Triggering, v=Serving
    private static readonly string[][] Matrix =
    [
        ["cfgostv","fgortv","fiortv","fiortv","fiortv","cfgortv","fiortv","fiortv","ao","no","fotv","fotv","fortv","fortv","fortv","fortv","ao","fortv","fotv","fortv","or","fotv","nor","ao","or","ao","o","fotv","fotv","no","fotv","fotv","o","nor","acfginorstv","o","fotv","ao","no","fotv","nor","fotv","o","nor","fotv","ao","nor","or","no","fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","no","or","o","acfginorstv"], // ApplicationCollaboration
        ["fotv","cfgorstv","fiortv","fiortv","fiortv","cfgortv","fiortv","fiortv","ao","no","fotv","fotv","fortv","fortv","fortv","fortv","ao","fortv","fotv","fortv","or","fotv","nor","ao","or","ao","o","fotv","fotv","no","fotv","fotv","o","nor","acfginorstv","o","fotv","ao","no","fotv","nor","fotv","o","nor","fotv","ao","nor","or","no","fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","no","or","o","acfginorstv"], // ApplicationComponent
        ["fotv","fotv","cfgostv","fotv","fotv","fotv","fotv","fotv","ao","no","fotv","fotv","fortv","fotv","fotv","fotv","ao","fotv","fotv","fotv","o","fotv","nor","ao","o","ao","o","fotv","fotv","no","fotv","fotv","o","nor","acfgnorstv","o","fotv","ao","no","fotv","nor","fotv","o","nor","fotv","ao","nor","o","no","fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","no","o","o","acfginorstv"], // ApplicationEvent
        ["fotv","fotv","fotv","cfgostv","cfgotv","fotv","cfgotv","fortv","ao","no","fotv","fotv","fotv","fortv","fortv","fotv","ao","fortv","fotv","fortv","or","fotv","nor","ao","or","ao","o","fotv","fotv","no","fotv","fotv","o","nor","acfgnorstv","o","fotv","ao","no","fotv","nor","fotv","o","nor","fotv","ao","nor","o","no","fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","no","or","o","acfginorstv"], // ApplicationFunction
        ["fotv","fotv","fotv","cfgotv","cfgostv","fotv","cfgotv","fortv","ao","no","fotv","fotv","fotv","fortv","fortv","fotv","ao","fortv","fotv","fortv","or","fotv","nor","ao","or","ao","o","fotv","fotv","no","fotv","fotv","o","nor","acfgnorstv","o","fotv","ao","no","fotv","nor","fotv","o","nor","fotv","ao","nor","o","no","fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","no","or","o","acfginorstv"], // ApplicationInteraction
        ["fotv","fotv","fotv","fotv","fotv","cfgostv","fotv","fiotv","ao","no","fotv","fotv","fotv","fotv","fotv","fortv","ao","fotv","fotv","fortv","or","fotv","nor","ao","or","ao","o","fotv","fotv","no","fotv","fotv","o","nor","acfginorstv","o","fotv","ao","no","fotv","nor","fotv","o","nor","fotv","ao","nor","or","no","fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","no","or","o","acfginorstv"], // ApplicationInterface
        ["fotv","fotv","fotv","cfgotv","cfgotv","fotv","cfgostv","fortv","ao","no","fotv","fotv","fotv","fortv","fortv","fotv","ao","fortv","fotv","fortv","or","fotv","nor","ao","or","ao","o","fotv","fotv","no","fotv","fotv","o","nor","acfgnorstv","o","fotv","ao","no","fotv","nor","fotv","o","nor","fotv","ao","nor","o","no","fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","no","or","o","acfginorstv"], // ApplicationProcess
        ["fotv","fotv","fotv","fotv","fotv","fotv","fotv","cfgostv","ao","no","fotv","fotv","fotv","fotv","fotv","fotv","ao","fotv","fotv","fortv","or","fotv","nor","ao","or","ao","o","fotv","fotv","no","fotv","fotv","o","nor","acfgnorstv","o","fotv","ao","no","fotv","nor","fotv","o","nor","fotv","ao","nor","o","no","fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","no","or","o","acfginorstv"], // ApplicationService
        ["or","or","or","or","or","or","or","or","cgors","no","o","o","or","or","or","or","or","or","o","or","or","o","nor","or","or","or","o","o","o","no","o","o","o","nor","cgnors","o","o","o","no","o","nor","o","o","nor","o","o","nor","or","no","or","o","or","or","or","or","or","or","no","or","o","acfginorstv"], // Artifact
        ["o","o","o","o","o","o","o","o","o","cgnos","o","o","o","o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","no","o","o","o","no","cgnos","o","o","o","no","o","no","o","o","no","o","o","no","o","no","o","o","o","o","o","o","o","o","no","o","o","acfginorstv"], // Assessment
        ["fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","ao","no","cfgostv","fotv","fiotv","fiotv","fiotv","cfgiotv","ao","fiotv","fiotv","fiortv","or","fotv","nor","ao","or","ao","o","fotv","fotv","no","fotv","fotv","o","nor","acfginorstv","io","fotv","ao","no","fotv","nor","fotv","o","nor","fotv","ao","nor","or","ino","fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","no","or","io","acfginorstv"], // BusinessActor
        ["fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","ao","no","fgotv","cfgostv","fiotv","fiotv","fiotv","cfgiotv","ao","fiotv","fgiotv","fiortv","or","fotv","nor","ao","or","ao","o","fotv","fotv","no","fotv","fotv","o","nor","acfginorstv","io","fotv","ao","no","fotv","nor","fotv","o","nor","fotv","ao","nor","or","ino","fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","no","or","io","acfginorstv"], // BusinessCollaboration
        ["fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","ao","no","fotv","fotv","cfgostv","fotv","fotv","fotv","ao","fotv","fotv","fotv","o","fotv","nor","ao","o","ao","o","fotv","fotv","no","fotv","fotv","o","nor","acfgnorstv","o","fotv","ao","no","fotv","nor","fotv","o","nor","fotv","ao","nor","o","no","fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","no","o","o","acfginorstv"], // BusinessEvent
        ["fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","ao","no","fotv","fotv","fotv","cfgostv","cfgotv","fotv","ao","cfgotv","fotv","fortv","or","fotv","nor","ao","or","ao","o","fotv","fotv","no","fotv","fotv","o","nor","acfgnorstv","o","fotv","ao","no","fotv","nor","fotv","o","nor","fotv","ao","nor","o","no","fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","no","or","o","acfginorstv"], // BusinessFunction
        ["fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","ao","no","fotv","fotv","fotv","cfgotv","cfgostv","fotv","ao","cfgotv","fotv","fortv","or","fotv","nor","ao","or","ao","o","fotv","fotv","no","fotv","fotv","o","nor","acfgnorstv","o","fotv","ao","no","fotv","nor","fotv","o","nor","fotv","ao","nor","o","no","fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","no","or","o","acfginorstv"], // BusinessInteraction
        ["fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","ao","no","fotv","fotv","fotv","fotv","fotv","cfgostv","ao","fotv","fotv","fiotv","or","fotv","nor","ao","or","ao","o","fotv","fotv","no","fotv","fotv","o","nor","acfginorstv","o","fotv","ao","no","fotv","nor","fotv","o","nor","fotv","ao","nor","or","no","fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","no","or","o","acfginorstv"], // BusinessInterface
        ["o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","cgos","o","o","o","or","o","nor","cgos","or","o","o","o","o","no","o","o","o","nor","cgnors","o","o","o","no","o","nor","o","o","nor","o","o","nor","or","no","o","o","o","o","o","o","o","o","no","or","o","acfginorstv"], // BusinessObject
        ["fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","ao","no","fotv","fotv","fotv","cfgotv","cfgotv","fotv","ao","cfgostv","fotv","fortv","or","fotv","nor","ao","or","ao","o","fotv","fotv","no","fotv","fotv","o","nor","acfgnorstv","o","fotv","ao","no","fotv","nor","fotv","o","nor","fotv","ao","nor","o","no","fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","no","or","o","acfginorstv"], // BusinessProcess
        ["fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","ao","no","fotv","fotv","fiotv","fiotv","fiotv","cfgotv","ao","fiotv","cfgostv","fiortv","or","fotv","nor","ao","or","ao","o","fotv","fotv","no","fotv","fotv","o","nor","acfginorstv","io","fotv","ao","no","fotv","nor","fotv","o","nor","fotv","ao","nor","or","ino","fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","no","or","io","acfginorstv"], // BusinessRole
        ["fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","ao","no","fotv","fotv","fotv","fotv","fotv","fotv","ao","fotv","fotv","cfgostv","or","fotv","nor","ao","or","ao","o","fotv","fotv","no","fotv","fotv","o","nor","acfgnorstv","o","fotv","ao","no","fotv","nor","fotv","o","nor","fotv","ao","nor","o","no","fotv","fotv","fotv","fotv","fotv","fotv","fotv","fotv","no","or","o","acfginorstv"], // BusinessService
        ["o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","o","o","o","o","cfgostv","o","nor","o","fortv","o","o","o","o","no","o","o","o","nor","cfgnorstv","o","o","o","no","o","nor","o","o","nor","o","o","nor","fotv","no","o","o","o","o","o","o","o","o","no","fotv","o","acfginorstv"], // Capability
        ["fortv","fortv","fortv","fortv","fortv","fortv","fortv","fortv","aio","no","fortv","fortv","fortv","fortv","fortv","fortv","ao","fortv","fortv","fortv","or","cfgostv","nor","ao","or","ao","o","fgortv","fotv","no","fortv","fortv","o","nor","acfginorstv","o","fotv","ao","no","fortv","nor","fortv","o","nor","fotv","ao","nor","or","nor","fgiortv","fortv","fiortv","fiortv","fiortv","fgiortv","fiortv","fiortv","no","or","o","acfginorstv"], // CommunicationNetwork
        ["o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","o","o","o","o","o","o","cgnos","o","o","o","o","o","o","no","o","o","o","nor","cgnors","o","o","o","no","o","nor","o","o","nor","o","o","cgnos","o","no","o","o","o","o","o","o","o","o","no","o","o","acfginorstv"], // Constraint
        ["o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","cgos","o","o","o","or","o","nor","cgos","or","o","o","o","o","no","o","o","o","nor","cgnors","o","o","o","no","o","nor","o","o","nor","o","o","nor","or","no","o","o","o","o","o","o","o","o","no","or","o","acfginorstv"], // Contract
        ["o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","o","o","o","o","fotv","o","nor","o","cfgostv","o","o","o","o","no","o","o","o","nor","cfgnorstv","o","o","o","no","o","nor","o","o","nor","o","o","nor","fotv","no","o","o","o","o","o","o","o","o","no","fotv","o","acfginorstv"], // CourseOfAction
        ["o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","or","o","o","o","or","o","nor","or","or","cgos","o","o","o","no","o","o","o","nor","cgnors","o","o","o","no","o","nor","o","o","nor","o","o","nor","or","no","o","o","o","o","o","o","o","o","no","or","o","acfginorstv"], // DataObject
        ["or","or","or","or","or","or","or","or","or","no","or","or","or","or","or","or","or","or","or","or","or","or","nor","or","or","or","cgos","or","or","no","or","or","o","nor","cgnors","o","or","or","no","or","nor","or","or","nor","or","or","nor","or","nor","or","or","or","or","or","or","or","or","no","or","o","acfginorstv"], // Deliverable
        ["fortv","fortv","fortv","fortv","fortv","fortv","fortv","fortv","aio","no","fotv","fotv","fortv","fortv","fortv","fortv","ao","fortv","fotv","fortv","or","fotv","nor","ao","or","ao","o","cfgostv","fotv","no","fotv","fotv","o","nor","acfginorstv","o","fotv","ao","no","fotv","nor","fotv","o","nor","fotv","ao","nor","or","no","cfgiortv","fotv","fiortv","fiortv","fiortv","cfgiortv","fiortv","fiortv","no","or","o","acfginorstv"], // Device
        ["fortv","fortv","fortv","fortv","fortv","fortv","fortv","fortv","aio","no","fiortv","fiortv","fiortv","fiortv","fiortv","fiortv","ao","fiortv","fiortv","fiortv","or","fotv","nor","ao","or","ao","o","fgiortv","cfgostv","no","fgiortv","fgiortv","o","nor","acfginorstv","io","fotv","aio","no","fgiortv","nor","fortv","o","nor","fotv","ao","nor","or","inor","fgiortv","fortv","fiortv","fiortv","fiortv","fgiortv","fiortv","fiortv","no","or","io","acfginorstv"], // DistributionNetwork
        ["o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","cgnos","o","o","o","no","cgnos","o","o","o","no","o","no","o","o","no","o","o","no","o","no","o","o","o","o","o","o","o","o","no","o","o","acfginorstv"], // Driver
        ["fortv","fortv","fortv","fortv","fortv","fortv","fortv","fortv","aio","no","fotv","fotv","fortv","fortv","fortv","fortv","ao","fortv","fotv","fortv","or","fotv","nor","ao","or","ao","o","cfgortv","fotv","no","cfgorstv","fotv","o","nor","acfginorstv","o","fotv","aio","no","fotv","nor","fotv","o","nor","fotv","ao","nor","or","no","cfgiortv","fotv","fiortv","fiortv","fiortv","cfgiortv","fiortv","fiortv","no","or","o","acfginorstv"], // Equipment
        ["fortv","fortv","fortv","fortv","fortv","fortv","fortv","fortv","aio","no","fiotv","fiotv","fiortv","fiortv","fiortv","fiortv","ao","fiortv","fiotv","fiortv","or","fotv","nor","ao","or","ao","o","cfgiortv","fotv","no","cfgiortv","cfgiostv","o","nor","acfginorstv","io","fotv","aio","no","cfgiotv","nor","fotv","o","nor","fotv","ao","nor","or","ino","cfgiortv","fotv","fiortv","fiortv","fiortv","cfgiortv","fiortv","fiortv","no","or","io","acfginorstv"], // Facility
        ["o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","cgos","o","cgos","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","o","acfginorstv"], // Gap
        ["o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","no","o","o","o","cgnos","cgnos","o","o","o","no","o","no","o","o","no","o","o","no","o","no","o","o","o","o","o","o","o","o","no","o","o","acfginorstv"], // Goal
        ["cfgorstv","cfgorstv","cfgiorstv","cfgiorstv","cfgiorstv","cfgorstv","cfgiorstv","cfgiorstv","acgiors","cgnos","cfgiorstv","cfgiorstv","cfgiorstv","cfgiorstv","cfgiorstv","cfgiorstv","acgors","cfgiorstv","cfgiorstv","cfgiorstv","cfgiorstv","cfgorstv","cgnors","acgors","cfgorstv","acgors","acgors","cfgiorstv","cfgorstv","cgnos","cfgiorstv","cfgiorstv","cgos","cgnors","acfginorstv","cfgiost","cfgorstv","acgiors","cgnos","cfgiorstv","cgnors","cfgorstv","cfgorst","cgnors","cfgorstv","acgors","cgnors","cfgorstv","cginors","cfgiorstv","cfgorstv","cfgiorstv","cfgiorstv","cfgiorstv","cfgiorstv","cfgiorstv","cfgiorstv","cgnos","cfgiorstv","cfgiost","acfginorstv"], // Grouping
        ["o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","o","o","o","o","o","o","no","o","o","o","ao","o","o","no","o","o","o","no","acfgnost","cfgost","o","o","no","o","no","o","fot","no","o","o","no","o","no","o","o","o","o","o","o","o","o","no","o","fot","acfginorstv"], // ImplementationEvent
        ["cfgortv","cfgortv","cfgiortv","cfgiortv","cfgiortv","cfgortv","cfgiortv","cfgiortv","acgio","cgno","cfgiortv","cfgiortv","cfgiortv","cfgiortv","cfgiortv","cfgiortv","acgo","cfgiortv","cfgiortv","cfgiortv","cgor","cfgotv","cgnor","acgo","cgor","acgo","cgo","cfgiortv","cfgotv","cgno","cfgiortv","cfgiortv","cgo","cgnor","acfginorstv","cgio","cfgostv","acgio","cgno","cfgiortv","cgnor","cfgortv","cgo","cgnor","cfgotv","acgo","cgnor","cgor","cginor","cfgiortv","cfgortv","cfgiortv","cfgiortv","cfgiortv","cfgiortv","cfgiortv","cfgiortv","cgno","cgor","cgio","acfginorstv"], // Location
        ["or","or","or","or","or","or","or","or","or","no","o","o","or","or","or","or","or","or","o","or","or","o","nor","or","or","or","o","or","o","no","or","o","o","nor","cgnors","o","o","cgors","no","o","nor","o","o","nor","o","o","nor","or","no","or","o","or","or","or","or","or","or","no","or","o","acfginorstv"], // Material
        ["o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","no","o","o","o","no","cgnos","o","o","o","cgnos","o","no","o","o","no","o","o","no","o","no","o","o","o","o","o","o","o","o","no","o","o","acfginorstv"], // Meaning
        ["fortv","fortv","fortv","fortv","fortv","fortv","fortv","fortv","aio","no","fiotv","fiotv","fiortv","fiortv","fiortv","fiortv","ao","fiortv","fiotv","fiortv","or","fotv","nor","ao","or","ao","o","cfgiortv","fotv","no","cfgiortv","cfgiotv","o","nor","acfginorstv","io","fotv","aio","no","cfgiostv","nor","fotv","o","nor","fotv","ao","nor","or","ino","cfgiortv","fotv","fiortv","fiortv","fiortv","cfgiortv","fiortv","fiortv","no","or","io","acfginorstv"], // Node
        ["o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","no","o","o","o","nor","cgnors","o","o","o","no","o","cgnos","o","o","no","o","o","no","o","no","o","o","o","o","o","o","o","o","no","o","o","acfginorstv"], // Outcome
        ["fortv","fortv","fortv","fortv","fortv","fortv","fortv","fortv","aio","no","fiotv","fiotv","fiortv","fiortv","fiortv","fiortv","ao","fiortv","fiotv","fiortv","or","fotv","nor","ao","or","ao","o","fgiortv","fotv","no","fgiortv","fgiotv","o","nor","acfginorstv","io","fotv","aio","no","fgiotv","nor","cfgostv","o","nor","fotv","ao","nor","or","ino","fgiortv","fgotv","fiortv","fiortv","fiortv","fgiortv","fiortv","fiortv","no","or","io","acfginorstv"], // Path
        ["cgor","cgor","cgor","cgor","cgor","cgor","cgor","cgor","cgor","no","cgor","cgor","cgor","cgor","cgor","cgor","cgor","cgor","cgor","cgor","cgor","cgor","cgnor","cgor","cgor","cgor","ao","cgor","cgor","no","cgor","cgor","o","cgnor","acfginorst","fot","cgor","cgor","no","cgor","cgnor","cgor","cfgost","nor","cgor","cgor","cgnor","cgor","inor","cgor","cgor","cgor","cgor","cgor","cgor","cgor","cgor","no","cgor","fot","acfginorstv"], // Plateau
        ["o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","no","o","o","o","nor","cgnors","o","o","o","no","o","nor","o","o","cgnos","o","o","no","o","no","o","o","o","o","o","o","o","o","no","o","o","acfginorstv"], // Principle
        ["fortv","fortv","fortv","fortv","fortv","fortv","fortv","cfgortv","acgo","no","fotv","fotv","fortv","fortv","fortv","fortv","acgo","fortv","fotv","cfgortv","or","fotv","nor","acgo","or","acgo","o","fortv","fotv","no","fortv","fotv","o","nor","acfgnorstv","o","fotv","acgo","no","fotv","nor","fotv","o","nor","cfgostv","acgo","nor","or","no","fortv","fotv","fortv","fortv","fortv","fortv","fortv","cfgortv","no","or","o","acfginorstv"], // Product
        ["o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","or","o","o","o","or","o","nor","or","or","o","o","o","o","no","o","o","o","nor","cgnors","o","o","o","no","o","nor","o","o","nor","o","cgos","nor","or","no","o","o","o","o","o","o","o","o","no","or","o","acfginorstv"], // Representation
        ["o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","o","o","o","o","o","o","cgnos","o","o","o","o","o","o","no","o","o","o","nor","cgnors","o","o","o","no","o","nor","o","o","nor","o","o","cgnos","o","no","o","o","o","o","o","o","o","o","no","o","o","acfginorstv"], // Requirement
        ["o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","o","o","o","o","fiotv","o","nor","o","fortv","o","o","o","o","no","o","o","o","nor","cfginorstv","o","o","o","no","o","nor","o","o","nor","o","o","nor","cfgostv","no","o","o","o","o","o","o","o","o","no","fiotv","o","acfginorstv"], // Resource
        ["o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","no","o","o","o","no","cgnos","o","o","o","no","o","no","o","o","no","o","o","no","o","cgnos","o","o","o","o","o","o","o","o","no","o","o","acfginorstv"], // Stakeholder
        ["fortv","fortv","fortv","fortv","fortv","fortv","fortv","fortv","aio","no","fotv","fotv","fortv","fortv","fortv","fortv","ao","fortv","fotv","fortv","or","fotv","nor","ao","or","ao","o","fotv","fotv","no","fotv","fotv","o","nor","acfginorstv","o","fotv","ao","no","fotv","nor","fotv","o","nor","fotv","ao","nor","or","no","cfgiorstv","fotv","fiortv","fiortv","fiortv","cfgiortv","fiortv","fiortv","no","or","o","acfginorstv"], // SystemSoftware
        ["fortv","fortv","fortv","fortv","fortv","fortv","fortv","fortv","aio","no","fiotv","fiotv","fiortv","fiortv","fiortv","fiortv","ao","fiortv","fiotv","fiortv","or","fotv","nor","ao","or","ao","o","fgiortv","fotv","no","fgiortv","fgiotv","o","nor","acfginorstv","io","fotv","aio","no","fgiotv","nor","fotv","o","nor","fotv","ao","nor","or","ino","fgiortv","cfgostv","fiortv","fiortv","fiortv","cfgiortv","fiortv","fiortv","no","or","io","acfginorstv"], // TechnologyCollaboration
        ["fotv","fotv","fortv","fotv","fotv","fotv","fotv","fotv","ao","no","fotv","fotv","fortv","fotv","fotv","fotv","ao","fotv","fotv","fotv","o","fotv","nor","ao","o","ao","o","fotv","fotv","no","fotv","fotv","o","nor","acfgnorstv","o","fotv","ao","no","fotv","nor","fotv","o","nor","fotv","ao","nor","o","no","fotv","fotv","cfgostv","fotv","fotv","fotv","fotv","fotv","no","o","o","acfginorstv"], // TechnologyEvent
        ["fotv","fotv","fotv","fortv","fortv","fotv","fortv","fortv","ao","no","fotv","fotv","fotv","fortv","fortv","fotv","ao","fortv","fotv","fortv","or","fotv","nor","ao","or","ao","o","fotv","fotv","no","fotv","fotv","o","nor","acfgnorstv","o","fotv","ao","no","fotv","nor","fotv","o","nor","fotv","ao","nor","o","no","fotv","fotv","fotv","cfgostv","cfgotv","fotv","cfgotv","fortv","no","or","o","acfginorstv"], // TechnologyFunction
        ["fotv","fotv","fotv","fortv","fortv","fotv","fortv","fortv","ao","no","fotv","fotv","fotv","fortv","fortv","fotv","ao","fortv","fotv","fortv","or","fotv","nor","ao","or","ao","o","fotv","fotv","no","fotv","fotv","o","nor","acfgnorstv","o","fotv","ao","no","fotv","nor","fotv","o","nor","fotv","ao","nor","o","no","fotv","fotv","fotv","cfgotv","cfgostv","fotv","cfgotv","fortv","no","or","o","acfginorstv"], // TechnologyInteraction
        ["fotv","fotv","fotv","fotv","fotv","fortv","fotv","fortv","ao","no","fotv","fotv","fotv","fotv","fotv","fortv","ao","fotv","fotv","fortv","or","fotv","nor","ao","or","ao","o","fotv","fotv","no","fotv","fotv","o","nor","acfginorstv","o","fotv","ao","no","fotv","nor","fotv","o","nor","fotv","ao","nor","or","no","fotv","fotv","fotv","fotv","fotv","cfgostv","fotv","fiotv","no","or","o","acfginorstv"], // TechnologyInterface
        ["fotv","fotv","fotv","fortv","fortv","fotv","fortv","fortv","ao","no","fotv","fotv","fotv","fortv","fortv","fotv","ao","fortv","fotv","fortv","or","fotv","nor","ao","or","ao","o","fotv","fotv","no","fotv","fotv","o","nor","acfgnorstv","o","fotv","ao","no","fotv","nor","fotv","o","nor","fotv","ao","nor","o","no","fotv","fotv","fotv","cfgotv","cfgotv","fotv","cfgostv","fortv","no","or","o","acfginorstv"], // TechnologyProcess
        ["fotv","fotv","fotv","fotv","fotv","fotv","fotv","fortv","ao","no","fotv","fotv","fotv","fotv","fotv","fotv","ao","fotv","fotv","fortv","or","fotv","nor","ao","or","ao","o","fotv","fotv","no","fotv","fotv","o","nor","acfgnorstv","o","fotv","ao","no","fotv","nor","fotv","o","nor","fotv","ao","nor","o","no","fotv","fotv","fotv","fotv","fotv","fotv","fotv","cfgostv","no","or","o","acfginorstv"], // TechnologyService
        ["o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","no","o","o","o","no","cgnos","o","o","o","no","o","no","o","o","no","o","o","no","o","no","o","o","o","o","o","o","o","o","cgnos","o","o","acfginorstv"], // Value
        ["o","o","o","o","o","o","o","o","o","no","o","o","o","o","o","o","o","o","o","o","fotv","o","nor","o","fortv","o","o","o","o","no","o","o","o","nor","cfgnorstv","o","o","o","no","o","nor","o","o","nor","o","o","nor","fotv","no","o","o","o","o","o","o","o","o","no","cfgostv","o","acfginorstv"], // ValueStream
        ["or","or","or","or","or","or","or","or","or","no","or","or","or","or","or","or","or","or","or","or","or","or","nor","or","or","or","aor","or","or","no","or","or","o","nor","acfgnorst","fot","or","or","no","or","nor","or","fort","nor","or","or","nor","or","nor","or","or","or","or","or","or","or","or","no","or","cfgost","acfginorstv"], // WorkPackage
        ["fortv","fortv","fiortv","fiortv","fiortv","fortv","fiortv","fiortv","aior","no","fiortv","fiortv","fiortv","fiortv","fiortv","fiortv","aor","fiortv","fiortv","fiortv","fiortv","fortv","nor","aor","fortv","aor","aor","fiortv","fortv","no","fiortv","fiortv","o","nor","afinortv","fiot","fortv","aior","no","fiortv","nor","fortv","fort","nor","fortv","aor","nor","fortv","inor","fiortv","fortv","fiortv","fiortv","fiortv","fiortv","fiortv","fiortv","no","fiortv","fiot","acfginorstv"], // Junction
    ];

    private static readonly (char Code, string RelationshipType)[] CodeOrder =
    [
        ('c', RelationshipTypes.Composition),
        ('g', RelationshipTypes.Aggregation),
        ('i', RelationshipTypes.Assignment),
        ('r', RelationshipTypes.Realization),
        ('v', RelationshipTypes.Serving),
        ('a', RelationshipTypes.Access),
        ('n', RelationshipTypes.Influence),
        ('t', RelationshipTypes.Triggering),
        ('f', RelationshipTypes.Flow),
        ('s', RelationshipTypes.Specialization),
        ('o', RelationshipTypes.Association),
    ];

    public static bool IsArchiMateElement(string? elementType) =>
        elementType is not null && elementType.StartsWith(Prefix, StringComparison.Ordinal);

    private static bool TryGetCodes(string sourceElementType, string targetElementType, out string codes)
    {
        codes = string.Empty;
        if (!IsArchiMateElement(sourceElementType) || !IsArchiMateElement(targetElementType))
        {
            return false;
        }

        var srcConcept = ElementTypes.IsJunction(sourceElementType) ? "Junction" : sourceElementType[Prefix.Length..];
        var tgtConcept = ElementTypes.IsJunction(targetElementType) ? "Junction" : targetElementType[Prefix.Length..];
        if (!ConceptIndex.TryGetValue(srcConcept, out var srcIdx) ||
            !ConceptIndex.TryGetValue(tgtConcept, out var tgtIdx))
        {
            return false;
        }

        codes = Matrix[srcIdx][tgtIdx];
        return true;
    }

    public static bool IsArchiMateRelationshipType(string relationshipType) =>
        ToCode(relationshipType).HasValue;

    private static char? ToCode(string relationshipType) => relationshipType switch
    {
        RelationshipTypes.Access => 'a',
        RelationshipTypes.Composition => 'c',
        RelationshipTypes.Flow => 'f',
        RelationshipTypes.Aggregation => 'g',
        RelationshipTypes.Assignment => 'i',
        RelationshipTypes.Influence => 'n',
        RelationshipTypes.Association => 'o',
        RelationshipTypes.Realization => 'r',
        RelationshipTypes.Specialization => 's',
        RelationshipTypes.Triggering => 't',
        RelationshipTypes.Serving => 'v',
        _ => null
    };

    public static IReadOnlyList<string> GetAllowedRelationships(string sourceElementType, string targetElementType)
    {
        if ((ElementTypes.IsJunction(sourceElementType) || ElementTypes.IsJunction(targetElementType)) &&
            (!IsArchiMateElement(sourceElementType) || !IsArchiMateElement(targetElementType)))
        {
            return [];
        }

        if (IsArchiMateElement(sourceElementType) && IsArchiMateElement(targetElementType))
        {
            if (!TryGetCodes(sourceElementType, targetElementType, out var codes))
            {
                return Array.Empty<string>();
            }

            var allowed = new List<string>(codes.Length);
            foreach (var (code, relType) in CodeOrder)
            {
                if (codes.Contains(code) && AllowsJunctionHop(sourceElementType, targetElementType, relType))
                {
                    allowed.Add(relType);
                }
            }
            return allowed;
        }

        if (UmlRelationshipMatrix.IsUmlElement(sourceElementType) && UmlRelationshipMatrix.IsUmlElement(targetElementType))
        {
            return UmlRelationshipMatrix.GetAllowedRelationships(sourceElementType, targetElementType);
        }

        if (BpmnRelationshipMatrix.IsBpmnElement(sourceElementType) && BpmnRelationshipMatrix.IsBpmnElement(targetElementType))
        {
            return BpmnRelationshipMatrix.GetAllowedRelationships(sourceElementType, targetElementType);
        }

        // Cross-notation (ArchiMate <-> UML <-> BPMN) remains flexible
        return RelationshipTypes.Allowed.ToList();
    }

    public static bool IsRelationshipAllowed(string sourceElementType, string targetElementType, string relationshipType)
    {
        if (!RelationshipTypes.IsValid(relationshipType))
        {
            return false;
        }

        if (IsArchiMateElement(sourceElementType) && IsArchiMateElement(targetElementType))
        {
            var code = ToCode(relationshipType);
            if (!code.HasValue)
            {
                return false;
            }

            return TryGetCodes(sourceElementType, targetElementType, out var codes) && codes.Contains(code.Value)
                && AllowsJunctionHop(sourceElementType, targetElementType, relationshipType);
        }

        if (UmlRelationshipMatrix.IsUmlElement(sourceElementType) && UmlRelationshipMatrix.IsUmlElement(targetElementType))
        {
            return UmlRelationshipMatrix.IsRelationshipAllowed(sourceElementType, targetElementType, relationshipType);
        }

        if (BpmnRelationshipMatrix.IsBpmnElement(sourceElementType) && BpmnRelationshipMatrix.IsBpmnElement(targetElementType))
        {
            return BpmnRelationshipMatrix.IsRelationshipAllowed(sourceElementType, targetElementType, relationshipType);
        }

        // Cross-notation (ArchiMate <-> UML <-> BPMN) remains flexible
        return !ElementTypes.IsJunction(sourceElementType) && !ElementTypes.IsJunction(targetElementType);
    }

    private static bool AllowsJunctionHop(string sourceType, string targetType, string relationshipType) =>
        (!ElementTypes.IsJunction(sourceType) && !ElementTypes.IsJunction(targetType)) ||
        ArchiMateJunctionRules.IsContainment(sourceType, targetType, relationshipType) ||
        ArchiMateJunctionRules.ChainRelationshipTypes.Contains(relationshipType);

    public static bool ValidateRelationship(
        string sourceElementType,
        string targetElementType,
        string relationshipType,
        string? accessType,
        string? influenceModifier,
        bool? isDirected,
        out string? error,
        out IReadOnlyList<string>? allowedTypes,
        string? sourceMultiplicity = null,
        string? targetMultiplicity = null,
        string? sourceRole = null,
        string? targetRole = null,
        string? stereotype = null,
        bool? isDefaultFlow = null,
        string? conditionExpression = null,
        string? crudFlags = null,
        bool? isSystemOfRecord = null)
    {
        error = null;
        allowedTypes = null;

        if (!RelationshipTypes.IsValid(relationshipType))
        {
            error = $"Invalid relationshipType '{relationshipType}'. Allowed values: {string.Join(", ", RelationshipTypes.Allowed)}.";
            return false;
        }

        if (!IsRelationshipAllowed(sourceElementType, targetElementType, relationshipType))
        {
            allowedTypes = GetAllowedRelationships(sourceElementType, targetElementType);
            var isUmlPair = UmlRelationshipMatrix.IsUmlElement(sourceElementType) && UmlRelationshipMatrix.IsUmlElement(targetElementType);
            var isBpmnPair = BpmnRelationshipMatrix.IsBpmnElement(sourceElementType) && BpmnRelationshipMatrix.IsBpmnElement(targetElementType);
            var standardName = isBpmnPair ? "BPMN 2.0.2" : isUmlPair ? "UML 2.5.1" : "ArchiMate 3.2";
            static string StripPrefix(string t) =>
                t.StartsWith(Prefix, StringComparison.Ordinal) ? t[Prefix.Length..] :
                t.StartsWith("UML_", StringComparison.Ordinal) ? t["UML_".Length..] :
                t.StartsWith("BPMN_", StringComparison.Ordinal) ? t["BPMN_".Length..] : t;
            var srcName = StripPrefix(sourceElementType);
            var tgtName = StripPrefix(targetElementType);
            error = allowedTypes.Count > 0
                ? $"{standardName} does not allow relationship '{relationshipType}' from '{srcName}' to '{tgtName}'. Allowed relationships: {string.Join(", ", allowedTypes)}."
                : $"{standardName} does not allow any direct relationship from '{srcName}' to '{tgtName}'.";
            return false;
        }

        return ValidateRelationshipAttributes(
            relationshipType, accessType, influenceModifier, isDirected, sourceMultiplicity,
            targetMultiplicity, sourceRole, targetRole, stereotype, isDefaultFlow,
            conditionExpression, crudFlags, isSystemOfRecord, out error);
    }

    internal static bool ValidateRelationshipAttributes(
        string relationshipType,
        string? accessType,
        string? influenceModifier,
        bool? isDirected,
        string? sourceMultiplicity,
        string? targetMultiplicity,
        string? sourceRole,
        string? targetRole,
        string? stereotype,
        bool? isDefaultFlow,
        string? conditionExpression,
        string? crudFlags,
        bool? isSystemOfRecord,
        out string? error)
    {
        error = null;

        if (accessType is not null)
        {
            if (relationshipType != RelationshipTypes.Access)
            {
                error = "accessType is only valid for Access relationships.";
                return false;
            }
            if (!AccessTypes.IsValid(accessType))
            {
                error = $"Invalid accessType '{accessType}'. Allowed values: {string.Join(", ", AccessTypes.Allowed)}.";
                return false;
            }
        }

        if (!string.IsNullOrEmpty(crudFlags))
        {
            if (relationshipType != RelationshipTypes.Access)
            {
                error = "crudFlags is only valid for Access relationships.";
                return false;
            }
            if (!CrudFlags.IsValid(crudFlags))
            {
                error = $"Invalid crudFlags '{crudFlags}'. Allowed: any subset of the letters C, R, U, D.";
                return false;
            }
        }

        if (isSystemOfRecord == true && relationshipType != RelationshipTypes.Access)
        {
            error = "isSystemOfRecord is only valid for Access relationships.";
            return false;
        }

        if (!string.IsNullOrEmpty(influenceModifier))
        {
            if (relationshipType != RelationshipTypes.Influence)
            {
                error = "influenceModifier is only valid for Influence relationships.";
                return false;
            }
            if (influenceModifier.Length > 20)
            {
                error = "influenceModifier cannot exceed 20 characters.";
                return false;
            }
        }

        if (isDirected.HasValue && relationshipType != RelationshipTypes.Association)
        {
            error = "isDirected is only valid for Association relationships.";
            return false;
        }

        var hasEndLabels =
            !string.IsNullOrEmpty(sourceMultiplicity) ||
            !string.IsNullOrEmpty(targetMultiplicity) ||
            !string.IsNullOrEmpty(sourceRole) ||
            !string.IsNullOrEmpty(targetRole);

        if (hasEndLabels && !UmlRelationshipMatrix.MultiplicityRelationships.Contains(relationshipType))
        {
            error = $"Multiplicity and role attributes are only valid for: {string.Join(", ", UmlRelationshipMatrix.MultiplicityRelationships)}.";
            return false;
        }

        if (sourceMultiplicity is { Length: > 40 } || targetMultiplicity is { Length: > 40 })
        {
            error = "Multiplicity values cannot exceed 40 characters.";
            return false;
        }

        if (sourceRole is { Length: > 100 } || targetRole is { Length: > 100 })
        {
            error = "Role names cannot exceed 100 characters.";
            return false;
        }

        if (stereotype is { Length: > 100 })
        {
            error = "Stereotype cannot exceed 100 characters.";
            return false;
        }

        if (isDefaultFlow.HasValue && relationshipType != RelationshipTypes.SequenceFlow)
        {
            error = "isDefaultFlow is only valid for BPMN SequenceFlow relationships.";
            return false;
        }

        if (!string.IsNullOrEmpty(conditionExpression))
        {
            if (relationshipType != RelationshipTypes.SequenceFlow)
            {
                error = "conditionExpression is only valid for BPMN SequenceFlow relationships.";
                return false;
            }
            if (conditionExpression.Length > 500)
            {
                error = "conditionExpression cannot exceed 500 characters.";
                return false;
            }
            if (isDefaultFlow == true)
            {
                error = "A BPMN default SequenceFlow (isDefaultFlow = true) cannot also specify a conditionExpression.";
                return false;
            }
        }

        return true;
    }
}
