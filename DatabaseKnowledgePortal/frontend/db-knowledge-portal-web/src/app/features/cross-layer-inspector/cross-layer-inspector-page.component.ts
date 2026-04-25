import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { toObservable, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { catchError, debounceTime, distinctUntilChanged, of, switchMap, tap } from 'rxjs';
import {
  ChainConfidenceLevel,
  CrossLayerChainExportResult,
  CrossLayerChainGroup,
  CrossLayerFullChain
} from '../../core/models/database.models';
import { PortalApiService } from '../../core/services/portal-api.service';
import { EmptyStateComponent } from '../../shared/components/empty-state/empty-state.component';
import { LoadingSkeletonComponent } from '../../shared/components/loading-skeleton/loading-skeleton.component';

@Component({
  selector: 'app-cross-layer-inspector-page',
  standalone: true,
  imports: [DatePipe, RouterLink, EmptyStateComponent, LoadingSkeletonComponent],
  templateUrl: './cross-layer-inspector-page.component.html',
  styleUrl: './cross-layer-inspector-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class CrossLayerInspectorPageComponent {
  private readonly api = inject(PortalApiService);
  private readonly destroyRef = inject(DestroyRef);

  readonly loading = signal(true);
  readonly search = signal('');
  readonly minimumConfidence = signal<ChainConfidenceLevel>('High');
  readonly groupBy = signal<'db' | 'api'>('db');
  readonly result = signal<CrossLayerChainExportResult | null>(null);

  readonly confidenceOptions: ChainConfidenceLevel[] = ['High', 'Medium', 'Low'];
  readonly groupOptions: Array<'db' | 'api'> = ['db', 'api'];

  readonly filteredChains = computed(() => {
    const all = this.result()?.chains ?? [];
    const term = this.search().trim().toLowerCase();

    if (!term) {
      return all;
    }

    return all.filter((chain) => this.chainMatchesTerm(chain, term));
  });

  readonly groupedChains = computed<CrossLayerChainGroup[]>(() => {
    const chains = this.filteredChains();
    const mode = this.groupBy();
    const grouped = new Map<string, CrossLayerFullChain[]>();

    for (const chain of chains) {
      const key = mode === 'db' ? chain.dbObjectId : chain.apiEndpointId;
      const bucket = grouped.get(key) ?? [];
      bucket.push(chain);
      grouped.set(key, bucket);
    }

    return Array.from(grouped.entries())
      .sort(([a], [b]) => a.localeCompare(b))
      .map(([groupKey, groupChains]) => ({
        groupBy: mode,
        groupKey,
        count: groupChains.length,
        chains: groupChains
      }));
  });

  readonly totalGroupCount = computed(() => this.groupedChains().length);

  constructor() {
    toObservable(
      computed(() => ({
        minimumConfidence: this.minimumConfidence(),
        groupBy: this.groupBy()
      }))
    )
      .pipe(
        debounceTime(120),
        distinctUntilChanged(
          (a, b) => a.minimumConfidence === b.minimumConfidence && a.groupBy === b.groupBy
        ),
        tap(() => this.loading.set(true)),
        switchMap((filters) =>
          this.api.getHighConfidenceChains(filters.minimumConfidence, filters.groupBy).pipe(
            catchError((error: unknown) => of(this.createErrorResult(error)))
          )
        ),
        takeUntilDestroyed(this.destroyRef)
      )
      .subscribe((response) => {
        this.result.set(response);
        this.loading.set(false);
      });
  }

  setMinimumConfidence(value: ChainConfidenceLevel): void {
    this.minimumConfidence.set(value);
  }

  setGroupBy(value: 'db' | 'api'): void {
    this.groupBy.set(value);
  }

  isPotentiallyMeaningful(chain: CrossLayerFullChain): boolean {
    const apiToXml = chain.links.find((link) => link.linkType === 'ApiToXml');
    const hasBinding = !!chain.xmlBindingId;
    const hasService = chain.apiServiceTypes.length > 0;

    return !!apiToXml && apiToXml.confidenceScore >= 80 && hasBinding && hasService;
  }

  groupLabel(groupBy: string): string {
    return groupBy === 'api' ? 'API Endpoint' : 'DB Object';
  }

  tableRouteForChain(chain: CrossLayerFullChain): string[] | null {
    const parts = chain.dbObjectId.split('.');
    if (parts.length !== 2 || !parts[0] || !parts[1]) {
      return null;
    }

    return ['/tables', parts[0], parts[1]];
  }

  private chainMatchesTerm(chain: CrossLayerFullChain, term: string): boolean {
    const haystack = [
      chain.dbObjectId,
      chain.apiEndpointId,
      chain.apiRoute,
      chain.apiHandlerName,
      chain.apiSourceFilePath,
      chain.apiServiceTypes.join(' '),
      chain.xmlDocumentId,
      chain.xmlDocumentPath,
      chain.xmlBindingId ?? '',
      chain.xmlBindingPath ?? '',
      chain.xmlBindingKind ?? '',
      chain.overallConfidence,
      ...chain.links.flatMap((link) => [
        link.linkType,
        link.source,
        link.confidence,
        link.reason,
        link.evidence
      ])
    ]
      .join(' ')
      .toLowerCase();

    return haystack.includes(term);
  }

  private createErrorResult(error: unknown): CrossLayerChainExportResult {
    const message =
      error instanceof Error ? error.message : 'Cross-layer chain endpoint request failed.';

    return {
      generatedAtUtc: new Date().toISOString(),
      minimumConfidence: this.minimumConfidence(),
      groupBy: this.groupBy(),
      totalChains: 0,
      confidenceRules: [],
      chains: [],
      groups: [],
      warnings: [message]
    };
  }
}
