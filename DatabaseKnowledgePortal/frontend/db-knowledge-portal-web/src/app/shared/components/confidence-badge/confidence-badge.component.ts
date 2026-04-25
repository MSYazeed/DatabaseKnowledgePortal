import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { ConfidenceLevel } from '../../../core/models/database.models';

@Component({
  selector: 'app-confidence-badge',
  standalone: true,
  templateUrl: './confidence-badge.component.html',
  styleUrl: './confidence-badge.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ConfidenceBadgeComponent {
  readonly value = input.required<ConfidenceLevel>();
}
