import { day, figuresLine, modelLine, modelName, searchLine, tokensLine } from './chat-details';
import { ChatFiguresDto, ChatSearchDto } from './models';

function aSearch(changes: Partial<ChatSearchDto> = {}): ChatSearchDto {
  return {
    query: 'raport lunar',
    project: null,
    person: null,
    from: null,
    to: null,
    date: 'Created',
    includeArchived: false,
    found: 5,
    ...changes,
  };
}

function someFigures(changes: Partial<ChatFiguresDto> = {}): ChatFiguresDto {
  return {
    kind: 'completed',
    project: null,
    person: null,
    from: null,
    to: null,
    by: null,
    ...changes,
  };
}

/** docs/UI_UX_SPEC.md §7.10: "Cum a căutat", one line a search or a report, and the tokens. */
describe('chat details', () => {
  it('writes a day as the app does', () => {
    expect(day('2026-11-01')).toBe('01.11.2026');
  });

  describe('searchLine', () => {
    it('quotes the search and says how many it found', () => {
      expect(searchLine(aSearch())).toBe('„raport lunar” · 5 găsite');
      expect(searchLine(aSearch({ found: 1 }))).toBe('„raport lunar” · 1 găsit');
      expect(searchLine(aSearch({ found: 0 }))).toBe('„raport lunar” · 0 găsite');
    });

    it('adds the filters it ran with, the period by the date it is of', () => {
      expect(
        searchLine(
          aSearch({
            project: 'Kanabol',
            person: 'Ana Pop',
            from: '2026-11-01',
            to: '2026-11-30',
            includeArchived: true,
          }),
        ),
      ).toBe(
        '„raport lunar” · Kanabol · Ana Pop · create între 01.11.2026 și 30.11.2026 · cu arhivate · 5 găsite',
      );
      expect(searchLine(aSearch({ date: 'Completed', from: '2026-11-01' }))).toBe(
        '„raport lunar” · terminate de la 01.11.2026 · 5 găsite',
      );
      expect(searchLine(aSearch({ to: '2026-11-30' }))).toBe(
        '„raport lunar” · create până la 30.11.2026 · 5 găsite',
      );
    });
  });

  describe('figuresLine', () => {
    it('names each report as the Reports page does, and the count of the tasks now', () => {
      expect(
        (['completed', 'cycle_time', 'deadlines', 'work_time', 'tasks_now'] as const).map((kind) =>
          figuresLine(someFigures({ kind })),
        ),
      ).toEqual([
        'Task-uri finalizate',
        'Lead time și cycle time',
        'Deadline-uri',
        'Estimare și timp lucrat',
        'Task-urile de acum',
      ]);
    });

    it('adds its filters, its period and its step', () => {
      expect(
        figuresLine(
          someFigures({
            project: 'Kanabol',
            person: 'Ana Pop',
            from: '2026-11-01',
            to: '2026-11-30',
            by: 'Week',
          }),
        ),
      ).toBe(
        'Task-uri finalizate · Kanabol · Ana Pop · între 01.11.2026 și 30.11.2026 · pe săptămâni',
      );
      expect(figuresLine(someFigures({ kind: 'cycle_time', by: 'Month' }))).toBe(
        'Lead time și cycle time · pe luni',
      );
    });
  });

  it('names a model by its name, or by its id once it left the list', () => {
    expect(modelName({ id: 'claude-sonnet-5-5', name: 'Sonnet 5.5' })).toBe('Sonnet 5.5');
    expect(modelName({ id: 'claude-opus-4-8', name: null })).toBe('claude-opus-4-8');
    expect(modelLine({ id: 'claude-sonnet-5-5', name: 'Sonnet 5.5' })).toBe('Model: Sonnet 5.5.');
  });

  it('writes the tokens with the thousands apart', () => {
    expect(tokensLine({ search: 12, input: 8240, output: 312 })).toBe(
      'Tokeni: 12 la căutare, 8.240 citiți, 312 scriși.',
    );
  });
});
