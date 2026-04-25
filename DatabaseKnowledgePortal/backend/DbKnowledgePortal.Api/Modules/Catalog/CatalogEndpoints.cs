using DbKnowledgePortal.Api.Services;

namespace DbKnowledgePortal.Api.Modules.Catalog;

public static class CatalogEndpoints
{
    public static IEndpointRouteBuilder MapCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/catalog").WithTags("Catalog");

        group.MapGet("/", (IMetadataCatalogService service, string? search, string[]? types) =>
        {
            var parsedTypes = CatalogQueryParsing.ParseTypes(types);
            var result = service.GetCatalog(search, parsedTypes);
            return Results.Ok(result);
        });

        group.MapGet("/overview", (IMetadataCatalogService service) => Results.Ok(service.GetOverview()));

        return app;
    }
}
