import {
  type EnvironmentProviders,
  inject,
  makeEnvironmentProviders,
  provideEnvironmentInitializer,
} from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { type AiModel, type Workspace, Workspaces } from '@jagveerllc/platform/shell';
import {
  type TestAppOptions,
  type TestSettings,
  provideTestApp,
  testWorkspace,
} from '@jagveerllc/platform/testing';
import type { Settings } from '../config';
import { WorkspaceService } from './workspace.service';

/** A Team called Acme that the person owns, with every feature. */
export function testTeam(overrides: Partial<Workspace> = {}): Workspace {
  return testWorkspace({
    id: 'ws-1',
    slug: 'acme',
    name: 'Acme',
    kind: 'Team',
    entitlements: { tier: 'team', features: ['agents', 'ai'] },
    ...overrides,
  });
}

/** A model Ask can use. With one, a server has AI. */
export function testModel(overrides: Partial<AiModel> = {}): AiModel {
  return { id: 'helium', name: 'Helium', usageMultiplier: 1, default: true, ...overrides };
}

interface BiostoxTestOptions extends Omit<TestAppOptions, 'config'> {
  config?: Omit<TestSettings, 'settings'>;
  settings?: Partial<Settings>;
  /** The first one is open. */
  workspaces?: Workspace[];
}

/** Biostox around the page or service under test: `provideTestApp` with a Team open and Biostox's own settings. */
export function provideBiostox(options: BiostoxTestOptions = {}): EnvironmentProviders {
  const { settings, workspaces = [testTeam()], config, ...app } = options;
  return makeEnvironmentProviders([
    provideTestApp({
      ...app,
      config: {
        app: { name: 'Biostox', version: 'test' },
        ...config,
        settings: { ai: { models: [] }, marketData: false, ...settings },
      } as TestSettings,
    }),
    { provide: Workspaces, useExisting: WorkspaceService },
    provideEnvironmentInitializer(() => {
      const service = inject(WorkspaceService);
      service.setWorkspaces(workspaces);
      if (workspaces.length) {
        service.select(workspaces[0].slug);
      }
    }),
  ]);
}

/** Someone opens another workspace, or theirs changed. */
export function openWorkspace(workspace: Workspace): void {
  const service = TestBed.inject(WorkspaceService);
  service.setWorkspaces([workspace]);
  service.select(workspace.slug);
}
