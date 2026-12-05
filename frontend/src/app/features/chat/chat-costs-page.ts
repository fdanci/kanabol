import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButton } from '@angular/material/button';
import { MatTableModule } from '@angular/material/table';
import { ActivatedRoute } from '@angular/router';
import { firstValueFrom, map } from 'rxjs';
import { Chart } from '../../shared/ui/chart';
import type { ChartSeries } from '../../shared/ui/chart';
import { EmptyState } from '../../shared/ui/empty-state';
import { Crumb, PageHeader } from '../../shared/ui/page-header';
import { Segment, SegmentedNav } from '../../shared/ui/segmented-nav';
import { Skeleton } from '../../shared/ui/skeleton';
import { StatTile } from '../../shared/ui/stat-tile';
import { ChatApi } from './chat-api';
import {
  callsOf,
  count,
  money,
  monthName,
  periodLabel,
  periodRow,
  vectorsCost,
  withoutCost,
} from './chat-costs';
import { ChatCostPeriodDto, ChatCostStep, ChatCostsDto } from './models';

type CostsState = 'loading' | 'ready' | 'error';

/** The table's columns: the chat model's calls and tokens apart by price, the embedding model's tokens, the cost. */
const COLUMNS = [
  'period',
  'chatCalls',
  'input',
  'output',
  'cacheWrite',
  'cacheRead',
  'search',
  'vectorization',
  'cost',
];

/** The models' table: the chat model's calls and tokens apart by price, and the cost (docs/SPEC.md §25.6). */
const MODEL_COLUMNS = ['model', 'calls', 'input', 'output', 'cacheWrite', 'cacheRead', 'cost'];

/**
 * "Costuri chat" (docs/UI_UX_SPEC.md §7.11, docs/SPEC.md §24.7), for chat.costs, at /chat/costs: what the calls
 * to the models cost, from GET /api/chat/costs, in the API's own period, by month or, with ?by=day, by day. Three
 * tiles of this month against the limit, the chat's cost by model over the whole period (group 33), the chart of
 * each period's cost, chat and vectors stacked, and the table of the periods, the newest first, with their total. An estimate from the tokens, not the bill; no CSV,
 * no cost by person. It works with the chat off.
 */
@Component({
  selector: 'kb-chat-costs-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    Chart,
    EmptyState,
    MatButton,
    MatTableModule,
    PageHeader,
    SegmentedNav,
    Skeleton,
    StatTile,
  ],
  templateUrl: './chat-costs-page.html',
  styleUrl: './chat-costs-page.scss',
})
export class ChatCostsPage {
  private readonly api = inject(ChatApi);
  private latest = 0;

  protected readonly heading = $localize`Costuri chat`;
  protected readonly crumbs: Crumb[] = [
    { label: $localize`Acasă`, link: '/' },
    { label: $localize`Costuri chat` },
  ];
  protected readonly segments: Segment[] = [
    { label: $localize`Pe luni`, link: '/chat/costs', queryParams: {} },
    { label: $localize`Pe zile`, link: '/chat/costs', queryParams: { by: 'day' } },
  ];
  protected readonly stepLabel = $localize`Perioada`;
  protected readonly loadFailed = $localize`Nu am putut încărca costurile.`;
  protected readonly columns = COLUMNS;
  protected readonly modelColumns = MODEL_COLUMNS;
  protected readonly money = money;
  protected readonly count = count;

  protected readonly by = signal<ChatCostStep>('Month');
  protected readonly state = signal<CostsState>('loading');
  private readonly costs = signal<ChatCostsDto | null>(null);

  protected readonly chartTitle = computed(() =>
    this.by() === 'Day' ? $localize`Cost pe zile` : $localize`Cost pe luni`,
  );
  protected readonly modelsTitle = computed(() =>
    this.by() === 'Day'
      ? $localize`Pe modele, luna aceasta`
      : $localize`Pe modele, în ultimele 12 luni`,
  );
  /** As the API orders them: the most expensive first, then the server's order, then those outside it. */
  protected readonly models = computed(() => this.costs()?.models ?? []);
  protected readonly tableTitle = computed(() =>
    this.by() === 'Day' ? $localize`Pe zile` : $localize`Pe luni`,
  );

  /** This month against the limit: never under zero, and nothing to say without a limit. */
  protected readonly month = computed(() => {
    const costs = this.costs();
    if (costs === null) {
      return null;
    }
    const { costUsd, limitUsd, reached, from } = costs.currentMonth;
    return {
      cost: money(costUsd),
      name: monthName(from),
      limit: limitUsd === null ? '—' : money(limitUsd),
      limitCaption: limitUsd === null ? $localize`nepusă` : $localize`pe toată aplicația`,
      left: limitUsd === null ? '—' : money(reached ? 0 : Math.max(0, limitUsd - costUsd)),
      leftCaption: reached
        ? $localize`chat-ul e oprit până luna viitoare`
        : $localize`până la limită`,
      reached,
    };
  });

  protected readonly timeZone = computed(() => this.costs()?.timeZone ?? '');

  /** Oldest first, as the chart reads from left to right. */
  private readonly periods = computed(() =>
    [...(this.costs()?.periods ?? [])].sort((a, b) => a.from.localeCompare(b.from)),
  );

  protected readonly noCalls = computed(() => {
    const costs = this.costs();
    return costs !== null && callsOf(costs.total) === 0;
  });

  protected readonly chartLabels = computed(() =>
    this.periods().map((period) => periodLabel(period, this.by())),
  );
  protected readonly chartSeries = computed<ChartSeries[]>(() => [
    {
      label: $localize`Chat`,
      values: this.periods().map((period) => period.chat.costUsd),
      tone: 'primary',
    },
    {
      label: $localize`Vectori`,
      values: this.periods().map(vectorsCost),
      tone: 'secondary',
    },
  ]);

  /** The newest first. */
  protected readonly rows = computed(() => [...this.periods()].reverse());
  protected readonly total = computed(() => this.costs()?.total ?? null);
  protected readonly withoutCost = computed(() => {
    const calls = this.total()?.callsWithoutCost ?? 0;
    return calls > 0 ? withoutCost(calls) : null;
  });

  constructor() {
    inject(ActivatedRoute)
      .queryParamMap.pipe(
        map((params): ChatCostStep => (params.get('by') === 'day' ? 'Day' : 'Month')),
        takeUntilDestroyed(inject(DestroyRef)),
      )
      .subscribe((by) => {
        this.by.set(by);
        void this.load();
      });
  }

  protected periodName(period: ChatCostPeriodDto): string {
    return periodRow(period, this.by());
  }

  /** Only the last one asked lands, whatever order the answers come in. */
  protected async load(): Promise<void> {
    const asked = ++this.latest;
    this.state.set('loading');
    try {
      const costs = await firstValueFrom(this.api.costs(this.by()));
      if (asked === this.latest) {
        this.costs.set(costs);
        this.state.set('ready');
      }
    } catch {
      if (asked === this.latest) {
        this.state.set('error');
      }
    }
  }
}
