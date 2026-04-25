namespace DbKnowledgePortal.Api.Models;

public sealed record WorkflowSearchMatch(
    string WorkflowId,
    string Name,
    string Intent,
    int MatchScore,
    IReadOnlyList<string> MatchedTerms,
    int ConfidenceScore,
    int StepCount,
    int PreconditionCount,
    int FieldRequirementCount
);
