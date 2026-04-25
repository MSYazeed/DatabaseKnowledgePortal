import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { toObservable, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { catchError, debounceTime, distinctUntilChanged, forkJoin, of, switchMap, tap } from 'rxjs';
import {
  FeatureRecipe,
  FeatureRecipeResult,
  WorkflowCatalogCount,
  WorkflowCatalogDuplicateHint,
  WorkflowCatalogEntry,
  WorkflowCatalogResult,
  WorkflowInfo,
  WorkflowSearchMatch,
  WorkflowSearchResult,
  WorkflowArtifactLink,
  WorkflowFieldRequirement,
  WorkflowPrecondition
} from '../../core/models/database.models';
import { PortalApiService } from '../../core/services/portal-api.service';
import { EmptyStateComponent } from '../../shared/components/empty-state/empty-state.component';
import { LoadingSkeletonComponent } from '../../shared/components/loading-skeleton/loading-skeleton.component';

interface LookupPayload {
  catalog: WorkflowCatalogResult;
  search: WorkflowSearchResult;
  recipes: FeatureRecipeResult;
}

interface WorkflowDetailPayload {
  workflow: WorkflowInfo | null;
  recipe: FeatureRecipe | null;
  error: string | null;
}

type FlowSectionKey = 'summary' | 'prerequisites' | 'fields' | 'steps' | 'artifacts' | 'confidence';

interface SourceGroup {
  key: 'api' | 'xml' | 'db' | 'other';
  title: string;
  className: string;
  links: WorkflowArtifactLink[];
}

@Component({
  selector: 'app-workflow-discovery-page',
  standalone: true,
  imports: [DatePipe, RouterLink, EmptyStateComponent, LoadingSkeletonComponent],
  templateUrl: './workflow-discovery-page.component.html',
  styleUrl: './workflow-discovery-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class WorkflowDiscoveryPageComponent {
  private readonly api = inject(PortalApiService);
  private readonly destroyRef = inject(DestroyRef);

  readonly query = signal('');
  readonly maxResults = signal(12);
  readonly groupBy = signal<'none' | 'verb' | 'entity'>('entity');
  readonly sortBy = signal<'confidence' | 'relevance' | 'name'>('confidence');
  readonly loading = signal(true);
  readonly catalogResult = signal<WorkflowCatalogResult | null>(null);
  readonly searchResult = signal<WorkflowSearchResult | null>(null);
  readonly recipeResult = signal<FeatureRecipeResult | null>(null);

  readonly selectedWorkflowId = signal<string | null>(null);
  readonly workflowDetail = signal<WorkflowInfo | null>(null);
  readonly workflowRecipe = signal<FeatureRecipe | null>(null);
  readonly workflowDetailLoading = signal(false);
  readonly workflowDetailError = signal<string | null>(null);

  readonly showAllPrerequisites = signal(false);
  readonly showAllFields = signal(false);
  readonly showAllArtifacts = signal(false);
  readonly showAllEvidence = signal(false);

  readonly expandSummarySection = signal(true);
  readonly expandPrerequisitesSection = signal(true);
  readonly expandFieldsSection = signal(true);
  readonly expandStepsSection = signal(true);
  readonly expandArtifactsSection = signal(false);
  readonly expandConfidenceSection = signal(true);

  readonly copiedArtifactLinkId = signal<string | null>(null);

  readonly quickPhrases = ['participant books a course', 'create event', 'assign participant'];
  readonly maxResultOptions = [8, 12, 20];
  readonly groupByOptions: Array<'entity' | 'verb' | 'none'> = ['entity', 'verb', 'none'];
  readonly sortByOptions: Array<'confidence' | 'relevance' | 'name'> = ['confidence', 'relevance', 'name'];

  readonly hasQuery = computed(() => this.query().trim().length > 0);
  readonly catalogWorkflows = computed(() => this.catalogResult()?.workflows ?? []);
  readonly catalogGroups = computed(() => this.catalogResult()?.groups ?? []);
  readonly verbSummary = computed<WorkflowCatalogCount[]>(() => this.catalogResult()?.verbSummary ?? []);
  readonly entitySummary = computed<WorkflowCatalogCount[]>(() => this.catalogResult()?.entitySummary ?? []);
  readonly weakWorkflows = computed<WorkflowCatalogEntry[]>(() => this.catalogResult()?.weakWorkflows ?? []);
  readonly duplicateHints = computed<WorkflowCatalogDuplicateHint[]>(() => this.catalogResult()?.duplicateHints ?? []);

  readonly matches = computed(() => this.searchResult()?.matches ?? []);
  readonly recipes = computed(() => this.recipeResult()?.recipes ?? []);

  readonly searchMatchByWorkflowId = computed(() => {
    const map = new Map<string, WorkflowSearchMatch>();
    for (const match of this.matches()) {
      if (!map.has(match.workflowId)) {
        map.set(match.workflowId, match);
      }
    }

    return map;
  });

  readonly selectedRecipe = computed(() => {
    const workflowId = this.selectedWorkflowId();
    if (!workflowId) {
      return null;
    }

    if (this.hasQuery()) {
      const queryRecipe = this.recipes().find((item) => item.workflowId === workflowId);
      if (queryRecipe) {
        return queryRecipe;
      }
    }

    return this.workflowRecipe();
  });

  readonly rules = computed(() => {
    const catalogRules = this.catalogResult()?.rules ?? [];
    if (catalogRules.length > 0) {
      return catalogRules;
    }

    const searchRules = this.searchResult()?.rules ?? [];
    if (searchRules.length > 0) {
      return searchRules;
    }

    return this.recipeResult()?.rules ?? [];
  });

  readonly warnings = computed(() => {
    const allWarnings = [
      ...(this.catalogResult()?.warnings ?? []),
      ...(this.searchResult()?.warnings ?? []),
      ...(this.recipeResult()?.warnings ?? []),
      ...(this.workflowDetailError() ? [this.workflowDetailError() as string] : [])
    ];

    return Array.from(new Set(allWarnings));
  });

  readonly likelyPreconditions = computed<WorkflowPrecondition[]>(() => {
    const workflow = this.workflowDetail();
    if (!workflow) {
      return [];
    }

    return [...workflow.preconditions]
      .sort((a, b) => b.confidenceScore - a.confidenceScore)
      .slice(0, 40);
  });

  readonly hasLongPrerequisiteSection = computed(() => this.likelyPreconditions().length > 8);

  readonly visiblePreconditions = computed(() => {
    const all = this.likelyPreconditions();
    return this.showAllPrerequisites() ? all : all.slice(0, 8);
  });

  readonly inferredFieldRequirements = computed<WorkflowFieldRequirement[]>(() => {
    const workflow = this.workflowDetail();
    if (!workflow) {
      return [];
    }

    return [...workflow.fieldRequirements].sort((a, b) => {
      if (a.isRequired !== b.isRequired) {
        return a.isRequired ? -1 : 1;
      }

      return b.confidenceScore - a.confidenceScore;
    });
  });

  readonly keyRequiredFields = computed(() => {
    const required = this.inferredFieldRequirements().filter((item) => item.isRequired);

    const ordered = [...required].sort((a, b) => {
      const aRank = this.isExplicitRequired(a) ? 0 : this.isInferredRequired(a) ? 1 : 2;
      const bRank = this.isExplicitRequired(b) ? 0 : this.isInferredRequired(b) ? 1 : 2;
      if (aRank !== bRank) {
        return aRank - bRank;
      }

      return b.confidenceScore - a.confidenceScore;
    });

    return ordered.slice(0, 5);
  });

  readonly hasLongFieldSection = computed(() => this.inferredFieldRequirements().length > 10);
  readonly hasLongArtifactSection = computed(() => (this.workflowDetail()?.artifactLinks?.length ?? 0) > 20);

  readonly visibleFieldRequirements = computed<WorkflowFieldRequirement[]>(() => {
    const ordered = this.inferredFieldRequirements();
    if (this.showAllFields()) {
      return ordered;
    }

    return ordered.slice(0, 10);
  });

  readonly workflowHumanSummary = computed(() => {
    const workflow = this.workflowDetail();
    if (!workflow) {
      return null;
    }

    const topPreconditions = this.likelyPreconditions()
      .map((item) => this.displayEntity(item.entityId))
      .filter((item, index, all) => all.indexOf(item) === index)
      .slice(0, 3);

    const explicitRequired = this.inferredFieldRequirements()
      .filter((item) => this.isExplicitRequired(item))
      .map((item) => item.fieldName)
      .slice(0, 4);

    const inferredRequired = this.inferredFieldRequirements()
      .filter((item) => this.isInferredRequired(item))
      .map((item) => item.fieldName)
      .slice(0, 4);

    const contextual = this.inferredFieldRequirements()
      .filter((item) => this.isContextualField(item))
      .map((item) => item.fieldName)
      .slice(0, 4);

    const useWhen = `you want to ${workflow.intent.toLowerCase()} and need a practical path through the system.`;

    const beforeStart = topPreconditions.length > 0
      ? `Before starting, make sure ${this.toNaturalList(topPreconditions)} are available.`
      : 'Before starting, no clear prerequisites were identified for this workflow.';

    const provideParts: string[] = [];
    if (explicitRequired.length > 0) {
      provideParts.push(`explicit required fields like ${this.toNaturalList(explicitRequired)}`);
    }

    if (inferredRequired.length > 0) {
      provideParts.push(`inferred relationship fields like ${this.toNaturalList(inferredRequired)}`);
    }

    if (provideParts.length === 0 && contextual.length > 0) {
      provideParts.push(`contextual fields like ${this.toNaturalList(contextual)}`);
    }

    const provide = provideParts.length > 0
      ? `You will likely need to provide ${this.toNaturalList(provideParts)}.`
      : 'No clear input fields were identified yet for this workflow.';

    return {
      useWhen,
      beforeStart,
      provide
    };
  });

  readonly confidencePercent = computed(() => {
    const score = this.workflowDetail()?.confidenceScore ?? 0;
    return Math.max(0, Math.min(100, score));
  });

  readonly confidenceBreakdown = computed(() => {
    const summary = this.artifactTypeSummary();
    const getCount = (type: string) => summary.find((item) => item.type.toLowerCase() === type.toLowerCase())?.count ?? 0;

    const api = getCount('ApiEndpoint');
    const xml = getCount('XmlDocument') + getCount('XmlBinding');
    const db = getCount('DbObject');
    const total = Math.max(1, api + xml + db);

    return [
      { key: 'API', count: api, percent: Math.round((api / total) * 100), className: 'api' },
      { key: 'XML', count: xml, percent: Math.round((xml / total) * 100), className: 'xml' },
      { key: 'DB', count: db, percent: Math.round((db / total) * 100), className: 'db' }
    ];
  });

  readonly evidenceReasons = computed(() => {
    const workflow = this.workflowDetail();
    if (!workflow) {
      return [] as string[];
    }

    const reasons = [workflow.reason, ...workflow.evidence].filter((item) => item.trim().length > 0);
    return Array.from(new Set(reasons));
  });

  readonly visibleEvidenceReasons = computed(() => {
    const all = this.evidenceReasons();
    if (this.showAllEvidence()) {
      return all;
    }

    return all.slice(0, 3);
  });

  readonly artifactTypeSummary = computed(() => {
    const workflow = this.workflowDetail();
    if (!workflow) {
      return [] as Array<{ type: string; count: number }>;
    }

    const counts = new Map<string, number>();
    for (const link of workflow.artifactLinks) {
      counts.set(link.artifactType, (counts.get(link.artifactType) ?? 0) + 1);
    }

    return Array.from(counts.entries())
      .map(([type, count]) => ({ type, count }))
      .sort((a, b) => b.count - a.count || a.type.localeCompare(b.type));
  });

  readonly visibleArtifactLinks = computed<WorkflowArtifactLink[]>(() => {
    const workflow = this.workflowDetail();
    if (!workflow) {
      return [];
    }

    const ordered = [...workflow.artifactLinks].sort((a, b) => b.confidenceScore - a.confidenceScore);

    if (this.showAllArtifacts()) {
      return ordered;
    }

    return ordered.slice(0, 20);
  });

  readonly sourceGroups = computed<SourceGroup[]>(() => {
    const links = this.visibleArtifactLinks();
    const api = links.filter((item) => item.artifactType.toLowerCase() === 'apiendpoint');
    const xml = links.filter((item) =>
      item.artifactType.toLowerCase() === 'xmldocument' || item.artifactType.toLowerCase() === 'xmlbinding');
    const db = links.filter((item) => item.artifactType.toLowerCase() === 'dbobject');
    const other = links.filter((item) => !api.includes(item) && !xml.includes(item) && !db.includes(item));

    return [
      { key: 'api', title: 'API', className: 'source-api', links: api },
      { key: 'xml', title: 'XML', className: 'source-xml', links: xml },
      { key: 'db', title: 'Database', className: 'source-db', links: db },
      { key: 'other', title: 'Other', className: 'source-other', links: other }
    ];
  });

  readonly stepFlow = computed(() => {
    const steps = this.workflowDetail()?.steps ?? [];
    return steps.map((step) => ({
      ...step,
      type: this.stepType(step.action),
      typeLabel: this.stepTypeLabel(step.action)
    }));
  });

  constructor() {
    toObservable(
      computed(() => ({
        query: this.query().trim(),
        maxResults: this.maxResults(),
        groupBy: this.groupBy(),
        sortBy: this.sortBy()
      }))
    )
      .pipe(
        debounceTime(220),
        distinctUntilChanged(
          (a, b) =>
            a.query === b.query &&
            a.maxResults === b.maxResults &&
            a.groupBy === b.groupBy &&
            a.sortBy === b.sortBy
        ),
        tap(() => {
          this.loading.set(true);
          this.workflowDetailError.set(null);
          this.showAllPrerequisites.set(false);
          this.showAllFields.set(false);
          this.showAllArtifacts.set(false);
          this.showAllEvidence.set(false);
          this.resetSectionDefaults();
        }),
        switchMap((filters) => {
          return forkJoin({
            catalog: this.api
              .getWorkflowCatalog(filters.groupBy, filters.sortBy, filters.query || undefined, filters.maxResults)
              .pipe(
                catchError((error: unknown) =>
                  of(this.createCatalogErrorResult(filters.groupBy, filters.sortBy, filters.query, error))
                )
              ),
            search: (filters.query
              ? this.api.searchWorkflows(filters.query, filters.maxResults)
              : of(this.createEmptySearchResult(filters.query))
            ).pipe(
              catchError((error: unknown) => of(this.createSearchErrorResult(filters.query, error)))
            ),
            recipes: (filters.query
              ? this.api.searchFeatureRecipes(filters.query, Math.min(6, filters.maxResults))
              : of(this.createEmptyRecipeResult(filters.query))
            ).pipe(
              catchError((error: unknown) => of(this.createRecipeErrorResult(filters.query, error)))
            )
          });
        }),
        takeUntilDestroyed(this.destroyRef)
      )
      .subscribe((payload) => {
        this.catalogResult.set(payload.catalog);
        this.searchResult.set(payload.search);
        this.recipeResult.set(payload.recipes);
        this.loading.set(false);

        const currentWorkflowId = this.selectedWorkflowId();
        const availableWorkflowIds = new Set(payload.catalog.workflows.map((item) => item.workflowId));

        if (payload.catalog.workflows.length === 0) {
          this.selectedWorkflowId.set(null);
          this.workflowDetail.set(null);
          this.workflowRecipe.set(null);
          return;
        }

        if (!currentWorkflowId || !availableWorkflowIds.has(currentWorkflowId)) {
          this.selectedWorkflowId.set(payload.catalog.workflows[0]?.workflowId ?? null);
        }
      });

    toObservable(this.selectedWorkflowId)
      .pipe(
        distinctUntilChanged(),
        tap((workflowId) => {
          this.workflowDetailError.set(null);

          if (!workflowId) {
            this.workflowDetailLoading.set(false);
            this.workflowDetail.set(null);
            this.workflowRecipe.set(null);
            return;
          }

          this.workflowDetailLoading.set(true);
          this.showAllPrerequisites.set(false);
          this.showAllFields.set(false);
          this.showAllArtifacts.set(false);
          this.showAllEvidence.set(false);
          this.resetSectionDefaults();
        }),
        switchMap((workflowId) => {
          if (!workflowId) {
            return of<WorkflowDetailPayload | null>(null);
          }

          const queryHint = this.query().trim();

          return forkJoin({
            workflow: this.api.getWorkflow(workflowId),
            recipe: this.api
              .getWorkflowRecipe(workflowId, queryHint || undefined)
              .pipe(catchError(() => of<FeatureRecipe | null>(null)))
          }).pipe(
            switchMap((result) =>
              of<WorkflowDetailPayload>({
                workflow: result.workflow,
                recipe: result.recipe,
                error: null
              })
            ),
            catchError((error: unknown) =>
              of<WorkflowDetailPayload>({
                workflow: null,
                recipe: null,
                error: error instanceof Error ? error.message : 'Failed to load workflow details.'
              })
            )
          );
        }),
        takeUntilDestroyed(this.destroyRef)
      )
      .subscribe((response) => {
        if (!response) {
          this.workflowDetailLoading.set(false);
          this.workflowDetail.set(null);
          this.workflowRecipe.set(null);
          return;
        }

        if (response.error) {
          this.workflowDetailLoading.set(false);
          this.workflowDetail.set(null);
          this.workflowRecipe.set(null);
          this.workflowDetailError.set(response.error);
          return;
        }

        this.workflowDetail.set(response.workflow);
        this.workflowRecipe.set(response.recipe);
        this.workflowDetailLoading.set(false);
      });
  }

  updateQuery(value: string): void {
    this.query.set(value);
  }

  applyQuickPhrase(phrase: string): void {
    this.query.set(phrase);
  }

  setMaxResults(value: number): void {
    this.maxResults.set(value);
  }

  setGroupBy(value: 'none' | 'verb' | 'entity'): void {
    this.groupBy.set(value);
  }

  setSortBy(value: 'confidence' | 'relevance' | 'name'): void {
    this.sortBy.set(value);
  }

  openWorkflowDetails(workflowId: string): void {
    this.selectedWorkflowId.set(workflowId);
  }

  isSelected(workflowId: string): boolean {
    return this.selectedWorkflowId() === workflowId;
  }

  termHelp(term: 'inferred' | 'prerequisite' | 'confidence' | 'artifact' | 'workflow'): string {
    switch (term) {
      case 'inferred':
        return 'Inferred means the system estimated this from code, metadata, and relationships instead of a single explicit declaration.';
      case 'prerequisite':
        return 'A prerequisite is something that should already exist before this workflow can run successfully.';
      case 'confidence':
        return 'Confidence is a signal score. Higher values usually mean stronger and more consistent evidence across API, DB, and XML sources.';
      case 'artifact':
        return 'A linked source is supporting evidence such as an API endpoint, database object, XML document, or XML binding.';
      case 'workflow':
        return 'A workflow is a likely sequence of actions the system inferred for a business task.';
      default:
        return '';
    }
  }

  sectionHelp(section: 'summary' | 'prerequisites' | 'fields' | 'steps' | 'sources' | 'confidence'): string {
    switch (section) {
      case 'summary':
        return 'This summary gives a quick practical view of when to use the workflow, what should exist first, and what inputs are usually needed.';
      case 'prerequisites':
        return 'Prerequisites are likely records or entities that should exist before starting this workflow.';
      case 'fields':
        return 'Field badges show how certain the requirement is: explicit from API/DTO, inferred from relationships, or contextual.';
      case 'steps':
        return 'Steps show a likely execution path based on endpoint behavior and related metadata.';
      case 'sources':
        return 'Linked sources are evidence references (API, DB, XML) explaining why workflow steps and fields appear.';
      case 'confidence':
        return 'Confidence summarizes how strong the evidence is across linked sources. Higher usually means more reliable guidance.';
      default:
        return '';
    }
  }

  confidenceRingBackground(): string {
    const percent = this.confidencePercent();
    return `conic-gradient(rgba(73, 214, 197, 0.82) 0 ${percent}%, rgba(128, 157, 207, 0.22) ${percent}% 100%)`;
  }

  toggleSection(section: FlowSectionKey): void {
    switch (section) {
      case 'summary':
        this.expandSummarySection.update((current) => !current);
        break;
      case 'prerequisites':
        this.expandPrerequisitesSection.update((current) => !current);
        break;
      case 'fields':
        this.expandFieldsSection.update((current) => !current);
        break;
      case 'steps':
        this.expandStepsSection.update((current) => !current);
        break;
      case 'artifacts':
        this.expandArtifactsSection.update((current) => !current);
        break;
      case 'confidence':
        this.expandConfidenceSection.update((current) => !current);
        break;
      default:
        break;
    }
  }

  expandAllSections(): void {
    this.expandSummarySection.set(true);
    this.expandPrerequisitesSection.set(true);
    this.expandFieldsSection.set(true);
    this.expandStepsSection.set(true);
    this.expandArtifactsSection.set(true);
    this.expandConfidenceSection.set(true);
  }

  collapseAllSections(): void {
    this.expandSummarySection.set(false);
    this.expandPrerequisitesSection.set(false);
    this.expandFieldsSection.set(false);
    this.expandStepsSection.set(false);
    this.expandArtifactsSection.set(false);
    this.expandConfidenceSection.set(false);
  }

  fieldClarityLabel(field: WorkflowFieldRequirement): string {
    if (this.isExplicitRequired(field)) {
      return 'Explicit required';
    }

    if (this.isInferredRequired(field)) {
      return 'Inferred required';
    }

    return 'Contextual';
  }

  isExplicitRequired(field: WorkflowFieldRequirement): boolean {
    return field.isRequired && field.source.toLowerCase() === 'dtoproperty';
  }

  isInferredRequired(field: WorkflowFieldRequirement): boolean {
    return field.isRequired && !this.isExplicitRequired(field);
  }

  isContextualField(field: WorkflowFieldRequirement): boolean {
    return !field.isRequired;
  }

  fieldClarityHint(field: WorkflowFieldRequirement): string {
    if (this.isExplicitRequired(field)) {
      return 'Explicit required fields come directly from API or DTO declarations.';
    }

    if (this.isInferredRequired(field)) {
      return 'Inferred required fields are estimated from relationships and supporting evidence.';
    }

    return 'Contextual fields are useful in some scenarios, but not always required.';
  }

  searchMatchFor(workflowId: string): WorkflowSearchMatch | undefined {
    return this.searchMatchByWorkflowId().get(workflowId);
  }

  groupLabel(value: string): string {
    return value === 'verb' ? 'Verb' : value === 'entity' ? 'Primary Entity' : 'All Workflows';
  }

  tableRouteForDbObject(dbObjectId: string | null): string[] | null {
    if (!dbObjectId) {
      return null;
    }

    const parts = dbObjectId.split('.');
    if (parts.length !== 2 || !parts[0] || !parts[1]) {
      return null;
    }

    return ['/tables', parts[0], parts[1]];
  }

  togglePrerequisiteExpansion(): void {
    this.showAllPrerequisites.update((current) => !current);
  }

  toggleFieldsSection(): void {
    this.toggleSection('fields');
  }

  toggleArtifactsSection(): void {
    this.toggleSection('artifacts');
  }

  toggleFieldExpansion(): void {
    this.showAllFields.update((current) => !current);
  }

  toggleArtifactExpansion(): void {
    this.showAllArtifacts.update((current) => !current);
  }

  toggleEvidenceExpansion(): void {
    this.showAllEvidence.update((current) => !current);
  }

  isApiSource(link: WorkflowArtifactLink): boolean {
    return link.artifactType.toLowerCase() === 'apiendpoint';
  }

  async copySourceReference(link: WorkflowArtifactLink): Promise<void> {
    try {
      if (typeof navigator !== 'undefined' && navigator.clipboard?.writeText) {
        await navigator.clipboard.writeText(link.artifactId);
      }

      this.copiedArtifactLinkId.set(link.linkId);
      setTimeout(() => {
        if (this.copiedArtifactLinkId() === link.linkId) {
          this.copiedArtifactLinkId.set(null);
        }
      }, 1200);
    } catch {
      this.copiedArtifactLinkId.set(null);
    }
  }

  stepType(action: string): 'validation' | 'create' | 'update' | 'notify' | 'general' {
    const normalized = action.toLowerCase();
    if (normalized.includes('validate') || normalized.includes('check') || normalized.includes('verify')) {
      return 'validation';
    }

    if (normalized.includes('create') || normalized.includes('assign') || normalized.includes('book')) {
      return 'create';
    }

    if (normalized.includes('update') || normalized.includes('process') || normalized.includes('copy')) {
      return 'update';
    }

    if (normalized.includes('send') || normalized.includes('notify')) {
      return 'notify';
    }

    return 'general';
  }

  stepTypeLabel(action: string): string {
    const type = this.stepType(action);
    return type === 'validation'
      ? 'Validation'
      : type === 'create'
        ? 'Create/Assign'
        : type === 'update'
          ? 'Update/Process'
          : type === 'notify'
            ? 'Notify/Send'
            : 'General';
  }

  sourceIcon(group: SourceGroup): string {
    return group.key === 'api'
      ? 'API'
      : group.key === 'xml'
        ? 'XML'
        : group.key === 'db'
          ? 'DB'
          : 'SRC';
  }

  preconditionState(precondition: WorkflowPrecondition): 'Required' | 'Optional' {
    return precondition.confidenceScore >= 80 || precondition.requirementType.toLowerCase() === 'databaseforeignkey'
      ? 'Required'
      : 'Optional';
  }

  private displayEntity(entityId: string): string {
    const parts = entityId.split('.');
    return parts.length === 2 ? parts[1] : entityId;
  }

  private toNaturalList(items: string[]): string {
    if (items.length === 0) {
      return '';
    }

    if (items.length === 1) {
      return items[0] as string;
    }

    if (items.length === 2) {
      return `${items[0]} and ${items[1]}`;
    }

    return `${items.slice(0, -1).join(', ')}, and ${items[items.length - 1]}`;
  }

  private resetSectionDefaults(): void {
    this.expandSummarySection.set(true);
    this.expandPrerequisitesSection.set(true);
    this.expandFieldsSection.set(true);
    this.expandStepsSection.set(true);
    this.expandArtifactsSection.set(false);
    this.expandConfidenceSection.set(true);
  }

  private createEmptySearchResult(query: string): WorkflowSearchResult {
    return {
      generatedAtUtc: new Date().toISOString(),
      query,
      totalMatches: 0,
      matches: [],
      rules: [],
      warnings: []
    };
  }

  private createEmptyRecipeResult(query: string): FeatureRecipeResult {
    return {
      generatedAtUtc: new Date().toISOString(),
      query,
      totalMatches: 0,
      recipes: [],
      rules: [],
      warnings: []
    };
  }

  private createCatalogErrorResult(
    groupBy: 'none' | 'verb' | 'entity',
    sortBy: 'confidence' | 'relevance' | 'name',
    query: string,
    error: unknown
  ): WorkflowCatalogResult {
    const message = error instanceof Error ? error.message : 'Workflow catalog request failed.';

    return {
      generatedAtUtc: new Date().toISOString(),
      groupBy,
      sortBy,
      query: query || null,
      totalWorkflows: 0,
      workflows: [],
      groups: [],
      verbSummary: [],
      entitySummary: [],
      weakWorkflows: [],
      duplicateHints: [],
      rules: [],
      warnings: [message]
    };
  }

  private createEmptyLookup(query: string): LookupPayload {
    return {
      catalog: {
        generatedAtUtc: new Date().toISOString(),
        groupBy: this.groupBy(),
        sortBy: this.sortBy(),
        query: query || null,
        totalWorkflows: 0,
        workflows: [],
        groups: [],
        verbSummary: [],
        entitySummary: [],
        weakWorkflows: [],
        duplicateHints: [],
        rules: [],
        warnings: []
      },
      search: {
        generatedAtUtc: new Date().toISOString(),
        query,
        totalMatches: 0,
        matches: [],
        rules: [],
        warnings: []
      },
      recipes: {
        generatedAtUtc: new Date().toISOString(),
        query,
        totalMatches: 0,
        recipes: [],
        rules: [],
        warnings: []
      }
    };
  }

  private createSearchErrorResult(query: string, error: unknown): WorkflowSearchResult {
    const message = error instanceof Error ? error.message : 'Workflow search request failed.';

    return {
      generatedAtUtc: new Date().toISOString(),
      query,
      totalMatches: 0,
      matches: [],
      rules: [],
      warnings: [message]
    };
  }

  private createRecipeErrorResult(query: string, error: unknown): FeatureRecipeResult {
    const message = error instanceof Error ? error.message : 'Feature recipe request failed.';

    return {
      generatedAtUtc: new Date().toISOString(),
      query,
      totalMatches: 0,
      recipes: [],
      rules: [],
      warnings: [message]
    };
  }
}
