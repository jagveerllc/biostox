import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ATLAS_DOMAINS } from '@/core/intelligence/atlas.types';
import {
  LENSES,
  type DevelopmentAssociation,
  type DiscoveryLensId,
  type DiscoveryStructure,
  type ExploreDevelopment,
} from '@/core/intelligence/explore.types';
import { FollowButtonComponent } from '../../follows/follow-button.component';
import { OrganizationLinkComponent } from '../organization-link.component';
import { IndicationsComponent } from '../indications.component';
import { ProgramLinkComponent } from '../../programs/program-link.component';
import { TrialResultsComponent } from '../results/trial-results.component';
import { postedResults, registryResultsUrl } from '../results/trial-results';
import { PlaceMapComponent } from './place-map.component';
import {
  basisLabel,
  changeParts,
  factRows,
  formatDay,
  fullDate,
  kindLabel,
  pubMedUrl,
  relativeDay,
  safeUrl,
  sourceFactRows,
  withoutCaveats,
} from './development-text';

interface LensGroup {
  lens: string;
  label: string;
  associations: (DevelopmentAssociation & { structureLabel: string })[];
}

/**
 * A development's page (`developments/{id}`), in Explore's aside and on `/w/:slug/d/:id`: facts,
 * why it appears in each lens (the matched text), subjects, places, companies, the source and related records.
 * The record-kind qualifier appears here once. Every source text is interpolated as text. Its
 * structures, subjects and companies each have a Follow button, the record a Watch button, and its
 * History lists the changes Biostox saw to its tracked facts.
 */
@Component({
  selector: 'app-development-detail',
  imports: [
    RouterLink,
    PlaceMapComponent,
    FollowButtonComponent,
    OrganizationLinkComponent,
    IndicationsComponent,
    ProgramLinkComponent,
    TrialResultsComponent,
  ],
  templateUrl: './development-detail.component.html',
  styleUrl: './development-detail.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DevelopmentDetailComponent {
  readonly item = input.required<ExploreDevelopment>();
  readonly structures = input<readonly DiscoveryStructure[]>([]);
  /** `aside` in Explore (actions change the view), `page` on the item page (related records are links). */
  readonly mode = input<'aside' | 'page'>('aside');
  /** Section headings sit under the title: h2 on the page (title h1), h3 in the aside (title h2). */
  readonly sectionLevel = computed(() => (this.mode() === 'page' ? 2 : 3));
  readonly slug = input('');
  /** Explore's lens and subject, so the aside puts what placed the item in this view first. */
  readonly lens = input<DiscoveryLensId | null>(null);
  readonly subjectId = input<string | null>(null);
  readonly focusedStructureId = input<string | null>(null);
  readonly associationSelected = output<DevelopmentAssociation>();
  readonly companySelected = output<string>();
  readonly subjectSelected = output<string>();
  readonly placeSelected = output<string>();
  readonly relatedSelected = output<string>();

  readonly kindLabel = kindLabel;
  /** Discovery only. This opens a public-identifier search, never a claim of a match. */
  readonly openAlexSearch = computed(() => {
    const facts = this.item().facts;
    const id = facts?.['nctId'] ?? facts?.['doi'];
    return typeof id === 'string' && /^(NCT[0-9]{8}|10\.\d{4,9}\/[^\s"]{1,180})$/i.test(id)
      ? 'https://openalex.org/works?search=' + encodeURIComponent('"' + id + '"')
      : null;
  });
  readonly basisLabel = basisLabel;
  readonly withoutCaveats = withoutCaveats;
  readonly fullDate = fullDate;
  readonly facts = computed(() => factRows(this.item().facts));
  /** What an approved drug's current label says it is for. */
  readonly label = computed(() => {
    const facts = this.item().facts ?? {};
    const lines = facts['indications'];
    const text = (key: string) => (typeof facts[key] === 'string' ? (facts[key] as string) : null);
    return Array.isArray(lines) && lines.length
      ? {
          lines: lines.filter((line): line is string => typeof line === 'string'),
          url: safeUrl(text('labelUrl')),
          date: text('labelDate'),
        }
      : null;
  });
  /** What a study's sponsor posted for its primary outcomes. */
  readonly results = computed(() => {
    const results = postedResults(this.item());
    const posted = this.item().facts?.['resultsFirstPostedDate'];
    return results
      ? {
          results,
          url: registryResultsUrl(this.item()),
          date: typeof posted === 'string' ? posted : null,
        }
      : null;
  });
  readonly sourceFacts = computed(() => sourceFactRows(this.item().facts));
  /** How the source knows its places: a study says the same of each of its sites, so each note shows once. */
  readonly placeNotes = computed(() => [
    ...new Set(
      this.item()
        .places.map((p) => p.context)
        .filter((c): c is string => !!c)
    ),
  ]);
  /** The source evidence when it says more than the title and summary already do. */
  readonly evidenceText = computed(() => {
    const item = this.item();
    const text = withoutCaveats(item.evidence.text);
    return text && text !== withoutCaveats(item.summary) && text !== item.title.trim()
      ? text
      : null;
  });
  /** The fields of the source record the evidence comes from. */
  readonly locators = computed(() =>
    this.item()
      .evidence.locator.split(';')
      .map((l) => l.trim())
      .filter(Boolean)
  );
  readonly sourceUrl = computed(() => safeUrl(this.item().url));
  /** Changes to the record's tracked facts, newest first, as the fact rows show them. */
  readonly history = computed(() =>
    (this.item().changes ?? []).map((c) => ({
      at: c.detectedAt,
      day: formatDay(c.detectedAt) ?? c.detectedAt,
      ...changeParts(c.field, c.before, c.after),
    }))
  );
  /** A study's "Results published": the articles PubMed indexes under its NCT number, linked to PubMed. */
  readonly publications = computed(() =>
    this.item().kind === 'ClinicalStudy'
      ? (this.item().publications ?? []).map((p) => ({
          pmid: p.pmid,
          title: p.title,
          url: pubMedUrl(p.pmid),
          meta: [
            p.journal,
            p.publishedOn && (formatDay(p.publishedOn) ?? p.publishedOn),
            `PMID ${p.pmid}`,
          ]
            .filter(Boolean)
            .join(' · '),
        }))
      : []
  );
  readonly domains = computed(() =>
    this.item().domains.map((id) => ATLAS_DOMAINS.find((d) => d.id === id)?.label ?? id)
  );
  /** Associations by lens, the current lens first. */
  readonly groups = computed<LensGroup[]>(() => {
    const groups = new Map<string, LensGroup>();
    for (const association of this.item().associations) {
      const lens = association.lens || this.structureOf(association.structureId)?.lens || '';
      let group = groups.get(lens);
      if (!group) {
        group = {
          lens,
          label: LENSES.find((l) => l.id === lens)?.label ?? 'Other',
          associations: [],
        };
        groups.set(lens, group);
      }
      group.associations.push({
        ...association,
        structureLabel: this.structureOf(association.structureId)?.label ?? association.structureId,
      });
    }
    const current = this.lens();
    return [...groups.values()].sort(
      (a, b) => Number(b.lens === current) - Number(a.lens === current)
    );
  });
  /** In the Network lens with a subject: how this record names it. */
  readonly subjectRelations = computed(() => {
    const id = this.subjectId();
    if (this.lens() !== 'network' || !id) return [];
    return this.item().subjects.filter((s) => s.id === id);
  });
  readonly companies = computed(() =>
    this.item().companies.map((c) => ({ ...c, url: safeUrl(c.sourceUrl) }))
  );
  /** Where a record with no structure is still drawn: "Network and Globe views". */
  readonly otherViews = computed(() => {
    const { places, companies } = this.item();
    const views = [
      'Network',
      ...(places.length ? ['Globe'] : []),
      ...(companies.length ? ['Markets'] : []),
    ];
    const names = new Intl.ListFormat('en', { type: 'conjunction' }).format(views);
    return `${names} ${views.length > 1 ? 'views' : 'view'}`;
  });

  /** A lens as Explore's URL names it. */
  lensParam(lens: string): string {
    return lens === 'bioprocess' ? 'production' : lens;
  }
  /** "5 days ago", with the whole date in its tooltip; a month or an unreadable value as written. */
  day(value: string): string {
    return relativeDay(value) ?? formatDay(value) ?? value;
  }
  shortDate(value: string): string {
    return formatDay(value) ?? value;
  }
  sourceKind(kind: string): string {
    return kind === 'EditorialSummary' ? 'Curated summary of the source' : 'Source record';
  }
  private structureOf(id: string): DiscoveryStructure | undefined {
    return this.structures().find((s) => s.id === id);
  }
}
