namespace DbKnowledgePortal.Api.Models;

public sealed record DataFlowLink(
    string LinkId,
    string LinkType,
    string? DbObjectId,
    string? ApiEndpointId,
    string? XmlDocumentId,
    string? XmlBindingId,
    string Evidence
);
