namespace DbKnowledgePortal.Api.Models;

public sealed record ApiEndpointInfo(
    string EndpointId,
    string HttpMethod,
    string RouteTemplate,
    string HandlerName,
    string SourceFilePath,
    IReadOnlyList<string> RequestDtoTypes,
    IReadOnlyList<string> ResponseDtoTypes,
    IReadOnlyList<string> ServiceTypes,
    IReadOnlyList<string> ReferencedDbObjects
);
