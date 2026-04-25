namespace DbKnowledgePortal.Api.Models;

public sealed record AnnotationInput(
    string Title,
    string Description,
    string Notes,
    string Domain,
    bool IsDeprecated,
    IReadOnlyList<string> Tags
);
