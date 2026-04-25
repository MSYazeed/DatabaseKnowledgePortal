namespace DbKnowledgePortal.Api.Services;

public sealed class WorkflowDiscoveryOptions
{
    public const string SectionName = "WorkflowDiscovery";

    public string ApiSourcePath { get; init; } = string.Empty;

    public int CacheDurationSeconds { get; init; } = 300;

    public int MaxFilesToScan { get; init; } = 12000;

    public int MaxFieldRequirementsPerWorkflow { get; init; } = 80;

    public int MaxArtifactLinksPerWorkflow { get; init; } = 220;

    public int MaxRecipesReturned { get; init; } = 12;
}
