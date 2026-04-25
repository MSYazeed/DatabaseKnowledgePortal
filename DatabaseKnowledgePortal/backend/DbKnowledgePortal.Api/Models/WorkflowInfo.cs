namespace DbKnowledgePortal.Api.Models;

public sealed record WorkflowInfo(
    string WorkflowId,
    string Name,
    string PrimaryVerb,
    string PrimaryEntity,
    string Intent,
    string Summary,
    IReadOnlyList<string> Tags,
    int ConfidenceScore,
    string Source,
    string Reason,
    IReadOnlyList<WorkflowStep> Steps,
    IReadOnlyList<WorkflowPrecondition> Preconditions,
    IReadOnlyList<WorkflowFieldRequirement> FieldRequirements,
    IReadOnlyList<WorkflowArtifactLink> ArtifactLinks,
    IReadOnlyList<string> Evidence
);
