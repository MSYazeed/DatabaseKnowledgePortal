import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { toObservable, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { debounceTime, distinctUntilChanged, map, switchMap, tap } from 'rxjs';
import { DatabaseObjectSummary, DatabaseObjectType } from '../../core/models/database.models';
import { PortalApiService } from '../../core/services/portal-api.service';
import { EmptyStateComponent } from '../../shared/components/empty-state/empty-state.component';
import { LoadingSkeletonComponent } from '../../shared/components/loading-skeleton/loading-skeleton.component';
import { ObjectTypeBadgeComponent } from '../../shared/components/object-type-badge/object-type-badge.component';

@Component({
  selector: 'app-catalog-page',
  standalone: true,
  imports: [RouterLink, EmptyStateComponent, LoadingSkeletonComponent, ObjectTypeBadgeComponent],
  templateUrl: './catalog-page.component.html',
  styleUrl: './catalog-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class CatalogPageComponent {
  private readonly api = inject(PortalApiService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  readonly search = signal('');
  readonly loading = signal(true);
  readonly objects = signal<DatabaseObjectSummary[]>([]);

  readonly selectedTypes = signal<DatabaseObjectType[]>(['Table', 'Column', 'View', 'StoredProcedure']);

  readonly typeOptions: DatabaseObjectType[] = ['Table', 'Column', 'View', 'StoredProcedure'];

  readonly activeTypeCountLabel = computed(() => `${this.selectedTypes().length} active filters`);

  constructor() {
    this.route.queryParamMap
      .pipe(
        map((params) => (params.get('q') ?? '').trim()),
        distinctUntilChanged(),
        takeUntilDestroyed(this.destroyRef)
      )
      .subscribe((query) => {
        this.search.set(query);
      });

    toObservable(computed(() => ({ search: this.search().trim(), types: this.selectedTypes() })))
      .pipe(
        debounceTime(170),
        tap(() => this.loading.set(true)),
        switchMap((filters) => this.api.getCatalog(filters.search, filters.types)),
        takeUntilDestroyed(this.destroyRef)
      )
      .subscribe((results) => {
        this.objects.set(results);
        this.loading.set(false);
      });
  }

  onSearchChange(value: string): void {
    this.search.set(value);
    this.router.navigate([], {
      relativeTo: this.route,
      queryParams: value.trim() ? { q: value.trim() } : {},
      queryParamsHandling: 'merge'
    });
  }

  toggleType(type: DatabaseObjectType): void {
    const current = this.selectedTypes();
    const exists = current.includes(type);

    if (exists && current.length === 1) {
      return;
    }

    this.selectedTypes.set(exists ? current.filter((item) => item !== type) : [...current, type]);
  }

  isTypeActive(type: DatabaseObjectType): boolean {
    return this.selectedTypes().includes(type);
  }

  tableRoute(item: DatabaseObjectSummary): string[] | null {
    if (item.objectType === 'Table') {
      return ['/tables', item.schema, item.name];
    }

    if (item.objectType === 'Column') {
      const [tableName] = item.name.split('.');
      return ['/tables', item.schema, tableName];
    }

    return null;
  }

  relationshipRoute(item: DatabaseObjectSummary): string[] | null {
    if (item.objectType !== 'Table') {
      return null;
    }

    return ['/relationships', item.schema, item.name];
  }
}
