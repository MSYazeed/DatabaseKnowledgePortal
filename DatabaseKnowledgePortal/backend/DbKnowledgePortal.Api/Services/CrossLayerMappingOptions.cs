namespace DbKnowledgePortal.Api.Services;

public sealed class CrossLayerMappingOptions
{
    public const string SectionName = "CrossLayerMapping";

    public string ApiSourcePath { get; init; } = string.Empty;

    public string XmlSourcePath { get; init; } = string.Empty;

    public int CacheDurationSeconds { get; init; } = 300;

    public int MaxFilesToScanPerArea { get; init; } = 5000;

    public int MaxBindingsPerFile { get; init; } = 400;

    public int MaxIdentifiersPerFile { get; init; } = 120;
}
