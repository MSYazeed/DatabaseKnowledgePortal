namespace DbKnowledgePortal.Api.Models;

public sealed record WorkflowReviewSummaryEntry(
    string WorkflowId,
    string Name,
    string PrimaryVerb,
    string PrimaryEntity,
    int ConfidenceScore,
    int StepCount,
    int PreconditionCount,
    int RequiredFieldCount,
    int OptionalFieldCount,
    int ArtifactCount,
    IReadOnlyList<string> TopSteps,
    IReadOnlyList<string> TopPreconditions,
    IReadOnlyList<string> RequiredFields,
    IReadOnlyList<WorkflowArtifactTypeCount> ArtifactTypeSummary,
    string Reason,
    IReadOnlyList<string> Evidence
);
