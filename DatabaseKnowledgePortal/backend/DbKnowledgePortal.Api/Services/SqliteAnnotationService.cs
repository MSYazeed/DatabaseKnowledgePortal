using System.Text.Json;
using System.Globalization;
using Dapper;
using DbKnowledgePortal.Api.Models;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace DbKnowledgePortal.Api.Services;

public sealed class SqliteAnnotationService : IAnnotationService
{
    private readonly AnnotationStoreOptions _options;
    private readonly object _initLock = new();
    private bool _isInitialized;

    public SqliteAnnotationService(IOptions<AnnotationStoreOptions> options)
    {
        _options = options.Value;
    }

    public IReadOnlyList<Annotation> GetAnnotations(string schema, string tableName)
    {
        EnsureInitialized();

        using var connection = CreateConnection();

        var rows = connection.Query<AnnotationRow>(
            """
            SELECT
                id,
                object_id,
                schema_name,
                table_name,
                title,
                description,
                notes,
                domain,
                is_deprecated,
                tags_json,
                created_at_utc,
                updated_at_utc
            FROM annotations
            WHERE schema_name = @SchemaName
              AND table_name = @TableName
            ORDER BY updated_at_utc DESC;
            """,
            new { SchemaName = schema.Trim(), TableName = tableName.Trim() });

        return rows.Select(Map).ToList();
    }

    public Annotation AddAnnotation(string schema, string tableName, AnnotationInput input)
    {
        EnsureInitialized();

        var now = DateTimeOffset.UtcNow;
        var id = Guid.NewGuid();
        var cleanSchema = schema.Trim();
        var cleanTable = tableName.Trim();

        using var connection = CreateConnection();
        connection.Execute(
            """
            INSERT INTO annotations (
                id,
                object_id,
                schema_name,
                table_name,
                title,
                description,
                notes,
                domain,
                is_deprecated,
                tags_json,
                created_at_utc,
                updated_at_utc
            )
            VALUES (
                @Id,
                @ObjectId,
                @SchemaName,
                @TableName,
                @Title,
                @Description,
                @Notes,
                @Domain,
                @IsDeprecated,
                @TagsJson,
                @CreatedAtUtc,
                @UpdatedAtUtc
            );
            """,
            new
            {
                Id = id.ToString("D"),
                ObjectId = BuildObjectId(cleanSchema, cleanTable),
                SchemaName = cleanSchema,
                TableName = cleanTable,
                Title = input.Title,
                Description = input.Description,
                Notes = input.Notes,
                Domain = input.Domain,
                IsDeprecated = input.IsDeprecated ? 1 : 0,
                TagsJson = SerializeTags(input.Tags),
                CreatedAtUtc = now.UtcDateTime,
                UpdatedAtUtc = now.UtcDateTime
            });

        return GetById(connection, cleanSchema, cleanTable, id)
            ?? throw new InvalidOperationException("Failed to load newly created annotation.");
    }

    public Annotation? UpdateAnnotation(string schema, string tableName, Guid annotationId, AnnotationInput input)
    {
        EnsureInitialized();

        var cleanSchema = schema.Trim();
        var cleanTable = tableName.Trim();
        var now = DateTimeOffset.UtcNow;

        using var connection = CreateConnection();

        var rows = connection.Execute(
            """
            UPDATE annotations
            SET
                title = @Title,
                description = @Description,
                notes = @Notes,
                domain = @Domain,
                is_deprecated = @IsDeprecated,
                tags_json = @TagsJson,
                updated_at_utc = @UpdatedAtUtc
            WHERE id = @Id
              AND schema_name = @SchemaName
              AND table_name = @TableName;
            """,
            new
            {
                Id = annotationId.ToString("D"),
                SchemaName = cleanSchema,
                TableName = cleanTable,
                Title = input.Title,
                Description = input.Description,
                Notes = input.Notes,
                Domain = input.Domain,
                IsDeprecated = input.IsDeprecated ? 1 : 0,
                TagsJson = SerializeTags(input.Tags),
                UpdatedAtUtc = now.UtcDateTime
            });

        if (rows == 0)
        {
            return null;
        }

        return GetById(connection, cleanSchema, cleanTable, annotationId);
    }

    public bool DeleteAnnotation(string schema, string tableName, Guid annotationId)
    {
        EnsureInitialized();

        using var connection = CreateConnection();
        var rows = connection.Execute(
            """
            DELETE FROM annotations
            WHERE id = @Id
              AND schema_name = @SchemaName
              AND table_name = @TableName;
            """,
            new
            {
                Id = annotationId.ToString("D"),
                SchemaName = schema.Trim(),
                TableName = tableName.Trim()
            });

        return rows > 0;
    }

    public IReadOnlyList<Annotation> GetAnnotations(string objectId)
    {
        if (!TrySplitObjectId(objectId, out var schema, out var tableName))
        {
            return Array.Empty<Annotation>();
        }

        return GetAnnotations(schema, tableName);
    }

    public Annotation AddAnnotation(string objectId, string author, string text)
    {
        if (!TrySplitObjectId(objectId, out var schema, out var tableName))
        {
            throw new ArgumentException("Object id must be in 'schema.table' format.", nameof(objectId));
        }

        var input = new AnnotationInput(
            string.IsNullOrWhiteSpace(author) ? "Legacy note" : author.Trim(),
            string.Empty,
            text.Trim(),
            schema,
            false,
            Array.Empty<string>());

        return AddAnnotation(schema, tableName, input);
    }

    private Annotation? GetById(SqliteConnection connection, string schema, string tableName, Guid id)
    {
        var row = connection.QuerySingleOrDefault<AnnotationRow>(
            """
            SELECT
                id,
                object_id,
                schema_name,
                table_name,
                title,
                description,
                notes,
                domain,
                is_deprecated,
                tags_json,
                created_at_utc,
                updated_at_utc
            FROM annotations
            WHERE id = @Id
              AND schema_name = @SchemaName
              AND table_name = @TableName;
            """,
            new
            {
                Id = id.ToString("D"),
                SchemaName = schema,
                TableName = tableName
            });

        return row is null ? null : Map(row);
    }

    private SqliteConnection CreateConnection()
    {
        if (string.IsNullOrWhiteSpace(_options.ConnectionString))
        {
            throw new InvalidOperationException("AnnotationStore:ConnectionString is missing.");
        }

        var builder = new SqliteConnectionStringBuilder(_options.ConnectionString);
        var dataSource = builder.DataSource;

        if (!string.IsNullOrWhiteSpace(dataSource) && !Path.IsPathRooted(dataSource))
        {
            var resolvedPath = Path.GetFullPath(dataSource, AppContext.BaseDirectory);
            builder.DataSource = resolvedPath;
            dataSource = resolvedPath;
        }

        if (!string.IsNullOrWhiteSpace(dataSource))
        {
            var directory = Path.GetDirectoryName(dataSource);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }
        }

        var connection = new SqliteConnection(builder.ToString());
        connection.Open();
        return connection;
    }

    private void EnsureInitialized()
    {
        if (_isInitialized)
        {
            return;
        }

        lock (_initLock)
        {
            if (_isInitialized)
            {
                return;
            }

            using var connection = CreateConnection();

            connection.Execute(
                """
                CREATE TABLE IF NOT EXISTS annotations (
                    id TEXT PRIMARY KEY,
                    object_id TEXT NOT NULL,
                    schema_name TEXT NOT NULL,
                    table_name TEXT NOT NULL,
                    title TEXT NOT NULL,
                    description TEXT NOT NULL,
                    notes TEXT NOT NULL,
                    domain TEXT NOT NULL,
                    is_deprecated INTEGER NOT NULL,
                    tags_json TEXT NOT NULL,
                    created_at_utc TEXT NOT NULL,
                    updated_at_utc TEXT NOT NULL
                );

                CREATE INDEX IF NOT EXISTS idx_annotations_schema_table
                    ON annotations (schema_name, table_name);

                CREATE INDEX IF NOT EXISTS idx_annotations_updated
                    ON annotations (updated_at_utc DESC);
                """);

            _isInitialized = true;
        }
    }

    private static bool TrySplitObjectId(string objectId, out string schema, out string tableName)
    {
        schema = string.Empty;
        tableName = string.Empty;

        if (string.IsNullOrWhiteSpace(objectId))
        {
            return false;
        }

        var trimmed = objectId.Trim();
        var separatorIndex = trimmed.IndexOf('.');

        if (separatorIndex <= 0 || separatorIndex >= trimmed.Length - 1)
        {
            return false;
        }

        schema = trimmed[..separatorIndex].Trim();
        tableName = trimmed[(separatorIndex + 1)..].Trim();
        return schema.Length > 0 && tableName.Length > 0;
    }

    private static Annotation Map(AnnotationRow row)
    {
        return new Annotation(
            Guid.Parse(row.id),
            row.object_id,
            row.schema_name,
            row.table_name,
            row.title,
            row.description,
            row.notes,
            row.domain,
            row.is_deprecated != 0,
            DeserializeTags(row.tags_json),
            ParseUtc(row.created_at_utc),
            ParseUtc(row.updated_at_utc));
    }

    private static DateTimeOffset ParseUtc(string value)
    {
        if (DateTimeOffset.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var parsed))
        {
            return parsed;
        }

        throw new FormatException($"Annotation timestamp '{value}' is not a valid UTC date/time value.");
    }

    private static string BuildObjectId(string schema, string tableName) => $"{schema}.{tableName}";

    private static string SerializeTags(IReadOnlyList<string> tags)
    {
        return JsonSerializer.Serialize(tags.Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }

    private static IReadOnlyList<string> DeserializeTags(string tagsJson)
    {
        if (string.IsNullOrWhiteSpace(tagsJson))
        {
            return Array.Empty<string>();
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(tagsJson) ?? new List<string>();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private sealed class AnnotationRow
    {
        public string id { get; init; } = string.Empty;

        public string object_id { get; init; } = string.Empty;

        public string schema_name { get; init; } = string.Empty;

        public string table_name { get; init; } = string.Empty;

        public string title { get; init; } = string.Empty;

        public string description { get; init; } = string.Empty;

        public string notes { get; init; } = string.Empty;

        public string domain { get; init; } = string.Empty;

        public long is_deprecated { get; init; }

        public string tags_json { get; init; } = string.Empty;

        public string created_at_utc { get; init; } = string.Empty;

        public string updated_at_utc { get; init; } = string.Empty;
    }
}
