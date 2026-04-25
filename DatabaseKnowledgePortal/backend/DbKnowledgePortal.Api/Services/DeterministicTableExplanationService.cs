using DbKnowledgePortal.Api.Models;

namespace DbKnowledgePortal.Api.Services;

public sealed class DeterministicTableExplanationService : ITableExplanationService
{
    public TableExplanation Build(
        TableInfo table,
        IReadOnlyList<Annotation> annotations,
        IReadOnlyList<DatabaseObjectSummary> allTableSummaries)
    {
        var trace = new List<ExplanationRuleTraceEntry>();
        var calibration = BuildCalibration(allTableSummaries);

        var inferred = table.InferredRelationships ?? Array.Empty<RelatedTableLink>();
        var allLinks = table.RelatedTables.Concat(inferred).ToList();

        var classification = Classify(table, calibration, trace);
        var connectionSummary = BuildConnectionSummary(table, allLinks);
        var warnings = BuildWarnings(table, annotations, inferred, classification.Classification, calibration, connectionSummary, trace);
        var connectivity = DetermineConnectivityRole(table, inferred, warnings, connectionSummary, calibration, trace);

        var representation = BuildRepresentation(table, classification.Classification, classification.Reasons, connectivity.Role, warnings);
        var badges = BuildBadges(classification.Classification, connectionSummary, warnings);

        var debug = new TableExplanationDebug(
            new Dictionary<string, double>
            {
                ["scoreP25"] = calibration.ScoreP25,
                ["scoreP50"] = calibration.ScoreP50,
                ["scoreP75"] = calibration.ScoreP75,
                ["centralScoreThreshold"] = calibration.CentralScoreThreshold,
                ["peripheralScoreThreshold"] = calibration.PeripheralScoreThreshold,
                ["riskInferredRatioThreshold"] = calibration.RiskInferredRatioThreshold,
                ["lowConfidenceInferredWarningThreshold"] = calibration.LowConfidenceInferredWarningThreshold,
                ["tableCount"] = calibration.TableCount
            },
            classification.Scores,
            trace);

        return new TableExplanation(
            representation,
            classification.Classification,
            classification.Reasons,
            connectivity.Role,
            connectivity.Reasons,
            connectionSummary,
            warnings,
            badges,
            debug
        );
    }

    private static ClassificationResult Classify(
        TableInfo table,
        ExplanationCalibration calibration,
        List<ExplanationRuleTraceEntry> trace)
    {
        var scores = Enum.GetValues<TableClassification>()
            .ToDictionary(item => item, _ => 0);

        var reasons = Enum.GetValues<TableClassification>()
            .ToDictionary(item => item, _ => new List<string>());

        var objectName = (table.Schema + " " + table.Name).ToLowerInvariant();
        var columnNames = table.Columns.Select(column => column.Name.ToLowerInvariant()).ToList();

        ApplyClassificationRule(
            ruleId: "R_CLASS_AUDIT_NAME",
            condition: ContainsAny(objectName, "audit", "log", "changelog", "event"),
            classification: TableClassification.Audit,
            scoreImpact: 72,
            reason: "Schema/table naming contains audit-log indicators.",
            metric: $"name={table.Schema}.{table.Name}",
            threshold: "contains audit/log keywords",
            scores,
            reasons,
            trace);

        ApplyClassificationRule(
            ruleId: "R_CLASS_HISTORY_NAME",
            condition: ContainsAny(objectName, "history", "archive", "snapshot"),
            classification: TableClassification.History,
            scoreImpact: 68,
            reason: "Schema/table naming suggests historical or archived records.",
            metric: $"name={table.Schema}.{table.Name}",
            threshold: "contains history/archive keywords",
            scores,
            reasons,
            trace);

        var lookupPatternMatch = ContainsAny(objectName, "lookup", "reference", "status", "type", "code") ||
                                 (table.Columns.Count <= 12 &&
                                  columnNames.Any(name => name.Contains("code")) &&
                                  columnNames.Any(name => name.Contains("name")));

        ApplyClassificationRule(
            ruleId: "R_CLASS_LOOKUP_PATTERN",
            condition: lookupPatternMatch,
            classification: TableClassification.Lookup,
            scoreImpact: 58,
            reason: "Compact table shape with code/name pattern fits lookup usage.",
            metric: $"columns={table.Columns.Count}",
            threshold: "<=12 columns and code+name pattern",
            scores,
            reasons,
            trace);

        ApplyClassificationRule(
            ruleId: "R_CLASS_CONFIG_NAME",
            condition: ContainsAny(objectName, "config", "setting", "parameter", "option"),
            classification: TableClassification.Config,
            scoreImpact: 62,
            reason: "Schema/table naming indicates configuration semantics.",
            metric: $"name={table.Schema}.{table.Name}",
            threshold: "contains config/setting keywords",
            scores,
            reasons,
            trace);

        ApplyClassificationRule(
            ruleId: "R_CLASS_STAGING_NAME",
            condition: table.Schema.StartsWith("stg", StringComparison.OrdinalIgnoreCase) ||
                       ContainsAny(objectName, "staging", "stage", "tmp"),
            classification: TableClassification.Staging,
            scoreImpact: 66,
            reason: "Schema/table naming indicates staging or temporary load usage.",
            metric: $"schema={table.Schema}",
            threshold: "schema starts with stg or stage keywords",
            scores,
            reasons,
            trace);

        var fkDensity = (table.ForeignKeysOut.Count + table.ForeignKeysIn.Count) / Math.Max(1d, table.Columns.Count);

        ApplyClassificationRule(
            ruleId: "R_CLASS_JOIN_DENSITY",
            condition: table.ForeignKeysOut.Count >= 2 &&
                       table.Columns.Count <= 14 &&
                       fkDensity >= 0.22 &&
                       table.ForeignKeysIn.Count <= 2,
            classification: TableClassification.Join,
            scoreImpact: 60,
            reason: "High FK density with narrow column shape indicates join/mapping usage.",
            metric: $"fkDensity={fkDensity:F2}",
            threshold: ">=0.22 with >=2 outgoing FKs",
            scores,
            reasons,
            trace);

        ApplyClassificationRule(
            ruleId: "R_CLASS_MASTER_INBOUND",
            condition: table.ForeignKeysIn.Count >= 2 && table.ForeignKeysOut.Count <= 2,
            classification: TableClassification.Master,
            scoreImpact: 50,
            reason: "Multiple inbound references with limited outbound references indicates a master entity.",
            metric: $"fkIn={table.ForeignKeysIn.Count}, fkOut={table.ForeignKeysOut.Count}",
            threshold: "fkIn>=2 and fkOut<=2",
            scores,
            reasons,
            trace);

        var transactionSignals = columnNames.Count(name =>
            name.Contains("date") ||
            name.Contains("time") ||
            name.Contains("status") ||
            name.Contains("amount") ||
            name.Contains("total") ||
            name.Contains("created") ||
            name.Contains("updated"));

        ApplyClassificationRule(
            ruleId: "R_CLASS_TRANSACTION_SHAPE",
            condition: table.ForeignKeysOut.Count >= 1 && transactionSignals >= 2,
            classification: TableClassification.Transaction,
            scoreImpact: 54,
            reason: "FK usage and lifecycle/amount temporal columns indicate transactional behavior.",
            metric: $"transactionSignals={transactionSignals}",
            threshold: ">=2 transactional columns and >=1 outgoing FK",
            scores,
            reasons,
            trace);

        if (scores.All(item => item.Value == 0))
        {
            scores[TableClassification.Unknown] = 1;
            reasons[TableClassification.Unknown].Add("No deterministic classification rule matched this table.");

            trace.Add(new ExplanationRuleTraceEntry(
                "R_CLASS_FALLBACK_UNKNOWN",
                "Classification",
                true,
                1,
                "Fallback to Unknown because no classification score was assigned."));
        }

        var winner = scores
            .OrderByDescending(item => item.Value)
            .ThenBy(item => item.Key)
            .First().Key;

        var winnerReasons = reasons[winner];
        if (winnerReasons.Count == 0)
        {
            winnerReasons.Add("Classification chosen by highest deterministic score.");
        }

        var scoreMap = scores.ToDictionary(item => item.Key.ToString(), item => item.Value);
        return new ClassificationResult(winner, winnerReasons, scoreMap);
    }

    private static TableConnectionSummary BuildConnectionSummary(TableInfo table, IReadOnlyList<RelatedTableLink> allLinks)
    {
        var topConnected = allLinks
            .OrderByDescending(link => link.ConfidenceScore)
            .ThenBy(link => link.Schema)
            .ThenBy(link => link.Table)
            .Take(5)
            .Select(link => new ConnectedTableInsight(
                link.Schema,
                link.Table,
                link.RelationshipType,
                link.Source,
                link.Confidence,
                link.ConfidenceScore,
                link.IsInferred,
                link.Reason))
            .ToList();

        var inferredCount = allLinks.Count(link => link.IsInferred);
        var realCount = allLinks.Count(link => !link.IsInferred);
        var dependencyCount = table.Dependencies.Count;
        var totalConnectionScore = (realCount * 3) + inferredCount + (dependencyCount * 2);

        return new TableConnectionSummary(
            realCount,
            inferredCount,
            dependencyCount,
            totalConnectionScore,
            topConnected);
    }

    private static ConnectivityResult DetermineConnectivityRole(
        TableInfo table,
        IReadOnlyList<RelatedTableLink> inferred,
        IReadOnlyList<ExplanationWarning> warnings,
        TableConnectionSummary summary,
        ExplanationCalibration calibration,
        List<ExplanationRuleTraceEntry> trace)
    {
        var reasons = new List<string>();

        var inferredRatio = summary.InferredRelationshipCount / Math.Max(1d, summary.InferredRelationshipCount + summary.RealRelationshipCount);
        var lowConfidenceInferred = inferred.Count(link => link.Confidence == ConfidenceLevel.Low);
        var hasHighWarning = warnings.Any(warning => warning.Severity.Equals("High", StringComparison.OrdinalIgnoreCase));

        var legacyRiskByWarnings = hasHighWarning;
        trace.Add(new ExplanationRuleTraceEntry(
            "R_CONN_LEGACY_HIGH_WARNING",
            "Connectivity",
            legacyRiskByWarnings,
            legacyRiskByWarnings ? 100 : 0,
            "High severity warning can force LegacyRisky classification.",
            $"highWarnings={warnings.Count(w => w.Severity.Equals("High", StringComparison.OrdinalIgnoreCase))}",
            ">=1"));

        var legacyRiskByInferredPattern =
            inferredRatio >= calibration.RiskInferredRatioThreshold &&
            summary.RealRelationshipCount == 0 &&
            lowConfidenceInferred >= calibration.LowConfidenceInferredWarningThreshold;

        trace.Add(new ExplanationRuleTraceEntry(
            "R_CONN_LEGACY_INFERRED_RATIO",
            "Connectivity",
            legacyRiskByInferredPattern,
            legacyRiskByInferredPattern ? 80 : 0,
            "High inferred-ratio with no real links indicates potentially brittle legacy coupling.",
            $"inferredRatio={inferredRatio:F2}, real={summary.RealRelationshipCount}, lowInferred={lowConfidenceInferred}",
            $"ratio>={calibration.RiskInferredRatioThreshold:F2}, real=0, lowInferred>={calibration.LowConfidenceInferredWarningThreshold}"));

        if (legacyRiskByWarnings || legacyRiskByInferredPattern)
        {
            reasons.Add("Warning severity or inferred-link dominance indicates elevated legacy/risk characteristics.");
            if (table.PrimaryKeyColumns.Count == 0)
            {
                reasons.Add("Missing primary key metadata increases integrity and lineage risk.");
            }

            return new ConnectivityResult(ConnectivityRole.LegacyRisky, reasons);
        }

        var centralByScore = summary.TotalConnectionScore >= calibration.CentralScoreThreshold;
        trace.Add(new ExplanationRuleTraceEntry(
            "R_CONN_CENTRAL_SCORE",
            "Connectivity",
            centralByScore,
            centralByScore ? 40 : 0,
            "Connection score above calibrated central threshold.",
            $"totalScore={summary.TotalConnectionScore}",
            $">={calibration.CentralScoreThreshold}"));

        if (centralByScore)
        {
            reasons.Add($"Connection score {summary.TotalConnectionScore} is above calibrated central threshold {calibration.CentralScoreThreshold}.");
            return new ConnectivityResult(ConnectivityRole.Central, reasons);
        }

        var peripheralByScore = summary.TotalConnectionScore <= calibration.PeripheralScoreThreshold &&
                                summary.RealRelationshipCount <= 1 &&
                                summary.DependencyCount <= 1;

        trace.Add(new ExplanationRuleTraceEntry(
            "R_CONN_PERIPHERAL_SCORE",
            "Connectivity",
            peripheralByScore,
            peripheralByScore ? 30 : 0,
            "Low score and sparse concrete links indicate peripheral role.",
            $"totalScore={summary.TotalConnectionScore}, real={summary.RealRelationshipCount}, deps={summary.DependencyCount}",
            $"score<={calibration.PeripheralScoreThreshold}, real<=1, deps<=1"));

        if (peripheralByScore)
        {
            reasons.Add($"Connection score {summary.TotalConnectionScore} is at/below peripheral threshold {calibration.PeripheralScoreThreshold} with sparse concrete links.");
            return new ConnectivityResult(ConnectivityRole.Peripheral, reasons);
        }

        reasons.Add("Connection shape is between peripheral and central thresholds; classified as central supporting table.");
        return new ConnectivityResult(ConnectivityRole.Central, reasons);
    }

    private static IReadOnlyList<ExplanationWarning> BuildWarnings(
        TableInfo table,
        IReadOnlyList<Annotation> annotations,
        IReadOnlyList<RelatedTableLink> inferred,
        TableClassification classification,
        ExplanationCalibration calibration,
        TableConnectionSummary summary,
        List<ExplanationRuleTraceEntry> trace)
    {
        var warnings = new List<ExplanationWarning>();

        var missingPk = table.PrimaryKeyColumns.Count == 0;
        if (missingPk)
        {
            var severity = classification is TableClassification.Join or TableClassification.Lookup ? "Medium" : "High";

            warnings.Add(new ExplanationWarning(
                "MISSING_PK",
                severity,
                "Primary key is not documented.",
                "Table metadata does not include primary key columns."));
        }

        trace.Add(new ExplanationRuleTraceEntry(
            "R_WARN_MISSING_PK",
            "Warning",
            missingPk,
            missingPk ? 1 : 0,
            "Primary-key warning severity is classification-aware to reduce false positives.",
            $"pkCount={table.PrimaryKeyColumns.Count}, classification={classification}",
            "pkCount=0"));

        var deprecatedCount = annotations.Count(annotation => annotation.IsDeprecated);
        if (deprecatedCount > 0)
        {
            warnings.Add(new ExplanationWarning(
                "DEPRECATED",
                "High",
                "Deprecated usage flagged in annotations.",
                $"{deprecatedCount} annotation(s) explicitly mark this table as deprecated."));
        }

        trace.Add(new ExplanationRuleTraceEntry(
            "R_WARN_DEPRECATED_ANNOTATION",
            "Warning",
            deprecatedCount > 0,
            deprecatedCount,
            "Deprecated warning only when explicit annotation flag is present.",
            $"deprecatedAnnotations={deprecatedCount}",
            ">=1"));

        var explicitDuplicateTagCount = annotations.Count(annotation =>
            annotation.Tags.Any(tag =>
                tag.Equals("duplicate", StringComparison.OrdinalIgnoreCase) ||
                tag.Equals("redundant", StringComparison.OrdinalIgnoreCase) ||
                tag.Equals("legacy-copy", StringComparison.OrdinalIgnoreCase)));

        var duplicateTextCount = annotations.Count(annotation =>
            ContainsAny(annotation.Title, "duplicate", "redundant", "shadow table", "copy of") ||
            ContainsAny(annotation.Description, "duplicate", "redundant", "shadow table", "copy of") ||
            ContainsAny(annotation.Notes, "duplicate", "redundant", "shadow table", "copy of"));

        var duplicateSignal =
            (explicitDuplicateTagCount >= 1 && duplicateTextCount >= 1) ||
            explicitDuplicateTagCount >= 2 ||
            duplicateTextCount >= 2;

        if (duplicateSignal)
        {
            warnings.Add(new ExplanationWarning(
                "DUPLICATE_USAGE",
                "Medium",
                "Duplicate-like usage marked by annotations.",
                "Duplicate warning requires repeated or corroborated annotation signals."));
        }

        trace.Add(new ExplanationRuleTraceEntry(
            "R_WARN_DUPLICATE_SIGNALS",
            "Warning",
            duplicateSignal,
            duplicateSignal ? 1 : 0,
            "Duplicate warning requires corroboration to reduce false positives.",
            $"tagSignals={explicitDuplicateTagCount}, textSignals={duplicateTextCount}",
            "(tags>=1 and text>=1) or tags>=2 or text>=2"));

        var lowConfidenceInferred = inferred.Count(link => link.Confidence == ConfidenceLevel.Low);
        var inferredRatio = summary.InferredRelationshipCount / Math.Max(1d, summary.InferredRelationshipCount + summary.RealRelationshipCount);

        var heuristicWarning =
            lowConfidenceInferred >= calibration.LowConfidenceInferredWarningThreshold &&
            inferredRatio >= calibration.RiskInferredRatioThreshold;

        if (heuristicWarning)
        {
            warnings.Add(new ExplanationWarning(
                "HEURISTIC_LINKS",
                "Medium",
                "High proportion of low-confidence heuristic links detected.",
                "Connectivity relies heavily on low-confidence inferred relationships."));
        }

        trace.Add(new ExplanationRuleTraceEntry(
            "R_WARN_HEURISTIC_DENSITY",
            "Warning",
            heuristicWarning,
            heuristicWarning ? 1 : 0,
            "Heuristic-link warning uses calibrated thresholds to reduce false positives.",
            $"lowInferred={lowConfidenceInferred}, inferredRatio={inferredRatio:F2}",
            $"lowInferred>={calibration.LowConfidenceInferredWarningThreshold} and inferredRatio>={calibration.RiskInferredRatioThreshold:F2}"));

        return warnings;
    }

    private static IReadOnlyList<string> BuildBadges(
        TableClassification classification,
        TableConnectionSummary summary,
        IReadOnlyList<ExplanationWarning> warnings)
    {
        var badges = new List<string> { ToLabel(classification) };

        if (summary.RealRelationshipCount > 0)
        {
            badges.Add("FK-Linked");
        }

        if (summary.InferredRelationshipCount > 0)
        {
            badges.Add("Inferred-Links");
        }

        if (summary.DependencyCount > 0)
        {
            badges.Add("Dependency-Referenced");
        }

        if (warnings.Any(warning => warning.Code == "DEPRECATED"))
        {
            badges.Add("Deprecated");
        }

        return badges;
    }

    private static ExplanationCalibration BuildCalibration(IReadOnlyList<DatabaseObjectSummary> tableSummaries)
    {
        var scores = tableSummaries
            .Select(item => (double)item.ConnectionScore)
            .OrderBy(item => item)
            .ToList();

        if (scores.Count == 0)
        {
            return new ExplanationCalibration(0, 2, 5, 9, 10, 3, 0.65, 3);
        }

        var p25 = Percentile(scores, 0.25);
        var p50 = Percentile(scores, 0.50);
        var p75 = Percentile(scores, 0.75);

        var centralThreshold = Math.Max(8, (int)Math.Ceiling(p75));
        var peripheralThreshold = Math.Max(2, (int)Math.Floor(p25));

        var riskInferredRatioThreshold = scores.Count > 600 ? 0.72 : scores.Count > 250 ? 0.68 : 0.62;
        var lowConfidenceThreshold = scores.Count > 600 ? 4 : 3;

        return new ExplanationCalibration(
            scores.Count,
            p25,
            p50,
            p75,
            centralThreshold,
            peripheralThreshold,
            riskInferredRatioThreshold,
            lowConfidenceThreshold);
    }

    private static double Percentile(IReadOnlyList<double> sortedValues, double percentile)
    {
        if (sortedValues.Count == 0)
        {
            return 0;
        }

        if (sortedValues.Count == 1)
        {
            return sortedValues[0];
        }

        var index = percentile * (sortedValues.Count - 1);
        var lower = (int)Math.Floor(index);
        var upper = (int)Math.Ceiling(index);

        if (lower == upper)
        {
            return sortedValues[lower];
        }

        var fraction = index - lower;
        return sortedValues[lower] + (sortedValues[upper] - sortedValues[lower]) * fraction;
    }

    private static string BuildRepresentation(
        TableInfo table,
        TableClassification classification,
        IReadOnlyList<string> classificationReasons,
        ConnectivityRole connectivityRole,
        IReadOnlyList<ExplanationWarning> warnings)
    {
        var primaryReason = classificationReasons.FirstOrDefault() ?? "deterministic metadata signals";
        var warningSuffix = warnings.Count == 0
            ? "No warning flags are currently raised."
            : $"{warnings.Count} warning flag(s) are currently raised and should be reviewed.";

        return
            $"{table.Schema}.{table.Name} is classified as {ToLabel(classification)} because {primaryReason} Connectivity is {ToConnectivityLabel(connectivityRole)}. {warningSuffix}";
    }

    private static void ApplyClassificationRule(
        string ruleId,
        bool condition,
        TableClassification classification,
        int scoreImpact,
        string reason,
        string metric,
        string threshold,
        IDictionary<TableClassification, int> scores,
        IDictionary<TableClassification, List<string>> reasons,
        ICollection<ExplanationRuleTraceEntry> trace)
    {
        if (condition)
        {
            scores[classification] += scoreImpact;
            reasons[classification].Add(reason);
        }

        trace.Add(new ExplanationRuleTraceEntry(
            ruleId,
            "Classification",
            condition,
            condition ? scoreImpact : 0,
            reason,
            metric,
            threshold));
    }

    private static string ToLabel(TableClassification classification)
    {
        return classification switch
        {
            TableClassification.Master => "Master",
            TableClassification.Transaction => "Transaction",
            TableClassification.Lookup => "Lookup",
            TableClassification.Join => "Join",
            TableClassification.History => "History",
            TableClassification.Audit => "Audit",
            TableClassification.Config => "Config",
            TableClassification.Staging => "Staging",
            _ => "Unknown"
        };
    }

    private static string ToConnectivityLabel(ConnectivityRole role)
    {
        return role switch
        {
            ConnectivityRole.LegacyRisky => "Legacy / Risky",
            ConnectivityRole.Central => "Central",
            ConnectivityRole.Peripheral => "Peripheral",
            _ => role.ToString()
        };
    }

    private static bool ContainsAny(string value, params string[] needles)
    {
        foreach (var needle in needles)
        {
            if (value.Contains(needle, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private sealed record ClassificationResult(
        TableClassification Classification,
        IReadOnlyList<string> Reasons,
        IReadOnlyDictionary<string, int> Scores);

    private sealed record ConnectivityResult(
        ConnectivityRole Role,
        IReadOnlyList<string> Reasons);
}
