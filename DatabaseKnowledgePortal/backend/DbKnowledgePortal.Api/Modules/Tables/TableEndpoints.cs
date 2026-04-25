using DbKnowledgePortal.Api.Services;

namespace DbKnowledgePortal.Api.Modules.Tables;

public static class TableEndpoints
{
    public static IEndpointRouteBuilder MapTableEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/tables").WithTags("Tables");

        group.MapGet("/{schema}/{table}", (IMetadataCatalogService service, IAnnotationService annotationService, ITableExplanationService explanationService, string schema, string table) =>
        {
            var result = service.GetTable(schema, table);

            if (result is null)
            {
                return Results.NotFound();
            }

            var annotations = annotationService.GetAnnotations(schema, table);
            var summaries = service.GetAllTableSummaries();
            var explanation = explanationService.Build(result, annotations, summaries);
            return Results.Ok(result with { Explanation = explanation });
        });

        group.MapGet("/{schema}/{table}/explanation", (IMetadataCatalogService service, IAnnotationService annotationService, ITableExplanationService explanationService, string schema, string table) =>
        {
            var result = service.GetTable(schema, table);

            if (result is null)
            {
                return Results.NotFound();
            }

            var annotations = annotationService.GetAnnotations(schema, table);
            var summaries = service.GetAllTableSummaries();
            var explanation = explanationService.Build(result, annotations, summaries);
            return Results.Ok(explanation);
        });

        group.MapGet("/{schema}/{table}/related", (IMetadataCatalogService service, string schema, string table) =>
            Results.Ok(service.GetRelatedTables(schema, table)));

        group.MapGet("/{schema}/{table}/dependencies", (IMetadataCatalogService service, string schema, string table) =>
            Results.Ok(service.GetDependencies(schema, table)));

        return app;
    }
}
