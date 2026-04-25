using DbKnowledgePortal.Api.Services;

namespace DbKnowledgePortal.Api.Modules.CrossLayer;

public static class CrossLayerEndpoints
{
    public static IEndpointRouteBuilder MapCrossLayerEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/cross-layer").WithTags("CrossLayer");

        group.MapGet("/", (ICrossLayerMappingService service) =>
        {
            var discovery = service.GetDiscovery();
            return Results.Ok(discovery);
        });

        group.MapGet("/api-endpoints", (ICrossLayerMappingService service) =>
        {
            var discovery = service.GetDiscovery();
            return Results.Ok(discovery.ApiEndpoints);
        });

        group.MapGet("/xml-documents", (ICrossLayerMappingService service) =>
        {
            var discovery = service.GetDiscovery();
            return Results.Ok(discovery.XmlDocuments);
        });

        group.MapGet("/xml-bindings", (ICrossLayerMappingService service) =>
        {
            var discovery = service.GetDiscovery();
            return Results.Ok(discovery.XmlBindings);
        });

        group.MapGet("/links", (ICrossLayerMappingService service) =>
        {
            var discovery = service.GetDiscovery();
            return Results.Ok(discovery.DataFlowLinks);
        });

        group.MapGet("/chains/high-confidence", (ICrossLayerChainExportService service, string? minimumConfidence, string? groupBy) =>
        {
            var result = service.GetFullChains(minimumConfidence ?? "High", groupBy ?? "none");
            return Results.Ok(result);
        });

        return app;
    }
}
