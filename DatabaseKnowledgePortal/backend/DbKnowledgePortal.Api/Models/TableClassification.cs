namespace DbKnowledgePortal.Api.Models;

public enum TableClassification
{
    Master,
    Transaction,
    Lookup,
    Join,
    History,
    Audit,
    Config,
    Staging,
    Unknown
}
