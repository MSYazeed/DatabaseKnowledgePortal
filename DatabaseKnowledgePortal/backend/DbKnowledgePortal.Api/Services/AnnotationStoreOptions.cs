namespace DbKnowledgePortal.Api.Services;

public sealed class AnnotationStoreOptions
{
    public const string SectionName = "AnnotationStore";

    public string ConnectionString { get; init; } = "Data Source=App_Data/annotations.db";
}
