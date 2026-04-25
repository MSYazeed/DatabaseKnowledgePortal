namespace DbKnowledgePortal.Api.Models;

public sealed record WorkflowReviewSummaryResult(
    DateTimeOffset GeneratedAtUtc,
    int RequestedCount,
    int FoundCount,
    IReadOnlyList<string> MissingWorkflowIds,
    IReadOnlyList<WorkflowReviewSummaryEntry> Workflows,
    IReadOnlyList<string> Rules,
    IReadOnlyList<string> Warnings
);
