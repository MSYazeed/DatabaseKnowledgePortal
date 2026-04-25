namespace DbKnowledgePortal.Api.Services;

public sealed class MetadataCatalogOptions
{
    public const string SectionName = "MetadataCatalog";

    public string ConnectionStringName { get; init; } = "CampusNetCorporate";

    public int CacheDurationSeconds { get; init; } = 300;
}
