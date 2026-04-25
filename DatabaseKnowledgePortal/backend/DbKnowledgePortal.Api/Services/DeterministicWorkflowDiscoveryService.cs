using System.Text.RegularExpressions;
using DbKnowledgePortal.Api.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace DbKnowledgePortal.Api.Services;

public sealed class DeterministicWorkflowDiscoveryService : IWorkflowDiscoveryService
{
    private const string CacheKey = "workflow-discovery-v1";

    private static readonly IReadOnlyList<string> DiscoveryRules =
    [
        "W1 Workflow seed: API endpoint action + primary entity token (from route/handler/DB references).",
        "W2 Workflow steps: pre-actions (validate/check/get), main action, then post-actions (process/send/cancel) within same entity cluster.",
        "W3 Preconditions: DB foreign-key targets from referenced tables + multi-entity action dependencies.",
        "W4 Field requirements: DTO class properties with [Required]/required keyword + XML binding field/path metadata linked to API.",
        "W5 Artifact links: deterministic API endpoint, DB object, XML document, and XML binding links with evidence and confidence.",
        "W6 Search and feature recipe scoring: deterministic token overlap across workflow intent, tags, steps, prerequisites, and fields."
    ];

    private static readonly Regex ClassRegex = new(
        @"\b(?:class|record)\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)",
        RegexOptions.Compiled);

    private static readonly Regex PropertyRegex = new(
        @"public\s+(?<requiredKeyword>required\s+)?(?<type>[A-Za-z_][A-Za-z0-9_\.<>\?,\[\]]*)\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*\{",
        RegexOptions.Compiled);

    private static readonly Regex TokenRegex = new(
        @"[A-Za-z_][A-Za-z0-9_]*",
        RegexOptions.Compiled);

    private static readonly Regex TokenPartRegex = new(
        @"[A-Z]?[a-z]+|[A-Z]+(?![a-z])|\d+",
        RegexOptions.Compiled);

    private static readonly HashSet<string> ExcludedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", "bin", "obj", "node_modules", "packages", "_Archive", "TestResults"
    };

    private static readonly HashSet<string> ActionTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "create", "add", "assign", "book", "register", "cancel", "delete", "remove", "update", "edit",
        "cancellation", "cancelation", "validate", "verify", "check", "get", "list", "find", "search", "process", "send", "notify",
        "copy", "calculate", "approve", "reject"
    };

    private static readonly HashSet<string> SeedActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "create", "add", "assign", "book", "register", "process", "cancel"
    };

    private static readonly HashSet<string> PreActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "validate", "verify", "check", "get", "list", "find", "search"
    };

    private static readonly HashSet<string> PostActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "process", "send", "notify", "approve", "reject", "cancel"
    };

    private static readonly HashSet<string> FieldBindingKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        "Field", "Binding", "EntityReference"
    };

    private static readonly HashSet<string> NoiseTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "api", "controller", "service", "request", "response", "data", "value", "values", "model", "dto",
        "command", "type", "item", "items", "with", "for", "from", "to", "by", "all", "new", "json", "xml",
        "campusnetcorporate", "corporate", "net", "suggest"
    };

    private static readonly Dictionary<string, string> CanonicalVerbMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["add"] = "create",
        ["register"] = "assign",
        ["book"] = "assign",
        ["remove"] = "cancel",
        ["delete"] = "cancel",
        ["cancellation"] = "cancel",
        ["cancelation"] = "cancel",
        ["notify"] = "send",
        ["verify"] = "validate",
        ["check"] = "validate",
        ["find"] = "get",
        ["list"] = "get",
        ["search"] = "get",
        ["edit"] = "update"
    };

    private static readonly Dictionary<string, string> EntityAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["eventparticipant"] = "Participant",
        ["participant"] = "Participant",
        ["actor"] = "Participant",
        ["orderitem"] = "OrderItem",
        ["productevent"] = "CourseEvent",
        ["event"] = "Event",
        ["mail"] = "Mail",
        ["externalreference"] = "ExternalReference",
        ["campu"] = "Campus",
        ["campus"] = "Campus",
        ["addre"] = "Address",
        ["addres"] = "Address",
        ["addresse"] = "Address",
        ["address"] = "Address"
    };

    private static readonly HashSet<string> WeakEntityTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "data", "value", "values", "result", "results", "response", "request", "service", "operation"
    };

    private static readonly Dictionary<string, string[]> QuerySynonyms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["book"] = new[] { "assign", "register", "order" },
        ["booking"] = new[] { "book", "order", "assign" },
        ["course"] = new[] { "event", "productevent", "orderitem" },
        ["participant"] = new[] { "actor", "eventparticipant" },
        ["enroll"] = new[] { "register", "book", "assign" }
    };

    private readonly WorkflowDiscoveryOptions _options;
    private readonly IMemoryCache _cache;
    private readonly ICrossLayerMappingService _crossLayerMappingService;
    private readonly IMetadataCatalogService _metadataCatalogService;

    public DeterministicWorkflowDiscoveryService(
        IOptions<WorkflowDiscoveryOptions> options,
        IMemoryCache cache,
        ICrossLayerMappingService crossLayerMappingService,
        IMetadataCatalogService metadataCatalogService)
    {
        _options = options.Value;
        _cache = cache;
        _crossLayerMappingService = crossLayerMappingService;
        _metadataCatalogService = metadataCatalogService;
    }

    public WorkflowDiscoveryResult GetDiscovery()
    {
        return _cache.GetOrCreate(CacheKey, entry =>
        {
            var ttlSeconds = Math.Clamp(_options.CacheDurationSeconds, 30, 3600);
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(ttlSeconds);
            return BuildDiscovery();
        }) ?? new WorkflowDiscoveryResult(DateTimeOffset.UtcNow, DiscoveryRules, Array.Empty<WorkflowInfo>(), new[] { "Workflow discovery cache returned no result." });
    }

    public WorkflowInfo? GetWorkflow(string workflowId)
    {
        var discovery = GetDiscovery();
        return discovery.Workflows.FirstOrDefault(item => item.WorkflowId.Equals(workflowId, StringComparison.OrdinalIgnoreCase));
    }

    public WorkflowCatalogResult GetCatalog(string? groupBy, string? sortBy, string? query, int maxResults)
    {
        var discovery = GetDiscovery();
        var normalizedGroupBy = NormalizeGroupBy(groupBy);
        var normalizedSortBy = NormalizeSortBy(sortBy);
        var queryTokens = string.IsNullOrWhiteSpace(query) ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : ExpandQueryTokens(query);

        var entries = discovery.Workflows
            .Select(workflow => BuildCatalogEntry(workflow, queryTokens))
            .ToList();

        var sortedEntries = SortCatalogEntries(entries, normalizedSortBy);

        var limit = maxResults <= 0 ? sortedEntries.Count : Math.Clamp(maxResults, 1, 500);
        var sliced = sortedEntries.Take(limit).ToList();
        var groups = BuildCatalogGroups(sliced, normalizedGroupBy);
        var verbSummary = BuildCatalogSummary(sliced, item => item.PrimaryVerb);
        var entitySummary = BuildCatalogSummary(sliced, item => item.PrimaryEntity);
        var weakWorkflows = sliced
            .Where(item => IsWeakWorkflow(item))
            .OrderBy(item => item.ConfidenceScore)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Take(25)
            .ToList();
        var duplicateHints = BuildDuplicateHints(discovery.Workflows)
            .Take(25)
            .ToList();

        return new WorkflowCatalogResult(
            discovery.GeneratedAtUtc,
            normalizedGroupBy,
            normalizedSortBy,
            string.IsNullOrWhiteSpace(query) ? null : query,
            sliced.Count,
            sliced,
            groups,
            verbSummary,
            entitySummary,
            weakWorkflows,
            duplicateHints,
            DiscoveryRules,
            discovery.Warnings);
    }

    public WorkflowReviewSummaryResult GetReviewSummary(IReadOnlyList<string> workflowIds, int maxItems)
    {
        var discovery = GetDiscovery();
        var selectedIds = workflowIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var selected = selectedIds.Count == 0
            ? discovery.Workflows
            : discovery.Workflows
                .Where(workflow => selectedIds.Contains(workflow.WorkflowId, StringComparer.OrdinalIgnoreCase))
                .ToList();

        var missing = selectedIds
            .Where(id => selected.All(workflow => !workflow.WorkflowId.Equals(id, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var limit = Math.Clamp(maxItems, 1, 20);
        var summary = selected
            .OrderByDescending(item => item.ConfidenceScore)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Select(workflow => BuildReviewSummaryEntry(workflow, limit))
            .ToList();

        return new WorkflowReviewSummaryResult(
            discovery.GeneratedAtUtc,
            selectedIds.Count,
            summary.Count,
            missing,
            summary,
            DiscoveryRules,
            discovery.Warnings);
    }

    public WorkflowComparisonResult? CompareWorkflows(string leftWorkflowId, string rightWorkflowId, int maxItems)
    {
        if (string.IsNullOrWhiteSpace(leftWorkflowId) || string.IsNullOrWhiteSpace(rightWorkflowId))
        {
            return null;
        }

        var discovery = GetDiscovery();
        var left = discovery.Workflows.FirstOrDefault(item => item.WorkflowId.Equals(leftWorkflowId, StringComparison.OrdinalIgnoreCase));
        var right = discovery.Workflows.FirstOrDefault(item => item.WorkflowId.Equals(rightWorkflowId, StringComparison.OrdinalIgnoreCase));
        if (left is null || right is null)
        {
            return null;
        }

        var limit = Math.Clamp(maxItems, 1, 30);
        var leftSummary = BuildReviewSummaryEntry(left, limit);
        var rightSummary = BuildReviewSummaryEntry(right, limit);

        var leftRoutes = left.Steps.Select(step => $"{step.HttpMethod} {step.RouteTemplate}").ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rightRoutes = right.Steps.Select(step => $"{step.HttpMethod} {step.RouteTemplate}").ToHashSet(StringComparer.OrdinalIgnoreCase);

        var leftPreconditions = left.Preconditions.Select(item => item.EntityId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rightPreconditions = right.Preconditions.Select(item => item.EntityId).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var leftRequiredFields = left.FieldRequirements.Where(item => item.IsRequired).Select(item => item.FieldName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rightRequiredFields = right.FieldRequirements.Where(item => item.IsRequired).Select(item => item.FieldName).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var notes = new List<string>
        {
            $"Confidence delta: {left.ConfidenceScore - right.ConfidenceScore}.",
            $"Step count delta: {left.Steps.Count - right.Steps.Count}.",
            $"Precondition delta: {left.Preconditions.Count - right.Preconditions.Count}.",
            $"Required field delta: {leftRequiredFields.Count - rightRequiredFields.Count}."
        };

        return new WorkflowComparisonResult(
            discovery.GeneratedAtUtc,
            leftSummary,
            rightSummary,
            leftRoutes.Intersect(rightRoutes, StringComparer.OrdinalIgnoreCase).OrderBy(item => item, StringComparer.OrdinalIgnoreCase).Take(limit).ToList(),
            leftRoutes.Except(rightRoutes, StringComparer.OrdinalIgnoreCase).OrderBy(item => item, StringComparer.OrdinalIgnoreCase).Take(limit).ToList(),
            rightRoutes.Except(leftRoutes, StringComparer.OrdinalIgnoreCase).OrderBy(item => item, StringComparer.OrdinalIgnoreCase).Take(limit).ToList(),
            leftPreconditions.Intersect(rightPreconditions, StringComparer.OrdinalIgnoreCase).OrderBy(item => item, StringComparer.OrdinalIgnoreCase).Take(limit).ToList(),
            leftPreconditions.Except(rightPreconditions, StringComparer.OrdinalIgnoreCase).OrderBy(item => item, StringComparer.OrdinalIgnoreCase).Take(limit).ToList(),
            rightPreconditions.Except(leftPreconditions, StringComparer.OrdinalIgnoreCase).OrderBy(item => item, StringComparer.OrdinalIgnoreCase).Take(limit).ToList(),
            leftRequiredFields.Intersect(rightRequiredFields, StringComparer.OrdinalIgnoreCase).OrderBy(item => item, StringComparer.OrdinalIgnoreCase).Take(limit).ToList(),
            leftRequiredFields.Except(rightRequiredFields, StringComparer.OrdinalIgnoreCase).OrderBy(item => item, StringComparer.OrdinalIgnoreCase).Take(limit).ToList(),
            rightRequiredFields.Except(leftRequiredFields, StringComparer.OrdinalIgnoreCase).OrderBy(item => item, StringComparer.OrdinalIgnoreCase).Take(limit).ToList(),
            notes);
    }

    public FeatureRecipe? GetWorkflowRecipe(string workflowId, string? queryHint)
    {
        var workflow = GetWorkflow(workflowId);
        if (workflow is null)
        {
            return null;
        }

        var query = string.IsNullOrWhiteSpace(queryHint) ? workflow.Name : queryHint;
        var score = Math.Clamp(workflow.ConfidenceScore + 5, 1, 250);
        var matchedTerms = BuildRecipeMatchedTerms(query, workflow);

        return BuildFeatureRecipe(query, workflow, score, matchedTerms);
    }

    public WorkflowSearchResult SearchWorkflows(string query, int maxResults)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            var discovery = GetDiscovery();
            return new WorkflowSearchResult(
                discovery.GeneratedAtUtc,
                query ?? string.Empty,
                0,
                Array.Empty<WorkflowSearchMatch>(),
                DiscoveryRules,
                discovery.Warnings);
        }

        var discoveryResult = GetCatalog("none", "relevance", query, Math.Clamp(maxResults, 1, 50));
        var queryTokens = ExpandQueryTokens(query);
        var matches = discoveryResult.Workflows
            .Where(item => item.RelevanceScore > 0)
            .Select(entry => new WorkflowSearchMatch(
                entry.WorkflowId,
                entry.Name,
                entry.Intent,
                entry.RelevanceScore,
            ExtractMatchedTerms(entry, queryTokens),
                entry.ConfidenceScore,
                entry.StepCount,
                entry.PreconditionCount,
                entry.FieldRequirementCount))
            .OrderByDescending(item => item.MatchScore)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Clamp(maxResults, 1, 50))
            .ToList();

        return new WorkflowSearchResult(
            discoveryResult.GeneratedAtUtc,
            query,
            matches.Count,
            matches,
            DiscoveryRules,
            discoveryResult.Warnings);
    }

    public FeatureRecipeResult SearchFeatureRecipes(string query, int maxResults)
    {
        var limit = Math.Clamp(maxResults, 1, Math.Max(1, _options.MaxRecipesReturned));
        var discovery = GetDiscovery();
        var workflowById = discovery.Workflows.ToDictionary(item => item.WorkflowId, item => item, StringComparer.OrdinalIgnoreCase);
        var workflowMatches = SearchWorkflows(query, limit).Matches;

        var recipes = workflowMatches
            .Where(match => workflowById.ContainsKey(match.WorkflowId))
            .Select(match => BuildFeatureRecipe(query, workflowById[match.WorkflowId], match.MatchScore, match.MatchedTerms))
            .OrderByDescending(item => item.MatchScore)
            .ThenBy(item => item.WorkflowName, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .ToList();

        return new FeatureRecipeResult(
            discovery.GeneratedAtUtc,
            query,
            recipes.Count,
            recipes,
            DiscoveryRules,
            discovery.Warnings);
    }

    private WorkflowDiscoveryResult BuildDiscovery()
    {
        var warnings = new List<string>();
        var crossLayer = _crossLayerMappingService.GetDiscovery();
        warnings.AddRange(crossLayer.Warnings);

        var dtoFieldMap = BuildDtoFieldMap(warnings);
        var xmlBindingById = crossLayer.XmlBindings.ToDictionary(item => item.BindingId, item => item, StringComparer.OrdinalIgnoreCase);
        var xmlDocById = crossLayer.XmlDocuments.ToDictionary(item => item.DocumentId, item => item, StringComparer.OrdinalIgnoreCase);

        var descriptors = crossLayer.ApiEndpoints
            .Select(BuildOperationDescriptor)
            .Where(item => item.MainEntity.Length > 0)
            .ToList();

        var workflowCandidates = new List<WorkflowInfo>();

        foreach (var seed in descriptors)
        {
            var relatedDescriptors = descriptors
                .Where(candidate =>
                    candidate.Endpoint.EndpointId.Equals(seed.Endpoint.EndpointId, StringComparison.OrdinalIgnoreCase) ||
                    IsSameCluster(seed, candidate))
                .ToList();

            var steps = BuildWorkflowSteps(seed, relatedDescriptors);
            if (steps.Count == 0)
            {
                continue;
            }

            var endpointIds = steps.Select(item => item.ApiEndpointId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var dbObjects = relatedDescriptors
                .Where(item => endpointIds.Contains(item.Endpoint.EndpointId))
                .SelectMany(item => item.Endpoint.ReferencedDbObjects)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(item => item, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var preconditions = BuildPreconditions(seed, dbObjects);
            var artifactLinks = BuildArtifactLinks(seed, crossLayer, xmlBindingById, xmlDocById, endpointIds, dbObjects)
                .Take(Math.Clamp(_options.MaxArtifactLinksPerWorkflow, 20, 80))
                .ToList();
            var fieldRequirements = BuildFieldRequirements(seed, dtoFieldMap, crossLayer, xmlBindingById, endpointIds, preconditions);

            var workflowId = BuildWorkflowId(seed);
            var name = BuildWorkflowName(seed);
            var intent = BuildWorkflowIntent(seed);
            var tags = BuildTags(seed, relatedDescriptors, dbObjects);
            var evidence = BuildWorkflowEvidence(seed, steps, preconditions, fieldRequirements, artifactLinks);
            var confidence = AdjustConfidenceForEntity(
                CalculateWorkflowConfidence(steps, preconditions, fieldRequirements, artifactLinks),
                seed.MainEntity);
            var reason = BuildWorkflowReason(seed, preconditions, fieldRequirements, artifactLinks);

            workflowCandidates.Add(new WorkflowInfo(
                workflowId,
                name,
                seed.Action,
                seed.MainEntity,
                intent,
                $"Deterministic process model inferred from {steps.Count} API step(s), {dbObjects.Count} DB artifact(s), and {artifactLinks.Count(item => item.ArtifactType.Equals("XmlDocument", StringComparison.OrdinalIgnoreCase) || item.ArtifactType.Equals("XmlBinding", StringComparison.OrdinalIgnoreCase))} XML artifact link(s).",
                tags,
                confidence,
                "WorkflowInventoryInference",
                reason,
                steps,
                preconditions,
                fieldRequirements,
                artifactLinks,
                evidence));
        }

        var distinctWorkflows = workflowCandidates
            .GroupBy(item => item.WorkflowId, StringComparer.OrdinalIgnoreCase)
            .Select(MergeWorkflowGroup)
            .OrderByDescending(item => item.ConfidenceScore)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new WorkflowDiscoveryResult(
            DateTimeOffset.UtcNow,
            DiscoveryRules,
            distinctWorkflows,
            warnings.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToList());
    }

    private IReadOnlyDictionary<string, IReadOnlyList<DtoFieldInfo>> BuildDtoFieldMap(ICollection<string> warnings)
    {
        var map = new Dictionary<string, List<DtoFieldInfo>>(StringComparer.OrdinalIgnoreCase);
        var files = EnumerateApiFiles(_options.ApiSourcePath, warnings);

        foreach (var file in files)
        {
            string[] lines;
            try
            {
                lines = File.ReadAllLines(file);
            }
            catch (Exception ex)
            {
                warnings.Add($"Failed to read DTO source file '{file}': {ex.Message}");
                continue;
            }

            string? currentClass = null;
            var pendingAttributes = new List<string>();

            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                if (line.Length == 0)
                {
                    pendingAttributes.Clear();
                    continue;
                }

                var classMatch = ClassRegex.Match(line);
                if (classMatch.Success)
                {
                    var className = classMatch.Groups["name"].Value;
                    currentClass = IsDtoType(className) ? className : null;
                    pendingAttributes.Clear();
                    continue;
                }

                if (line.StartsWith("[", StringComparison.Ordinal))
                {
                    pendingAttributes.Add(line);
                    continue;
                }

                if (currentClass is null)
                {
                    pendingAttributes.Clear();
                    continue;
                }

                var propertyMatch = PropertyRegex.Match(line);
                if (!propertyMatch.Success)
                {
                    pendingAttributes.Clear();
                    continue;
                }

                var propertyType = propertyMatch.Groups["type"].Value.Trim();
                var propertyName = propertyMatch.Groups["name"].Value.Trim();
                var requiredByKeyword = propertyMatch.Groups["requiredKeyword"].Success;
                var requiredByAttribute = pendingAttributes.Any(item =>
                    item.Contains("Required", StringComparison.OrdinalIgnoreCase) ||
                    item.Contains("BindRequired", StringComparison.OrdinalIgnoreCase));

                var isRequired = requiredByKeyword || requiredByAttribute;
                var attributeEvidence = pendingAttributes.Count == 0
                    ? Array.Empty<string>()
                    : pendingAttributes.Select(item => item.Trim()).ToArray();

                if (!map.TryGetValue(currentClass, out var fields))
                {
                    fields = new List<DtoFieldInfo>();
                    map[currentClass] = fields;
                }

                fields.Add(new DtoFieldInfo(
                    currentClass,
                    propertyName,
                    propertyType,
                    isRequired,
                    requiredByKeyword ? "CSharpRequiredKeyword" : requiredByAttribute ? "DataAnnotation" : "DtoProperty",
                    attributeEvidence));

                pendingAttributes.Clear();
            }
        }

        return map.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<DtoFieldInfo>)pair.Value
                .GroupBy(item => item.FieldName, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.OrderByDescending(item => item.IsRequired).First())
                .OrderBy(item => item.FieldName, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            StringComparer.OrdinalIgnoreCase);
    }

    private static bool IsDtoType(string typeName)
    {
        return typeName.EndsWith("Dto", StringComparison.OrdinalIgnoreCase) ||
               typeName.EndsWith("Request", StringComparison.OrdinalIgnoreCase) ||
               typeName.EndsWith("Command", StringComparison.OrdinalIgnoreCase) ||
               typeName.EndsWith("Model", StringComparison.OrdinalIgnoreCase);
    }

    private IReadOnlyList<string> EnumerateApiFiles(string rootPath, ICollection<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(rootPath))
        {
            warnings.Add("WorkflowDiscovery: ApiSourcePath is not configured.");
            return Array.Empty<string>();
        }

        if (!Directory.Exists(rootPath))
        {
            warnings.Add($"WorkflowDiscovery: ApiSourcePath does not exist: {rootPath}");
            return Array.Empty<string>();
        }

        var files = new List<string>();
        foreach (var file in Directory.EnumerateFiles(rootPath, "*.cs", SearchOption.AllDirectories))
        {
            if (files.Count >= _options.MaxFilesToScan)
            {
                warnings.Add($"WorkflowDiscovery: stopped scanning '{rootPath}' after {_options.MaxFilesToScan} files (limit reached).");
                break;
            }

            if (IsExcludedPath(file))
            {
                continue;
            }

            files.Add(file);
        }

        return files;
    }

    private static bool IsExcludedPath(string fullPath)
    {
        var parts = fullPath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return parts.Any(part => ExcludedDirectories.Contains(part));
    }

    private static OperationDescriptor BuildOperationDescriptor(ApiEndpointInfo endpoint)
    {
        var dbEntities = endpoint.ReferencedDbObjects
            .Select(GetDbEntityName)
            .SelectMany(value => ExpandTokenVariants(value))
            .Select(NormalizeEntityToken)
            .Where(item => item.Length > 0)
            .ToList();

        var tokens = Tokenize($"{endpoint.RouteTemplate} {endpoint.HandlerName} {string.Join(' ', endpoint.RequestDtoTypes)} {string.Join(' ', endpoint.ResponseDtoTypes)}")
            .ToList();

        var rawAction = tokens.FirstOrDefault(token => ActionTokens.Contains(token)) ?? InferActionFromHttpMethod(endpoint.HttpMethod);
        var action = CanonicalizeVerb(rawAction);

        var entityTokens = tokens
            .Where(token => !ActionTokens.Contains(token) && !NoiseTokens.Contains(token) && token.Length >= 3)
            .Select(token => NormalizeEntityToken(RemoveActionPrefix(token, action)))
            .Concat(dbEntities.Select(NormalizeEntityToken))
            .Where(token => token.Length >= 3 && !WeakEntityTokens.Contains(token))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var mainEntity = ResolvePrimaryEntity(action, dbEntities, entityTokens, endpoint);

        var actionRank = ResolveActionRank(action);

        return new OperationDescriptor(endpoint, action, actionRank, mainEntity, entityTokens.ToHashSet(StringComparer.OrdinalIgnoreCase));
    }

    private static string InferActionFromHttpMethod(string httpMethod)
    {
        if (httpMethod.Equals("POST", StringComparison.OrdinalIgnoreCase))
        {
            return "create";
        }

        if (httpMethod.Equals("PUT", StringComparison.OrdinalIgnoreCase) ||
            httpMethod.Equals("PATCH", StringComparison.OrdinalIgnoreCase))
        {
            return "update";
        }

        if (httpMethod.Equals("DELETE", StringComparison.OrdinalIgnoreCase))
        {
            return "delete";
        }

        return "get";
    }

    private static int ResolveActionRank(string action)
    {
        return action.ToLowerInvariant() switch
        {
            "validate" or "verify" or "check" => 10,
            "get" or "list" or "find" or "search" => 20,
            "create" or "add" or "book" or "register" => 30,
            "assign" or "copy" => 40,
            "process" or "calculate" or "update" or "edit" => 50,
            "send" or "notify" => 60,
            "cancel" or "remove" or "delete" => 70,
            _ => 45
        };
    }

    private static bool IsSameCluster(OperationDescriptor seed, OperationDescriptor candidate)
    {
        if (seed.MainEntity.Equals(candidate.MainEntity, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!candidate.Entities.Contains(seed.MainEntity) || !seed.Entities.Contains(candidate.MainEntity))
        {
            return false;
        }

        if (!HasEntityAnchor(candidate, seed.MainEntity))
        {
            return false;
        }

        var overlapCount = seed.Entities.Intersect(candidate.Entities, StringComparer.OrdinalIgnoreCase).Count();
        return overlapCount >= 2;
    }

    private static IReadOnlyList<WorkflowStep> BuildWorkflowSteps(OperationDescriptor seed, IReadOnlyList<OperationDescriptor> candidates)
    {
        var pre = candidates
            .Where(item =>
                !item.Endpoint.EndpointId.Equals(seed.Endpoint.EndpointId, StringComparison.OrdinalIgnoreCase) &&
                PreActions.Contains(item.Action) &&
                IsCompatiblePreAction(seed.Action, item.Action) &&
                IsStepCandidateForSeed(seed, item))
            .OrderBy(item => item.ActionRank)
            .ThenBy(item => item.Endpoint.RouteTemplate, StringComparer.OrdinalIgnoreCase)
            .Take(3)
            .ToList();

        var post = candidates
            .Where(item =>
                !item.Endpoint.EndpointId.Equals(seed.Endpoint.EndpointId, StringComparison.OrdinalIgnoreCase) &&
                PostActions.Contains(item.Action) &&
                IsCompatiblePostAction(seed.Action, item.Action) &&
                IsStepCandidateForSeed(seed, item))
            .OrderBy(item => item.ActionRank)
            .ThenBy(item => item.Endpoint.RouteTemplate, StringComparer.OrdinalIgnoreCase)
            .Take(3)
            .ToList();

        var ordered = pre
            .Concat(new[] { seed })
            .Concat(post)
            .GroupBy(item => item.Endpoint.EndpointId, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(item => item.ActionRank)
            .ThenBy(item => item.Endpoint.RouteTemplate, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var steps = new List<WorkflowStep>();
        for (var index = 0; index < ordered.Count; index++)
        {
            var descriptor = ordered[index];
            var evidence = new List<string>
            {
                $"Action token '{descriptor.Action}' extracted from route/handler metadata.",
                $"Entity anchor with seed '{seed.MainEntity}' confirmed by deterministic token overlap."
            };

            if (descriptor.Endpoint.ReferencedDbObjects.Count > 0)
            {
                evidence.Add($"Endpoint references DB object(s): {string.Join(", ", descriptor.Endpoint.ReferencedDbObjects)}.");
            }

            var stepTitle = BuildStepTitle(descriptor);
            var stepDescription = BuildStepDescription(descriptor, index + 1, ordered.Count);
            var confidence = Math.Clamp(70 + Math.Min(20, descriptor.Entities.Count * 3), 65, 95);

            steps.Add(new WorkflowStep(
                $"{seed.Endpoint.EndpointId}:step:{index + 1}".ToLowerInvariant(),
                index + 1,
                BuildOperationKey(descriptor),
                descriptor.Action,
                stepTitle,
                stepDescription,
                descriptor.Endpoint.EndpointId,
                descriptor.Endpoint.HttpMethod,
                descriptor.Endpoint.RouteTemplate,
                descriptor.Endpoint.HandlerName,
                confidence,
                evidence));
        }

        return steps;
    }

    private static bool IsStepCandidateForSeed(OperationDescriptor seed, OperationDescriptor candidate)
    {
        if (candidate.MainEntity.Equals(seed.MainEntity, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!candidate.Entities.Contains(seed.MainEntity))
        {
            return false;
        }

        return HasEntityAnchor(candidate, seed.MainEntity);
    }

    private static bool IsCompatiblePreAction(string seedAction, string candidateAction)
    {
        if (seedAction.Equals("get", StringComparison.OrdinalIgnoreCase))
        {
            return candidateAction.Equals("get", StringComparison.OrdinalIgnoreCase);
        }

        if (seedAction.Equals("validate", StringComparison.OrdinalIgnoreCase))
        {
            return candidateAction.Equals("validate", StringComparison.OrdinalIgnoreCase);
        }

        if (seedAction.Equals("send", StringComparison.OrdinalIgnoreCase))
        {
            return candidateAction.Equals("validate", StringComparison.OrdinalIgnoreCase) ||
                   candidateAction.Equals("get", StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    private static bool IsCompatiblePostAction(string seedAction, string candidateAction)
    {
        return seedAction.ToLowerInvariant() switch
        {
            "create" => candidateAction is "process" or "send" or "notify",
            "assign" => candidateAction is "process" or "send" or "notify",
            "copy" => candidateAction is "process" or "send",
            "process" => candidateAction is "send" or "notify",
            "cancel" => candidateAction is "send" or "notify",
            "get" => false,
            "validate" => false,
            "send" => false,
            _ => candidateAction is "process" or "send"
        };
    }

    private static bool HasEntityAnchor(OperationDescriptor descriptor, string seedEntity)
    {
        if (string.IsNullOrWhiteSpace(seedEntity))
        {
            return false;
        }

        var haystack = $"{descriptor.Endpoint.RouteTemplate} {descriptor.Endpoint.HandlerName}";
        foreach (var token in ExpandEntityAnchorTokens(seedEntity))
        {
            if (haystack.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static IReadOnlyList<string> ExpandEntityAnchorTokens(string entity)
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            entity
        };

        foreach (var variant in ExpandTokenVariants(entity))
        {
            tokens.Add(variant);
            if (variant.EndsWith("y", StringComparison.OrdinalIgnoreCase) && variant.Length > 3)
            {
                tokens.Add(variant[..^1] + "ies");
            }
            else if (!variant.EndsWith("s", StringComparison.OrdinalIgnoreCase) && variant.Length > 3)
            {
                tokens.Add(variant + "s");
            }
        }

        return tokens
            .Where(token => token.Length >= 3)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string BuildOperationKey(OperationDescriptor descriptor)
    {
        return $"{descriptor.Action}:{descriptor.MainEntity}".ToLowerInvariant();
    }

    private static string BuildStepTitle(OperationDescriptor descriptor)
    {
        var action = Capitalize(descriptor.Action);
        var entity = Capitalize(descriptor.MainEntity);
        return entity.Length == 0 ? action : $"{action} {entity}";
    }

    private static string BuildStepDescription(OperationDescriptor descriptor, int sequence, int total)
    {
        var entityList = descriptor.Entities.Count == 0
            ? "no explicit entity tokens"
            : string.Join(", ", descriptor.Entities.OrderBy(item => item, StringComparer.OrdinalIgnoreCase).Take(5));

        return $"Step {sequence}/{total}: {descriptor.Endpoint.HttpMethod} {descriptor.Endpoint.RouteTemplate} handled by {descriptor.Endpoint.HandlerName}; inferred entities: {entityList}.";
    }

    private IReadOnlyList<WorkflowPrecondition> BuildPreconditions(
        OperationDescriptor seed,
        IReadOnlyList<string> dbObjects)
    {
        var preconditions = new List<WorkflowPrecondition>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seedDbObjects = seed.Endpoint.ReferencedDbObjects
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var prioritizedDbObjects = dbObjects
            .Where(dbObject => IsDbObjectRelevantToSeed(seed, dbObject))
            .OrderByDescending(dbObject => seedDbObjects.Contains(dbObject))
            .ThenByDescending(dbObject => GetDbEntityName(dbObject).Contains(seed.MainEntity, StringComparison.OrdinalIgnoreCase))
            .ThenBy(dbObject => dbObject, StringComparer.OrdinalIgnoreCase)
            .Take(16)
            .ToList();

        foreach (var dbObject in prioritizedDbObjects)
        {
            if (!TryParseDbObject(dbObject, out var schema, out var table))
            {
                continue;
            }

            var tableInfo = _metadataCatalogService.GetTable(schema, table);
            if (tableInfo is null)
            {
                continue;
            }

            foreach (var fk in tableInfo.ForeignKeysOut)
            {
                var target = $"{fk.TargetSchema}.{fk.TargetTable}";
                if (!IsDbObjectRelevantToSeed(seed, target))
                {
                    continue;
                }

                var preconditionId = $"pre:fk:{dbObject}:{target}".ToLowerInvariant();
                if (!seen.Add(preconditionId))
                {
                    continue;
                }

                var isSeedTable = seedDbObjects.Contains(dbObject);
                var confidence = isSeedTable ? 92 : 84;

                preconditions.Add(new WorkflowPrecondition(
                    preconditionId,
                    "DatabaseForeignKey",
                    target,
                    $"{dbObject} requires existing {target} via FK {fk.Name} ({fk.SourceColumn} -> {fk.TargetColumn}).",
                    confidence,
                    new[] { "Derived from SQL metadata foreign key relationship." }));
            }
        }

        if (seed.Action is "assign" or "book" or "register")
        {
            var seedRouteTokens = Tokenize(seed.Endpoint.RouteTemplate);
            foreach (var entity in seed.Entities
                         .Where(item => !item.Equals(seed.MainEntity, StringComparison.OrdinalIgnoreCase))
                         .Where(item => item.Length >= 4)
                         .Where(item => !NoiseTokens.Contains(item) && !WeakEntityTokens.Contains(item))
                         .Where(item => IsEntityMentionedInRoute(item, seedRouteTokens))
                         .OrderBy(item => item, StringComparer.OrdinalIgnoreCase)
                         .Take(6))
            {
                var preconditionId = $"pre:entity:{seed.Endpoint.EndpointId}:{entity}".ToLowerInvariant();
                if (!seen.Add(preconditionId))
                {
                    continue;
                }

                preconditions.Add(new WorkflowPrecondition(
                    preconditionId,
                    "EntityDependency",
                    entity,
                    $"{Capitalize(entity)} should exist before '{seed.Action}' operation on {Capitalize(seed.MainEntity)}.",
                    74,
                    new[] { "Action type implies relationship between multiple entities in endpoint metadata." }));
            }
        }

        return preconditions
            .OrderByDescending(item => item.ConfidenceScore)
            .ThenBy(item => item.EntityId, StringComparer.OrdinalIgnoreCase)
            .Take(18)
            .ToList();
    }

    private static bool IsEntityMentionedInRoute(string entity, HashSet<string> routeTokens)
    {
        if (routeTokens.Contains(entity))
        {
            return true;
        }

        return routeTokens.Any(token => HasTokenOverlap(token, entity));
    }

    private static bool IsDbObjectRelevantToSeed(OperationDescriptor seed, string dbObject)
    {
        var entityName = NormalizeEntityToken(GetDbEntityName(dbObject));
        if (entityName.Length == 0)
        {
            return false;
        }

        if (entityName.Equals(seed.MainEntity, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (seed.Entities.Contains(entityName))
        {
            return true;
        }

        return HasTokenOverlap(entityName, seed.MainEntity);
    }

    private static bool HasTokenOverlap(string left, string right)
    {
        var leftTokens = ExpandTokenVariants(left)
            .Where(token => token.Length >= 3)
            .Select(token => token.ToLowerInvariant())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rightTokens = ExpandTokenVariants(right)
            .Where(token => token.Length >= 3)
            .Select(token => token.ToLowerInvariant())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return leftTokens.Intersect(rightTokens, StringComparer.OrdinalIgnoreCase).Any();
    }

    private static IReadOnlyList<WorkflowArtifactLink> BuildArtifactLinks(
        OperationDescriptor seed,
        CrossLayerDiscoveryResult crossLayer,
        IReadOnlyDictionary<string, XmlBindingInfo> xmlBindingById,
        IReadOnlyDictionary<string, XmlDocumentInfo> xmlDocById,
        HashSet<string> endpointIds,
        IReadOnlyList<string> dbObjects)
    {
        var links = new List<WorkflowArtifactLink>();

        foreach (var endpointId in endpointIds.OrderBy(item => item, StringComparer.OrdinalIgnoreCase))
        {
            links.Add(new WorkflowArtifactLink(
                $"artifact:api:{endpointId}".ToLowerInvariant(),
                "ApiEndpoint",
                endpointId,
                "WorkflowStep",
                endpointId,
                null,
                null,
                null,
                90,
                new[] { "API endpoint selected as deterministic workflow step." }));
        }

        foreach (var dbObject in dbObjects)
        {
            links.Add(new WorkflowArtifactLink(
                $"artifact:db:{dbObject}".ToLowerInvariant(),
                "DbObject",
                dbObject,
                "StateStore",
                null,
                dbObject,
                null,
                null,
                88,
                new[] { "DB object referenced by workflow endpoint metadata." }));
        }

        var apiToXmlLinks = crossLayer.DataFlowLinks
            .Where(link =>
                endpointIds.Contains(link.ApiEndpointId ?? string.Empty) &&
                link.LinkType.Equals("ApiToXml", StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var link in apiToXmlLinks)
        {
            if (!string.IsNullOrWhiteSpace(link.XmlDocumentId) && xmlDocById.TryGetValue(link.XmlDocumentId, out var xmlDoc))
            {
                if (IsXmlArtifactRelevantToSeed(seed, link.Evidence, xmlDoc.FilePath))
                {
                    links.Add(new WorkflowArtifactLink(
                        $"artifact:xmldoc:{link.ApiEndpointId}:{xmlDoc.DocumentId}".ToLowerInvariant(),
                        "XmlDocument",
                        xmlDoc.DocumentId,
                        "UiConfiguration",
                        link.ApiEndpointId,
                        null,
                        xmlDoc.DocumentId,
                        null,
                        link.Evidence.Contains("route fragment", StringComparison.OrdinalIgnoreCase) ? 90 : 72,
                        new[] { link.Evidence, $"XML source: {xmlDoc.FilePath}" }));
                }
            }

            if (!string.IsNullOrWhiteSpace(link.XmlBindingId) && xmlBindingById.TryGetValue(link.XmlBindingId, out var binding))
            {
                if (!IsXmlArtifactRelevantToSeed(seed, link.Evidence, binding.Key, binding.Value, binding.XmlPath))
                {
                    continue;
                }

                links.Add(new WorkflowArtifactLink(
                    $"artifact:xmlbind:{link.ApiEndpointId}:{binding.BindingId}".ToLowerInvariant(),
                    "XmlBinding",
                    binding.BindingId,
                    "UiFieldBinding",
                    link.ApiEndpointId,
                    null,
                    binding.DocumentId,
                    binding.BindingId,
                    link.Evidence.Contains("route fragment", StringComparison.OrdinalIgnoreCase) ? 88 : 70,
                    new[] { link.Evidence, $"Binding: {binding.Key}={binding.Value}" }));
            }
        }

        return links
            .GroupBy(item => item.LinkId, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderByDescending(item => item.ConfidenceScore)
            .ThenBy(item => item.ArtifactType, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.ArtifactId, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool IsXmlArtifactRelevantToSeed(OperationDescriptor seed, params string[] values)
    {
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            if (value.Contains("route fragment", StringComparison.OrdinalIgnoreCase) &&
                value.Contains(seed.MainEntity, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (value.Contains(seed.MainEntity, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            foreach (var token in seed.Entities)
            {
                if (token.Length >= 4 && value.Contains(token, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private IReadOnlyList<WorkflowFieldRequirement> BuildFieldRequirements(
        OperationDescriptor seed,
        IReadOnlyDictionary<string, IReadOnlyList<DtoFieldInfo>> dtoFieldMap,
        CrossLayerDiscoveryResult crossLayer,
        IReadOnlyDictionary<string, XmlBindingInfo> xmlBindingById,
        HashSet<string> endpointIds,
        IReadOnlyList<WorkflowPrecondition> preconditions)
    {
        var requirements = new List<WorkflowFieldRequirement>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var endpoint in crossLayer.ApiEndpoints.Where(item => endpointIds.Contains(item.EndpointId)))
        {
            var isSeedEndpoint = endpoint.EndpointId.Equals(seed.Endpoint.EndpointId, StringComparison.OrdinalIgnoreCase);

            foreach (var dtoType in endpoint.RequestDtoTypes)
            {
                if (!dtoFieldMap.TryGetValue(dtoType, out var fields))
                {
                    continue;
                }

                foreach (var field in fields)
                {
                    if (!isSeedEndpoint && !field.IsRequired)
                    {
                        continue;
                    }

                    var requirementId = $"field:dto:{endpoint.EndpointId}:{dtoType}:{field.FieldName}".ToLowerInvariant();
                    if (!seen.Add(requirementId))
                    {
                        continue;
                    }

                    var evidence = new List<string>
                    {
                        $"DTO field '{field.FieldName}' from type '{dtoType}'.",
                        $"Source rule: {field.SourceRule}."
                    };

                    evidence.AddRange(field.AttributeEvidence);

                    requirements.Add(new WorkflowFieldRequirement(
                        requirementId,
                        field.FieldName,
                        field.DataType,
                        field.IsRequired,
                        "DtoProperty",
                        BuildOperationKey(BuildOperationDescriptor(endpoint)),
                        endpoint.EndpointId,
                        field.IsRequired ? 88 : isSeedEndpoint ? 74 : 68,
                        evidence));
                }
            }
        }

        var apiToXmlBindings = crossLayer.DataFlowLinks
            .Where(link =>
                endpointIds.Contains(link.ApiEndpointId ?? string.Empty) &&
                !string.IsNullOrWhiteSpace(link.XmlBindingId) &&
                link.LinkType.Equals("ApiToXml", StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var link in apiToXmlBindings)
        {
            var isSeedEndpoint = link.ApiEndpointId?.Equals(seed.Endpoint.EndpointId, StringComparison.OrdinalIgnoreCase) ?? false;
            if (!xmlBindingById.TryGetValue(link.XmlBindingId!, out var binding))
            {
                continue;
            }

            if (!FieldBindingKinds.Contains(binding.Kind))
            {
                continue;
            }

            var fieldName = ResolveFieldNameFromBinding(binding);
            if (fieldName.Length == 0)
            {
                continue;
            }

            var requirementId = $"field:xml:{link.ApiEndpointId}:{binding.BindingId}:{fieldName}".ToLowerInvariant();
            if (!seen.Add(requirementId))
            {
                continue;
            }

            var inferredRequired = binding.Key.Contains("required", StringComparison.OrdinalIgnoreCase) ||
                                   binding.Value.Contains("required", StringComparison.OrdinalIgnoreCase) ||
                                   binding.Key.Contains("mandatory", StringComparison.OrdinalIgnoreCase) ||
                                   binding.Value.Contains("mandatory", StringComparison.OrdinalIgnoreCase);

            if (!isSeedEndpoint && !inferredRequired)
            {
                continue;
            }

            requirements.Add(new WorkflowFieldRequirement(
                requirementId,
                fieldName,
                "string",
                inferredRequired,
                "XmlBinding",
                $"{seed.Action}:{seed.MainEntity}".ToLowerInvariant(),
                link.ApiEndpointId,
                inferredRequired
                    ? 76
                    : isSeedEndpoint ? 74 : link.Evidence.Contains("route fragment", StringComparison.OrdinalIgnoreCase) ? 82 : 66,
                new[]
                {
                    $"XML binding '{binding.Key}' at path '{binding.XmlPath}'.",
                    $"Binding value '{binding.Value}'.",
                    link.Evidence
                }));
        }

        if (!requirements.Any(item => item.IsRequired))
        {
            var inferredDependencyFields = preconditions
                .Where(item => item.RequirementType.Equals("DatabaseForeignKey", StringComparison.OrdinalIgnoreCase))
                .Select(item => GetDbEntityName(item.EntityId))
                .Where(item => item.Length > 0)
                .Select(NormalizeEntityToken)
                .Where(item => item.Length >= 3)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(3)
                .ToList();

            foreach (var dependency in inferredDependencyFields)
            {
                var fieldName = BuildEntityForeignKeyFieldName(dependency);
                var requirementId = $"field:inferred:{seed.Endpoint.EndpointId}:{fieldName}".ToLowerInvariant();
                if (!seen.Add(requirementId))
                {
                    continue;
                }

                requirements.Add(new WorkflowFieldRequirement(
                    requirementId,
                    fieldName,
                    "string",
                    true,
                    "PreconditionInference",
                    $"{seed.Action}:{seed.MainEntity}".ToLowerInvariant(),
                    seed.Endpoint.EndpointId,
                    62,
                    new[]
                    {
                        $"Inferred required field from FK prerequisite entity '{dependency}'.",
                        "Fallback rule: no explicit required DTO/XML fields were discovered for this workflow."
                    }));
            }
        }

        return requirements
            .OrderByDescending(item => item.IsRequired)
            .ThenByDescending(item => item.ConfidenceScore)
            .ThenBy(item => item.FieldName, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Max(10, _options.MaxFieldRequirementsPerWorkflow))
            .ToList();
    }

    private static string BuildEntityForeignKeyFieldName(string entity)
    {
        var value = NormalizeEntityToken(entity);
        if (value.Length == 0)
        {
            return "entityId";
        }

        var camel = char.ToLowerInvariant(value[0]) + value[1..];
        return camel.EndsWith("Id", StringComparison.OrdinalIgnoreCase)
            ? camel
            : camel + "Id";
    }

    private static string ResolveFieldNameFromBinding(XmlBindingInfo binding)
    {
        var raw = binding.Value.Trim();
        if (raw.Length == 0)
        {
            return string.Empty;
        }

        var candidates = Tokenize(raw)
            .Where(token => !ActionTokens.Contains(token) && !NoiseTokens.Contains(token) && token.Length >= 3)
            .ToList();

        if (candidates.Count > 0)
        {
            return candidates[0];
        }

        return binding.Key;
    }

    private static string BuildWorkflowId(OperationDescriptor seed)
    {
        var actionKey = seed.Action.Trim().ToLowerInvariant();
        var entityKey = seed.MainEntity.Trim().ToLowerInvariant();
        return $"workflow:{actionKey}:{entityKey}";
    }

    private static string BuildWorkflowName(OperationDescriptor seed)
    {
        var action = VerbDisplayLabel(seed.Action);
        var entity = EntityDisplayLabel(seed.MainEntity);
        return entity.Length == 0 ? $"{action} Workflow" : $"{action} {entity} Workflow";
    }

    private static string BuildWorkflowIntent(OperationDescriptor seed)
    {
        var entity = seed.MainEntity.Length == 0 ? "business object" : EntityDisplayLabel(seed.MainEntity);
        return $"{VerbDisplayLabel(seed.Action)} {entity}";
    }

    private static IReadOnlyList<string> BuildTags(
        OperationDescriptor seed,
        IReadOnlyList<OperationDescriptor> relatedDescriptors,
        IReadOnlyList<string> dbObjects)
    {
        var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            seed.Action,
            seed.MainEntity
        };

        foreach (var entity in relatedDescriptors.SelectMany(item => item.Entities))
        {
            if (entity.Length >= 3)
            {
                tags.Add(entity);
            }
        }

        foreach (var db in dbObjects.Select(GetDbEntityName))
        {
            if (db.Length >= 3)
            {
                tags.Add(db);
            }
        }

        return tags
            .Where(item => item.Length > 0)
            .OrderBy(item => item, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static IReadOnlyList<string> BuildWorkflowEvidence(
        OperationDescriptor seed,
        IReadOnlyList<WorkflowStep> steps,
        IReadOnlyList<WorkflowPrecondition> preconditions,
        IReadOnlyList<WorkflowFieldRequirement> fieldRequirements,
        IReadOnlyList<WorkflowArtifactLink> artifactLinks)
    {
        var evidence = new List<string>
        {
            $"Seed endpoint: {seed.Endpoint.HttpMethod} {seed.Endpoint.RouteTemplate} ({seed.Endpoint.HandlerName}).",
            $"Steps inferred: {steps.Count}; preconditions inferred: {preconditions.Count}; field requirements inferred: {fieldRequirements.Count}; artifacts linked: {artifactLinks.Count}."
        };

        if (seed.Endpoint.ReferencedDbObjects.Count > 0)
        {
            evidence.Add($"Seed DB references: {string.Join(", ", seed.Endpoint.ReferencedDbObjects)}.");
        }

        if (artifactLinks.Any(item => item.ArtifactType.Equals("XmlBinding", StringComparison.OrdinalIgnoreCase)))
        {
            evidence.Add("Workflow includes XML binding artifacts linked through ApiToXml deterministic rules.");
        }

        return evidence;
    }

    private static int CalculateWorkflowConfidence(
        IReadOnlyList<WorkflowStep> steps,
        IReadOnlyList<WorkflowPrecondition> preconditions,
        IReadOnlyList<WorkflowFieldRequirement> fieldRequirements,
        IReadOnlyList<WorkflowArtifactLink> artifactLinks)
    {
        var stepScore = steps.Count == 0 ? 60 : (int)Math.Round(steps.Average(item => item.ConfidenceScore));
        var preconditionScore = preconditions.Count == 0 ? 65 : (int)Math.Round(preconditions.Average(item => item.ConfidenceScore));
        var fieldScore = fieldRequirements.Count == 0 ? 60 : (int)Math.Round(fieldRequirements.Average(item => item.ConfidenceScore));
        var artifactScore = artifactLinks.Count == 0 ? 60 : (int)Math.Round(artifactLinks.Average(item => item.ConfidenceScore));

        var hasDbArtifacts = artifactLinks.Any(item => item.ArtifactType.Equals("DbObject", StringComparison.OrdinalIgnoreCase));
        var hasXmlArtifacts = artifactLinks.Any(item =>
            item.ArtifactType.Equals("XmlDocument", StringComparison.OrdinalIgnoreCase) ||
            item.ArtifactType.Equals("XmlBinding", StringComparison.OrdinalIgnoreCase));
        var requiredFieldCount = fieldRequirements.Count(item => item.IsRequired);
        var avgStepEvidence = steps.Count == 0 ? 0 : (int)Math.Round(steps.Average(step => step.Evidence.Count));

        var signalAdjustment = 0;
        signalAdjustment += hasDbArtifacts ? 4 : -6;
        signalAdjustment += hasXmlArtifacts ? 3 : -3;
        signalAdjustment += requiredFieldCount >= 2 ? 3 : requiredFieldCount == 1 ? 1 : -2;
        signalAdjustment += avgStepEvidence >= 2 ? 2 : -2;

        var weighted = (int)Math.Round((stepScore * 0.45) + (preconditionScore * 0.2) + (fieldScore * 0.2) + (artifactScore * 0.15)) + signalAdjustment;
        return Math.Clamp(weighted, 50, 98);
    }

    private static WorkflowCatalogEntry BuildCatalogEntry(WorkflowInfo workflow, HashSet<string> queryTokens)
    {
        var relevance = ComputeRelevanceScore(workflow, queryTokens);

        return new WorkflowCatalogEntry(
            workflow.WorkflowId,
            workflow.Name,
            workflow.PrimaryVerb,
            workflow.PrimaryEntity,
            workflow.Intent,
            workflow.ConfidenceScore,
            relevance,
            workflow.Source,
            workflow.Reason,
            workflow.Steps.Count,
            workflow.Preconditions.Count,
            workflow.FieldRequirements.Count,
            workflow.ArtifactLinks.Count,
            workflow.Tags,
            workflow.Evidence);
    }

    private static int ComputeRelevanceScore(WorkflowInfo workflow, HashSet<string> queryTokens)
    {
        if (queryTokens.Count == 0)
        {
            return workflow.ConfidenceScore;
        }

        var score = 0;
        foreach (var token in queryTokens)
        {
            if (workflow.Tags.Any(tag => tag.Equals(token, StringComparison.OrdinalIgnoreCase)))
            {
                score += 22;
            }

            if (workflow.Name.Contains(token, StringComparison.OrdinalIgnoreCase) ||
                workflow.Intent.Contains(token, StringComparison.OrdinalIgnoreCase) ||
                workflow.PrimaryEntity.Contains(token, StringComparison.OrdinalIgnoreCase) ||
                workflow.PrimaryVerb.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                score += 16;
            }

            if (workflow.Steps.Any(step =>
                step.RouteTemplate.Contains(token, StringComparison.OrdinalIgnoreCase) ||
                step.HandlerName.Contains(token, StringComparison.OrdinalIgnoreCase) ||
                step.Title.Contains(token, StringComparison.OrdinalIgnoreCase)))
            {
                score += 10;
            }

            if (workflow.Preconditions.Any(precondition =>
                precondition.EntityId.Contains(token, StringComparison.OrdinalIgnoreCase) ||
                precondition.Description.Contains(token, StringComparison.OrdinalIgnoreCase)))
            {
                score += 8;
            }

            if (workflow.FieldRequirements.Any(field => field.FieldName.Contains(token, StringComparison.OrdinalIgnoreCase)))
            {
                score += 6;
            }
        }

        return score <= 0 ? 0 : Math.Clamp(score + (workflow.ConfidenceScore / 10), 1, 250);
    }

    private static IReadOnlyList<WorkflowCatalogEntry> SortCatalogEntries(IReadOnlyList<WorkflowCatalogEntry> entries, string sortBy)
    {
        return sortBy switch
        {
            "name" => entries
                .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(item => item.ConfidenceScore)
                .ToList(),

            "relevance" => entries
                .OrderByDescending(item => item.RelevanceScore)
                .ThenByDescending(item => item.ConfidenceScore)
                .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .ToList(),

            _ => entries
                .OrderByDescending(item => item.ConfidenceScore)
                .ThenByDescending(item => item.RelevanceScore)
                .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .ToList()
        };
    }

    private static IReadOnlyList<WorkflowCatalogGroup> BuildCatalogGroups(IReadOnlyList<WorkflowCatalogEntry> entries, string groupBy)
    {
        if (groupBy.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            return Array.Empty<WorkflowCatalogGroup>();
        }

        var grouped = groupBy.Equals("verb", StringComparison.OrdinalIgnoreCase)
            ? entries.GroupBy(item => item.PrimaryVerb, StringComparer.OrdinalIgnoreCase)
            : entries.GroupBy(item => item.PrimaryEntity, StringComparer.OrdinalIgnoreCase);

        return grouped
            .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => new WorkflowCatalogGroup(groupBy, group.Key, group.Count(), group.ToList()))
            .ToList();
    }

    private static IReadOnlyList<WorkflowCatalogCount> BuildCatalogSummary(
        IReadOnlyList<WorkflowCatalogEntry> entries,
        Func<WorkflowCatalogEntry, string> keySelector)
    {
        return entries
            .GroupBy(keySelector, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var high = group.Count(item => item.ConfidenceScore >= 85);
                var medium = group.Count(item => item.ConfidenceScore >= 72 && item.ConfidenceScore < 85);
                var low = group.Count(item => item.ConfidenceScore < 72);

                return new WorkflowCatalogCount(group.Key, group.Count(), high, medium, low);
            })
            .OrderByDescending(item => item.Count)
            .ThenBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool IsWeakWorkflow(WorkflowCatalogEntry entry)
    {
        if (entry.ConfidenceScore < 72)
        {
            return true;
        }

        if (entry.ArtifactCount < 6)
        {
            return true;
        }

        if (entry.FieldRequirementCount == 0)
        {
            return true;
        }

        return entry.Evidence.Count < 2;
    }

    private static IReadOnlyList<WorkflowCatalogDuplicateHint> BuildDuplicateHints(IReadOnlyList<WorkflowInfo> workflows)
    {
        var hints = new List<WorkflowCatalogDuplicateHint>();
        var hintCountPerWorkflow = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < workflows.Count; i++)
        {
            var left = workflows[i];
            var leftEndpoints = left.Steps.Select(step => step.ApiEndpointId).ToHashSet(StringComparer.OrdinalIgnoreCase);

            for (var j = i + 1; j < workflows.Count; j++)
            {
                var right = workflows[j];
                if (!left.PrimaryVerb.Equals(right.PrimaryVerb, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!AreEntitiesPotentialDuplicates(left.PrimaryEntity, right.PrimaryEntity))
                {
                    continue;
                }

                if (hintCountPerWorkflow.TryGetValue(left.WorkflowId, out var leftHintCount) && leftHintCount >= 2)
                {
                    continue;
                }

                if (hintCountPerWorkflow.TryGetValue(right.WorkflowId, out var rightHintCount) && rightHintCount >= 2)
                {
                    continue;
                }

                var rightEndpoints = right.Steps.Select(step => step.ApiEndpointId).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var overlap = leftEndpoints.Intersect(rightEndpoints, StringComparer.OrdinalIgnoreCase).Count();
                if (overlap == 0)
                {
                    continue;
                }

                var baseCount = Math.Max(1, Math.Min(leftEndpoints.Count, rightEndpoints.Count));
                var similarity = (int)Math.Round((overlap / (double)baseCount) * 100);

                if (similarity < 75)
                {
                    continue;
                }

                var hintId = $"dup:{left.WorkflowId}:{right.WorkflowId}".ToLowerInvariant();
                var reason = $"Same-verb workflows with similar entities share {overlap} API step endpoint(s) with {similarity}% overlap; review for potential merge.";

                hints.Add(new WorkflowCatalogDuplicateHint(
                    hintId,
                    left.PrimaryEntity.Equals(right.PrimaryEntity, StringComparison.OrdinalIgnoreCase)
                        ? left.PrimaryEntity
                        : $"{left.PrimaryEntity}/{right.PrimaryEntity}",
                    similarity,
                    reason,
                    new[] { left.WorkflowId, right.WorkflowId },
                    new[] { left.Name, right.Name }));

                hintCountPerWorkflow[left.WorkflowId] = hintCountPerWorkflow.TryGetValue(left.WorkflowId, out var existingLeft)
                    ? existingLeft + 1
                    : 1;
                hintCountPerWorkflow[right.WorkflowId] = hintCountPerWorkflow.TryGetValue(right.WorkflowId, out var existingRight)
                    ? existingRight + 1
                    : 1;
            }
        }

        return hints
            .OrderByDescending(item => item.SimilarityScore)
            .ThenBy(item => item.PrimaryEntity, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool AreEntitiesPotentialDuplicates(string leftEntity, string rightEntity)
    {
        if (leftEntity.Equals(rightEntity, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var leftWords = GetEntityWords(leftEntity);
        var rightWords = GetEntityWords(rightEntity);
        if (leftWords.Count == 0 || rightWords.Count == 0)
        {
            return false;
        }

        var overlap = leftWords.Intersect(rightWords, StringComparer.OrdinalIgnoreCase).Count();
        if (overlap == 0)
        {
            return false;
        }

        var minWordCount = Math.Max(1, Math.Min(leftWords.Count, rightWords.Count));
        if (overlap >= minWordCount)
        {
            return true;
        }

        var jaccard = overlap / (double)leftWords.Union(rightWords, StringComparer.OrdinalIgnoreCase).Count();
        if (jaccard >= 0.6)
        {
            return true;
        }

        if (leftWords.Count == 1 && rightWords.Count == 1)
        {
            var leftWord = leftWords[0];
            var rightWord = rightWords[0];
            var prefix = CommonPrefixLength(leftWord, rightWord);
            if (prefix >= 5 && Math.Abs(leftWord.Length - rightWord.Length) <= 3)
            {
                return true;
            }
        }

        return false;
    }

    private static List<string> GetEntityWords(string entity)
    {
        var words = TokenPartRegex
            .Matches(entity)
            .Select(match => match.Value)
            .Where(token => token.Length >= 3)
            .Select(token => token.ToLowerInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return words;
    }

    private static int CommonPrefixLength(string left, string right)
    {
        var max = Math.Min(left.Length, right.Length);
        var count = 0;
        for (var index = 0; index < max; index++)
        {
            if (char.ToLowerInvariant(left[index]) != char.ToLowerInvariant(right[index]))
            {
                break;
            }

            count++;
        }

        return count;
    }

    private static IReadOnlyList<string> ExtractMatchedTerms(WorkflowCatalogEntry entry, HashSet<string> queryTokens)
    {
        if (queryTokens.Count == 0)
        {
            return Array.Empty<string>();
        }

        var matched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in queryTokens)
        {
            if (entry.Name.Contains(token, StringComparison.OrdinalIgnoreCase) ||
                entry.Intent.Contains(token, StringComparison.OrdinalIgnoreCase) ||
                entry.PrimaryEntity.Contains(token, StringComparison.OrdinalIgnoreCase) ||
                entry.PrimaryVerb.Contains(token, StringComparison.OrdinalIgnoreCase) ||
                entry.Tags.Any(tag => tag.Equals(token, StringComparison.OrdinalIgnoreCase)))
            {
                matched.Add(token);
            }
        }

        return matched.OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string NormalizeGroupBy(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "none";
        }

        if (value.Equals("verb", StringComparison.OrdinalIgnoreCase))
        {
            return "verb";
        }

        if (value.Equals("entity", StringComparison.OrdinalIgnoreCase))
        {
            return "entity";
        }

        return "none";
    }

    private static string NormalizeSortBy(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "confidence";
        }

        if (value.Equals("name", StringComparison.OrdinalIgnoreCase))
        {
            return "name";
        }

        if (value.Equals("relevance", StringComparison.OrdinalIgnoreCase))
        {
            return "relevance";
        }

        return "confidence";
    }

    private static string CanonicalizeVerb(string action)
    {
        if (CanonicalVerbMap.TryGetValue(action, out var canonical))
        {
            return canonical;
        }

        return action.ToLowerInvariant();
    }

    private static string ResolvePrimaryEntity(
        string action,
        IReadOnlyList<string> dbEntities,
        IReadOnlyList<string> entityTokens,
        ApiEndpointInfo endpoint)
    {
        var dbCandidate = dbEntities.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(dbCandidate))
        {
            return NormalizeEntityToken(dbCandidate);
        }

        var orderedCandidates = entityTokens
            .Where(token => !token.Equals(action, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(token => token.Length >= 5)
            .ThenBy(token => token.Length)
            .ToList();

        if (orderedCandidates.Count > 0)
        {
            return NormalizeEntityToken(orderedCandidates[0]);
        }

        var routeTokens = endpoint.RouteTemplate
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(fragment => fragment.Trim('{', '}'))
            .Select(fragment => NormalizeEntityToken(RemoveActionPrefix(fragment, action)))
            .Where(fragment => fragment.Length >= 3)
            .ToList();

        if (routeTokens.Count > 0)
        {
            return routeTokens[0];
        }

        return "WorkflowEntity";
    }

    private static string RemoveActionPrefix(string token, string action)
    {
        if (token.StartsWith(action, StringComparison.OrdinalIgnoreCase) && token.Length > action.Length)
        {
            return token[action.Length..];
        }

        return token;
    }

    private static string NormalizeEntityToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return string.Empty;
        }

        var normalized = token
            .Replace("_", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Trim();

        normalized = normalized
            .Replace("controller", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("service", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("request", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("response", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("command", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("model", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("dto", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim();

        if (normalized.EndsWith("ies", StringComparison.OrdinalIgnoreCase) && normalized.Length > 4)
        {
            normalized = normalized[..^3] + "y";
        }
        else if (normalized.EndsWith("s", StringComparison.OrdinalIgnoreCase) &&
                 normalized.Length > 4 &&
                 !normalized.EndsWith("ss", StringComparison.OrdinalIgnoreCase) &&
                 !normalized.EndsWith("us", StringComparison.OrdinalIgnoreCase) &&
                 !normalized.EndsWith("is", StringComparison.OrdinalIgnoreCase) &&
                 !normalized.EndsWith("as", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[..^1];
        }

        if (EntityAliases.TryGetValue(normalized, out var alias))
        {
            return alias;
        }

        return CapitalizeWords(normalized);
    }

    private static string VerbDisplayLabel(string verb)
    {
        return verb.Length == 0 ? "Workflow" : CapitalizeWords(verb);
    }

    private static string EntityDisplayLabel(string entity)
    {
        return CapitalizeWords(entity);
    }

    private static string CapitalizeWords(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var parts = new List<string>();
        foreach (var segment in value.Split(new[] { '_', '-', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var wordMatches = TokenPartRegex.Matches(segment);
            if (wordMatches.Count == 0)
            {
                parts.Add(segment.ToLowerInvariant());
                continue;
            }

            foreach (Match match in wordMatches)
            {
                parts.Add(match.Value.ToLowerInvariant());
            }
        }

        parts = parts
            .Where(part => part.Length > 0)
            .ToList();

        if (parts.Count == 0)
        {
            return string.Empty;
        }

        return string.Concat(parts.Select(part => char.ToUpperInvariant(part[0]) + part[1..]));
    }

    private static WorkflowInfo MergeWorkflowGroup(IGrouping<string, WorkflowInfo> group)
    {
        var ordered = group
            .OrderByDescending(item => item.ConfidenceScore)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var primary = ordered[0];

        var steps = ordered
            .SelectMany(item => item.Steps)
            .GroupBy(item => item.ApiEndpointId, StringComparer.OrdinalIgnoreCase)
            .Select(stepGroup => stepGroup.OrderByDescending(item => item.ConfidenceScore).First())
            .OrderBy(item => item.Sequence)
            .ThenBy(item => item.RouteTemplate, StringComparer.OrdinalIgnoreCase)
            .Select((step, index) => step with
            {
                Sequence = index + 1,
                StepId = $"{primary.WorkflowId}:step:{index + 1}".ToLowerInvariant()
            })
            .ToList();

        var preconditions = ordered
            .SelectMany(item => item.Preconditions)
            .GroupBy(item => $"{item.RequirementType}:{item.EntityId}", StringComparer.OrdinalIgnoreCase)
            .Select(preconditionGroup => preconditionGroup.OrderByDescending(item => item.ConfidenceScore).First())
            .OrderByDescending(item => item.ConfidenceScore)
            .ThenBy(item => item.EntityId, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var fields = ordered
            .SelectMany(item => item.FieldRequirements)
            .GroupBy(item => item.FieldName, StringComparer.OrdinalIgnoreCase)
            .Select(fieldGroup => fieldGroup
                .OrderByDescending(item => item.IsRequired)
                .ThenByDescending(item => item.ConfidenceScore)
                .First())
            .OrderByDescending(item => item.IsRequired)
            .ThenByDescending(item => item.ConfidenceScore)
            .ThenBy(item => item.FieldName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var artifacts = ordered
            .SelectMany(item => item.ArtifactLinks)
            .GroupBy(item => item.LinkId, StringComparer.OrdinalIgnoreCase)
            .Select(artifactGroup => artifactGroup.OrderByDescending(item => item.ConfidenceScore).First())
            .OrderByDescending(item => item.ConfidenceScore)
            .ThenBy(item => item.ArtifactType, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.ArtifactId, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var tags = ordered
            .SelectMany(item => item.Tags)
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(item => item, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var evidence = ordered
            .SelectMany(item => item.Evidence)
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(20)
            .ToList();

        var confidence = AdjustConfidenceForEntity(
            CalculateWorkflowConfidence(steps, preconditions, fields, artifacts),
            primary.PrimaryEntity);
        confidence = ApplyConfidenceCalibration(confidence, steps, preconditions, fields, artifacts, evidence, ordered.Count);
        var summary = $"Deterministic workflow inventory entry merged from {ordered.Count} similar operation seed(s): {steps.Count} step(s), {preconditions.Count} prerequisite(s), {fields.Count} field requirement(s), {artifacts.Count} artifact link(s).";

        return primary with
        {
            Summary = summary,
            ConfidenceScore = confidence,
            Steps = steps,
            Preconditions = preconditions,
            FieldRequirements = fields,
            ArtifactLinks = artifacts,
            Tags = tags,
            Evidence = evidence,
            Reason = $"Merged {ordered.Count} similar operations into stable workflow '{primary.PrimaryVerb}:{primary.PrimaryEntity}'."
        };
    }

    private static string BuildWorkflowReason(
        OperationDescriptor seed,
        IReadOnlyList<WorkflowPrecondition> preconditions,
        IReadOnlyList<WorkflowFieldRequirement> fieldRequirements,
        IReadOnlyList<WorkflowArtifactLink> artifactLinks)
    {
        var hasDb = seed.Endpoint.ReferencedDbObjects.Count > 0;
        var hasXml = artifactLinks.Any(link =>
            link.ArtifactType.Equals("XmlDocument", StringComparison.OrdinalIgnoreCase) ||
            link.ArtifactType.Equals("XmlBinding", StringComparison.OrdinalIgnoreCase));
        var hasRequiredField = fieldRequirements.Any(field => field.IsRequired);

        return $"Seeded by API endpoint {seed.Endpoint.HttpMethod} {seed.Endpoint.RouteTemplate}; DB refs={(hasDb ? "yes" : "no")}, XML refs={(hasXml ? "yes" : "no")}, prerequisites={preconditions.Count}, required-fields={(hasRequiredField ? "yes" : "inferred-only")}.";
    }

    private static int AdjustConfidenceForEntity(int baseConfidence, string primaryEntity)
    {
        var normalized = primaryEntity.Trim();
        if (normalized.Length == 0)
        {
            return Math.Max(50, baseConfidence - 12);
        }

        var penalty = 0;
        if (normalized.Length <= 4)
        {
            penalty += 6;
        }

        if (WeakEntityTokens.Contains(normalized))
        {
            penalty += 8;
        }

        return Math.Clamp(baseConfidence - penalty, 50, 98);
    }

    private static int ApplyConfidenceCalibration(
        int baseConfidence,
        IReadOnlyList<WorkflowStep> steps,
        IReadOnlyList<WorkflowPrecondition> preconditions,
        IReadOnlyList<WorkflowFieldRequirement> fields,
        IReadOnlyList<WorkflowArtifactLink> artifacts,
        IReadOnlyList<string> evidence,
        int mergedSeedCount)
    {
        var penalty = 0;

        if (steps.Count <= 1)
        {
            penalty += 6;
        }
        else if (steps.Count == 2)
        {
            penalty += 3;
        }

        if (fields.Count == 0)
        {
            penalty += 5;
        }
        else if (fields.Count <= 2)
        {
            penalty += 2;
        }

        if (preconditions.Count == 0)
        {
            penalty += 2;
        }

        if (artifacts.Count < 8)
        {
            penalty += 3;
        }
        else if (artifacts.Count < 12)
        {
            penalty += 1;
        }

        if (evidence.Count < 4)
        {
            penalty += 2;
        }

        if (mergedSeedCount <= 1)
        {
            penalty += 2;
        }

        var distinctActions = steps
            .Select(step => step.Action)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
        if (distinctActions <= 1)
        {
            penalty += 2;
        }

        var bonus = 0;
        if (steps.Count >= 4 && fields.Count >= 4 && artifacts.Count >= 12 && evidence.Count >= 5)
        {
            bonus += 2;
        }

        return Math.Clamp(baseConfidence - penalty + bonus, 50, 98);
    }

    private static WorkflowReviewSummaryEntry BuildReviewSummaryEntry(WorkflowInfo workflow, int maxItems)
    {
        var limit = Math.Clamp(maxItems, 1, 20);

        var requiredFields = workflow.FieldRequirements
            .Where(item => item.IsRequired)
            .Select(item => item.FieldName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(item => item, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .ToList();

        var optionalFieldCount = workflow.FieldRequirements.Count(item => !item.IsRequired);

        var artifactSummary = workflow.ArtifactLinks
            .GroupBy(item => item.ArtifactType, StringComparer.OrdinalIgnoreCase)
            .Select(group => new WorkflowArtifactTypeCount(group.Key, group.Count()))
            .OrderByDescending(item => item.Count)
            .ThenBy(item => item.ArtifactType, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .ToList();

        return new WorkflowReviewSummaryEntry(
            workflow.WorkflowId,
            workflow.Name,
            workflow.PrimaryVerb,
            workflow.PrimaryEntity,
            workflow.ConfidenceScore,
            workflow.Steps.Count,
            workflow.Preconditions.Count,
            requiredFields.Count,
            optionalFieldCount,
            workflow.ArtifactLinks.Count,
            workflow.Steps
                .OrderBy(step => step.Sequence)
                .Take(limit)
                .Select(step => $"{step.Sequence}. {step.Action} ({step.HttpMethod} {step.RouteTemplate})")
                .ToList(),
            workflow.Preconditions
                .OrderByDescending(item => item.ConfidenceScore)
                .ThenBy(item => item.EntityId, StringComparer.OrdinalIgnoreCase)
                .Take(limit)
                .Select(item => $"{item.RequirementType}: {item.EntityId}")
                .ToList(),
            requiredFields,
            artifactSummary,
            workflow.Reason,
            workflow.Evidence.Take(limit).ToList());
    }

    private static IReadOnlyList<string> BuildRecipeMatchedTerms(string query, WorkflowInfo workflow)
    {
        var queryTokens = ExpandQueryTokens(query);
        var matched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var token in queryTokens)
        {
            if (workflow.Name.Contains(token, StringComparison.OrdinalIgnoreCase) ||
                workflow.Intent.Contains(token, StringComparison.OrdinalIgnoreCase) ||
                workflow.PrimaryEntity.Contains(token, StringComparison.OrdinalIgnoreCase) ||
                workflow.PrimaryVerb.Contains(token, StringComparison.OrdinalIgnoreCase) ||
                workflow.Tags.Any(tag => tag.Equals(token, StringComparison.OrdinalIgnoreCase)))
            {
                matched.Add(token);
            }
        }

        return matched.OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static FeatureRecipe BuildFeatureRecipe(string query, WorkflowInfo workflow, int matchScore, IReadOnlyList<string> matchedTerms)
    {
        var sequence = workflow.Steps
            .OrderBy(item => item.Sequence)
            .Select(item => $"{item.Sequence}. {item.Title} ({item.HttpMethod} {item.RouteTemplate})")
            .ToList();

        var requiredEntities = workflow.Preconditions
            .Select(item => item.EntityId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(item => item, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var requiredFields = workflow.FieldRequirements
            .Where(item => item.IsRequired)
            .Select(item => item.FieldName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(item => item, StringComparer.OrdinalIgnoreCase)
            .Take(20)
            .ToList();

        if (requiredFields.Count == 0)
        {
            requiredFields = workflow.FieldRequirements
                .OrderByDescending(item => item.ConfidenceScore)
                .ThenBy(item => item.FieldName, StringComparer.OrdinalIgnoreCase)
                .Select(item => item.FieldName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(15)
                .ToList();
        }

        var reusePatterns = new List<string>();
        if (workflow.Steps.Any(step => PreActions.Contains(step.Action)) && workflow.Steps.Any(step => SeedActions.Contains(step.Action)))
        {
            reusePatterns.Add("Validate/check existing state before executing the main create/assign/book operation.");
        }

        if (workflow.Preconditions.Any(item => item.RequirementType.Equals("DatabaseForeignKey", StringComparison.OrdinalIgnoreCase)))
        {
            reusePatterns.Add("Respect FK-derived prerequisites: referenced entities should exist before write operations.");
        }

        if (workflow.ArtifactLinks.Any(item => item.ArtifactType.Equals("XmlBinding", StringComparison.OrdinalIgnoreCase)))
        {
            reusePatterns.Add("Reuse XML binding pattern where UI binding metadata maps deterministically to API endpoints.");
        }

        if (reusePatterns.Count == 0)
        {
            reusePatterns.Add("Reuse existing endpoint/action ordering and required input field patterns from matched workflow steps.");
        }

        return new FeatureRecipe(
            $"recipe:{workflow.WorkflowId}:{Math.Clamp(matchScore, 1, 999)}".ToLowerInvariant(),
            query,
            workflow.WorkflowId,
            workflow.Name,
            matchScore,
            sequence,
            requiredEntities,
            requiredFields,
            workflow.ArtifactLinks,
            reusePatterns,
            new[]
            {
                $"Query matched workflow '{workflow.Name}' with score {matchScore}.",
                $"Matched terms: {string.Join(", ", matchedTerms)}.",
                $"Workflow confidence: {workflow.ConfidenceScore}."
            });
    }

    private static bool TryParseDbObject(string value, out string schema, out string table)
    {
        schema = string.Empty;
        table = string.Empty;
        var parts = value.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2)
        {
            return false;
        }

        schema = parts[0];
        table = parts[1];
        return true;
    }

    private static string GetDbEntityName(string dbObject)
    {
        return TryParseDbObject(dbObject, out _, out var table)
            ? table
            : string.Empty;
    }

    private static string Capitalize(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return char.ToUpperInvariant(value[0]) + value[1..];
    }

    private static HashSet<string> Tokenize(string value)
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (Match match in TokenRegex.Matches(value))
        {
            foreach (var expanded in ExpandTokenVariants(match.Value))
            {
                if (expanded.Length < 3)
                {
                    continue;
                }

                tokens.Add(expanded.ToLowerInvariant());
            }
        }

        return tokens;
    }

    private static HashSet<string> ExpandQueryTokens(string query)
    {
        var tokens = Tokenize(query);
        var expanded = new HashSet<string>(tokens, StringComparer.OrdinalIgnoreCase);

        foreach (var token in tokens)
        {
            if (QuerySynonyms.TryGetValue(token, out var synonyms))
            {
                foreach (var synonym in synonyms)
                {
                    expanded.Add(synonym);
                }
            }

            if (token.EndsWith("s", StringComparison.OrdinalIgnoreCase) && token.Length > 3)
            {
                expanded.Add(token[..^1]);
            }
        }

        return expanded;
    }

    private static IEnumerable<string> ExpandTokenVariants(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            yield break;
        }

        yield return token;

        foreach (var segment in token.Split('_', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!segment.Equals(token, StringComparison.Ordinal))
            {
                yield return segment;
            }

            foreach (Match match in TokenPartRegex.Matches(segment))
            {
                if (!match.Value.Equals(segment, StringComparison.Ordinal))
                {
                    yield return match.Value;
                }
            }
        }
    }

    private sealed record DtoFieldInfo(
        string DtoType,
        string FieldName,
        string DataType,
        bool IsRequired,
        string SourceRule,
        IReadOnlyList<string> AttributeEvidence);

    private sealed record OperationDescriptor(
        ApiEndpointInfo Endpoint,
        string Action,
        int ActionRank,
        string MainEntity,
        HashSet<string> Entities);
}
