namespace DbKnowledgePortal.Api.Models;

public sealed record CrossLayerChainExportResult(
    DateTimeOffset GeneratedAtUtc,
    string MinimumConfidence,
    string GroupBy,
    int TotalChains,
    IReadOnlyList<string> ConfidenceRules,
    IReadOnlyList<CrossLayerFullChain> Chains,
    IReadOnlyList<CrossLayerChainGroup> Groups,
    IReadOnlyList<string> Warnings
);
