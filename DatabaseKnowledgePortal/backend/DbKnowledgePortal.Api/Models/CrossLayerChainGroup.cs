namespace DbKnowledgePortal.Api.Models;

public sealed record CrossLayerChainGroup(
    string GroupBy,
    string GroupKey,
    int Count,
    IReadOnlyList<CrossLayerFullChain> Chains
);
