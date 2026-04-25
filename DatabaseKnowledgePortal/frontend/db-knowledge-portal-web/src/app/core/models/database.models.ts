export type DatabaseObjectType = 'Table' | 'Column' | 'View' | 'StoredProcedure';

export type ConfidenceLevel = 'Low' | 'Medium' | 'High';

export type RelationshipSource = 'ForeignKey' | 'DependencyPattern' | 'Heuristic';

export type TableClassification = 'Master' | 'Transaction' | 'Lookup' | 'Join' | 'History' | 'Audit' | 'Config' | 'Staging' | 'Unknown';

export type ConnectivityRole = 'Central' | 'Peripheral' | 'LegacyRisky';

export interface DatabaseObjectSummary {
  id: string;
  schema: string;
  name: string;
  objectType: DatabaseObjectType;
  summary: string;
  domain: string;
  connectionScore: number;
}

export interface ColumnInfo {
  name: string;
  dataType: string;
  isNullable: boolean;
  description: string;
}

export interface ForeignKeyInfo {
  name: string;
  sourceSchema: string;
  sourceTable: string;
  sourceColumn: string;
  targetSchema: string;
  targetTable: string;
  targetColumn: string;
}

export interface DependencyInfo {
  objectSchema: string;
  objectName: string;
  objectType: DatabaseObjectType;
  dependencyType: string;
  notes: string;
}

export interface RelatedTableLink {
  schema: string;
  table: string;
  relationshipType: string;
  confidence: ConfidenceLevel;
  reason: string;
  confidenceScore: number;
  source: RelationshipSource;
  isInferred: boolean;
}

export interface InferredRelationship {
  sourceSchema: string;
  sourceTable: string;
  sourceColumn: string;
  targetSchema: string;
  targetTable: string;
  targetColumn: string;
  confidence: ConfidenceLevel;
  reason: string;
  confidenceScore: number;
  source: RelationshipSource;
  relationshipType: string;
}

export interface RelationshipGraphNode {
  id: string;
  schema: string;
  table: string;
  isFocus: boolean;
  role: string;
}

export interface RelationshipGraphEdge {
  fromId: string;
  toId: string;
  label: string;
  confidence: ConfidenceLevel;
  inferred: boolean;
  confidenceScore: number;
  source: RelationshipSource;
  reason: string;
}

export interface RelationshipGraph {
  focusTableId: string;
  nodes: RelationshipGraphNode[];
  edges: RelationshipGraphEdge[];
  inferredRelationships: InferredRelationship[];
}

export interface ConnectedTableInsight {
  schema: string;
  table: string;
  relationshipType: string;
  source: RelationshipSource;
  confidence: ConfidenceLevel;
  confidenceScore: number;
  isInferred: boolean;
  reason: string;
}

export interface TableConnectionSummary {
  realRelationshipCount: number;
  inferredRelationshipCount: number;
  dependencyCount: number;
  totalConnectionScore: number;
  topConnectedTables: ConnectedTableInsight[];
}

export interface ExplanationWarning {
  code: string;
  severity: string;
  message: string;
  reason: string;
}

export interface TableExplanation {
  representation: string;
  classification: TableClassification;
  classificationReasons: string[];
  connectivityRole: ConnectivityRole;
  connectivityReasons: string[];
  connectionSummary: TableConnectionSummary;
  warnings: ExplanationWarning[];
  badges: string[];
  debug?: TableExplanationDebug;
}

export interface ExplanationRuleTraceEntry {
  ruleId: string;
  category: string;
  matched: boolean;
  scoreImpact: number;
  reason: string;
  metric?: string;
  threshold?: string;
}

export interface TableExplanationDebug {
  appliedThresholds: Record<string, number>;
  classificationScores: Record<string, number>;
  ruleTrace: ExplanationRuleTraceEntry[];
}

export interface TableInfo {
  id: string;
  schema: string;
  name: string;
  summary: string;
  domain: string;
  primaryKeyColumns: string[];
  columns: ColumnInfo[];
  foreignKeysOut: ForeignKeyInfo[];
  foreignKeysIn: ForeignKeyInfo[];
  rowCount: number | null;
  relatedTables: RelatedTableLink[];
  dependencies: DependencyInfo[];
  inferredRelationships?: RelatedTableLink[];
  explanation?: TableExplanation;
}

export interface DomainGroup {
  key: string;
  displayName: string;
  description: string;
  tables: number;
  views: number;
  storedProcedures: number;
  highlightTables: string[];
}

export interface Annotation {
  id: string;
  objectId: string;
  schema: string;
  tableName: string;
  title: string;
  description: string;
  notes: string;
  domain: string;
  isDeprecated: boolean;
  tags: string[];
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface UpsertAnnotationRequest {
  title: string;
  description: string;
  notes: string;
  domain: string;
  isDeprecated: boolean;
  tags: string[];
}

export interface DashboardOverview {
  tables: number;
  columns: number;
  views: number;
  storedProcedures: number;
  recentlyViewed: DatabaseObjectSummary[];
  topConnectedTables: DatabaseObjectSummary[];
}

export type ChainConfidenceLevel = 'Low' | 'Medium' | 'High';

export interface CrossLayerChainLinkDetail {
  linkId: string;
  linkType: string;
  source: string;
  confidence: ChainConfidenceLevel;
  confidenceScore: number;
  reason: string;
  evidence: string;
}

export interface CrossLayerFullChain {
  chainId: string;
  dbObjectId: string;
  apiEndpointId: string;
  apiRoute: string;
  apiHandlerName: string;
  apiSourceFilePath: string;
  apiServiceTypes: string[];
  xmlDocumentId: string;
  xmlDocumentPath: string;
  xmlBindingId: string | null;
  xmlBindingPath: string | null;
  xmlBindingKind: string | null;
  overallConfidence: ChainConfidenceLevel;
  overallConfidenceScore: number;
  links: CrossLayerChainLinkDetail[];
}

export interface CrossLayerChainGroup {
  groupBy: string;
  groupKey: string;
  count: number;
  chains: CrossLayerFullChain[];
}

export interface CrossLayerChainExportResult {
  generatedAtUtc: string;
  minimumConfidence: string;
  groupBy: string;
  totalChains: number;
  confidenceRules: string[];
  chains: CrossLayerFullChain[];
  groups: CrossLayerChainGroup[];
  warnings: string[];
}

export interface WorkflowStep {
  stepId: string;
  sequence: number;
  operationKey: string;
  action: string;
  title: string;
  description: string;
  apiEndpointId: string;
  httpMethod: string;
  routeTemplate: string;
  handlerName: string;
  confidenceScore: number;
  evidence: string[];
}

export interface WorkflowPrecondition {
  preconditionId: string;
  requirementType: string;
  entityId: string;
  description: string;
  confidenceScore: number;
  evidence: string[];
}

export interface WorkflowFieldRequirement {
  requirementId: string;
  fieldName: string;
  dataType: string;
  isRequired: boolean;
  source: string;
  appliesToOperationKey: string;
  appliesToApiEndpointId: string | null;
  confidenceScore: number;
  evidence: string[];
}

export interface WorkflowArtifactLink {
  linkId: string;
  artifactType: string;
  artifactId: string;
  role: string;
  apiEndpointId: string | null;
  dbObjectId: string | null;
  xmlDocumentId: string | null;
  xmlBindingId: string | null;
  confidenceScore: number;
  evidence: string[];
}

export interface WorkflowInfo {
  workflowId: string;
  name: string;
  primaryVerb: string;
  primaryEntity: string;
  intent: string;
  summary: string;
  tags: string[];
  confidenceScore: number;
  source: string;
  reason: string;
  steps: WorkflowStep[];
  preconditions: WorkflowPrecondition[];
  fieldRequirements: WorkflowFieldRequirement[];
  artifactLinks: WorkflowArtifactLink[];
  evidence: string[];
}

export interface WorkflowDiscoveryResult {
  generatedAtUtc: string;
  rules: string[];
  workflows: WorkflowInfo[];
  warnings: string[];
}

export interface WorkflowSearchMatch {
  workflowId: string;
  name: string;
  intent: string;
  matchScore: number;
  matchedTerms: string[];
  confidenceScore: number;
  stepCount: number;
  preconditionCount: number;
  fieldRequirementCount: number;
}

export interface WorkflowSearchResult {
  generatedAtUtc: string;
  query: string;
  totalMatches: number;
  matches: WorkflowSearchMatch[];
  rules: string[];
  warnings: string[];
}

export interface FeatureRecipe {
  recipeId: string;
  query: string;
  workflowId: string;
  workflowName: string;
  matchScore: number;
  sequence: string[];
  requiredEntities: string[];
  requiredFields: string[];
  artifactLinks: WorkflowArtifactLink[];
  reusePatterns: string[];
  evidence: string[];
}

export interface FeatureRecipeResult {
  generatedAtUtc: string;
  query: string;
  totalMatches: number;
  recipes: FeatureRecipe[];
  rules: string[];
  warnings: string[];
}

export interface WorkflowCatalogEntry {
  workflowId: string;
  name: string;
  primaryVerb: string;
  primaryEntity: string;
  intent: string;
  confidenceScore: number;
  relevanceScore: number;
  source: string;
  reason: string;
  stepCount: number;
  preconditionCount: number;
  fieldRequirementCount: number;
  artifactCount: number;
  tags: string[];
  evidence: string[];
}

export interface WorkflowCatalogGroup {
  groupBy: string;
  groupKey: string;
  count: number;
  workflows: WorkflowCatalogEntry[];
}

export interface WorkflowCatalogCount {
  key: string;
  count: number;
  highConfidenceCount: number;
  mediumConfidenceCount: number;
  lowConfidenceCount: number;
}

export interface WorkflowCatalogDuplicateHint {
  hintId: string;
  primaryEntity: string;
  similarityScore: number;
  reason: string;
  workflowIds: string[];
  workflowNames: string[];
}

export interface WorkflowCatalogResult {
  generatedAtUtc: string;
  groupBy: string;
  sortBy: string;
  query: string | null;
  totalWorkflows: number;
  workflows: WorkflowCatalogEntry[];
  groups: WorkflowCatalogGroup[];
  verbSummary: WorkflowCatalogCount[];
  entitySummary: WorkflowCatalogCount[];
  weakWorkflows: WorkflowCatalogEntry[];
  duplicateHints: WorkflowCatalogDuplicateHint[];
  rules: string[];
  warnings: string[];
}
