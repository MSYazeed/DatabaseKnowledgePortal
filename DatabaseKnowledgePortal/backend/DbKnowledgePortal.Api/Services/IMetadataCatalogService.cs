using DbKnowledgePortal.Api.Models;

namespace DbKnowledgePortal.Api.Services;

public interface IMetadataCatalogService
{
    IReadOnlyList<DatabaseObjectSummary> GetCatalog(string? search, IReadOnlyCollection<DatabaseObjectType>? types);

    IReadOnlyList<DatabaseObjectSummary> GetAllTableSummaries();

    DashboardOverview GetOverview();

    TableInfo? GetTable(string schema, string table);

    IReadOnlyList<RelatedTableLink> GetRelatedTables(string schema, string table);

    IReadOnlyList<DependencyInfo> GetDependencies(string schema, string table);

    RelationshipGraph? GetRelationshipGraph(string schema, string table);

    IReadOnlyList<DomainGroup> GetDomains();
}
