using DbKnowledgePortal.Api.Models;

namespace DbKnowledgePortal.Api.Services;

public interface IWorkflowDiscoveryService
{
    WorkflowDiscoveryResult GetDiscovery();

    WorkflowCatalogResult GetCatalog(string? groupBy, string? sortBy, string? query, int maxResults);

    WorkflowReviewSummaryResult GetReviewSummary(IReadOnlyList<string> workflowIds, int maxItems);

    WorkflowComparisonResult? CompareWorkflows(string leftWorkflowId, string rightWorkflowId, int maxItems);

    WorkflowInfo? GetWorkflow(string workflowId);

    FeatureRecipe? GetWorkflowRecipe(string workflowId, string? queryHint);

    WorkflowSearchResult SearchWorkflows(string query, int maxResults);

    FeatureRecipeResult SearchFeatureRecipes(string query, int maxResults);
}
