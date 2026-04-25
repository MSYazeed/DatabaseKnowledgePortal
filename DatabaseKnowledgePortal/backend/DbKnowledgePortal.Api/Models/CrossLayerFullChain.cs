namespace DbKnowledgePortal.Api.Models;

public sealed record CrossLayerFullChain(
    string ChainId,
    string DbObjectId,
    string ApiEndpointId,
    string ApiRoute,
    string ApiHandlerName,
    string ApiSourceFilePath,
    IReadOnlyList<string> ApiServiceTypes,
    string XmlDocumentId,
    string XmlDocumentPath,
    string? XmlBindingId,
    string? XmlBindingPath,
    string? XmlBindingKind,
    ChainConfidenceLevel OverallConfidence,
    int OverallConfidenceScore,
    IReadOnlyList<CrossLayerChainLinkDetail> Links
);
