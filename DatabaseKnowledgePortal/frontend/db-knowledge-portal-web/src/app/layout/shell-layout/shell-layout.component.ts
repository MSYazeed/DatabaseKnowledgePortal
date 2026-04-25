import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';

@Component({
  selector: 'app-shell-layout',
  standalone: true,
  imports: [RouterLink, RouterLinkActive, RouterOutlet],
  templateUrl: './shell-layout.component.html',
  styleUrl: './shell-layout.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ShellLayoutComponent {
  private readonly router = inject(Router);

  readonly globalSearch = signal('');

  runGlobalSearch(): void {
    const value = this.globalSearch().trim();

    this.router.navigate(['/catalog'], {
      queryParams: value ? { q: value } : {}
    });
  }
}
