using DbKnowledgePortal.Api.Services;

namespace DbKnowledgePortal.Api.Modules.Domains;

public static class DomainEndpoints
{
    public static IEndpointRouteBuilder MapDomainEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/domains").WithTags("Domains");

        group.MapGet("/", (IMetadataCatalogService service) => Results.Ok(service.GetDomains()));

        return app;
    }
}
