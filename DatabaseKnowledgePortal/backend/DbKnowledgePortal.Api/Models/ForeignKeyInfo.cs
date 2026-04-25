namespace DbKnowledgePortal.Api.Models;

public sealed record ForeignKeyInfo(
    string Name,
    string SourceSchema,
    string SourceTable,
    string SourceColumn,
    string TargetSchema,
    string TargetTable,
    string TargetColumn
);
