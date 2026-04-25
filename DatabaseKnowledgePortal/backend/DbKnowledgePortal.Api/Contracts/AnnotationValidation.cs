using DbKnowledgePortal.Api.Models;

namespace DbKnowledgePortal.Api.Contracts;

public static class AnnotationValidation
{
    public static string? ValidateRouteKey(string value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return $"{fieldName} is required.";
        }

        if (value.Trim().Length > 128)
        {
            return $"{fieldName} must be 128 characters or fewer.";
        }

        return null;
    }

    public static (bool IsValid, string? Error, AnnotationInput? Input) ValidateUpsert(UpsertAnnotationRequest request)
    {
        var title = (request.Title ?? string.Empty).Trim();
        var description = (request.Description ?? string.Empty).Trim();
        var notes = (request.Notes ?? string.Empty).Trim();
        var domain = (request.Domain ?? string.Empty).Trim();
        var tags = (request.Tags ?? Array.Empty<string>())
            .Where(tag => !string.IsNullOrWhiteSpace(tag))
            .Select(tag => tag.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (title.Length == 0)
        {
            return (false, "Title is required.", null);
        }

        if (title.Length > 200)
        {
            return (false, "Title must be 200 characters or fewer.", null);
        }

        if (description.Length > 2000)
        {
            return (false, "Description must be 2000 characters or fewer.", null);
        }

        if (notes.Length > 8000)
        {
            return (false, "Notes must be 8000 characters or fewer.", null);
        }

        if (domain.Length > 120)
        {
            return (false, "Domain must be 120 characters or fewer.", null);
        }

        if (tags.Count > 25)
        {
            return (false, "At most 25 tags are allowed.", null);
        }

        if (tags.Any(tag => tag.Length > 40))
        {
            return (false, "Each tag must be 40 characters or fewer.", null);
        }

        var input = new AnnotationInput(
            title,
            description,
            notes,
            domain,
            request.IsDeprecated,
            tags);

        return (true, null, input);
    }
}
