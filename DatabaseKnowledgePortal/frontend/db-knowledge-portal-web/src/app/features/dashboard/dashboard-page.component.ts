import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { PortalApiService } from '../../core/services/portal-api.service';
import { DatabaseObjectSummary } from '../../core/models/database.models';
import { EmptyStateComponent } from '../../shared/components/empty-state/empty-state.component';
import { LoadingSkeletonComponent } from '../../shared/components/loading-skeleton/loading-skeleton.component';
import { ObjectTypeBadgeComponent } from '../../shared/components/object-type-badge/object-type-badge.component';

@Component({
  selector: 'app-dashboard-page',
  standalone: true,
  imports: [RouterLink, EmptyStateComponent, LoadingSkeletonComponent, ObjectTypeBadgeComponent],
  templateUrl: './dashboard-page.component.html',
  styleUrl: './dashboard-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class DashboardPageComponent {
  private readonly api = inject(PortalApiService);

  readonly overview = toSignal(this.api.getOverview(), { initialValue: null });
  readonly domains = toSignal(this.api.getDomains(), { initialValue: [] });

  readonly topConnectedTables = computed(() =>
    (this.overview()?.topConnectedTables ?? []).filter((item) => item.objectType === 'Table')
  );

  readonly recentlyViewed = computed(() => this.overview()?.recentlyViewed ?? []);

  readonly statCards = computed(() => {
    const overview = this.overview();

    if (!overview) {
      return [];
    }

    return [
      { label: 'Tables', value: overview.tables.toLocaleString() },
      { label: 'Columns', value: overview.columns.toLocaleString() },
      { label: 'Views', value: overview.views.toLocaleString() },
      { label: 'Procedures', value: overview.storedProcedures.toLocaleString() }
    ];
  });

  tableRoute(item: DatabaseObjectSummary): string[] {
    if (item.objectType !== 'Table') {
      return ['/catalog'];
    }

    return ['/tables', item.schema, item.name];
  }

  relationshipRoute(item: DatabaseObjectSummary): string[] {
    return ['/relationships', item.schema, item.name];
  }
}
