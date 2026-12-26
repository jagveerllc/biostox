import {
  Component,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
  untracked,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  NavigationEnd,
  NavigationSkipped,
  Router,
  RouterLink,
  convertToParamMap,
} from '@angular/router';
import { filter } from 'rxjs';
import { Assistant, Conversations, TurnDetails } from '@jagveerllc/platform/assistant';
import { AiModelChoice } from '@jagveerllc/platform/shell';
import { DialogFocusDirective } from '@jagveerllc/platform/ui';
import { APP_CONFIG } from '@/core/config';
import { AskStore, type AskTurn } from '@/core/assistant/assistant.store';
import { MAX_QUESTION, type AssistantContext } from '@/core/assistant/assistant.types';
import { ExploreState } from '@/core/intelligence/explore.state';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { exploreQueryParams, readExploreUrl } from '../explore/explore-url';

/** Who may ask here, or why not. */
export type AskAccess = 'ready' | 'off' | 'not-in-plan' | 'viewer';

/**
 * The Ask panel, a drawer on Explore and on a development's page: the shared assistant with suggestions for what is
 * open, links from an answer's sources back into Explore, and the person's earlier conversations.
 *
 * Members and above with the plan's `ai` feature may ask; Viewers and plans without `ai` see why not. The
 * conversation lives in {@link AskStore}, so closing the panel or moving between Explore and a development's page
 * keeps it.
 */
@Component({
  selector: 'app-ask-panel',
  imports: [Assistant, Conversations, DialogFocusDirective, RouterLink, TurnDetails],
  templateUrl: './ask-panel.component.html',
  host: { class: 'bx-drawer' },
})
export class AskPanelComponent {
  readonly slug = input.required<string>();
  /** Where the question is asked: Explore's filters, the open development. */
  readonly context = input<AssistantContext | null>(null);
  /** A short line saying what that context is ("About: …"). */
  readonly contextLabel = input<string | null>(null);
  readonly closed = output<void>();

  protected readonly store = inject(AskStore);
  private readonly models = inject(AiModelChoice);
  private readonly workspaces = inject(WorkspaceService);
  /** Explore's taxonomy when Ask opens on Explore; on a record or company page there is none. */
  private readonly explore = inject(ExploreState, { optional: true });
  protected readonly appName = inject(APP_CONFIG).app.name;
  protected readonly maxQuestion = MAX_QUESTION;
  protected readonly showThreads = signal(false);

  protected readonly access = computed<AskAccess>(() => {
    if (!this.workspaces.askEnabled) return 'off';
    if (!this.workspaces.hasFeature('ai')) return 'not-in-plan';
    return this.workspaces.canEdit() ? 'ready' : 'viewer';
  });

  protected readonly suggestions = computed(() => {
    const context = this.context();
    const filters = context?.filters;
    if (context?.itemId)
      return [
        'What does this record establish, and what remains uncertain?',
        'Which related records share subjects with this one?',
      ];
    if (filters?.company)
      return [
        `Which studies involving ${filters.company} are due to complete in the next year?`,
        `What changed recently for ${filters.company}? Cite the records.`,
      ];
    if (filters?.place)
      return [
        'Which studies have sites here, and who sponsors them?',
        'What does this location represent in each record?',
      ];
    if (filters?.subject || filters?.structure)
      return [
        'What connects these records to this selection?',
        'Which organizations appear most often in these results?',
      ];
    return [
      'What are the latest developments in this view?',
      'Which active studies here are due to complete in the next 90 days?',
    ];
  });

  constructor() {
    effect(() => {
      const slug = this.slug();
      untracked(() => this.store.attach(slug));
    });
    // The panel would cover the page that a source opened, also when that page is open already.
    inject(Router)
      .events.pipe(
        filter((event) => event instanceof NavigationEnd || event instanceof NavigationSkipped),
        takeUntilDestroyed()
      )
      .subscribe(() => this.closed.emit());
  }

  protected ask(question: string, context = this.context()): void {
    this.store.ask(question, context, this.models.requested());
  }

  protected startOver(): void {
    this.store.newConversation();
    this.showThreads.set(false);
  }

  protected open(threadId: string): void {
    this.store.openThread(threadId);
    this.showThreads.set(false);
  }

  /** The sources of an answer that Explore can show, each with the filters of the question. */
  protected inExplore(turn: AskTurn) {
    return turn.citations
      .filter((citation) => citation.kind === 'development')
      .map(({ number, id }) => ({ number, query: this.exploreQuery(turn.context, id) }));
  }

  /**
   * Reopens the filters from this turn, never a link or query supplied in answer prose: in the Globe for a place,
   * Markets for a company, the structure's own lens (from Explore's taxonomy) for a structure, else Network.
   */
  private exploreQuery(context: AssistantContext | null, item: string) {
    const filters = context?.filters;
    const structure = filters?.structure
      ? this.explore?.structures().find((s) => s.id === filters.structure)
      : undefined;
    const lens = filters?.place
      ? 'globe'
      : filters?.company
        ? 'markets'
        : (structure?.lens ?? 'network');
    return exploreQueryParams(
      readExploreUrl(
        convertToParamMap({
          ...filters,
          lens,
          item,
          domains: filters?.domains?.join(','),
          kinds: filters?.kinds?.join(','),
          study: filters?.study?.join(','),
        })
      )
    );
  }
}
