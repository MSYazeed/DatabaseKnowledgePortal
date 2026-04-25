namespace DbKnowledgePortal.Api.Models;

public sealed record WorkflowCatalogCount(
    string Key,
    int Count,
    int HighConfidenceCount,
    int MediumConfidenceCount,
    int LowConfidenceCount
);
