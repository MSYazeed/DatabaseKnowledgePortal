namespace DbKnowledgePortal.Api.Models;

public sealed record WorkflowCatalogGroup(
    string GroupBy,
    string GroupKey,
    int Count,
    IReadOnlyList<WorkflowCatalogEntry> Workflows
);
