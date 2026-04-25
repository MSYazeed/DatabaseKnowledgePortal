using DbKnowledgePortal.Api.Models;
using DbKnowledgePortal.Api.Services;

namespace DbKnowledgePortal.Api.Tests;

public class DeterministicTableExplanationServiceTests
{
    private readonly DeterministicTableExplanationService _service = new();

    [Fact]
    public void Build_ShouldClassifyAuditTable_WithTrace()
    {
        var table = CreateTable(
            schema: "audit",
            name: "ChangeLog",
            columns: ["ChangeLogId", "EntityName", "ChangedUtc", "PayloadJson"],
            primaryKeyColumns: ["ChangeLogId"],
            foreignKeysOut: 0,
            foreignKeysIn: 1,
            relatedReal: 1,
            inferredLow: 0,
            dependencies: 1);

        var explanation = _service.Build(table, [], CreateCalibrationSummaries());

        Assert.Equal(TableClassification.Audit, explanation.Classification);
        Assert.Contains(explanation.ClassificationReasons, reason => reason.Contains("audit-log indicators", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(explanation.Debug);
        Assert.Contains(explanation.Debug!.RuleTrace, entry => entry.RuleId == "R_CLASS_AUDIT_NAME" && entry.Matched);
    }

    [Fact]
    public void Build_ShouldClassifyCentral_WhenConnectionScoreAboveCalibratedThreshold()
    {
        var table = CreateTable(
            schema: "dbo",
            name: "Orders",
            columns: ["OrderId", "CustomerId", "StatusCode", "CreatedUtc", "AmountTotal"],
            primaryKeyColumns: ["OrderId"],
            foreignKeysOut: 2,
            foreignKeysIn: 2,
            relatedReal: 4,
            inferredLow: 1,
            dependencies: 2);

        var explanation = _service.Build(table, [], CreateCalibrationSummaries());

        Assert.Equal(ConnectivityRole.Central, explanation.ConnectivityRole);
        Assert.True(explanation.ConnectionSummary.TotalConnectionScore >= (int)explanation.Debug!.AppliedThresholds["centralScoreThreshold"]);
        Assert.Contains(explanation.ConnectivityReasons, reason => reason.Contains("central threshold", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Build_ShouldNotRaiseDuplicateWarning_OnSingleWeakSignal()
    {
        var table = CreateTable(
            schema: "dbo",
            name: "LegacyData",
            columns: ["LegacyDataId", "Code", "Name"],
            primaryKeyColumns: ["LegacyDataId"],
            foreignKeysOut: 0,
            foreignKeysIn: 0,
            relatedReal: 0,
            inferredLow: 0,
            dependencies: 0);

        var weakAnnotation = new Annotation(
            Guid.NewGuid(),
            "dbo.LegacyData",
            "dbo",
            "LegacyData",
            "Potential duplicate",
            "",
            "Needs review",
            "dbo",
            false,
            [],
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);

        var explanation = _service.Build(table, [weakAnnotation], CreateCalibrationSummaries());

        Assert.DoesNotContain(explanation.Warnings, warning => warning.Code == "DUPLICATE_USAGE");
    }

    [Fact]
    public void Build_ShouldRaiseDuplicateWarning_OnCorroboratedSignals()
    {
        var table = CreateTable(
            schema: "dbo",
            name: "LegacyData",
            columns: ["LegacyDataId", "Code", "Name"],
            primaryKeyColumns: ["LegacyDataId"],
            foreignKeysOut: 0,
            foreignKeysIn: 0,
            relatedReal: 0,
            inferredLow: 0,
            dependencies: 0);

        var annotation1 = new Annotation(
            Guid.NewGuid(),
            "dbo.LegacyData",
            "dbo",
            "LegacyData",
            "Legacy copy",
            "duplicate row source",
            "shadow table",
            "dbo",
            false,
            ["duplicate"],
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);

        var annotation2 = new Annotation(
            Guid.NewGuid(),
            "dbo.LegacyData",
            "dbo",
            "LegacyData",
            "Redundant mapping",
            "redundant usage",
            "",
            "dbo",
            false,
            [],
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);

        var explanation = _service.Build(table, [annotation1, annotation2], CreateCalibrationSummaries());

        Assert.Contains(explanation.Warnings, warning => warning.Code == "DUPLICATE_USAGE");
    }

    [Theory]
    [MemberData(nameof(PeripheralThresholdCases))]
    public void Build_ShouldApplyPeripheralBoundary_ForCentralVsPeripheral(
        string scenario,
        int relatedReal,
        int inferredLow,
        int dependencies,
        ConnectivityRole expectedRole,
        bool expectedPeripheralRuleMatch,
        int expectedScoreDeltaFromThreshold)
    {
        Assert.False(string.IsNullOrWhiteSpace(scenario));

        var table = CreateTable(
            schema: "dbo",
            name: "ConnectivityBoundary",
            columns: ["ConnectivityBoundaryId", "Name", "Code"],
            primaryKeyColumns: ["ConnectivityBoundaryId"],
            foreignKeysOut: 0,
            foreignKeysIn: 0,
            relatedReal: relatedReal,
            inferredLow: inferredLow,
            dependencies: dependencies);

        var explanation = _service.Build(table, [], CreateCalibrationSummaries());
        var peripheralThreshold = (int)explanation.Debug!.AppliedThresholds["peripheralScoreThreshold"];
        var scoreDelta = explanation.ConnectionSummary.TotalConnectionScore - peripheralThreshold;
        var peripheralTrace = explanation.Debug.RuleTrace.Single(entry => entry.RuleId == "R_CONN_PERIPHERAL_SCORE");

        Assert.Equal(expectedRole, explanation.ConnectivityRole);
        Assert.Equal(expectedPeripheralRuleMatch, peripheralTrace.Matched);
        Assert.Equal(expectedScoreDeltaFromThreshold, scoreDelta);
        Assert.Equal(expectedPeripheralRuleMatch, scoreDelta <= 0);
    }

    [Theory]
    [MemberData(nameof(CentralThresholdCases))]
    public void Build_ShouldApplyCentralBoundary_ForCentralVsPeripheral(
        string scenario,
        int relatedReal,
        int inferredLow,
        int dependencies,
        bool expectedCentralRuleMatch,
        int expectedScoreDeltaFromThreshold,
        string expectedConnectivityReasonFragment)
    {
        Assert.False(string.IsNullOrWhiteSpace(scenario));

        var table = CreateTable(
            schema: "dbo",
            name: "CentralBoundary",
            columns: ["CentralBoundaryId", "CreatedUtc", "AmountTotal", "StatusCode"],
            primaryKeyColumns: ["CentralBoundaryId"],
            foreignKeysOut: 1,
            foreignKeysIn: 1,
            relatedReal: relatedReal,
            inferredLow: inferredLow,
            dependencies: dependencies);

        var explanation = _service.Build(table, [], CreateCalibrationSummaries());
        var centralThreshold = (int)explanation.Debug!.AppliedThresholds["centralScoreThreshold"];
        var scoreDelta = explanation.ConnectionSummary.TotalConnectionScore - centralThreshold;
        var centralTrace = explanation.Debug.RuleTrace.Single(entry => entry.RuleId == "R_CONN_CENTRAL_SCORE");

        Assert.Equal(ConnectivityRole.Central, explanation.ConnectivityRole);
        Assert.Equal(expectedCentralRuleMatch, centralTrace.Matched);
        Assert.Equal(expectedScoreDeltaFromThreshold, scoreDelta);
        Assert.Contains(explanation.ConnectivityReasons, reason => reason.Contains(expectedConnectivityReasonFragment, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [MemberData(nameof(LegacyHighWarningCases))]
    public void Build_ShouldApplyHighWarningBoundary_ForLegacyRisky(
        string scenario,
        int deprecatedAnnotationCount,
        ConnectivityRole expectedRole,
        bool expectedLegacyWarningRuleMatch)
    {
        Assert.False(string.IsNullOrWhiteSpace(scenario));

        var table = CreateTable(
            schema: "dbo",
            name: "OperationalLedger",
            columns: ["OperationalLedgerId", "Name", "Code"],
            primaryKeyColumns: ["OperationalLedgerId"],
            foreignKeysOut: 0,
            foreignKeysIn: 0,
            relatedReal: 1,
            inferredLow: 0,
            dependencies: 0);

        var annotations = CreateDeprecatedAnnotations(deprecatedAnnotationCount, "dbo", "OperationalLedger");
        var explanation = _service.Build(table, annotations, CreateCalibrationSummaries());
        var highWarningTrace = explanation.Debug!.RuleTrace.Single(entry => entry.RuleId == "R_CONN_LEGACY_HIGH_WARNING");

        Assert.Equal(expectedRole, explanation.ConnectivityRole);
        Assert.Equal(expectedLegacyWarningRuleMatch, highWarningTrace.Matched);

        if (expectedLegacyWarningRuleMatch)
        {
            Assert.Contains(explanation.Warnings, warning => warning.Code == "DEPRECATED");
            Assert.Contains(explanation.ConnectivityReasons, reason => reason.Contains("elevated legacy/risk", StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            Assert.DoesNotContain(explanation.Warnings, warning => warning.Code == "DEPRECATED");
        }
    }

    [Theory]
    [MemberData(nameof(LegacyInferredPatternCases))]
    public void Build_ShouldApplyInferredPatternBoundary_ForLegacyRisky(
        string scenario,
        int inferredLow,
        ConnectivityRole expectedRole,
        bool expectedLegacyInferredRuleMatch,
        int expectedLowConfidenceDelta)
    {
        Assert.False(string.IsNullOrWhiteSpace(scenario));

        var table = CreateTable(
            schema: "dbo",
            name: "EdgeInferredBoundary",
            columns: ["EdgeInferredBoundaryId", "Name", "Code"],
            primaryKeyColumns: ["EdgeInferredBoundaryId"],
            foreignKeysOut: 0,
            foreignKeysIn: 0,
            relatedReal: 0,
            inferredLow: inferredLow,
            dependencies: 0);

        var explanation = _service.Build(table, [], CreateCalibrationSummaries());
        var lowConfidenceThreshold = (int)explanation.Debug!.AppliedThresholds["lowConfidenceInferredWarningThreshold"];
        var lowConfidenceDelta = inferredLow - lowConfidenceThreshold;
        var legacyInferredTrace = explanation.Debug.RuleTrace.Single(entry => entry.RuleId == "R_CONN_LEGACY_INFERRED_RATIO");

        Assert.Equal(expectedRole, explanation.ConnectivityRole);
        Assert.Equal(expectedLegacyInferredRuleMatch, legacyInferredTrace.Matched);
        Assert.Equal(expectedLowConfidenceDelta, lowConfidenceDelta);
    }

    [Theory]
    [MemberData(nameof(LowConfidenceWarningCases))]
    public void Build_ShouldApplyLowConfidenceWarningBoundary(
        string scenario,
        int relatedReal,
        int inferredLow,
        bool expectedHeuristicWarning)
    {
        Assert.False(string.IsNullOrWhiteSpace(scenario));

        var table = CreateTable(
            schema: "dbo",
            name: "HeuristicBoundary",
            columns: ["HeuristicBoundaryId", "Name", "Code"],
            primaryKeyColumns: ["HeuristicBoundaryId"],
            foreignKeysOut: 0,
            foreignKeysIn: 0,
            relatedReal: relatedReal,
            inferredLow: inferredLow,
            dependencies: 0);

        var explanation = _service.Build(table, [], CreateCalibrationSummaries());
        var threshold = (int)explanation.Debug!.AppliedThresholds["lowConfidenceInferredWarningThreshold"];
        var trace = explanation.Debug.RuleTrace.Single(entry => entry.RuleId == "R_WARN_HEURISTIC_DENSITY");

        Assert.Equal(expectedHeuristicWarning, explanation.Warnings.Any(warning => warning.Code == "HEURISTIC_LINKS"));
        Assert.Equal(expectedHeuristicWarning, trace.Matched);
        Assert.Equal(expectedHeuristicWarning, inferredLow >= threshold);
    }

    [Theory]
    [MemberData(nameof(InferredRatioWarningCases))]
    public void Build_ShouldApplyInferredRatioWarningBoundary(
        string scenario,
        int relatedReal,
        int inferredLow,
        bool expectedHeuristicWarning)
    {
        Assert.False(string.IsNullOrWhiteSpace(scenario));

        var table = CreateTable(
            schema: "dbo",
            name: "RatioBoundary",
            columns: ["RatioBoundaryId", "Name", "Code"],
            primaryKeyColumns: ["RatioBoundaryId"],
            foreignKeysOut: 0,
            foreignKeysIn: 0,
            relatedReal: relatedReal,
            inferredLow: inferredLow,
            dependencies: 0);

        var explanation = _service.Build(table, [], CreateCalibrationSummaries());
        var ratioThreshold = explanation.Debug!.AppliedThresholds["riskInferredRatioThreshold"];
        var actualRatio = explanation.ConnectionSummary.InferredRelationshipCount /
                          Math.Max(1d, explanation.ConnectionSummary.InferredRelationshipCount + explanation.ConnectionSummary.RealRelationshipCount);
        var trace = explanation.Debug.RuleTrace.Single(entry => entry.RuleId == "R_WARN_HEURISTIC_DENSITY");

        Assert.Equal(expectedHeuristicWarning, actualRatio >= ratioThreshold);
        Assert.Equal(expectedHeuristicWarning, explanation.Warnings.Any(warning => warning.Code == "HEURISTIC_LINKS"));
        Assert.Equal(expectedHeuristicWarning, trace.Matched);
    }

    [Fact]
    public void Build_ShouldBuildConnectionSummary_WithWeightedScoreAndConfidenceOrdering()
    {
        var table = CreateTable(
            schema: "dbo",
            name: "ConnectionSummaryTable",
            columns: ["ConnectionSummaryTableId", "Name", "Code"],
            primaryKeyColumns: ["ConnectionSummaryTableId"],
            foreignKeysOut: 0,
            foreignKeysIn: 0,
            relatedReal: 2,
            inferredLow: 3,
            dependencies: 1);

        var explanation = _service.Build(table, [], CreateCalibrationSummaries());
        var summary = explanation.ConnectionSummary;

        Assert.Equal(2, summary.RealRelationshipCount);
        Assert.Equal(3, summary.InferredRelationshipCount);
        Assert.Equal(1, summary.DependencyCount);
        Assert.Equal((2 * 3) + 3 + (1 * 2), summary.TotalConnectionScore);
        Assert.Equal(5, summary.TopConnectedTables.Count);
        Assert.True(summary.TopConnectedTables[0].ConfidenceScore >= summary.TopConnectedTables[^1].ConfidenceScore);
        Assert.All(summary.TopConnectedTables.Take(2), tableInsight => Assert.False(tableInsight.IsInferred));
        Assert.All(summary.TopConnectedTables.Skip(2), tableInsight => Assert.True(tableInsight.IsInferred));
    }

    public static IEnumerable<object[]> PeripheralThresholdCases()
    {
        yield return ["below peripheral cutoff", 0, 1, 0, ConnectivityRole.Peripheral, true, -1];
        yield return ["exactly at peripheral cutoff", 0, 0, 1, ConnectivityRole.Peripheral, true, 0];
        yield return ["just above peripheral cutoff", 1, 0, 0, ConnectivityRole.Central, false, 1];
    }

    public static IEnumerable<object[]> CentralThresholdCases()
    {
        yield return ["just below central cutoff", 2, 0, 2, false, -1, "between peripheral and central thresholds"];
        yield return ["exactly at central cutoff", 3, 2, 0, true, 0, "above calibrated central threshold"];
        yield return ["just above central cutoff", 4, 0, 0, true, 1, "above calibrated central threshold"];
    }

    public static IEnumerable<object[]> LegacyHighWarningCases()
    {
        yield return ["below high-warning cutoff", 0, ConnectivityRole.Central, false];
        yield return ["exactly at high-warning cutoff", 1, ConnectivityRole.LegacyRisky, true];
        yield return ["above high-warning cutoff", 2, ConnectivityRole.LegacyRisky, true];
    }

    public static IEnumerable<object[]> LegacyInferredPatternCases()
    {
        yield return ["below low-confidence inferred cutoff", 2, ConnectivityRole.Peripheral, false, -1];
        yield return ["exactly at low-confidence inferred cutoff", 3, ConnectivityRole.LegacyRisky, true, 0];
        yield return ["above low-confidence inferred cutoff", 4, ConnectivityRole.LegacyRisky, true, 1];
    }

    public static IEnumerable<object[]> LowConfidenceWarningCases()
    {
        yield return ["below low-confidence warning cutoff", 1, 2, false];
        yield return ["exactly at low-confidence warning cutoff", 1, 3, true];
        yield return ["above low-confidence warning cutoff", 1, 4, true];
    }

    public static IEnumerable<object[]> InferredRatioWarningCases()
    {
        yield return ["below inferred-ratio warning cutoff", 2, 3, false];
        yield return ["exactly at inferred-ratio warning cutoff", 19, 31, true];
        yield return ["above inferred-ratio warning cutoff", 3, 5, true];
    }

    private static IReadOnlyList<Annotation> CreateDeprecatedAnnotations(int count, string schema, string table)
    {
        return Enumerable.Range(0, count)
            .Select(index => new Annotation(
                Guid.NewGuid(),
                $"{schema}.{table}",
                schema,
                table,
                $"Deprecated marker {index}",
                "Deprecated business flow",
                "Migration pending",
                "dbo",
                true,
                [],
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow))
            .ToList();
    }

    private static TableInfo CreateTable(
        string schema,
        string name,
        IReadOnlyList<string> columns,
        IReadOnlyList<string> primaryKeyColumns,
        int foreignKeysOut,
        int foreignKeysIn,
        int relatedReal,
        int inferredLow,
        int dependencies)
    {
        var columnInfos = columns
            .Select(column => new ColumnInfo(column, "int", false, "test"))
            .ToList();

        var fkOut = Enumerable.Range(0, foreignKeysOut)
            .Select(index => new ForeignKeyInfo($"FK_OUT_{index}", schema, name, $"Col{index}", "dbo", $"Parent{index}", "Id"))
            .ToList();

        var fkIn = Enumerable.Range(0, foreignKeysIn)
            .Select(index => new ForeignKeyInfo($"FK_IN_{index}", "dbo", $"Child{index}", "Id", schema, name, $"Col{index}"))
            .ToList();

        var related = Enumerable.Range(0, relatedReal)
            .Select(index => new RelatedTableLink(
                "dbo",
                $"Related{index}",
                "References",
                ConfidenceLevel.High,
                "FK relationship",
                95,
                RelationshipSource.ForeignKey,
                false))
            .ToList();

        var inferred = Enumerable.Range(0, inferredLow)
            .Select(index => new RelatedTableLink(
                "dbo",
                $"Inferred{index}",
                "Naming heuristic",
                ConfidenceLevel.Low,
                "Heuristic relationship",
                30,
                RelationshipSource.Heuristic,
                true))
            .ToList();

        var dependencyInfos = Enumerable.Range(0, dependencies)
            .Select(index => new DependencyInfo("reporting", $"vw{index}", DatabaseObjectType.View, "Reads", "test dependency"))
            .ToList();

        return new TableInfo(
            Id: $"{schema}.{name}",
            Schema: schema,
            Name: name,
            Summary: "test",
            Domain: schema,
            PrimaryKeyColumns: primaryKeyColumns,
            Columns: columnInfos,
            ForeignKeysOut: fkOut,
            ForeignKeysIn: fkIn,
            RowCount: null,
            RelatedTables: related,
            Dependencies: dependencyInfos,
            InferredRelationships: inferred,
            Explanation: null);
    }

    private static IReadOnlyList<DatabaseObjectSummary> CreateCalibrationSummaries()
    {
        return
        [
            new DatabaseObjectSummary("dbo.Table1", "dbo", "Table1", DatabaseObjectType.Table, "", "dbo", 1),
            new DatabaseObjectSummary("dbo.Table2", "dbo", "Table2", DatabaseObjectType.Table, "", "dbo", 2),
            new DatabaseObjectSummary("dbo.Table3", "dbo", "Table3", DatabaseObjectType.Table, "", "dbo", 3),
            new DatabaseObjectSummary("dbo.Table4", "dbo", "Table4", DatabaseObjectType.Table, "", "dbo", 4),
            new DatabaseObjectSummary("dbo.Table5", "dbo", "Table5", DatabaseObjectType.Table, "", "dbo", 8),
            new DatabaseObjectSummary("dbo.Table6", "dbo", "Table6", DatabaseObjectType.Table, "", "dbo", 10),
            new DatabaseObjectSummary("dbo.Table7", "dbo", "Table7", DatabaseObjectType.Table, "", "dbo", 12),
            new DatabaseObjectSummary("dbo.Table8", "dbo", "Table8", DatabaseObjectType.Table, "", "dbo", 15)
        ];
    }
}
