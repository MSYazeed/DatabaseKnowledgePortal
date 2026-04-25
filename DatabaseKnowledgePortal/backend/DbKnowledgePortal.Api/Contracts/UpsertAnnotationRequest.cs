namespace DbKnowledgePortal.Api.Contracts;

public sealed record UpsertAnnotationRequest(
    string Title,
    string Description,
    string Notes,
    string Domain,
    bool IsDeprecated,
    IReadOnlyList<string>? Tags
);
