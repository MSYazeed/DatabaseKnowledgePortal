namespace DbKnowledgePortal.Api.Models;

public sealed record ColumnInfo(
    string Name,
    string DataType,
    bool IsNullable,
    string Description
);
