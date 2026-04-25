namespace DbKnowledgePortal.Api.Models;

public sealed record ExplanationCalibration(
    int TableCount,
    double ScoreP25,
    double ScoreP50,
    double ScoreP75,
    int CentralScoreThreshold,
    int PeripheralScoreThreshold,
    double RiskInferredRatioThreshold,
    int LowConfidenceInferredWarningThreshold
);
