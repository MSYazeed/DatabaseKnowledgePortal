namespace DbKnowledgePortal.Api.Models;

public sealed record WorkflowSearchResult(
    DateTimeOffset GeneratedAtUtc,
    string Query,
    int TotalMatches,
    IReadOnlyList<WorkflowSearchMatch> Matches,
    IReadOnlyList<string> Rules,
    IReadOnlyList<string> Warnings
);
