using DbKnowledgePortal.Api.Models;

namespace DbKnowledgePortal.Api.Modules.Catalog;

public static class CatalogQueryParsing
{
    public static IReadOnlyCollection<DatabaseObjectType>? ParseTypes(string[]? rawTypes)
    {
        if (rawTypes is null || rawTypes.Length == 0)
        {
            return null;
        }

        var parsed = new List<DatabaseObjectType>();

        foreach (var item in rawTypes)
        {
            if (Enum.TryParse<DatabaseObjectType>(item, true, out var type))
            {
                parsed.Add(type);
            }
        }

        return parsed.Count == 0 ? null : parsed;
    }
}
