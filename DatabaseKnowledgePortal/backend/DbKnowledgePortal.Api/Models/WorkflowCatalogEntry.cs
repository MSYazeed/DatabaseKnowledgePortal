namespace DbKnowledgePortal.Api.Models;

public sealed record WorkflowCatalogEntry(
    string WorkflowId,
    string Name,
    string PrimaryVerb,
    string PrimaryEntity,
    string Intent,
    int ConfidenceScore,
    int RelevanceScore,
    string Source,
    string Reason,
    int StepCount,
    int PreconditionCount,
    int FieldRequirementCount,
    int ArtifactCount,
    IReadOnlyList<string> Tags,
    IReadOnlyList<string> Evidence
);
