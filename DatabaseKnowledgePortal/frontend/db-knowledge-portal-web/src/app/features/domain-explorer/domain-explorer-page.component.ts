import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { PortalApiService } from '../../core/services/portal-api.service';
import { LoadingSkeletonComponent } from '../../shared/components/loading-skeleton/loading-skeleton.component';

@Component({
  selector: 'app-domain-explorer-page',
  standalone: true,
  imports: [RouterLink, LoadingSkeletonComponent],
  templateUrl: './domain-explorer-page.component.html',
  styleUrl: './domain-explorer-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class DomainExplorerPageComponent {
  private readonly api = inject(PortalApiService);

  readonly domains = toSignal(this.api.getDomains(), { initialValue: [] });
}
