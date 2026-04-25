using System.Globalization;
using Dapper;
using DbKnowledgePortal.Api.Models;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace DbKnowledgePortal.Api.Services;

public sealed class SqlServerMetadataCatalogService : IMetadataCatalogService
{
    private const string CacheKey = "sql-metadata-snapshot-v2";

    private readonly IConfiguration _configuration;
    private readonly IMemoryCache _cache;
    private readonly MetadataCatalogOptions _options;

    public SqlServerMetadataCatalogService(
        IConfiguration configuration,
        IMemoryCache cache,
        IOptions<MetadataCatalogOptions> options)
    {
        _configuration = configuration;
        _cache = cache;
        _options = options.Value;
    }

    public IReadOnlyList<DatabaseObjectSummary> GetCatalog(string? search, IReadOnlyCollection<DatabaseObjectType>? types)
    {
        var snapshot = GetSnapshot();
        var query = snapshot.Catalog.AsEnumerable();

        if (types is { Count: > 0 })
        {
            var allowedTypes = types.ToHashSet();
            query = query.Where(item => allowedTypes.Contains(item.ObjectType));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(item =>
                item.Id.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.Schema.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.Summary.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.Domain.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        return query.Take(1000).ToList();
    }

    public IReadOnlyList<DatabaseObjectSummary> GetAllTableSummaries()
    {
        return GetSnapshot().Catalog
            .Where(item => item.ObjectType == DatabaseObjectType.Table)
            .ToList();
    }

    public DashboardOverview GetOverview()
    {
        var snapshot = GetSnapshot();

        return new DashboardOverview(
            snapshot.Catalog.Count(item => item.ObjectType == DatabaseObjectType.Table),
            snapshot.Catalog.Count(item => item.ObjectType == DatabaseObjectType.Column),
            snapshot.Catalog.Count(item => item.ObjectType == DatabaseObjectType.View),
            snapshot.Catalog.Count(item => item.ObjectType == DatabaseObjectType.StoredProcedure),
            snapshot.RecentlyViewed,
            snapshot.TopConnectedTables
        );
    }

    public TableInfo? GetTable(string schema, string table)
    {
        var snapshot = GetSnapshot();
        snapshot.Tables.TryGetValue(TableId(schema, table), out var tableInfo);
        return tableInfo;
    }

    public IReadOnlyList<RelatedTableLink> GetRelatedTables(string schema, string table)
    {
        return GetTable(schema, table)?.RelatedTables ?? Array.Empty<RelatedTableLink>();
    }

    public IReadOnlyList<DependencyInfo> GetDependencies(string schema, string table)
    {
        return GetTable(schema, table)?.Dependencies ?? Array.Empty<DependencyInfo>();
    }

    public RelationshipGraph? GetRelationshipGraph(string schema, string table)
    {
        var focus = GetTable(schema, table);

        if (focus is null)
        {
            return null;
        }

        var nodes = new List<RelationshipGraphNode>
        {
            new(focus.Id, focus.Schema, focus.Name, true, "focus")
        };

        var edges = new List<RelationshipGraphEdge>();

        foreach (var related in focus.RelatedTables)
        {
            var relatedId = TableId(related.Schema, related.Table);

            if (nodes.All(node => !node.Id.Equals(relatedId, StringComparison.OrdinalIgnoreCase)))
            {
                nodes.Add(new RelationshipGraphNode(
                    relatedId,
                    related.Schema,
                    related.Table,
                    false,
                    related.RelationshipType));
            }

            var isReferencedBy = related.RelationshipType.Equals("Referenced by", StringComparison.OrdinalIgnoreCase);
            var fromId = isReferencedBy ? relatedId : focus.Id;
            var toId = isReferencedBy ? focus.Id : relatedId;

            edges.Add(new RelationshipGraphEdge(
                fromId,
                toId,
                related.RelationshipType,
                related.Confidence,
                false,
                related.ConfidenceScore,
                related.Source,
                related.Reason));
        }

        var inferredLinks = focus.InferredRelationships ?? Array.Empty<RelatedTableLink>();
        foreach (var inferred in inferredLinks)
        {
            var relatedId = TableId(inferred.Schema, inferred.Table);

            if (nodes.All(node => !node.Id.Equals(relatedId, StringComparison.OrdinalIgnoreCase)))
            {
                nodes.Add(new RelationshipGraphNode(
                    relatedId,
                    inferred.Schema,
                    inferred.Table,
                    false,
                    inferred.RelationshipType));
            }

            edges.Add(new RelationshipGraphEdge(
                focus.Id,
                relatedId,
                inferred.RelationshipType,
                inferred.Confidence,
                true,
                inferred.ConfidenceScore,
                inferred.Source,
                inferred.Reason));
        }

        var inferredDetails = inferredLinks
            .Select(link => new InferredRelationship(
                focus.Schema,
                focus.Name,
                "n/a",
                link.Schema,
                link.Table,
                "n/a",
                link.Confidence,
                link.Reason,
                link.ConfidenceScore,
                link.Source,
                link.RelationshipType))
            .ToList();

        return new RelationshipGraph(focus.Id, nodes, edges, inferredDetails);
    }

    public IReadOnlyList<DomainGroup> GetDomains()
    {
        return GetSnapshot().Domains;
    }

    private MetadataSnapshot GetSnapshot()
    {
        return _cache.GetOrCreate(CacheKey, entry =>
        {
            var ttlSeconds = Math.Clamp(_options.CacheDurationSeconds, 30, 3600);
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(ttlSeconds);
            return LoadSnapshot();
        }) ?? throw new InvalidOperationException("Unable to load metadata snapshot.");
    }

    private MetadataSnapshot LoadSnapshot()
    {
        using var connection = CreateOpenReadOnlyConnection();

        connection.Execute("SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;");

        var tableRows = connection.Query<TableRow>(Sql.Tables).ToList();
        var tableByObjectId = tableRows.ToDictionary(row => row.ObjectId);

        var columnRows = connection.Query<ColumnRow>(Sql.Columns).ToList();
        var columnsByObjectId = columnRows
            .GroupBy(row => row.ObjectId)
            .ToDictionary(
                group => group.Key,
                group => group
                    .OrderBy(item => item.ColumnId)
                    .Select(MapColumn)
                    .ToList());

        var columnNamesByObjectId = columnRows
            .GroupBy(row => row.ObjectId)
            .ToDictionary(
                group => group.Key,
                group => group.Select(item => item.ColumnName).ToList());

        var primaryKeysByObjectId = connection.Query<PrimaryKeyRow>(Sql.PrimaryKeys)
            .GroupBy(row => row.ObjectId)
            .ToDictionary(
                group => group.Key,
                group => group.OrderBy(item => item.KeyOrdinal).Select(item => item.ColumnName).ToList());

        var indexByObjectId = connection.Query<IndexRow>(Sql.Indexes)
            .GroupBy(row => row.ObjectId)
            .ToDictionary(
                group => group.Key,
                group => group
                    .GroupBy(item => new { item.IndexName, item.TypeDesc, item.IsUnique })
                    .Select(indexGroup => new TableIndex(
                        indexGroup.Key.IndexName,
                        indexGroup.Key.TypeDesc,
                        indexGroup.Key.IsUnique,
                        indexGroup.OrderBy(item => item.KeyOrdinal).Select(item => item.ColumnName).ToList()))
                    .OrderBy(item => item.Name)
                    .ToList());

        var foreignKeyRows = connection.Query<ForeignKeyRow>(Sql.ForeignKeys).ToList();

        var foreignKeysOutByObjectId = foreignKeyRows
            .GroupBy(row => row.SourceObjectId)
            .ToDictionary(
                group => group.Key,
                group => group
                    .Select(row => new ForeignKeyInfo(
                        row.FkName,
                        row.SourceSchema,
                        row.SourceTable,
                        row.SourceColumn,
                        row.TargetSchema,
                        row.TargetTable,
                        row.TargetColumn))
                    .ToList());

        var foreignKeysInByObjectId = foreignKeyRows
            .GroupBy(row => row.TargetObjectId)
            .ToDictionary(
                group => group.Key,
                group => group
                    .Select(row => new ForeignKeyInfo(
                        row.FkName,
                        row.SourceSchema,
                        row.SourceTable,
                        row.SourceColumn,
                        row.TargetSchema,
                        row.TargetTable,
                        row.TargetColumn))
                    .ToList());

        var relatedByObjectId = BuildRelatedLinks(foreignKeyRows);

        var dependencyRows = connection.Query<DependencyRow>(Sql.Dependencies).ToList();
        var dependenciesByObjectId = dependencyRows
            .GroupBy(row => row.ReferencedObjectId)
            .ToDictionary(
                group => group.Key,
                group => group
                    .Select(MapDependency)
                    .OrderBy(item => item.ObjectType)
                    .ThenBy(item => item.ObjectSchema)
                    .ThenBy(item => item.ObjectName)
                    .DistinctBy(item => $"{item.ObjectSchema}.{item.ObjectName}.{item.ObjectType}")
                    .ToList());

        var inferredByObjectId = BuildInferredLinks(
            tableByObjectId,
            columnNamesByObjectId,
            primaryKeysByObjectId,
            dependencyRows,
            foreignKeyRows);

        var views = connection.Query<CodeObjectRow>(Sql.Views)
            .Select(item => new DatabaseObjectSummary(
                TableId(item.SchemaName, item.ObjectName),
                item.SchemaName,
                item.ObjectName,
                DatabaseObjectType.View,
                "View discovered via sys.views metadata.",
                item.SchemaName,
                dependencyRows.Count(dep =>
                    dep.ReferencingSchema.Equals(item.SchemaName, StringComparison.OrdinalIgnoreCase) &&
                    dep.ReferencingObject.Equals(item.ObjectName, StringComparison.OrdinalIgnoreCase))))
            .ToList();

        var procedures = connection.Query<CodeObjectRow>(Sql.Procedures)
            .Select(item => new DatabaseObjectSummary(
                TableId(item.SchemaName, item.ObjectName),
                item.SchemaName,
                item.ObjectName,
                DatabaseObjectType.StoredProcedure,
                "Stored procedure discovered via sys.procedures metadata.",
                item.SchemaName,
                dependencyRows.Count(dep =>
                    dep.ReferencingSchema.Equals(item.SchemaName, StringComparison.OrdinalIgnoreCase) &&
                    dep.ReferencingObject.Equals(item.ObjectName, StringComparison.OrdinalIgnoreCase))))
            .ToList();

        var tableInfos = new Dictionary<string, TableInfo>(StringComparer.OrdinalIgnoreCase);
        var catalog = new List<DatabaseObjectSummary>();
        var columnSummaries = new List<DatabaseObjectSummary>();

        foreach (var row in tableRows)
        {
            var columns = columnsByObjectId.GetValueOrDefault(row.ObjectId, []);
            var pkColumns = primaryKeysByObjectId.GetValueOrDefault(row.ObjectId, []);
            var fksOut = foreignKeysOutByObjectId.GetValueOrDefault(row.ObjectId, []);
            var fksIn = foreignKeysInByObjectId.GetValueOrDefault(row.ObjectId, []);
            var related = relatedByObjectId.GetValueOrDefault(row.ObjectId, []);
            var inferred = inferredByObjectId.GetValueOrDefault(row.ObjectId, []);
            var dependencies = dependenciesByObjectId.GetValueOrDefault(row.ObjectId, []);
            var indexes = indexByObjectId.GetValueOrDefault(row.ObjectId, []);

            var summary = BuildTableSummary(columns.Count, pkColumns.Count, fksOut.Count, fksIn.Count, indexes.Count);
            var connectionScore = related.Count + inferred.Count + dependencies.Count + indexes.Count;
            var domain = row.SchemaName;
            var tableId = TableId(row.SchemaName, row.TableName);

            tableInfos[tableId] = new TableInfo(
                tableId,
                row.SchemaName,
                row.TableName,
                summary,
                domain,
                pkColumns,
                columns,
                fksOut,
                fksIn,
                row.RowCount,
                related,
                dependencies,
                inferred);

            catalog.Add(new DatabaseObjectSummary(
                tableId,
                row.SchemaName,
                row.TableName,
                DatabaseObjectType.Table,
                summary,
                domain,
                connectionScore));

            foreach (var column in columns)
            {
                columnSummaries.Add(new DatabaseObjectSummary(
                    $"{tableId}.{column.Name}",
                    row.SchemaName,
                    $"{row.TableName}.{column.Name}",
                    DatabaseObjectType.Column,
                    $"{column.DataType} {(column.IsNullable ? "nullable" : "not null")}",
                    domain,
                    connectionScore));
            }
        }

        catalog.AddRange(columnSummaries);
        catalog.AddRange(views);
        catalog.AddRange(procedures);

        var tableSummaries = catalog.Where(item => item.ObjectType == DatabaseObjectType.Table).ToList();

        var recentlyViewed = tableRows
            .OrderByDescending(item => item.ModifyDateUtc)
            .Take(5)
            .Select(item => tableSummaries.First(summary =>
                summary.Schema.Equals(item.SchemaName, StringComparison.OrdinalIgnoreCase) &&
                summary.Name.Equals(item.TableName, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        var topConnectedTables = tableSummaries
            .OrderByDescending(item => item.ConnectionScore)
            .ThenBy(item => item.Schema)
            .ThenBy(item => item.Name)
            .Take(5)
            .ToList();

        var domains = BuildDomains(tableSummaries, views, procedures);

        return new MetadataSnapshot(tableInfos, catalog, domains, recentlyViewed, topConnectedTables);
    }

    private static Dictionary<int, List<RelatedTableLink>> BuildRelatedLinks(IEnumerable<ForeignKeyRow> foreignKeys)
    {
        var related = new Dictionary<int, List<RelatedTableLink>>();

        foreach (var fk in foreignKeys)
        {
            var sourceReason = $"High confidence because FK {fk.FkName} enforces {fk.SourceColumn} -> {fk.TargetColumn}.";
            var targetReason = $"High confidence because FK {fk.FkName} enforces {fk.SourceColumn} -> {fk.TargetColumn}.";

            Add(related, fk.SourceObjectId, new RelatedTableLink(
                fk.TargetSchema,
                fk.TargetTable,
                "References",
                ConfidenceLevel.High,
                sourceReason,
                95,
                RelationshipSource.ForeignKey,
                false));

            Add(related, fk.TargetObjectId, new RelatedTableLink(
                fk.SourceSchema,
                fk.SourceTable,
                "Referenced by",
                ConfidenceLevel.High,
                targetReason,
                95,
                RelationshipSource.ForeignKey,
                false));
        }

        foreach (var pair in related)
        {
            pair.Value.Sort((a, b) =>
            {
                var schemaComparison = string.Compare(a.Schema, b.Schema, StringComparison.OrdinalIgnoreCase);
                if (schemaComparison != 0)
                {
                    return schemaComparison;
                }

                return string.Compare(a.Table, b.Table, StringComparison.OrdinalIgnoreCase);
            });
        }

        return related;

        static void Add(Dictionary<int, List<RelatedTableLink>> dictionary, int objectId, RelatedTableLink link)
        {
            if (!dictionary.TryGetValue(objectId, out var links))
            {
                links = [];
                dictionary[objectId] = links;
            }

            if (!links.Any(existing =>
                    existing.Schema.Equals(link.Schema, StringComparison.OrdinalIgnoreCase) &&
                    existing.Table.Equals(link.Table, StringComparison.OrdinalIgnoreCase) &&
                    existing.RelationshipType.Equals(link.RelationshipType, StringComparison.OrdinalIgnoreCase) &&
                    existing.Source == link.Source))
            {
                links.Add(link);
            }
        }
    }

    private static Dictionary<int, List<RelatedTableLink>> BuildInferredLinks(
        IReadOnlyDictionary<int, TableRow> tableByObjectId,
        IReadOnlyDictionary<int, List<string>> columnNamesByObjectId,
        IReadOnlyDictionary<int, List<string>> primaryKeysByObjectId,
        IReadOnlyList<DependencyRow> dependencyRows,
        IReadOnlyList<ForeignKeyRow> foreignKeyRows)
    {
        var fkPairSet = foreignKeyRows
            .Select(fk => ToUndirectedPair(fk.SourceObjectId, fk.TargetObjectId))
            .ToHashSet();

        var dependencyCandidates = BuildDependencyCandidates(tableByObjectId, dependencyRows, fkPairSet);
        var dependencyPairSet = dependencyCandidates
            .Select(candidate => ToUndirectedPair(candidate.SourceObjectId, candidate.TargetObjectId))
            .ToHashSet();

        var heuristicCandidates = BuildHeuristicCandidates(
            tableByObjectId,
            columnNamesByObjectId,
            primaryKeysByObjectId,
            fkPairSet,
            dependencyPairSet);

        var bestByDirectedPair = new Dictionary<(int Source, int Target), InferredCandidate>();

        foreach (var candidate in dependencyCandidates.Concat(heuristicCandidates))
        {
            var key = (candidate.SourceObjectId, candidate.TargetObjectId);

            if (!bestByDirectedPair.TryGetValue(key, out var existing) || candidate.ConfidenceScore > existing.ConfidenceScore)
            {
                bestByDirectedPair[key] = candidate;
            }
        }

        var output = new Dictionary<int, List<RelatedTableLink>>();

        foreach (var candidate in bestByDirectedPair.Values)
        {
            Add(output, candidate.SourceObjectId, new RelatedTableLink(
                candidate.TargetSchema,
                candidate.TargetTable,
                candidate.RelationshipType,
                candidate.Confidence,
                candidate.Reason,
                candidate.ConfidenceScore,
                candidate.Source,
                true));
        }

        foreach (var pair in output)
        {
            pair.Value.Sort((a, b) => b.ConfidenceScore.CompareTo(a.ConfidenceScore));
        }

        return output;

        static void Add(Dictionary<int, List<RelatedTableLink>> dictionary, int objectId, RelatedTableLink link)
        {
            if (!dictionary.TryGetValue(objectId, out var links))
            {
                links = [];
                dictionary[objectId] = links;
            }

            if (!links.Any(existing =>
                    existing.Schema.Equals(link.Schema, StringComparison.OrdinalIgnoreCase) &&
                    existing.Table.Equals(link.Table, StringComparison.OrdinalIgnoreCase) &&
                    existing.Source == link.Source &&
                    existing.RelationshipType.Equals(link.RelationshipType, StringComparison.OrdinalIgnoreCase)))
            {
                links.Add(link);
            }
        }
    }

    private static IReadOnlyList<InferredCandidate> BuildDependencyCandidates(
        IReadOnlyDictionary<int, TableRow> tableByObjectId,
        IReadOnlyList<DependencyRow> dependencyRows,
        IReadOnlySet<(int A, int B)> foreignKeyPairs)
    {
        var pairEvidence = new Dictionary<(int A, int B), PairEvidence>();

        var byReferencingObject = dependencyRows
            .GroupBy(row => row.ReferencingObjectId)
            .Select(group => new
            {
                ObjectIds = group
                    .Select(item => item.ReferencedObjectId)
                    .Where(tableByObjectId.ContainsKey)
                    .Distinct()
                    .ToList(),
                ObjectName = $"{group.First().ReferencingSchema}.{group.First().ReferencingObject}"
            })
            .Where(item => item.ObjectIds.Count > 1);

        foreach (var reference in byReferencingObject)
        {
            for (var i = 0; i < reference.ObjectIds.Count; i++)
            {
                for (var j = i + 1; j < reference.ObjectIds.Count; j++)
                {
                    var pair = ToUndirectedPair(reference.ObjectIds[i], reference.ObjectIds[j]);

                    if (!pairEvidence.TryGetValue(pair, out var evidence))
                    {
                        evidence = new PairEvidence(new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                        pairEvidence[pair] = evidence;
                    }

                    evidence.ObjectNames.Add(reference.ObjectName);
                }
            }
        }

        var candidates = new List<InferredCandidate>();

        foreach (var (pair, evidence) in pairEvidence)
        {
            if (foreignKeyPairs.Contains(pair))
            {
                continue;
            }

            if (!tableByObjectId.TryGetValue(pair.A, out var tableA) || !tableByObjectId.TryGetValue(pair.B, out var tableB))
            {
                continue;
            }

            var count = evidence.ObjectNames.Count;
            var score = count >= 3 ? 82 : count == 2 ? 74 : 64;
            var sample = string.Join(", ", evidence.ObjectNames.Take(3));
            var reason = $"Medium confidence: co-referenced in {count} SQL object(s) via sys.sql_expression_dependencies ({sample}).";

            candidates.Add(new InferredCandidate(
                pair.A,
                pair.B,
                tableA.SchemaName,
                tableA.TableName,
                tableB.SchemaName,
                tableB.TableName,
                "n/a",
                "n/a",
                "Dependency co-usage",
                RelationshipSource.DependencyPattern,
                score,
                ConfidenceLevel.Medium,
                reason));

            candidates.Add(new InferredCandidate(
                pair.B,
                pair.A,
                tableB.SchemaName,
                tableB.TableName,
                tableA.SchemaName,
                tableA.TableName,
                "n/a",
                "n/a",
                "Dependency co-usage",
                RelationshipSource.DependencyPattern,
                score,
                ConfidenceLevel.Medium,
                reason));
        }

        return candidates;
    }

    private static IReadOnlyList<InferredCandidate> BuildHeuristicCandidates(
        IReadOnlyDictionary<int, TableRow> tableByObjectId,
        IReadOnlyDictionary<int, List<string>> columnNamesByObjectId,
        IReadOnlyDictionary<int, List<string>> primaryKeysByObjectId,
        IReadOnlySet<(int A, int B)> foreignKeyPairs,
        IReadOnlySet<(int A, int B)> dependencyPairs)
    {
        var bestByDirectedPair = new Dictionary<(int Source, int Target), InferredCandidate>();

        foreach (var source in tableByObjectId.Values)
        {
            var sourceColumns = columnNamesByObjectId.GetValueOrDefault(source.ObjectId, []);

            foreach (var sourceColumn in sourceColumns)
            {
                if (!sourceColumn.EndsWith("Id", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (var target in tableByObjectId.Values)
                {
                    if (source.ObjectId == target.ObjectId)
                    {
                        continue;
                    }

                    var undirected = ToUndirectedPair(source.ObjectId, target.ObjectId);
                    if (foreignKeyPairs.Contains(undirected) || dependencyPairs.Contains(undirected))
                    {
                        continue;
                    }

                    var targetPrimaryKeys = primaryKeysByObjectId.GetValueOrDefault(target.ObjectId, []);
                    if (targetPrimaryKeys.Count == 0)
                    {
                        continue;
                    }

                    var exactPkMatch = targetPrimaryKeys.Any(pk => pk.Equals(sourceColumn, StringComparison.OrdinalIgnoreCase));
                    var namePatternMatch = sourceColumn.Equals($"{Singularize(target.TableName)}Id", StringComparison.OrdinalIgnoreCase) ||
                                           sourceColumn.Equals($"{target.TableName}Id", StringComparison.OrdinalIgnoreCase);

                    if (!exactPkMatch && !namePatternMatch)
                    {
                        continue;
                    }

                    var score = exactPkMatch ? 38 : 30;
                    var reason = exactPkMatch
                        ? $"Low confidence heuristic: column '{sourceColumn}' in {source.SchemaName}.{source.TableName} matches primary key naming in {target.SchemaName}.{target.TableName}."
                        : $"Low confidence heuristic: column '{sourceColumn}' in {source.SchemaName}.{source.TableName} follows target table naming for {target.SchemaName}.{target.TableName}.";

                    var candidate = new InferredCandidate(
                        source.ObjectId,
                        target.ObjectId,
                        source.SchemaName,
                        source.TableName,
                        target.SchemaName,
                        target.TableName,
                        sourceColumn,
                        exactPkMatch ? sourceColumn : "n/a",
                        "Naming heuristic",
                        RelationshipSource.Heuristic,
                        score,
                        ConfidenceLevel.Low,
                        reason);

                    var key = (candidate.SourceObjectId, candidate.TargetObjectId);
                    if (!bestByDirectedPair.TryGetValue(key, out var existing) || candidate.ConfidenceScore > existing.ConfidenceScore)
                    {
                        bestByDirectedPair[key] = candidate;
                    }
                }
            }
        }

        return bestByDirectedPair.Values.ToList();
    }

    private SqlConnection CreateOpenReadOnlyConnection()
    {
        var connectionStringName = string.IsNullOrWhiteSpace(_options.ConnectionStringName)
            ? "CampusNetCorporate"
            : _options.ConnectionStringName;

        var rawConnectionString = _configuration.GetConnectionString(connectionStringName);

        if (string.IsNullOrWhiteSpace(rawConnectionString) &&
            connectionStringName.Equals("CampusNetCorporate", StringComparison.OrdinalIgnoreCase))
        {
            rawConnectionString = _configuration.GetConnectionString("LegacySqlServer");
        }

        if (string.IsNullOrWhiteSpace(rawConnectionString))
        {
            throw new InvalidOperationException(
                $"Missing connection string '{connectionStringName}'. Configure it under ConnectionStrings in appsettings.");
        }

        var builder = new SqlConnectionStringBuilder(rawConnectionString)
        {
            ApplicationIntent = ApplicationIntent.ReadOnly,
            ApplicationName = "DbKnowledgePortal.Metadata"
        };

        var connection = new SqlConnection(builder.ConnectionString);
        connection.Open();
        return connection;
    }

    private static DependencyInfo MapDependency(DependencyRow row)
    {
        var objectType = row.ReferencingType.Equals("V", StringComparison.OrdinalIgnoreCase)
            ? DatabaseObjectType.View
            : DatabaseObjectType.StoredProcedure;

        return new DependencyInfo(
            row.ReferencingSchema,
            row.ReferencingObject,
            objectType,
            "Reads",
            "Dependency discovered via sys.sql_expression_dependencies.");
    }

    private static ColumnInfo MapColumn(ColumnRow row)
    {
        return new ColumnInfo(
            row.ColumnName,
            FormatSqlType(row.TypeName, row.MaxLength, row.Precision, row.Scale),
            row.IsNullable,
            "Column discovered from sys.columns metadata.");
    }

    private static IReadOnlyList<DomainGroup> BuildDomains(
        IReadOnlyList<DatabaseObjectSummary> tables,
        IReadOnlyList<DatabaseObjectSummary> views,
        IReadOnlyList<DatabaseObjectSummary> procedures)
    {
        var schemaKeys = tables.Select(item => item.Schema)
            .Concat(views.Select(item => item.Schema))
            .Concat(procedures.Select(item => item.Schema))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(item => item, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return schemaKeys.Select(schema =>
        {
            var highlights = tables
                .Where(item => item.Schema.Equals(schema, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(item => item.ConnectionScore)
                .Take(3)
                .Select(item => item.Id)
                .ToList();

            return new DomainGroup(
                schema,
                ToDisplayName(schema),
                $"Schema-based grouping for '{schema}' objects.",
                tables.Count(item => item.Schema.Equals(schema, StringComparison.OrdinalIgnoreCase)),
                views.Count(item => item.Schema.Equals(schema, StringComparison.OrdinalIgnoreCase)),
                procedures.Count(item => item.Schema.Equals(schema, StringComparison.OrdinalIgnoreCase)),
                highlights);
        }).ToList();
    }

    private static string BuildTableSummary(
        int columnCount,
        int primaryKeyColumnCount,
        int outgoingForeignKeys,
        int incomingForeignKeys,
        int indexCount)
    {
        return $"{columnCount} columns, {primaryKeyColumnCount} PK columns, {outgoingForeignKeys} outgoing FK, {incomingForeignKeys} incoming FK, {indexCount} indexes.";
    }

    private static string ToDisplayName(string schema)
    {
        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(schema.Replace('_', ' '));
    }

    private static string Singularize(string value)
    {
        if (value.EndsWith("ies", StringComparison.OrdinalIgnoreCase) && value.Length > 3)
        {
            return value[..^3] + "y";
        }

        if (value.EndsWith("ses", StringComparison.OrdinalIgnoreCase) && value.Length > 3)
        {
            return value[..^2];
        }

        if (value.EndsWith("s", StringComparison.OrdinalIgnoreCase) && value.Length > 1)
        {
            return value[..^1];
        }

        return value;
    }

    private static (int A, int B) ToUndirectedPair(int first, int second)
    {
        return first < second ? (first, second) : (second, first);
    }

    private static string TableId(string schema, string table) => $"{schema}.{table}";

    private static string FormatSqlType(string typeName, short maxLength, byte precision, byte scale)
    {
        return typeName.ToLowerInvariant() switch
        {
            "varchar" or "char" or "varbinary" or "binary" => $"{typeName}({DisplayLength(maxLength)})",
            "nvarchar" or "nchar" => $"{typeName}({DisplayLength(maxLength / 2)})",
            "decimal" or "numeric" => $"{typeName}({precision},{scale})",
            "datetime2" or "datetimeoffset" or "time" => $"{typeName}({scale})",
            _ => typeName
        };

        static string DisplayLength(int length) => length < 0 ? "max" : length.ToString(CultureInfo.InvariantCulture);
    }

    private sealed record MetadataSnapshot(
        IReadOnlyDictionary<string, TableInfo> Tables,
        IReadOnlyList<DatabaseObjectSummary> Catalog,
        IReadOnlyList<DomainGroup> Domains,
        IReadOnlyList<DatabaseObjectSummary> RecentlyViewed,
        IReadOnlyList<DatabaseObjectSummary> TopConnectedTables);

    private sealed record TableIndex(
        string Name,
        string TypeDescription,
        bool IsUnique,
        IReadOnlyList<string> Columns);

    private sealed record PairEvidence(HashSet<string> ObjectNames);

    private sealed record InferredCandidate(
        int SourceObjectId,
        int TargetObjectId,
        string SourceSchema,
        string SourceTable,
        string TargetSchema,
        string TargetTable,
        string SourceColumn,
        string TargetColumn,
        string RelationshipType,
        RelationshipSource Source,
        int ConfidenceScore,
        ConfidenceLevel Confidence,
        string Reason);

    private sealed record TableRow(int ObjectId, string SchemaName, string TableName, long RowCount, DateTime ModifyDateUtc);

    private sealed record ColumnRow(
        int ObjectId,
        int ColumnId,
        string ColumnName,
        string TypeName,
        short MaxLength,
        byte Precision,
        byte Scale,
        bool IsNullable);

    private sealed record PrimaryKeyRow(int ObjectId, int KeyOrdinal, string ColumnName);

    private sealed record ForeignKeyRow(
        string FkName,
        int SourceObjectId,
        string SourceSchema,
        string SourceTable,
        string SourceColumn,
        int TargetObjectId,
        string TargetSchema,
        string TargetTable,
        string TargetColumn);

    private sealed record IndexRow(
        int ObjectId,
        string IndexName,
        string TypeDesc,
        bool IsUnique,
        int KeyOrdinal,
        string ColumnName);

    private sealed record DependencyRow(
        int ReferencedObjectId,
        int ReferencingObjectId,
        string ReferencingSchema,
        string ReferencingObject,
        string ReferencingType);

    private sealed record CodeObjectRow(int ObjectId, string SchemaName, string ObjectName);

    private static class Sql
    {
        public const string Tables = """
            SELECT
                t.object_id AS ObjectId,
                s.name AS SchemaName,
                t.name AS TableName,
                CAST(ISNULL(SUM(p.rows), 0) AS bigint) AS [RowCount],
                t.modify_date AS ModifyDateUtc
            FROM sys.tables AS t
            INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id
            LEFT JOIN sys.partitions AS p
                ON p.object_id = t.object_id
               AND p.index_id IN (0, 1)
            WHERE t.is_ms_shipped = 0
            GROUP BY t.object_id, s.name, t.name, t.modify_date;
            """;

        public const string Columns = """
            SELECT
                c.object_id AS ObjectId,
                c.column_id AS ColumnId,
                c.name AS ColumnName,
                ty.name AS TypeName,
                c.max_length AS MaxLength,
                c.precision AS Precision,
                c.scale AS Scale,
                c.is_nullable AS IsNullable
            FROM sys.columns AS c
            INNER JOIN sys.tables AS t ON t.object_id = c.object_id
            INNER JOIN sys.types AS ty ON ty.user_type_id = c.user_type_id
            WHERE t.is_ms_shipped = 0;
            """;

        public const string PrimaryKeys = """
            SELECT
                kc.parent_object_id AS ObjectId,
                CAST(ic.key_ordinal AS int) AS KeyOrdinal,
                c.name AS ColumnName
            FROM sys.key_constraints AS kc
            INNER JOIN sys.index_columns AS ic
                ON ic.object_id = kc.parent_object_id
               AND ic.index_id = kc.unique_index_id
            INNER JOIN sys.columns AS c
                ON c.object_id = ic.object_id
               AND c.column_id = ic.column_id
            INNER JOIN sys.tables AS t ON t.object_id = kc.parent_object_id
            WHERE kc.type = 'PK'
              AND t.is_ms_shipped = 0;
            """;

        public const string ForeignKeys = """
            SELECT
                fk.name AS FkName,
                srct.object_id AS SourceObjectId,
                srcs.name AS SourceSchema,
                srct.name AS SourceTable,
                srcc.name AS SourceColumn,
                tgtt.object_id AS TargetObjectId,
                tgts.name AS TargetSchema,
                tgtt.name AS TargetTable,
                tgtc.name AS TargetColumn
            FROM sys.foreign_keys AS fk
            INNER JOIN sys.foreign_key_columns AS fkc ON fk.object_id = fkc.constraint_object_id
            INNER JOIN sys.tables AS srct ON srct.object_id = fk.parent_object_id
            INNER JOIN sys.schemas AS srcs ON srcs.schema_id = srct.schema_id
            INNER JOIN sys.columns AS srcc
                ON srcc.object_id = fkc.parent_object_id
               AND srcc.column_id = fkc.parent_column_id
            INNER JOIN sys.tables AS tgtt ON tgtt.object_id = fk.referenced_object_id
            INNER JOIN sys.schemas AS tgts ON tgts.schema_id = tgtt.schema_id
            INNER JOIN sys.columns AS tgtc
                ON tgtc.object_id = fkc.referenced_object_id
               AND tgtc.column_id = fkc.referenced_column_id
            WHERE srct.is_ms_shipped = 0
              AND tgtt.is_ms_shipped = 0;
            """;

        public const string Indexes = """
            SELECT
                i.object_id AS ObjectId,
                i.name AS IndexName,
                i.type_desc AS TypeDesc,
                i.is_unique AS IsUnique,
                CAST(ic.key_ordinal AS int) AS KeyOrdinal,
                c.name AS ColumnName
            FROM sys.indexes AS i
            INNER JOIN sys.index_columns AS ic
                ON ic.object_id = i.object_id
               AND ic.index_id = i.index_id
            INNER JOIN sys.columns AS c
                ON c.object_id = ic.object_id
               AND c.column_id = ic.column_id
            INNER JOIN sys.tables AS t ON t.object_id = i.object_id
            WHERE t.is_ms_shipped = 0
              AND i.is_hypothetical = 0
              AND i.name IS NOT NULL
              AND ic.is_included_column = 0;
            """;

        public const string Views = """
            SELECT
                v.object_id AS ObjectId,
                s.name AS SchemaName,
                v.name AS ObjectName
            FROM sys.views AS v
            INNER JOIN sys.schemas AS s ON s.schema_id = v.schema_id
            WHERE v.is_ms_shipped = 0;
            """;

        public const string Procedures = """
            SELECT
                p.object_id AS ObjectId,
                s.name AS SchemaName,
                p.name AS ObjectName
            FROM sys.procedures AS p
            INNER JOIN sys.schemas AS s ON s.schema_id = p.schema_id
            WHERE p.is_ms_shipped = 0;
            """;

        public const string Dependencies = """
            SELECT DISTINCT
                sed.referenced_id AS ReferencedObjectId,
                ro.object_id AS ReferencingObjectId,
                rs.name AS ReferencingSchema,
                ro.name AS ReferencingObject,
                ro.type AS ReferencingType
            FROM sys.sql_expression_dependencies AS sed
            INNER JOIN sys.objects AS ro ON ro.object_id = sed.referencing_id
            INNER JOIN sys.schemas AS rs ON rs.schema_id = ro.schema_id
            INNER JOIN sys.tables AS rt ON rt.object_id = sed.referenced_id
            WHERE rt.is_ms_shipped = 0
              AND ro.type IN ('V', 'P', 'PC')
              AND sed.referenced_id IS NOT NULL;
            """;
    }
}
