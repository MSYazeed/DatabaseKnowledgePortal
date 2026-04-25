namespace DbKnowledgePortal.Api.Models;

public sealed record CrossLayerChainLinkDetail(
    string LinkId,
    string LinkType,
    string Source,
    ChainConfidenceLevel Confidence,
    int ConfidenceScore,
    string Reason,
    string Evidence
);
