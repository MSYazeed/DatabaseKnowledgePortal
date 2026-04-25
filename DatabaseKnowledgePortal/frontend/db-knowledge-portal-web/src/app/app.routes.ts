import { Routes } from '@angular/router';

export const routes: Routes = [
	{
		path: '',
		loadComponent: () => import('./layout/shell-layout/shell-layout.component').then((m) => m.ShellLayoutComponent),
		children: [
			{
				path: '',
				pathMatch: 'full',
				redirectTo: 'dashboard'
			},
			{
				path: 'dashboard',
				loadComponent: () => import('./features/dashboard/dashboard-page.component').then((m) => m.DashboardPageComponent)
			},
			{
				path: 'catalog',
				loadComponent: () => import('./features/catalog/catalog-page.component').then((m) => m.CatalogPageComponent)
			},
			{
				path: 'tables/:schema/:table',
				loadComponent: () => import('./features/table-details/table-details-page.component').then((m) => m.TableDetailsPageComponent)
			},
			{
				path: 'relationships/:schema/:table',
				loadComponent: () =>
					import('./features/relationship-explorer/relationship-explorer-page.component').then(
						(m) => m.RelationshipExplorerPageComponent
					)
			},
			{
				path: 'domains',
				loadComponent: () => import('./features/domain-explorer/domain-explorer-page.component').then((m) => m.DomainExplorerPageComponent)
			},
			{
				path: 'cross-layer',
				loadComponent: () =>
					import('./features/cross-layer-inspector/cross-layer-inspector-page.component').then(
						(m) => m.CrossLayerInspectorPageComponent
					)
			},
			{
				path: 'workflows',
				loadComponent: () =>
					import('./features/workflow-discovery/workflow-discovery-page.component').then(
						(m) => m.WorkflowDiscoveryPageComponent
					)
			}
		]
	},
	{
		path: '**',
		redirectTo: 'dashboard'
	}
];
