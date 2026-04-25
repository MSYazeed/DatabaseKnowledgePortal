using DbKnowledgePortal.Api.Services;

namespace DbKnowledgePortal.Api.Modules.Relationships;

public static class RelationshipEndpoints
{
    public static IEndpointRouteBuilder MapRelationshipEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/relationships").WithTags("Relationships");

        group.MapGet("/{schema}/{table}", (IMetadataCatalogService service, string schema, string table) =>
        {
            var graph = service.GetRelationshipGraph(schema, table);
            return graph is null ? Results.NotFound() : Results.Ok(graph);
        });

        return app;
    }
}
