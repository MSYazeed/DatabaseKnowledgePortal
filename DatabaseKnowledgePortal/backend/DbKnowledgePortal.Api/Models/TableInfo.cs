namespace DbKnowledgePortal.Api.Models;

public sealed record TableInfo(
    string Id,
    string Schema,
    string Name,
    string Summary,
    string Domain,
    IReadOnlyList<string> PrimaryKeyColumns,
    IReadOnlyList<ColumnInfo> Columns,
    IReadOnlyList<ForeignKeyInfo> ForeignKeysOut,
    IReadOnlyList<ForeignKeyInfo> ForeignKeysIn,
    long? RowCount,
    IReadOnlyList<RelatedTableLink> RelatedTables,
    IReadOnlyList<DependencyInfo> Dependencies,
    IReadOnlyList<RelatedTableLink>? InferredRelationships = null,
    TableExplanation? Explanation = null
);
