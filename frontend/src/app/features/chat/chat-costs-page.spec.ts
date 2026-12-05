import { ChangeDetectionStrategy, Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { MATERIAL_ANIMATIONS } from '@angular/material/core';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import type { ChartConfiguration } from 'chart.js';
import { NEVER, Observable, Subject, of, throwError } from 'rxjs';
import { CHART_RENDERER, ChartHandle } from '../../shared/ui/chart';
import { ChatApi } from './chat-api';
import { ChatCostsPage } from './chat-costs-page';
import { HAIKU, SONNET, aCostPeriod, aModelCosts, someCosts } from './chat-testing';
import { ChatCostStep, ChatCostsDto } from './models';

@Component({ changeDetection: ChangeDetectionStrategy.OnPush, template: `` })
class Elsewhere {}

/** Two months: November with a little of everything, December as the fixtures have it. */
function twoMonths(changes: Partial<ChatCostsDto> = {}): ChatCostsDto {
  const november = aCostPeriod({
    from: '2026-11-01',
    to: '2026-11-30',
    chat: {
      calls: 10,
      inputTokens: 30_000,
      outputTokens: 2_000,
      cacheWriteTokens: 1_000,
      cacheReadTokens: 20_000,
      costUsd: 1.2,
      callsWithoutCost: 0,
    },
    search: { calls: 5, tokens: 100, costUsd: 0, callsWithoutCost: 0 },
    vectorization: { calls: 2, tokens: 500, costUsd: 0.5, callsWithoutCost: 0 },
    costUsd: 1.7,
  });
  const december = aCostPeriod();
  return someCosts({
    periods: [december, november],
    total: aCostPeriod({
      from: '2026-01-01',
      to: '2026-12-31',
      chat: {
        calls: 50,
        inputTokens: 150_000,
        outputTokens: 11_000,
        cacheWriteTokens: 5_000,
        cacheReadTokens: 100_000,
        costUsd: 4.6,
        callsWithoutCost: 0,
      },
      search: { calls: 65, tokens: 1_000, costUsd: 0.0001, callsWithoutCost: 0 },
      vectorization: { calls: 32, tokens: 15_500, costUsd: 0.5199, callsWithoutCost: 0 },
      costUsd: 5.12,
    }),
    ...changes,
  });
}

/** docs/UI_UX_SPEC.md §7.11: the tiles of this month, the models, the chart and the table, by month or by day. */
describe('ChatCostsPage', () => {
  let api: { costs: ReturnType<typeof vi.fn<(by: ChatCostStep) => Observable<ChatCostsDto>>> };
  let charts: ChartConfiguration<'bar'>[];
  let harness: RouterTestingHarness;

  beforeEach(() => {
    charts = [];
    api = { costs: vi.fn(() => of(twoMonths())) };
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: '', component: Elsewhere },
          { path: 'chat/costs', component: ChatCostsPage },
        ]),
        { provide: ChatApi, useValue: api },
        {
          provide: CHART_RENDERER,
          useValue: {
            draw: (_canvas: HTMLCanvasElement, config: ChartConfiguration<'bar'>): ChartHandle => {
              charts.push(config);
              return { update: (next) => charts.push(next), destroy: () => undefined };
            },
          },
        },
        { provide: MATERIAL_ANIMATIONS, useValue: { animationsDisabled: true } },
      ],
    });
  });

  async function open(address = '/chat/costs'): Promise<HTMLElement> {
    harness = await RouterTestingHarness.create();
    await harness.navigateByUrl(address);
    await settle();
    return harness.routeNativeElement!;
  }

  // The chart comes with @defer, on idle.
  async function settle(): Promise<void> {
    await harness.fixture.whenStable();
    await new Promise((resolve) => setTimeout(resolve, 0));
    await harness.fixture.whenStable();
  }

  function text(element: Element | null): string {
    return (element?.textContent ?? '').trim().replace(/\s+/g, ' ');
  }

  function tiles(page: HTMLElement): string[] {
    return [...page.querySelectorAll('kb-stat-tile')].map((tile) =>
      [...tile.querySelectorAll('.label, .value, .caption')].map((part) => text(part)).join(' | '),
    );
  }

  /** The periods' table, each row's cells joined. */
  function rows(page: HTMLElement): string[] {
    return table(page, 'periods');
  }

  function table(page: HTMLElement, name: 'periods' | 'models'): string[] {
    return [...page.querySelectorAll(`table.${name} tr`)].map((row) =>
      [...row.querySelectorAll('th, td')].map((cell) => text(cell)).join(' | '),
    );
  }

  function titles(page: HTMLElement): string[] {
    return [...page.querySelectorAll('h2.kb-title')].map((title) => text(title));
  }

  function current(page: HTMLElement): string {
    return text(page.querySelector('kb-segmented-nav a[aria-current="page"]'));
  }

  it('is titled "Costuri chat", under Acasă, with "Pe luni" and "Pe zile"', async () => {
    const page = await open();

    expect(text(page.querySelector('h1'))).toBe('Costuri chat');
    expect(text(page.querySelector('kb-page-header'))).toContain('Acasă');
    const segments = [...page.querySelectorAll('kb-segmented-nav a')].map((link) => text(link));
    expect(segments).toEqual(['Pe luni', 'Pe zile']);
  });

  it('reads the costs by month, without a query', async () => {
    const page = await open();

    expect(api.costs).toHaveBeenCalledExactlyOnceWith('Month');
    expect(current(page)).toBe('Pe luni');
    expect(titles(page)).toEqual(['Pe modele, în ultimele 12 luni', 'Cost pe luni', 'Pe luni']);
  });

  it('reads them by day with ?by=day', async () => {
    api.costs.mockReturnValue(
      of(
        someCosts({
          by: 'Day',
          periods: [aCostPeriod({ from: '2026-12-05', to: '2026-12-05' })],
        }),
      ),
    );
    const page = await open('/chat/costs?by=day');

    expect(api.costs).toHaveBeenCalledExactlyOnceWith('Day');
    expect(current(page)).toBe('Pe zile');
    expect(titles(page)).toEqual(['Pe modele, luna aceasta', 'Cost pe zile', 'Pe zile']);
    expect(rows(page)[1]).toMatch(/^5 dec\. 2026 \| /);
    expect(charts.at(-1)?.data.labels).toEqual(['5 dec.']);
  });

  it('goes from months to days and back through the segments, the view in the address', async () => {
    const page = await open();

    page.querySelectorAll<HTMLElement>('kb-segmented-nav a')[1].click();
    await settle();

    expect(TestBed.inject(Router).url).toBe('/chat/costs?by=day');
    expect(api.costs).toHaveBeenLastCalledWith('Day');
    expect(current(page)).toBe('Pe zile');

    page.querySelectorAll<HTMLElement>('kb-segmented-nav a')[0].click();
    await settle();

    expect(TestBed.inject(Router).url).toBe('/chat/costs');
    expect(api.costs).toHaveBeenLastCalledWith('Month');
    expect(api.costs).toHaveBeenCalledTimes(3);
  });

  it('shows this month against the limit, with the notes under the tiles', async () => {
    const page = await open();

    expect(tiles(page)).toEqual([
      'Luna aceasta | 3,42 USD | decembrie 2026',
      'Limita lunară | 10,00 USD | pe toată aplicația',
      'Rămas | 6,58 USD | până la limită',
    ]);
    expect([...page.querySelectorAll('.notes p')].map((note) => text(note))).toEqual([
      'Estimare din tokeni, nu factura.',
      'Zilele și lunile sunt în fusul Europe/Bucharest.',
    ]);
    expect(page.querySelector('kb-stat-tile.left .caption.danger')).toBeNull();
  });

  it('says the limit is not set, with nothing left to count', async () => {
    api.costs.mockReturnValue(
      of(
        twoMonths({
          currentMonth: {
            from: '2026-12-01',
            to: '2026-12-31',
            costUsd: 3.42,
            limitUsd: null,
            reached: false,
          },
        }),
      ),
    );
    const page = await open();

    expect(tiles(page).slice(1)).toEqual([
      'Limita lunară | — | nepusă',
      'Rămas | — | până la limită',
    ]);
  });

  it('shows the limit reached in red, with the chat stopped until next month', async () => {
    api.costs.mockReturnValue(
      of(
        twoMonths({
          currentMonth: {
            from: '2026-12-01',
            to: '2026-12-31',
            costUsd: 10.3,
            limitUsd: 10,
            reached: true,
          },
        }),
      ),
    );
    const page = await open();

    const left = page.querySelector('kb-stat-tile.left')!;
    expect(text(left.querySelector('.value'))).toBe('0,00 USD');
    const caption = left.querySelector('.caption.danger')!;
    expect(text(caption.querySelector('.material-symbols-outlined'))).toBe('block');
    expect(text(caption).replace('block', '').trim()).toBe('chat-ul e oprit până luna viitoare');
  });

  it('draws each period, the oldest first, chat and vectors stacked, in dollars', async () => {
    await open();

    const chart = charts.at(-1)!;
    expect(chart.data.labels).toEqual(['nov. 2026', 'dec. 2026']);
    expect(chart.data.datasets.map((set) => set.label)).toEqual(['Chat', 'Vectori']);
    expect(chart.data.datasets[0].data).toEqual([1.2, 3.4]);
    expect(chart.data.datasets[1].data[0]).toBeCloseTo(0.5, 10);
    expect(chart.data.datasets[1].data[1]).toBeCloseTo(0.02, 10);
    expect(chart.options?.scales?.['x']?.stacked).toBe(true);
  });

  it('lists the periods, the newest first, with their total', async () => {
    const page = await open();

    expect(rows(page)).toEqual([
      'Perioada | Apeluri chat | Intrare | Ieșire | Scriși în cache | Citiți din cache | Căutare | Vectorizare | Cost',
      'decembrie 2026 | 40 | 120.000 | 9.000 | 4.000 | 80.000 | 900 | 15.000 | 3,42 USD',
      'noiembrie 2026 | 10 | 30.000 | 2.000 | 1.000 | 20.000 | 100 | 500 | 1,70 USD',
      'Total | 50 | 150.000 | 11.000 | 5.000 | 100.000 | 1.000 | 15.500 | 5,12 USD',
    ]);
    expect(page.querySelector('.without-cost')).toBeNull();
  });

  // docs/UI_UX_SPEC.md §7.11 (group 33): the chat by model over the whole period, as the API orders them.
  it('lists the chat by model, as the API orders them, with the total of the chat', async () => {
    api.costs.mockReturnValue(
      of(
        twoMonths({
          models: [
            aModelCosts(),
            aModelCosts({
              ...SONNET,
              calls: 10,
              inputTokens: 30_000,
              outputTokens: 2_000,
              cacheWriteTokens: 1_000,
              cacheReadTokens: 20_000,
              costUsd: 1.2,
            }),
            aModelCosts({
              ...HAIKU,
              calls: 0,
              inputTokens: 0,
              outputTokens: 0,
              cacheWriteTokens: 0,
              cacheReadTokens: 0,
              costUsd: 0,
            }),
          ],
        }),
      ),
    );
    const page = await open();

    expect(table(page, 'models')).toEqual([
      'Model | Apeluri | Intrare | Ieșire | Scriși în cache | Citiți din cache | Cost',
      'Opus 5.5 | 40 | 120.000 | 9.000 | 4.000 | 80.000 | 3,40 USD',
      'Sonnet 5.5 | 10 | 30.000 | 2.000 | 1.000 | 20.000 | 1,20 USD',
      'Haiku 5.5 | 0 | 0 | 0 | 0 | 0 | 0,00 USD',
      'Total chat | 50 | 150.000 | 11.000 | 5.000 | 100.000 | 4,60 USD',
    ]);
    expect(text(page.querySelector('.models-note'))).toBe(
      'Căutarea și vectorizarea folosesc alt model și nu intră aici.',
    );
  });

  it('names a model that left the list by its id, in the mono font', async () => {
    api.costs.mockReturnValue(
      of(twoMonths({ models: [aModelCosts({ id: 'claude-opus-4-8', name: null })] })),
    );
    const page = await open();

    const cell = page.querySelector('table.models td .kb-mono');
    expect(text(cell)).toBe('claude-opus-4-8');
  });

  it('says how many calls from before the prices have no cost', async () => {
    const costs = twoMonths();
    api.costs.mockReturnValue(of({ ...costs, total: { ...costs.total, callsWithoutCost: 3 } }));
    const page = await open();

    expect(text(page.querySelector('.without-cost'))).toBe(
      '3 apeluri de dinainte de prețuri au tokeni, dar n-au cost.',
    );
  });

  it('says there was no call in the period instead of an empty chart', async () => {
    const none = aCostPeriod({
      chat: {
        calls: 0,
        inputTokens: 0,
        outputTokens: 0,
        cacheWriteTokens: 0,
        cacheReadTokens: 0,
        costUsd: 0,
        callsWithoutCost: 0,
      },
      search: { calls: 0, tokens: 0, costUsd: 0, callsWithoutCost: 0 },
      vectorization: { calls: 0, tokens: 0, costUsd: 0, callsWithoutCost: 0 },
      costUsd: 0,
    });
    api.costs.mockReturnValue(of(someCosts({ total: none, periods: [none] })));
    const page = await open();

    expect(text(page.querySelector('.none'))).toBe('Niciun apel la modele în această perioadă.');
    expect(page.querySelector('kb-chart')).toBeNull();
    expect(charts).toEqual([]);
    expect(rows(page)[1]).toBe('decembrie 2026 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0,00 USD');
    expect(table(page, 'models').at(-1)).toBe('Total chat | 0 | 0 | 0 | 0 | 0 | 0,00 USD');
  });

  it('shows the skeleton while it reads', async () => {
    api.costs.mockReturnValue(NEVER);
    const page = await open();

    expect(page.querySelector('.placeholder[aria-busy="true"]')).not.toBeNull();
    expect(page.querySelector('kb-stat-tile')).toBeNull();
    expect(page.querySelector('table')).toBeNull();
  });

  it('says it could not read the costs, and tries again on "Reîncearcă"', async () => {
    api.costs.mockReturnValueOnce(throwError(() => new Error('down')));
    const page = await open();

    expect(text(page.querySelector('kb-empty-state'))).toContain('Nu am putut încărca costurile.');
    expect(page.querySelector('table')).toBeNull();

    page.querySelector<HTMLButtonElement>('kb-empty-state button')!.click();
    await settle();

    expect(api.costs).toHaveBeenCalledTimes(2);
    expect(page.querySelector('kb-empty-state')).toBeNull();
    expect(tiles(page)).toHaveLength(3);
  });

  it('keeps only the last view asked for, whatever order the answers come in', async () => {
    const months = new Subject<ChatCostsDto>();
    api.costs.mockImplementation((by) =>
      by === 'Month'
        ? months
        : of(someCosts({ by: 'Day', periods: [aCostPeriod({ from: '2026-12-05' })] })),
    );
    const page = await open();

    page.querySelectorAll<HTMLElement>('kb-segmented-nav a')[1].click();
    await settle();
    months.next(twoMonths());
    months.complete();
    await settle();

    expect(titles(page)).toEqual(['Pe modele, luna aceasta', 'Cost pe zile', 'Pe zile']);
    expect(rows(page)).toHaveLength(3);
    expect(rows(page)[1]).toMatch(/^5 dec\. 2026 \| /);
  });
});
