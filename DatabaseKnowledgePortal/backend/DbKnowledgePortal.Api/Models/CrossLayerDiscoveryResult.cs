namespace DbKnowledgePortal.Api.Models;

public sealed record CrossLayerDiscoveryResult(
    DateTimeOffset GeneratedAtUtc,
    IReadOnlyList<ApiEndpointInfo> ApiEndpoints,
    IReadOnlyList<XmlDocumentInfo> XmlDocuments,
    IReadOnlyList<XmlBindingInfo> XmlBindings,
    IReadOnlyList<DataFlowLink> DataFlowLinks,
    IReadOnlyList<string> Warnings
);
