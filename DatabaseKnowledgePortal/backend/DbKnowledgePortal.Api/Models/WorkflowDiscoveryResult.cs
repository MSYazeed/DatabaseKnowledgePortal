namespace DbKnowledgePortal.Api.Models;

public sealed record WorkflowDiscoveryResult(
    DateTimeOffset GeneratedAtUtc,
    IReadOnlyList<string> Rules,
    IReadOnlyList<WorkflowInfo> Workflows,
    IReadOnlyList<string> Warnings
);
