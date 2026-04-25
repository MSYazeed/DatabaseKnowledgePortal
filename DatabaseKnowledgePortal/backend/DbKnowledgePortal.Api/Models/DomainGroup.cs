namespace DbKnowledgePortal.Api.Models;

public sealed record DomainGroup(
    string Key,
    string DisplayName,
    string Description,
    int Tables,
    int Views,
    int StoredProcedures,
    IReadOnlyList<string> HighlightTables
);
