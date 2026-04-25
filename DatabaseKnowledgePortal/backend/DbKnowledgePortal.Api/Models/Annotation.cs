namespace DbKnowledgePortal.Api.Models;

public sealed record Annotation(
    Guid Id,
    string ObjectId,
    string Schema,
    string TableName,
    string Title,
    string Description,
    string Notes,
    string Domain,
    bool IsDeprecated,
    IReadOnlyList<string> Tags,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc
);
