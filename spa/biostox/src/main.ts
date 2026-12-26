import { startApp } from '@jagveerllc/platform/start';
import type { Settings } from './app/core/config';
import { WorkspaceService } from './app/core/workspaces/workspace.service';
import { pages, routes } from './app/app.routes';

void startApp<Settings>(() => ({ routes, pages, workspaces: WorkspaceService }));
