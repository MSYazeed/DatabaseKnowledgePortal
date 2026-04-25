using DbKnowledgePortal.Api.Services;

namespace DbKnowledgePortal.Api.Modules.Workflows;

public static class WorkflowEndpoints
{
    public static IEndpointRouteBuilder MapWorkflowEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/workflows").WithTags("Workflows");

        group.MapGet("/", (IWorkflowDiscoveryService service) =>
        {
            var result = service.GetDiscovery();
            return Results.Ok(result);
        });

        group.MapGet("/catalog", (IWorkflowDiscoveryService service, string? groupBy, string? sortBy, string? query, int? maxResults) =>
        {
            var result = service.GetCatalog(groupBy, sortBy, query, maxResults ?? 250);
            return Results.Ok(result);
        });

        group.MapGet("/review-summary", (IWorkflowDiscoveryService service, string[]? workflowIds, int? maxItems) =>
        {
            var selected = workflowIds ?? Array.Empty<string>();
            var result = service.GetReviewSummary(selected, maxItems ?? 6);
            return Results.Ok(result);
        });

        group.MapGet("/compare", (IWorkflowDiscoveryService service, string leftWorkflowId, string rightWorkflowId, int? maxItems) =>
        {
            var result = service.CompareWorkflows(leftWorkflowId, rightWorkflowId, maxItems ?? 8);
            return result is null ? Results.NotFound() : Results.Ok(result);
        });

        group.MapGet("/search", (IWorkflowDiscoveryService service, string query, int? maxResults) =>
        {
            var result = service.SearchWorkflows(query, maxResults ?? 12);
            return Results.Ok(result);
        });

        group.MapGet("/recipes", (IWorkflowDiscoveryService service, string query, int? maxResults) =>
        {
            var result = service.SearchFeatureRecipes(query, maxResults ?? 8);
            return Results.Ok(result);
        });

        group.MapGet("/{workflowId}", (IWorkflowDiscoveryService service, string workflowId) =>
        {
            var workflow = service.GetWorkflow(workflowId);
            return workflow is null ? Results.NotFound() : Results.Ok(workflow);
        });

        group.MapGet("/{workflowId}/recipe", (IWorkflowDiscoveryService service, string workflowId, string? queryHint) =>
        {
            var recipe = service.GetWorkflowRecipe(workflowId, queryHint);
            return recipe is null ? Results.NotFound() : Results.Ok(recipe);
        });

        return app;
    }
}
