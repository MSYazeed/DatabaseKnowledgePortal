namespace DbKnowledgePortal.Api.Models;

public sealed record WorkflowPrecondition(
    string PreconditionId,
    string RequirementType,
    string EntityId,
    string Description,
    int ConfidenceScore,
    IReadOnlyList<string> Evidence
);
