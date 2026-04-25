namespace DbKnowledgePortal.Api.Models;

public sealed record FeatureRecipeResult(
    DateTimeOffset GeneratedAtUtc,
    string Query,
    int TotalMatches,
    IReadOnlyList<FeatureRecipe> Recipes,
    IReadOnlyList<string> Rules,
    IReadOnlyList<string> Warnings
);
