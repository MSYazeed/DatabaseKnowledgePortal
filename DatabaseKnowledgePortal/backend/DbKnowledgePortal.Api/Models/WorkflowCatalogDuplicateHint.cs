namespace DbKnowledgePortal.Api.Models;

public sealed record WorkflowCatalogDuplicateHint(
    string HintId,
    string PrimaryEntity,
    int SimilarityScore,
    string Reason,
    IReadOnlyList<string> WorkflowIds,
    IReadOnlyList<string> WorkflowNames
);
