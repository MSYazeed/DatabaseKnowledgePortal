namespace DbKnowledgePortal.Api.Models;

public sealed record FeatureRecipe(
    string RecipeId,
    string Query,
    string WorkflowId,
    string WorkflowName,
    int MatchScore,
    IReadOnlyList<string> Sequence,
    IReadOnlyList<string> RequiredEntities,
    IReadOnlyList<string> RequiredFields,
    IReadOnlyList<WorkflowArtifactLink> ArtifactLinks,
    IReadOnlyList<string> ReusePatterns,
    IReadOnlyList<string> Evidence
);
