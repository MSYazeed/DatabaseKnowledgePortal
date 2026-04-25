using System.Text.RegularExpressions;
using System.Xml.Linq;
using DbKnowledgePortal.Api.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace DbKnowledgePortal.Api.Services;

public sealed class FileSystemCrossLayerMappingService : ICrossLayerMappingService
{
    private const string CacheKey = "cross-layer-discovery-v1";

    private static readonly Regex ClassRegex = new(
        @"\bclass\s+(?<name>[A-Za-z_]\w*)",
        RegexOptions.Compiled);

    private static readonly Regex RouteRegex = new(
        @"\[Route\(\s*\""(?<route>[^\""\)]+)\""\s*\)\]",
        RegexOptions.Compiled);

    private static readonly Regex HttpMethodRegex = new(
        @"\[(?<verb>HttpGet|HttpPost|HttpPut|HttpDelete|HttpPatch)(?:\(\s*\""(?<template>[^\""\)]*)\""\s*\))?\][\s\r\n]*(?:\[[^\]]+\][\s\r\n]*)*(?:public|internal|protected)\s+(?:async\s+)?(?<return>[^\r\n\(]+?)\s+(?<name>[A-Za-z_]\w*)\s*\((?<params>[^\)]*)\)",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex WebServiceMethodRegex = new(
        @"\[(?<attr>WebGet|WebInvoke)\((?<args>[^\)]*)\)\][\s\r\n]*(?:\[[^\]]+\][\s\r\n]*)*(?:public|internal|protected)\s+(?:async\s+)?(?<return>[^\r\n\(]+?)\s+(?<name>[A-Za-z_]\w*)\s*\((?<params>[^\)]*)\)",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex UriTemplateRegex = new(
        @"UriTemplate\s*=\s*\""(?<uri>[^\""\)]*)\""",
        RegexOptions.Compiled);

    private static readonly Regex WebInvokeMethodRegex = new(
        @"Method\s*=\s*\""(?<verb>[^\""\)]*)\""",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex ParameterRegex = new(
        @"(?:^|,)\s*(?:\[[^\]]+\]\s*)*(?<type>[A-Za-z_][\w\.<>\?,\[\]]*)\s+[A-Za-z_][\w]*(?:\s*=\s*[^,]+)?",
        RegexOptions.Compiled);

    private static readonly Regex SchemaTableBracketRegex = new(
        @"\[(?<schema>[A-Za-z_][\w]*)\]\.\[(?<table>[A-Za-z_][\w]*)\]",
        RegexOptions.Compiled);

    private static readonly Regex SchemaTableFlatRegex = new(
        @"\b(?<schema>[A-Za-z_][\w]*)\.(?<table>[A-Za-z_][\w]*)\b",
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

    private static readonly HashSet<string> IgnoredTypeTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "Task", "ValueTask", "ActionResult", "IActionResult", "IResult", "Result", "Results",
        "IEnumerable", "IReadOnlyList", "List", "Dictionary", "IDictionary", "ICollection",
        "IQueryable", "Queryable", "Enumerable", "Nullable", "String", "Int32", "Int64",
        "Boolean", "DateTime", "DateTimeOffset", "Guid", "Decimal", "Double", "Single",
        "Void", "Object", "CancellationToken", "HttpContext", "HttpRequest", "HttpResponse",
        "FromBody", "FromQuery", "FromRoute", "FromHeader", "System", "Microsoft"
    };

    private static readonly HashSet<string> IgnoredSemanticTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "api", "http", "https", "json", "xml", "service", "services", "request", "response",
        "create", "update", "delete", "remove", "add", "set", "get", "list", "find", "search",
        "check", "copy", "calculate", "final", "for", "with", "from", "to", "by", "all", "new",
        "data", "value", "values", "model", "entity", "dto", "controller", "method", "default"
    };

    private static readonly HashSet<string> XmlIdentifierNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "id", "name", "key", "registrationid", "entityname", "entitysource", "view", "screen", "title"
    };

    private static readonly HashSet<string> XmlBindingNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "binding", "bind", "path", "field", "property", "command", "label", "caption", "text", "entity", "source", "target"
    };

    private readonly CrossLayerMappingOptions _options;
    private readonly IMetadataCatalogService _metadataCatalogService;
    private readonly IMemoryCache _cache;

    public FileSystemCrossLayerMappingService(
        IOptions<CrossLayerMappingOptions> options,
        IMetadataCatalogService metadataCatalogService,
        IMemoryCache cache)
    {
        _options = options.Value;
        _metadataCatalogService = metadataCatalogService;
        _cache = cache;
    }

    public CrossLayerDiscoveryResult GetDiscovery()
    {
        return _cache.GetOrCreate(CacheKey, entry =>
        {
            var ttlSeconds = Math.Clamp(_options.CacheDurationSeconds, 30, 3600);
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(ttlSeconds);
            return BuildDiscovery();
        }) ?? new CrossLayerDiscoveryResult(
            DateTimeOffset.UtcNow,
            Array.Empty<ApiEndpointInfo>(),
            Array.Empty<XmlDocumentInfo>(),
            Array.Empty<XmlBindingInfo>(),
            Array.Empty<DataFlowLink>(),
            new[] { "Cross-layer discovery cache returned no result." });
    }

    private CrossLayerDiscoveryResult BuildDiscovery()
    {
        var warnings = new List<string>();
        var tableSummaries = _metadataCatalogService.GetAllTableSummaries();
        var knownDbObjects = BuildKnownDbObjectSet(tableSummaries);
        var tableNameIndex = BuildTableNameIndex(tableSummaries);

        var apiFiles = EnumerateFiles(
            _options.ApiSourcePath,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".cs" },
            warnings);

        var xmlFiles = EnumerateFiles(
            _options.XmlSourcePath,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".xml", ".config" },
            warnings);

        var explicitDbRefsByEndpoint = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var inferredDbScoresByEndpoint = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
        var apiEndpoints = DiscoverApiEndpoints(apiFiles, _options.ApiSourcePath, knownDbObjects, tableNameIndex, warnings, explicitDbRefsByEndpoint, inferredDbScoresByEndpoint);
        var (xmlDocuments, xmlBindings) = DiscoverXml(xmlFiles, _options.XmlSourcePath, knownDbObjects, warnings);
        var dataFlowLinks = BuildLinks(apiEndpoints, xmlDocuments, xmlBindings, explicitDbRefsByEndpoint, inferredDbScoresByEndpoint);

        return new CrossLayerDiscoveryResult(
            DateTimeOffset.UtcNow,
            apiEndpoints,
            xmlDocuments,
            xmlBindings,
            dataFlowLinks,
            warnings);
    }

    private IReadOnlyList<ApiEndpointInfo> DiscoverApiEndpoints(
        IReadOnlyList<string> files,
        string rootPath,
        HashSet<string> knownDbObjects,
        IReadOnlyDictionary<string, string> tableNameIndex,
        ICollection<string> warnings,
        IDictionary<string, HashSet<string>> explicitDbRefsByEndpoint,
        IDictionary<string, Dictionary<string, int>> inferredDbScoresByEndpoint)
    {
        var endpoints = new List<ApiEndpointInfo>();

        foreach (var file in files)
        {
            string source;
            try
            {
                source = File.ReadAllText(file);
            }
            catch (Exception ex)
            {
                warnings.Add($"Failed to read API source file '{file}': {ex.Message}");
                continue;
            }

            var relativeFile = NormalizePath(Path.GetRelativePath(rootPath, file));
            var className = ClassRegex.Match(source).Groups["name"].Value;
            if (string.IsNullOrWhiteSpace(className))
            {
                continue;
            }

            var classRoute = ResolveClassRoute(source, className);
            var serviceTypes = ExtractConstructorServiceTypes(source, className);
            var fileDbRefs = ExtractDbObjectReferences(source, knownDbObjects).ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (Match match in HttpMethodRegex.Matches(source))
            {
                var verb = match.Groups["verb"].Value.Replace("Http", string.Empty, StringComparison.OrdinalIgnoreCase).ToUpperInvariant();
                var methodRoute = match.Groups["template"].Value;
                var route = CombineRoute(classRoute, methodRoute);
                var methodName = match.Groups["name"].Value;
                var returnType = match.Groups["return"].Value;
                var parameters = match.Groups["params"].Value;

                var requestDtos = ExtractRequestDtoTypes(parameters);
                var responseDtos = ExtractResponseDtoTypes(returnType);
                var endpointId = BuildEndpointId(relativeFile, verb, route, methodName);
                var inferredDbScores = InferDbObjectScores(className, methodName, route, requestDtos, responseDtos, serviceTypes, tableNameIndex);
                var inferredDbRefs = inferredDbScores.Keys;
                var combinedDbRefs = fileDbRefs
                    .Concat(inferredDbRefs)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(item => item, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                explicitDbRefsByEndpoint[endpointId] = fileDbRefs;
                inferredDbScoresByEndpoint[endpointId] = inferredDbScores;

                endpoints.Add(new ApiEndpointInfo(
                    endpointId,
                    verb,
                    route,
                    $"{className}.{methodName}",
                    relativeFile,
                    requestDtos,
                    responseDtos,
                    serviceTypes,
                        combinedDbRefs));
            }

            foreach (Match match in WebServiceMethodRegex.Matches(source))
            {
                var args = match.Groups["args"].Value;
                var attr = match.Groups["attr"].Value;
                var uriTemplate = UriTemplateRegex.Match(args).Groups["uri"].Value;
                var invokeMethod = WebInvokeMethodRegex.Match(args).Groups["verb"].Value;
                var verb = attr.Equals("WebGet", StringComparison.OrdinalIgnoreCase)
                    ? "GET"
                    : string.IsNullOrWhiteSpace(invokeMethod)
                        ? "POST"
                        : invokeMethod.ToUpperInvariant();

                var methodName = match.Groups["name"].Value;
                var returnType = match.Groups["return"].Value;
                var parameters = match.Groups["params"].Value;
                var route = string.IsNullOrWhiteSpace(uriTemplate) ? $"/{methodName}" : $"/{uriTemplate.TrimStart('/')}";
                var endpointId = BuildEndpointId(relativeFile, verb, route, methodName);
                var requestDtos = ExtractRequestDtoTypes(parameters);
                var responseDtos = ExtractResponseDtoTypes(returnType);
                var inferredDbScores = InferDbObjectScores(className, methodName, route, requestDtos, responseDtos, serviceTypes, tableNameIndex);
                var inferredDbRefs = inferredDbScores.Keys;
                var combinedDbRefs = fileDbRefs
                    .Concat(inferredDbRefs)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(item => item, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                explicitDbRefsByEndpoint[endpointId] = fileDbRefs;
                inferredDbScoresByEndpoint[endpointId] = inferredDbScores;

                endpoints.Add(new ApiEndpointInfo(
                    endpointId,
                    verb,
                    route,
                    $"{className}.{methodName}",
                    relativeFile,
                    requestDtos,
                    responseDtos,
                    serviceTypes,
                    combinedDbRefs));
            }
        }

        return endpoints
            .OrderBy(item => item.RouteTemplate, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.HttpMethod, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.SourceFilePath, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private (IReadOnlyList<XmlDocumentInfo> Documents, IReadOnlyList<XmlBindingInfo> Bindings) DiscoverXml(
        IReadOnlyList<string> files,
        string rootPath,
        HashSet<string> knownDbObjects,
        ICollection<string> warnings)
    {
        var documents = new List<XmlDocumentInfo>();
        var bindings = new List<XmlBindingInfo>();

        foreach (var file in files)
        {
            var relativeFile = NormalizePath(Path.GetRelativePath(rootPath, file));
            var documentId = $"xml:{relativeFile}".ToLowerInvariant();

            XDocument? document = null;
            string rawText;

            try
            {
                rawText = File.ReadAllText(file);
            }
            catch (Exception ex)
            {
                warnings.Add($"Failed to read XML file '{file}': {ex.Message}");
                continue;
            }

            try
            {
                document = XDocument.Parse(rawText, LoadOptions.None);
            }
            catch
            {
                document = null;
            }

            if (document is null || document.Root is null)
            {
                var fallbackRefs = ExtractServiceReferences(rawText);
                documents.Add(new XmlDocumentInfo(
                    documentId,
                    relativeFile,
                    "UnparsedXml",
                    Array.Empty<string>(),
                    fallbackRefs,
                    Array.Empty<string>(),
                    ExtractDbObjectReferences(rawText, knownDbObjects)));
                continue;
            }

            var identifiers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var serviceRefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var entityRefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var dbRefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var element in document.Descendants())
            {
                var elementPath = BuildElementPath(element);

                foreach (var attribute in element.Attributes())
                {
                    var key = attribute.Name.LocalName;
                    var value = NormalizeValue(attribute.Value);
                    if (string.IsNullOrWhiteSpace(value))
                    {
                        continue;
                    }

                    if (XmlIdentifierNames.Contains(key) && identifiers.Count < _options.MaxIdentifiersPerFile)
                    {
                        identifiers.Add(value);
                    }

                    foreach (var reference in ExtractServiceReferences(value))
                    {
                        serviceRefs.Add(reference);
                    }

                    foreach (var entityRef in ExtractEntityReferences(key, value))
                    {
                        entityRefs.Add(entityRef);
                    }

                    foreach (var dbRef in ExtractDbObjectReferences(value, knownDbObjects))
                    {
                        dbRefs.Add(dbRef);
                    }

                    var kind = ResolveXmlBindingKind(key);
                    if (kind is null || bindings.Count(binding => binding.DocumentId == documentId) >= _options.MaxBindingsPerFile)
                    {
                        continue;
                    }

                    var bindingId = $"{documentId}#{bindings.Count(binding => binding.DocumentId == documentId) + 1}";
                    bindings.Add(new XmlBindingInfo(
                        bindingId,
                        documentId,
                        relativeFile,
                        elementPath,
                        kind,
                        key,
                        value,
                        ExtractServiceReferences(value),
                        ExtractEntityReferences(key, value),
                        ExtractDbObjectReferences(value, knownDbObjects)));
                }

                if (!element.HasElements)
                {
                    var key = element.Name.LocalName;
                    var value = NormalizeValue(element.Value);
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        if (XmlIdentifierNames.Contains(key) && identifiers.Count < _options.MaxIdentifiersPerFile)
                        {
                            identifiers.Add(value);
                        }

                        foreach (var reference in ExtractServiceReferences(value))
                        {
                            serviceRefs.Add(reference);
                        }

                        foreach (var entityRef in ExtractEntityReferences(key, value))
                        {
                            entityRefs.Add(entityRef);
                        }

                        foreach (var dbRef in ExtractDbObjectReferences(value, knownDbObjects))
                        {
                            dbRefs.Add(dbRef);
                        }

                        var kind = ResolveXmlBindingKind(key);
                        if (kind is not null && bindings.Count(binding => binding.DocumentId == documentId) < _options.MaxBindingsPerFile)
                        {
                            var bindingId = $"{documentId}#{bindings.Count(binding => binding.DocumentId == documentId) + 1}";
                            bindings.Add(new XmlBindingInfo(
                                bindingId,
                                documentId,
                                relativeFile,
                                BuildElementPath(element),
                                kind,
                                key,
                                value,
                                ExtractServiceReferences(value),
                                ExtractEntityReferences(key, value),
                                ExtractDbObjectReferences(value, knownDbObjects)));
                        }
                    }
                }
            }

            documents.Add(new XmlDocumentInfo(
                documentId,
                relativeFile,
                document.Root.Name.LocalName,
                identifiers.OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToList(),
                serviceRefs.OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToList(),
                entityRefs.OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToList(),
                dbRefs.OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToList()));
        }

        return (
            documents.OrderBy(item => item.FilePath, StringComparer.OrdinalIgnoreCase).ToList(),
            bindings.OrderBy(item => item.FilePath, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.XmlPath, StringComparer.OrdinalIgnoreCase).ToList());
    }

    private static IReadOnlyList<DataFlowLink> BuildLinks(
        IReadOnlyList<ApiEndpointInfo> apiEndpoints,
        IReadOnlyList<XmlDocumentInfo> xmlDocuments,
        IReadOnlyList<XmlBindingInfo> xmlBindings,
        IReadOnlyDictionary<string, HashSet<string>> explicitDbRefsByEndpoint,
        IReadOnlyDictionary<string, Dictionary<string, int>> inferredDbScoresByEndpoint)
    {
        var links = new List<DataFlowLink>();
        var endpointById = apiEndpoints.ToDictionary(item => item.EndpointId, item => item, StringComparer.OrdinalIgnoreCase);
        var documentById = xmlDocuments.ToDictionary(item => item.DocumentId, item => item, StringComparer.OrdinalIgnoreCase);
        var endpointTokens = apiEndpoints.ToDictionary(item => item.EndpointId, BuildEndpointTokens, StringComparer.OrdinalIgnoreCase);

        foreach (var endpoint in apiEndpoints)
        {
            foreach (var dbObject in endpoint.ReferencedDbObjects)
            {
                var hasExplicit = explicitDbRefsByEndpoint.TryGetValue(endpoint.EndpointId, out var explicitRefs) && explicitRefs.Contains(dbObject);
                var inferredScore = GetInferredScore(inferredDbScoresByEndpoint, endpoint.EndpointId, dbObject);
                links.Add(new DataFlowLink(
                    $"link:db-api:{endpoint.EndpointId}:{dbObject}".ToLowerInvariant(),
                    "DbToApi",
                    dbObject,
                    endpoint.EndpointId,
                    null,
                    null,
                    hasExplicit
                        ? "Explicit DB object reference found in API source file."
                        : inferredScore >= 4
                            ? "DB object inferred with strong route+handler token alignment."
                        : "DB object inferred from API route/handler/type token overlap."));
            }
        }

        foreach (var binding in xmlBindings)
        {
            var bindingTokens = Tokenize($"{binding.Key} {binding.Value} {string.Join(' ', binding.ReferencedEntities)} {string.Join(' ', binding.ReferencedServices)}");
            var matchedEndpoints = new List<(ApiEndpointInfo Endpoint, string Evidence)>();
            foreach (var endpoint in apiEndpoints)
            {
                var matchEvidence = ResolveEndpointBindingMatchEvidence(endpoint, endpointTokens[endpoint.EndpointId], binding, bindingTokens);
                if (matchEvidence is null)
                {
                    continue;
                }

                matchedEndpoints.Add((endpoint, matchEvidence));
            }

            foreach (var matched in matchedEndpoints)
            {
                var endpoint = matched.Endpoint;
                links.Add(new DataFlowLink(
                    $"link:api-xml:{endpoint.EndpointId}:{binding.BindingId}".ToLowerInvariant(),
                    "ApiToXml",
                    null,
                    endpoint.EndpointId,
                    binding.DocumentId,
                    binding.BindingId,
                    matched.Evidence));

                foreach (var dbObject in endpoint.ReferencedDbObjects)
                {
                    var hasExplicit = explicitDbRefsByEndpoint.TryGetValue(endpoint.EndpointId, out var explicitRefs) && explicitRefs.Contains(dbObject);
                    var inferredScore = GetInferredScore(inferredDbScoresByEndpoint, endpoint.EndpointId, dbObject);
                    links.Add(new DataFlowLink(
                        $"link:db-api-xml:{dbObject}:{endpoint.EndpointId}:{binding.BindingId}".ToLowerInvariant(),
                        "DbToApiToXml",
                        dbObject,
                        endpoint.EndpointId,
                        binding.DocumentId,
                        binding.BindingId,
                        hasExplicit
                            ? "Deterministic chain from explicit DB reference in API source to matched XML binding token."
                            : inferredScore >= 4
                                ? "Deterministic chain from strong route+handler DB inference to matched XML binding token."
                            : "Deterministic chain from inferred DB token in API metadata to matched XML binding token."));
                }
            }

            foreach (var dbObject in binding.ReferencedDbObjects)
            {
                links.Add(new DataFlowLink(
                    $"link:db-xml:{dbObject}:{binding.BindingId}".ToLowerInvariant(),
                    "DbToXml",
                    dbObject,
                    null,
                    binding.DocumentId,
                    binding.BindingId,
                    "DB object reference found directly in XML metadata."));
            }
        }

        foreach (var document in xmlDocuments)
        {
            if (!documentById.ContainsKey(document.DocumentId))
            {
                continue;
            }

            foreach (var serviceRef in document.ReferencedServices)
            {
                var matchingEndpoints = endpointById.Values
                    .Where(endpoint => RouteServiceReferenceMatches(endpoint.RouteTemplate, serviceRef))
                    .ToList();

                foreach (var endpoint in matchingEndpoints)
                {
                    links.Add(new DataFlowLink(
                        $"link:api-xml-doc:{endpoint.EndpointId}:{document.DocumentId}:{serviceRef}".ToLowerInvariant(),
                        "ApiToXml",
                        null,
                        endpoint.EndpointId,
                        document.DocumentId,
                        null,
                        "XML service reference contains API route fragment."));
                }
            }
        }

        return links
            .GroupBy(item => item.LinkId, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(item => item.LinkType, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.DbObjectId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.ApiEndpointId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.XmlBindingId, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string? ResolveEndpointBindingMatchEvidence(
        ApiEndpointInfo endpoint,
        HashSet<string> endpointTokens,
        XmlBindingInfo binding,
        HashSet<string> bindingTokens)
    {
        var routeFragments = GetRouteFragments(endpoint.RouteTemplate);
        foreach (var fragment in routeFragments)
        {
            if (binding.Value.Contains(fragment, StringComparison.OrdinalIgnoreCase))
            {
                return "XML binding value contains API route fragment.";
            }
        }

        var overlap = endpointTokens.Intersect(bindingTokens, StringComparer.OrdinalIgnoreCase).ToList();
        if (overlap.Count >= 2 || overlap.Any(token => token.Length >= 8))
        {
            return "Route or API token overlap detected between endpoint metadata and XML binding metadata.";
        }

        return null;
    }

    private static int GetInferredScore(
        IReadOnlyDictionary<string, Dictionary<string, int>> inferredDbScoresByEndpoint,
        string endpointId,
        string dbObjectId)
    {
        if (!inferredDbScoresByEndpoint.TryGetValue(endpointId, out var scoreMap))
        {
            return 0;
        }

        return scoreMap.TryGetValue(dbObjectId, out var score)
            ? score
            : 0;
    }

    private static bool RouteServiceReferenceMatches(string routeTemplate, string serviceReference)
    {
        foreach (var fragment in GetRouteFragments(routeTemplate))
        {
            if (serviceReference.Contains(fragment, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static IReadOnlyList<string> GetRouteFragments(string routeTemplate)
    {
        return routeTemplate
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(fragment => fragment.Trim('{', '}'))
            .Where(fragment => fragment.Length >= 3)
            .ToList();
    }

    private static HashSet<string> BuildEndpointTokens(ApiEndpointInfo endpoint)
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in Tokenize($"{endpoint.RouteTemplate} {endpoint.HandlerName} {string.Join(' ', endpoint.RequestDtoTypes)} {string.Join(' ', endpoint.ResponseDtoTypes)} {string.Join(' ', endpoint.ServiceTypes)}"))
        {
            tokens.Add(token);
        }

        return tokens;
    }

    private static IReadOnlyDictionary<string, string> BuildTableNameIndex(IReadOnlyList<DatabaseObjectSummary> tableSummaries)
    {
        var grouped = tableSummaries
            .GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in grouped)
        {
            if (group.Count() != 1)
            {
                continue;
            }

            var table = group.First();
            index[group.Key] = $"{table.Schema}.{table.Name}";
        }

        return index;
    }

    private static Dictionary<string, int> InferDbObjectScores(
        string className,
        string methodName,
        string route,
        IReadOnlyList<string> requestDtos,
        IReadOnlyList<string> responseDtos,
        IReadOnlyList<string> serviceTypes,
        IReadOnlyDictionary<string, string> tableNameIndex)
    {
        var routeTokens = Tokenize(route);
        var handlerTokens = Tokenize($"{className} {methodName}");
        var typeTokens = Tokenize($"{string.Join(' ', requestDtos)} {string.Join(' ', responseDtos)} {string.Join(' ', serviceTypes)}");

        var scores = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        void AddScore(HashSet<string> tokens, int weight)
        {
            foreach (var token in tokens)
            {
                if (!TryResolveDbObject(token, tableNameIndex, out var dbObjectId))
                {
                    continue;
                }

                scores[dbObjectId] = scores.TryGetValue(dbObjectId, out var current)
                    ? current + weight
                    : weight;
            }
        }

        AddScore(routeTokens, 2);
        AddScore(handlerTokens, 2);
        AddScore(typeTokens, 1);

        return scores
            .Where(pair => pair.Value >= 3)
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
    }

    private static bool TryResolveDbObject(string token, IReadOnlyDictionary<string, string> tableNameIndex, out string dbObjectId)
    {
        if (tableNameIndex.TryGetValue(token, out dbObjectId!))
        {
            return true;
        }

        if (token.EndsWith("ies", StringComparison.OrdinalIgnoreCase) && token.Length > 4)
        {
            var singularY = token[..^3] + "y";
            if (tableNameIndex.TryGetValue(singularY, out dbObjectId!))
            {
                return true;
            }
        }

        if (token.EndsWith("s", StringComparison.OrdinalIgnoreCase) && token.Length > 3)
        {
            var singular = token[..^1];
            if (tableNameIndex.TryGetValue(singular, out dbObjectId!))
            {
                return true;
            }
        }

        dbObjectId = string.Empty;
        return false;
    }

    private static HashSet<string> BuildKnownDbObjectSet(IReadOnlyList<DatabaseObjectSummary> tableSummaries)
    {
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var table in tableSummaries)
        {
            known.Add($"{table.Schema}.{table.Name}");
            known.Add(table.Name);
        }

        return known;
    }

    private IReadOnlyList<string> EnumerateFiles(
        string rootPath,
        HashSet<string> allowedExtensions,
        ICollection<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(rootPath))
        {
            warnings.Add("Cross-layer source path is not configured.");
            return Array.Empty<string>();
        }

        if (!Directory.Exists(rootPath))
        {
            warnings.Add($"Cross-layer source path does not exist: {rootPath}");
            return Array.Empty<string>();
        }

        var files = new List<string>();
        foreach (var file in Directory.EnumerateFiles(rootPath, "*.*", SearchOption.AllDirectories))
        {
            if (files.Count >= _options.MaxFilesToScanPerArea)
            {
                warnings.Add($"Stopped scanning '{rootPath}' after {_options.MaxFilesToScanPerArea} files (limit reached).");
                break;
            }

            if (IsExcludedPath(file))
            {
                continue;
            }

            var extension = Path.GetExtension(file);
            if (!allowedExtensions.Contains(extension))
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
        foreach (var part in parts)
        {
            if (ExcludedDirectories.Contains(part))
            {
                return true;
            }
        }

        return false;
    }

    private static string ResolveClassRoute(string source, string className)
    {
        var rawRoute = RouteRegex.Match(source).Groups["route"].Value.Trim();
        if (string.IsNullOrWhiteSpace(rawRoute))
        {
            return string.Empty;
        }

        var controllerToken = className.EndsWith("Controller", StringComparison.OrdinalIgnoreCase)
            ? className[..^"Controller".Length]
            : className;

        var replaced = rawRoute.Replace("[controller]", controllerToken, StringComparison.OrdinalIgnoreCase);
        return EnsureLeadingSlash(replaced);
    }

    private static string CombineRoute(string classRoute, string methodRoute)
    {
        var cleanClass = classRoute.Trim();
        var cleanMethod = methodRoute.Trim();

        if (string.IsNullOrWhiteSpace(cleanClass) && string.IsNullOrWhiteSpace(cleanMethod))
        {
            return "/";
        }

        if (string.IsNullOrWhiteSpace(cleanMethod))
        {
            return EnsureLeadingSlash(cleanClass);
        }

        if (cleanMethod.StartsWith('/'))
        {
            return cleanMethod;
        }

        if (string.IsNullOrWhiteSpace(cleanClass))
        {
            return EnsureLeadingSlash(cleanMethod);
        }

        return EnsureLeadingSlash($"{cleanClass.TrimEnd('/')}/{cleanMethod.TrimStart('/')}");
    }

    private static string EnsureLeadingSlash(string route)
    {
        if (string.IsNullOrWhiteSpace(route))
        {
            return "/";
        }

        return route.StartsWith('/') ? route : "/" + route;
    }

    private static string BuildEndpointId(string relativeFile, string verb, string route, string methodName)
    {
        return $"api:{relativeFile}:{verb}:{route}:{methodName}".ToLowerInvariant();
    }

    private static IReadOnlyList<string> ExtractConstructorServiceTypes(string source, string className)
    {
        var constructorRegex = new Regex(
            $@"public\s+{Regex.Escape(className)}\s*\((?<params>[^\)]*)\)",
            RegexOptions.Compiled | RegexOptions.Multiline);

        var match = constructorRegex.Match(source);
        if (!match.Success)
        {
            return Array.Empty<string>();
        }

        return ExtractRequestDtoTypes(match.Groups["params"].Value)
            .OrderBy(item => item, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static IReadOnlyList<string> ExtractRequestDtoTypes(string parameters)
    {
        var types = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (Match match in ParameterRegex.Matches(parameters))
        {
            var typeExpression = match.Groups["type"].Value;
            foreach (var token in ExtractTypeTokens(typeExpression))
            {
                if (!IgnoredTypeTokens.Contains(token))
                {
                    types.Add(token);
                }
            }
        }

        return types.OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static IReadOnlyList<string> ExtractResponseDtoTypes(string returnTypeExpression)
    {
        var types = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in ExtractTypeTokens(returnTypeExpression))
        {
            if (!IgnoredTypeTokens.Contains(token))
            {
                types.Add(token);
            }
        }

        return types.OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static IReadOnlyList<string> ExtractTypeTokens(string typeExpression)
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in TokenRegex.Matches(typeExpression))
        {
            foreach (var token in ExpandTokenVariants(match.Value))
            {
                if (token.Length < 2)
                {
                    continue;
                }

                tokens.Add(token);
            }
        }

        return tokens.ToList();
    }

    private static IReadOnlyList<string> ExtractDbObjectReferences(string text, HashSet<string> knownDbObjects)
    {
        var references = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (Match match in SchemaTableBracketRegex.Matches(text))
        {
            var candidate = $"{match.Groups["schema"].Value}.{match.Groups["table"].Value}";
            if (knownDbObjects.Contains(candidate))
            {
                references.Add(candidate);
            }
        }

        foreach (Match match in SchemaTableFlatRegex.Matches(text))
        {
            var schema = match.Groups["schema"].Value;
            var table = match.Groups["table"].Value;
            var candidate = $"{schema}.{table}";
            if (knownDbObjects.Contains(candidate))
            {
                references.Add(candidate);
            }
        }

        return references.OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static IReadOnlyList<string> ExtractServiceReferences(string text)
    {
        var references = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var segments = text.Split(new[] { ' ', '"', '\'', ';', ',', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var segment in segments)
        {
            if (segment.Contains(".svc", StringComparison.OrdinalIgnoreCase) ||
                segment.Contains("/api/", StringComparison.OrdinalIgnoreCase) ||
                segment.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                segment.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                references.Add(segment.Trim());
            }
        }

        return references.OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static IReadOnlyList<string> ExtractEntityReferences(string key, string value)
    {
        var refs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (key.Contains("entity", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("source", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("table", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("CampusNetCorporate", StringComparison.OrdinalIgnoreCase))
        {
            refs.Add(value.Trim());
        }

        foreach (var token in Tokenize(value))
        {
            if (token.EndsWith("Entity", StringComparison.OrdinalIgnoreCase) ||
                token.EndsWith("Dto", StringComparison.OrdinalIgnoreCase) ||
                token.EndsWith("Model", StringComparison.OrdinalIgnoreCase))
            {
                refs.Add(token);
            }
        }

        return refs.OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string? ResolveXmlBindingKind(string name)
    {
        if (!XmlBindingNames.Contains(name))
        {
            return null;
        }

        if (name.Contains("command", StringComparison.OrdinalIgnoreCase))
        {
            return "Command";
        }

        if (name.Contains("label", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("caption", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("text", StringComparison.OrdinalIgnoreCase))
        {
            return "Label";
        }

        if (name.Contains("field", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("property", StringComparison.OrdinalIgnoreCase))
        {
            return "Field";
        }

        if (name.Contains("entity", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("source", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("target", StringComparison.OrdinalIgnoreCase))
        {
            return "EntityReference";
        }

        return "Binding";
    }

    private static HashSet<string> Tokenize(string value)
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in TokenRegex.Matches(value))
        {
            foreach (var token in ExpandTokenVariants(match.Value))
            {
                if (token.Length < 3)
                {
                    continue;
                }

                if (IgnoredTypeTokens.Contains(token) || IgnoredSemanticTokens.Contains(token))
                {
                    continue;
                }

                tokens.Add(token);
            }
        }

        return tokens;
    }

    private static IEnumerable<string> ExpandTokenVariants(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            yield break;
        }

        yield return token;

        foreach (var part in token.Split('_', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!part.Equals(token, StringComparison.Ordinal))
            {
                yield return part;
            }

            foreach (Match match in TokenPartRegex.Matches(part))
            {
                var value = match.Value;
                if (!value.Equals(part, StringComparison.Ordinal))
                {
                    yield return value;
                }
            }
        }
    }

    private static string NormalizePath(string value)
    {
        return value.Replace('\\', '/');
    }

    private static string NormalizeValue(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length <= 400)
        {
            return trimmed;
        }

        return trimmed[..400] + "...";
    }

    private static string BuildElementPath(XElement element)
    {
        var segments = new Stack<string>();
        var current = element;
        while (current is not null)
        {
            segments.Push(current.Name.LocalName);
            current = current.Parent;
        }

        return "/" + string.Join('/', segments);
    }
}
