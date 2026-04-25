import { DatePipe, KeyValuePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { catchError, distinctUntilChanged, finalize, forkJoin, map, of, switchMap, tap } from 'rxjs';
import {
  Annotation,
  ConnectivityRole,
  DatabaseObjectType,
  DependencyInfo,
  ForeignKeyInfo,
  RelatedTableLink,
  RelationshipSource,
  TableClassification,
  TableInfo,
  UpsertAnnotationRequest
} from '../../core/models/database.models';
import { PortalApiService } from '../../core/services/portal-api.service';
import { ConfidenceBadgeComponent } from '../../shared/components/confidence-badge/confidence-badge.component';
import { EmptyStateComponent } from '../../shared/components/empty-state/empty-state.component';
import { LoadingSkeletonComponent } from '../../shared/components/loading-skeleton/loading-skeleton.component';
import { ObjectTypeBadgeComponent } from '../../shared/components/object-type-badge/object-type-badge.component';

@Component({
  selector: 'app-table-details-page',
  standalone: true,
  imports: [
    RouterLink,
    FormsModule,
    DatePipe,
    KeyValuePipe,
    ConfidenceBadgeComponent,
    ObjectTypeBadgeComponent,
    EmptyStateComponent,
    LoadingSkeletonComponent
  ],
  templateUrl: './table-details-page.component.html',
  styleUrl: './table-details-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class TableDetailsPageComponent {
  private readonly api = inject(PortalApiService);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);

  readonly loading = signal(true);
  readonly table = signal<TableInfo | null>(null);
  readonly relatedTables = signal<RelatedTableLink[]>([]);
  readonly inferredRelationships = signal<RelatedTableLink[]>([]);
  readonly dependencies = signal<DependencyInfo[]>([]);
  readonly annotations = signal<Annotation[]>([]);

  readonly annotationTitle = signal('');
  readonly annotationDescription = signal('');
  readonly annotationNotes = signal('');
  readonly annotationDomain = signal('');
  readonly annotationTags = signal('');
  readonly annotationIsDeprecated = signal(false);
  readonly editingAnnotationId = signal<string | null>(null);

  readonly saveInProgress = signal(false);

  readonly objectId = computed(() => this.table()?.id ?? '');

  constructor() {
    this.route.paramMap
      .pipe(
        map((params) => ({
          schema: params.get('schema') ?? '',
          table: params.get('table') ?? ''
        })),
        distinctUntilChanged((a, b) => a.schema === b.schema && a.table === b.table),
        tap(() => this.loading.set(true)),
        switchMap(({ schema, table }) =>
          forkJoin({
            table: this.api.getTable(schema, table).pipe(catchError(() => of(null))),
            related: this.api.getRelatedTables(schema, table).pipe(catchError(() => of([]))),
            dependencies: this.api.getDependencies(schema, table).pipe(catchError(() => of([]))),
            annotations: this.api.getAnnotations(schema, table).pipe(catchError(() => of([])))
          })
        ),
        takeUntilDestroyed(this.destroyRef)
      )
      .subscribe((result) => {
        this.table.set(result.table);
        this.relatedTables.set(result.related);
        this.inferredRelationships.set(result.table?.inferredRelationships ?? []);
        this.dependencies.set(result.dependencies);
        this.annotations.set(result.annotations);
        this.annotationDomain.set(result.table?.domain ?? '');
        this.clearAnnotationForm();
        this.loading.set(false);
      });
  }

  fkLabel(foreignKey: ForeignKeyInfo, outgoing: boolean): string {
    if (outgoing) {
      return `${foreignKey.sourceSchema}.${foreignKey.sourceTable}.${foreignKey.sourceColumn} -> ${foreignKey.targetSchema}.${foreignKey.targetTable}.${foreignKey.targetColumn}`;
    }

    return `${foreignKey.sourceSchema}.${foreignKey.sourceTable}.${foreignKey.sourceColumn} -> ${foreignKey.targetSchema}.${foreignKey.targetTable}.${foreignKey.targetColumn}`;
  }

  dependencyObjectType(type: DatabaseObjectType): DatabaseObjectType {
    return type;
  }

  sourceLabel(source: RelationshipSource): string {
    if (source === 'ForeignKey') {
      return 'FK';
    }

    if (source === 'DependencyPattern') {
      return 'Dependency';
    }

    return 'Heuristic';
  }

  classificationLabel(classification: TableClassification): string {
    return classification;
  }

  connectivityLabel(role: ConnectivityRole): string {
    if (role === 'LegacyRisky') {
      return 'Legacy / Risky';
    }

    return role;
  }

  warningSeverityClass(severity: string): string {
    const normalized = severity.toLowerCase();

    if (normalized === 'high') {
      return 'warning-high';
    }

    if (normalized === 'medium') {
      return 'warning-medium';
    }

    return 'warning-low';
  }

  saveAnnotation(): void {
    const table = this.table();
    const payload = this.buildAnnotationRequest();

    if (!table || !payload) {
      return;
    }

    this.saveInProgress.set(true);

    const editingId = this.editingAnnotationId();
    const request$ = editingId
      ? this.api.updateAnnotation(table.schema, table.name, editingId, payload)
      : this.api.addAnnotation(table.schema, table.name, payload);

    request$
      .pipe(
        switchMap(() => this.api.getAnnotations(table.schema, table.name)),
        finalize(() => this.saveInProgress.set(false)),
        takeUntilDestroyed(this.destroyRef)
      )
      .subscribe((annotations) => {
        this.annotations.set(annotations);
        this.clearAnnotationForm();
      });
  }

  editAnnotation(annotation: Annotation): void {
    this.editingAnnotationId.set(annotation.id);
    this.annotationTitle.set(annotation.title);
    this.annotationDescription.set(annotation.description);
    this.annotationNotes.set(annotation.notes);
    this.annotationDomain.set(annotation.domain);
    this.annotationTags.set(annotation.tags.join(', '));
    this.annotationIsDeprecated.set(annotation.isDeprecated);
  }

  cancelEdit(): void {
    this.clearAnnotationForm();
  }

  deleteAnnotation(annotationId: string): void {
    const table = this.table();

    if (!table || !annotationId) {
      return;
    }

    this.api
      .deleteAnnotation(table.schema, table.name, annotationId)
      .pipe(
        switchMap(() => this.api.getAnnotations(table.schema, table.name)),
        takeUntilDestroyed(this.destroyRef)
      )
      .subscribe((annotations) => {
        this.annotations.set(annotations);

        if (this.editingAnnotationId() === annotationId) {
          this.clearAnnotationForm();
        }
      });
  }

  private buildAnnotationRequest(): UpsertAnnotationRequest | null {
    const title = this.annotationTitle().trim();
    const notes = this.annotationNotes().trim();

    if (!title || !notes) {
      return null;
    }

    const tags = this.annotationTags()
      .split(',')
      .map((tag) => tag.trim())
      .filter((tag) => tag.length > 0);

    return {
      title,
      description: this.annotationDescription().trim(),
      notes,
      domain: this.annotationDomain().trim(),
      isDeprecated: this.annotationIsDeprecated(),
      tags
    };
  }

  private clearAnnotationForm(): void {
    this.editingAnnotationId.set(null);
    this.annotationTitle.set('');
    this.annotationDescription.set('');
    this.annotationNotes.set('');
    this.annotationTags.set('');
    this.annotationIsDeprecated.set(false);
  }
}
