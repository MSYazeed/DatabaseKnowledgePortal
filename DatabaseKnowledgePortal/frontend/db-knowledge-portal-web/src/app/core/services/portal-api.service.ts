import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  Annotation,
  ChainConfidenceLevel,
  CrossLayerChainExportResult,
  DashboardOverview,
  DatabaseObjectSummary,
  DatabaseObjectType,
  DependencyInfo,
  DomainGroup,
  RelatedTableLink,
  RelationshipGraph,
  TableExplanation,
  TableInfo,
  UpsertAnnotationRequest,
  WorkflowDiscoveryResult,
  WorkflowInfo,
  WorkflowSearchResult,
  FeatureRecipeResult,
  WorkflowCatalogResult,
  FeatureRecipe
} from '../models/database.models';

@Injectable({ providedIn: 'root' })
export class PortalApiService {
  private readonly http = inject(HttpClient);
  private readonly apiBaseUrl = environment.apiBaseUrl;

  getCatalog(search?: string, types?: DatabaseObjectType[]): Observable<DatabaseObjectSummary[]> {
    let params = new HttpParams();

    if (search && search.trim().length > 0) {
      params = params.set('search', search.trim());
    }

    if (types && types.length > 0) {
      for (const type of types) {
        params = params.append('types', type);
      }
    }

    return this.http.get<DatabaseObjectSummary[]>(`${this.apiBaseUrl}/catalog`, { params });
  }

  getOverview(): Observable<DashboardOverview> {
    return this.http.get<DashboardOverview>(`${this.apiBaseUrl}/catalog/overview`);
  }

  getTable(schema: string, table: string): Observable<TableInfo> {
    return this.http.get<TableInfo>(`${this.apiBaseUrl}/tables/${encodeURIComponent(schema)}/${encodeURIComponent(table)}`);
  }

  getTableExplanation(schema: string, table: string): Observable<TableExplanation> {
    return this.http.get<TableExplanation>(
      `${this.apiBaseUrl}/tables/${encodeURIComponent(schema)}/${encodeURIComponent(table)}/explanation`
    );
  }

  getRelatedTables(schema: string, table: string): Observable<RelatedTableLink[]> {
    return this.http.get<RelatedTableLink[]>(`${this.apiBaseUrl}/tables/${encodeURIComponent(schema)}/${encodeURIComponent(table)}/related`);
  }

  getDependencies(schema: string, table: string): Observable<DependencyInfo[]> {
    return this.http.get<DependencyInfo[]>(`${this.apiBaseUrl}/tables/${encodeURIComponent(schema)}/${encodeURIComponent(table)}/dependencies`);
  }

  getRelationshipGraph(schema: string, table: string): Observable<RelationshipGraph> {
    return this.http.get<RelationshipGraph>(`${this.apiBaseUrl}/relationships/${encodeURIComponent(schema)}/${encodeURIComponent(table)}`);
  }

  getDomains(): Observable<DomainGroup[]> {
    return this.http.get<DomainGroup[]>(`${this.apiBaseUrl}/domains`);
  }

  getAnnotations(schema: string, table: string): Observable<Annotation[]> {
    return this.http.get<Annotation[]>(
      `${this.apiBaseUrl}/annotations/${encodeURIComponent(schema)}/${encodeURIComponent(table)}`
    );
  }

  addAnnotation(schema: string, table: string, request: UpsertAnnotationRequest): Observable<Annotation> {
    return this.http.post<Annotation>(
      `${this.apiBaseUrl}/annotations/${encodeURIComponent(schema)}/${encodeURIComponent(table)}`,
      request
    );
  }

  updateAnnotation(schema: string, table: string, annotationId: string, request: UpsertAnnotationRequest): Observable<Annotation> {
    return this.http.put<Annotation>(
      `${this.apiBaseUrl}/annotations/${encodeURIComponent(schema)}/${encodeURIComponent(table)}/${encodeURIComponent(annotationId)}`,
      request
    );
  }

  deleteAnnotation(schema: string, table: string, annotationId: string): Observable<void> {
    return this.http.delete<void>(
      `${this.apiBaseUrl}/annotations/${encodeURIComponent(schema)}/${encodeURIComponent(table)}/${encodeURIComponent(annotationId)}`
    );
  }

  getHighConfidenceChains(
    minimumConfidence: ChainConfidenceLevel = 'High',
    groupBy: 'none' | 'db' | 'api' = 'none'
  ): Observable<CrossLayerChainExportResult> {
    const params = new HttpParams()
      .set('minimumConfidence', minimumConfidence)
      .set('groupBy', groupBy);

    return this.http.get<CrossLayerChainExportResult>(`${this.apiBaseUrl}/cross-layer/chains/high-confidence`, { params });
  }

  getWorkflowDiscovery(): Observable<WorkflowDiscoveryResult> {
    return this.http.get<WorkflowDiscoveryResult>(`${this.apiBaseUrl}/workflows`);
  }

  getWorkflowCatalog(
    groupBy: 'none' | 'verb' | 'entity' = 'entity',
    sortBy: 'confidence' | 'relevance' | 'name' = 'confidence',
    query?: string,
    maxResults = 250
  ): Observable<WorkflowCatalogResult> {
    let params = new HttpParams()
      .set('groupBy', groupBy)
      .set('sortBy', sortBy)
      .set('maxResults', maxResults);

    if (query && query.trim().length > 0) {
      params = params.set('query', query.trim());
    }

    return this.http.get<WorkflowCatalogResult>(`${this.apiBaseUrl}/workflows/catalog`, { params });
  }

  getWorkflow(workflowId: string): Observable<WorkflowInfo> {
    return this.http.get<WorkflowInfo>(`${this.apiBaseUrl}/workflows/${encodeURIComponent(workflowId)}`);
  }

  searchWorkflows(query: string, maxResults = 12): Observable<WorkflowSearchResult> {
    const params = new HttpParams()
      .set('query', query)
      .set('maxResults', maxResults);

    return this.http.get<WorkflowSearchResult>(`${this.apiBaseUrl}/workflows/search`, { params });
  }

  searchFeatureRecipes(query: string, maxResults = 8): Observable<FeatureRecipeResult> {
    const params = new HttpParams()
      .set('query', query)
      .set('maxResults', maxResults);

    return this.http.get<FeatureRecipeResult>(`${this.apiBaseUrl}/workflows/recipes`, { params });
  }

  getWorkflowRecipe(workflowId: string, queryHint?: string): Observable<FeatureRecipe> {
    let params = new HttpParams();
    if (queryHint && queryHint.trim().length > 0) {
      params = params.set('queryHint', queryHint.trim());
    }

    return this.http.get<FeatureRecipe>(`${this.apiBaseUrl}/workflows/${encodeURIComponent(workflowId)}/recipe`, { params });
  }
}
