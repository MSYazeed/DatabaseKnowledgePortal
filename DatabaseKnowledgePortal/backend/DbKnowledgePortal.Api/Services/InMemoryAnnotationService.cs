using System.Collections.Concurrent;
using DbKnowledgePortal.Api.Models;

namespace DbKnowledgePortal.Api.Services;

public sealed class InMemoryAnnotationService : IAnnotationService
{
    private readonly ConcurrentDictionary<string, List<Annotation>> _annotations = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<Annotation> GetAnnotations(string schema, string tableName)
    {
        return GetAnnotations(BuildObjectId(schema, tableName));
    }

    public Annotation AddAnnotation(string schema, string tableName, AnnotationInput input)
    {
        var objectId = BuildObjectId(schema, tableName);
        var now = DateTimeOffset.UtcNow;

        var annotation = new Annotation(
            Guid.NewGuid(),
            objectId,
            schema.Trim(),
            tableName.Trim(),
            input.Title,
            input.Description,
            input.Notes,
            input.Domain,
            input.IsDeprecated,
            input.Tags,
            now,
            now
        );

        var list = _annotations.GetOrAdd(objectId, _ => new List<Annotation>());

        lock (list)
        {
            list.Add(annotation);
        }

        return annotation;
    }

    public Annotation? UpdateAnnotation(string schema, string tableName, Guid annotationId, AnnotationInput input)
    {
        var objectId = BuildObjectId(schema, tableName);

        if (!_annotations.TryGetValue(objectId, out var list))
        {
            return null;
        }

        lock (list)
        {
            var index = list.FindIndex(item => item.Id == annotationId);

            if (index < 0)
            {
                return null;
            }

            var existing = list[index];
            var updated = existing with
            {
                Title = input.Title,
                Description = input.Description,
                Notes = input.Notes,
                Domain = input.Domain,
                IsDeprecated = input.IsDeprecated,
                Tags = input.Tags,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            };

            list[index] = updated;
            return updated;
        }
    }

    public bool DeleteAnnotation(string schema, string tableName, Guid annotationId)
    {
        var objectId = BuildObjectId(schema, tableName);

        if (!_annotations.TryGetValue(objectId, out var list))
        {
            return false;
        }

        lock (list)
        {
            var removed = list.RemoveAll(item => item.Id == annotationId);
            return removed > 0;
        }
    }

    public IReadOnlyList<Annotation> GetAnnotations(string objectId)
    {
        if (!_annotations.TryGetValue(objectId, out var list))
        {
            return Array.Empty<Annotation>();
        }

        lock (list)
        {
            return list
                .OrderByDescending(item => item.UpdatedAtUtc)
                .ToList();
        }
    }

    public Annotation AddAnnotation(string objectId, string author, string text)
    {
        if (!TrySplitObjectId(objectId, out var schema, out var tableName))
        {
            throw new ArgumentException("Object id must be in 'schema.table' format.", nameof(objectId));
        }

        var now = DateTimeOffset.UtcNow;
        var annotation = new Annotation(
            Guid.NewGuid(),
            objectId,
            schema,
            tableName,
            string.IsNullOrWhiteSpace(author) ? "Legacy note" : author.Trim(),
            string.Empty,
            text.Trim(),
            schema,
            false,
            Array.Empty<string>(),
            now,
            now
        );

        var list = _annotations.GetOrAdd(objectId, _ => new List<Annotation>());

        lock (list)
        {
            list.Add(annotation);
        }

        return annotation;
    }

    private static string BuildObjectId(string schema, string tableName) => $"{schema.Trim()}.{tableName.Trim()}";

    private static bool TrySplitObjectId(string objectId, out string schema, out string tableName)
    {
        schema = string.Empty;
        tableName = string.Empty;

        var separatorIndex = objectId.IndexOf('.');

        if (separatorIndex <= 0 || separatorIndex >= objectId.Length - 1)
        {
            return false;
        }

        schema = objectId[..separatorIndex].Trim();
        tableName = objectId[(separatorIndex + 1)..].Trim();
        return schema.Length > 0 && tableName.Length > 0;
    }
}
