import {
  day,
  figuresLine,
  foundInLine,
  modelLine,
  modelName,
  searchLine,
  tokensLine,
} from './chat-details';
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

    // Group 30: how many came from a comment or a file, after the count; a zero, or a search saved before, says nothing.
    it('says how many it found in comments and in files, never a zero', () => {
      expect(searchLine(aSearch({ inComments: 1, inFiles: 1 }))).toBe(
        '„raport lunar” · 5 găsite · 1 într-un comentariu · 1 într-un fișier',
      );
      expect(searchLine(aSearch({ inComments: 2, inFiles: 3 }))).toBe(
        '„raport lunar” · 5 găsite · 2 în comentarii · 3 în fișiere',
      );
      expect(searchLine(aSearch({ inComments: 0, inFiles: 2 }))).toBe(
        '„raport lunar” · 5 găsite · 2 în fișiere',
      );
      expect(searchLine(aSearch({ inComments: 0, inFiles: 0 }))).toBe('„raport lunar” · 5 găsite');
    });
  });

  describe('foundInLine', () => {
    it('names a comment by its author and its day, and a file by its name', () => {
      expect(
        foundInLine({
          kind: 'Comment',
          author: 'Dan Ionescu',
          at: '2026-11-12T10:00:00Z',
          fileName: null,
        }),
      ).toBe('Într-un comentariu · Dan Ionescu · 12.11.2026');
      expect(
        foundInLine({ kind: 'File', author: null, at: null, fileName: 'contract-client.pdf' }),
      ).toBe('În fișierul contract-client.pdf');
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

    // Group 34: a duration from similar tasks, by the key asked or the text described, and how many were found.
    describe('of a duration', () => {
      it('names the key asked and how many similar tasks were found', () => {
        expect(figuresLine(someFigures({ kind: 'duration', task: 'PORT-12', similar: 8 }))).toBe(
          'Durata unui task · PORT-12 · 8 asemănătoare',
        );
        expect(figuresLine(someFigures({ kind: 'duration', task: 'PORT-12', similar: 10 }))).toBe(
          'Durata unui task · PORT-12 · 10 asemănătoare',
        );
        expect(figuresLine(someFigures({ kind: 'duration', task: 'PORT-12', similar: 3 }))).toBe(
          'Durata unui task · PORT-12 · 3 asemănătoare',
        );
      });

      it('quotes the text described', () => {
        expect(
          figuresLine(
            someFigures({ kind: 'duration', task: null, text: 'export lunar în PDF', similar: 8 }),
          ),
        ).toBe('Durata unui task · „export lunar în PDF” · 8 asemănătoare');
      });

      it('puts a long text on one line, cut at 80 characters', () => {
        const text = `Exportul lunar\n\n${'în PDF, cu antetul clientului și totalurile pe proiecte, '.repeat(3)}`;
        const line = figuresLine(someFigures({ kind: 'duration', text, similar: 8 }));
        const quoted = line.split(' · ')[1];

        expect(quoted).toBe(
          '„Exportul lunar în PDF, cu antetul clientului și totalurile pe proiecte, în PDF,…”',
        );
        expect(Array.from(quoted.slice(1, -2)).length).toBeLessThanOrEqual(80);
        expect(
          figuresLine(someFigures({ kind: 'duration', text: 'a'.repeat(80), similar: 8 })),
        ).toBe(`Durata unui task · „${'a'.repeat(80)}” · 8 asemănătoare`);
      });

      it('says when under 3 are too few for a duration, and when none was found', () => {
        expect(figuresLine(someFigures({ kind: 'duration', task: 'PORT-12', similar: 2 }))).toBe(
          'Durata unui task · PORT-12 · 2 asemănătoare, prea puține pentru o durată',
        );
        expect(
          figuresLine(someFigures({ kind: 'duration', text: 'export lunar în PDF', similar: 1 })),
        ).toBe(
          'Durata unui task · „export lunar în PDF” · 1 asemănător, prea puține pentru o durată',
        );
        expect(figuresLine(someFigures({ kind: 'duration', task: 'PORT-12', similar: 0 }))).toBe(
          'Durata unui task · PORT-12 · niciun task asemănător',
        );
      });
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
