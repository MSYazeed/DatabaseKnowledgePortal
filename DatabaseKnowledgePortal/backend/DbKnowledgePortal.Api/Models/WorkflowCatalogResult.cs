namespace DbKnowledgePortal.Api.Models;

public sealed record WorkflowCatalogResult(
    DateTimeOffset GeneratedAtUtc,
    string GroupBy,
    string SortBy,
    string? Query,
    int TotalWorkflows,
    IReadOnlyList<WorkflowCatalogEntry> Workflows,
    IReadOnlyList<WorkflowCatalogGroup> Groups,
    IReadOnlyList<WorkflowCatalogCount> VerbSummary,
    IReadOnlyList<WorkflowCatalogCount> EntitySummary,
    IReadOnlyList<WorkflowCatalogEntry> WeakWorkflows,
    IReadOnlyList<WorkflowCatalogDuplicateHint> DuplicateHints,
    IReadOnlyList<string> Rules,
    IReadOnlyList<string> Warnings
);
