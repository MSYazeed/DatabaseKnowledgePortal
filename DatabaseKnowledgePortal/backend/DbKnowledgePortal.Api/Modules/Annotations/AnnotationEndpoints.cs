using DbKnowledgePortal.Api.Contracts;
using DbKnowledgePortal.Api.Services;

namespace DbKnowledgePortal.Api.Modules.Annotations;

public static class AnnotationEndpoints
{
    public static IEndpointRouteBuilder MapAnnotationEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/annotations").WithTags("Annotations");

        group.MapGet("/{schema}/{table}", (IAnnotationService service, string schema, string table) =>
        {
            var schemaError = AnnotationValidation.ValidateRouteKey(schema, "schema");
            if (schemaError is not null)
            {
                return Results.BadRequest(schemaError);
            }

            var tableError = AnnotationValidation.ValidateRouteKey(table, "table");
            if (tableError is not null)
            {
                return Results.BadRequest(tableError);
            }

            return Results.Ok(service.GetAnnotations(schema.Trim(), table.Trim()));
        });

        group.MapPost("/{schema}/{table}", (IAnnotationService service, string schema, string table, UpsertAnnotationRequest request) =>
        {
            var schemaError = AnnotationValidation.ValidateRouteKey(schema, "schema");
            if (schemaError is not null)
            {
                return Results.BadRequest(schemaError);
            }

            var tableError = AnnotationValidation.ValidateRouteKey(table, "table");
            if (tableError is not null)
            {
                return Results.BadRequest(tableError);
            }

            var validation = AnnotationValidation.ValidateUpsert(request);
            if (!validation.IsValid)
            {
                return Results.BadRequest(validation.Error);
            }

            var created = service.AddAnnotation(schema.Trim(), table.Trim(), validation.Input!);
            return Results.Ok(created);
        });

        group.MapPut("/{schema}/{table}/{annotationId:guid}", (IAnnotationService service, string schema, string table, Guid annotationId, UpsertAnnotationRequest request) =>
        {
            var schemaError = AnnotationValidation.ValidateRouteKey(schema, "schema");
            if (schemaError is not null)
            {
                return Results.BadRequest(schemaError);
            }

            var tableError = AnnotationValidation.ValidateRouteKey(table, "table");
            if (tableError is not null)
            {
                return Results.BadRequest(tableError);
            }

            var validation = AnnotationValidation.ValidateUpsert(request);
            if (!validation.IsValid)
            {
                return Results.BadRequest(validation.Error);
            }

            var updated = service.UpdateAnnotation(schema.Trim(), table.Trim(), annotationId, validation.Input!);
            return updated is null ? Results.NotFound() : Results.Ok(updated);
        });

        group.MapDelete("/{schema}/{table}/{annotationId:guid}", (IAnnotationService service, string schema, string table, Guid annotationId) =>
        {
            var schemaError = AnnotationValidation.ValidateRouteKey(schema, "schema");
            if (schemaError is not null)
            {
                return Results.BadRequest(schemaError);
            }

            var tableError = AnnotationValidation.ValidateRouteKey(table, "table");
            if (tableError is not null)
            {
                return Results.BadRequest(tableError);
            }

            var deleted = service.DeleteAnnotation(schema.Trim(), table.Trim(), annotationId);
            return deleted ? Results.NoContent() : Results.NotFound();
        });

        group.MapGet("/{objectId}", (IAnnotationService service, string objectId) =>
            Results.Ok(service.GetAnnotations(objectId)));

        group.MapPost("/{objectId}", (IAnnotationService service, string objectId, AddAnnotationRequest request) =>
        {
            if (string.IsNullOrWhiteSpace(request.Author) || string.IsNullOrWhiteSpace(request.Text))
            {
                return Results.BadRequest("Author and text are required.");
            }

            var created = service.AddAnnotation(objectId, request.Author.Trim(), request.Text.Trim());
            return Results.Ok(created);
        });

        return app;
    }
}
