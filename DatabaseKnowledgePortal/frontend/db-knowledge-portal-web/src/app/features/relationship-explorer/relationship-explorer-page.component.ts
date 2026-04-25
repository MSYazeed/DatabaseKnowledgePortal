import { NgStyle } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { catchError, distinctUntilChanged, map, of, switchMap, tap } from 'rxjs';
import { RelationshipGraph, RelationshipGraphNode, RelationshipSource } from '../../core/models/database.models';
import { PortalApiService } from '../../core/services/portal-api.service';
import { ConfidenceBadgeComponent } from '../../shared/components/confidence-badge/confidence-badge.component';
import { EmptyStateComponent } from '../../shared/components/empty-state/empty-state.component';
import { LoadingSkeletonComponent } from '../../shared/components/loading-skeleton/loading-skeleton.component';

@Component({
  selector: 'app-relationship-explorer-page',
  standalone: true,
  imports: [RouterLink, NgStyle, ConfidenceBadgeComponent, EmptyStateComponent, LoadingSkeletonComponent],
  templateUrl: './relationship-explorer-page.component.html',
  styleUrl: './relationship-explorer-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class RelationshipExplorerPageComponent {
  private readonly api = inject(PortalApiService);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);

  readonly loading = signal(true);
  readonly graph = signal<RelationshipGraph | null>(null);

  readonly selectedNodeId = signal<string>('');

  readonly focusNode = computed(() => this.graph()?.nodes.find((node) => node.isFocus) ?? null);

  readonly ringNodes = computed(() => (this.graph()?.nodes ?? []).filter((node) => !node.isFocus));
  readonly realEdges = computed(() => (this.graph()?.edges ?? []).filter((edge) => !edge.inferred));
  readonly inferredEdges = computed(() => (this.graph()?.edges ?? []).filter((edge) => edge.inferred));

  readonly selectedNode = computed(() => {
    const graph = this.graph();

    if (!graph) {
      return null;
    }

    const selectedId = this.selectedNodeId();
    return graph.nodes.find((node) => node.id === selectedId) ?? this.focusNode();
  });

  constructor() {
    this.route.paramMap
      .pipe(
        map((params) => ({
          schema: params.get('schema') ?? '',
          table: params.get('table') ?? ''
        })),
        distinctUntilChanged((a, b) => a.schema === b.schema && a.table === b.table),
        tap(() => this.loading.set(true)),
        switchMap(({ schema, table }) => this.api.getRelationshipGraph(schema, table).pipe(catchError(() => of(null)))),
        takeUntilDestroyed(this.destroyRef)
      )
      .subscribe((graph) => {
        this.graph.set(graph);
        this.selectedNodeId.set(graph?.focusTableId ?? '');
        this.loading.set(false);
      });
  }

  selectNode(nodeId: string): void {
    this.selectedNodeId.set(nodeId);
  }

  nodePosition(index: number, total: number): Record<string, string> {
    if (total === 0) {
      return { left: '50%', top: '50%' };
    }

    const angle = (Math.PI * 2 * index) / total;
    const radiusX = 260;
    const radiusY = 140;
    const centerX = 50;
    const centerY = 50;
    const x = centerX + (Math.cos(angle) * radiusX) / 7;
    const y = centerY + (Math.sin(angle) * radiusY) / 3.8;

    return {
      left: `${x}%`,
      top: `${y}%`
    };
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
}
