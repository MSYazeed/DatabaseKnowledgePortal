import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { DatabaseObjectType } from '../../../core/models/database.models';

@Component({
  selector: 'app-object-type-badge',
  standalone: true,
  templateUrl: './object-type-badge.component.html',
  styleUrl: './object-type-badge.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ObjectTypeBadgeComponent {
  readonly type = input.required<DatabaseObjectType>();
}
