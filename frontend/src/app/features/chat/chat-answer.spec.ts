import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MATERIAL_ANIMATIONS } from '@angular/material/core';
import { Router, provideRouter } from '@angular/router';
import { ChatAnswer } from './chat-answer';
import { aQuestion, aSource } from './chat-testing';
import { ChatQuestionDto } from './models';

/** docs/UI_UX_SPEC.md §7.10 and docs/SPEC.md §24.4 (group 29): under the answer. */
describe('ChatAnswer', () => {
  let fixture: ComponentFixture<ChatAnswer>;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: MATERIAL_ANIMATIONS, useValue: { animationsDisabled: true } },
      ],
    });
  });

  async function shown(question: ChatQuestionDto): Promise<HTMLElement> {
    fixture = TestBed.createComponent(ChatAnswer);
    fixture.componentRef.setInput('question', question);
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  }

  function toggle(element: HTMLElement): HTMLButtonElement {
    return element.querySelector<HTMLButtonElement>('button.toggle')!;
  }

  function details(element: HTMLElement): HTMLElement {
    return element.querySelector<HTMLElement>('.details')!;
  }

  describe('the sources', () => {
    it('are always there, each with its key, its title and its project', async () => {
      const element = await shown(
        aQuestion({
          sources: [
            aSource(),
            aSource({
              id: 's2',
              key: 'SUP-4',
              title: 'Export lunar în PDF',
              projectName: 'Suport',
              archived: true,
            }),
          ],
        }),
      );

      const label = element.querySelector('.sources .label')!;
      expect(label.textContent.trim()).toBe('Surse');
      expect(element.querySelector('.sources ul')?.getAttribute('aria-labelledby')).toBe(label.id);
      const rows = [...element.querySelectorAll<HTMLButtonElement>('button.source')];
      expect(
        rows.map((row) => [
          row.querySelector('.key')?.textContent.trim(),
          row.querySelector('.title')?.textContent.trim(),
          row.querySelector('.project')?.textContent.trim(),
          row.querySelector('kb-chip')?.textContent.trim() ?? null,
        ]),
      ).toEqual([
        ['KAN-12', 'Raport lunar pentru client', 'Kanabol', null],
        ['SUP-4', 'Export lunar în PDF', 'Suport', 'Arhivat'],
      ]);
    });

    // Group 30: a second line under the title, in its row, which grows from 28px to 44px.
    it('say where a task was found when a comment or a file matched, and nothing for its own text', async () => {
      const element = await shown(
        aQuestion({
          sources: [
            aSource(),
            aSource({
              id: 's2',
              key: 'SUP-4',
              foundIn: {
                kind: 'Comment',
                author: 'Dan Ionescu',
                at: '2026-11-12T10:00:00Z',
                fileName: null,
              },
            }),
            aSource({
              id: 's3',
              key: 'FAC-8',
              foundIn: { kind: 'File', author: null, at: null, fileName: 'format-extras.pdf' },
            }),
          ],
        }),
      );

      const rows = [...element.querySelectorAll<HTMLButtonElement>('button.source')];
      expect(
        rows.map((row) => [
          row.classList.contains('found'),
          row.querySelector('.where .material-symbols-outlined')?.textContent.trim() ?? null,
          row.querySelector('.where-text')?.textContent.trim() ?? null,
        ]),
      ).toEqual([
        [false, null, null],
        [true, 'chat_bubble', 'Într-un comentariu · Dan Ionescu · 12.11.2026'],
        [true, 'attach_file', 'În fișierul format-extras.pdf'],
      ]);
      expect(rows[2].textContent).toContain('În fișierul format-extras.pdf');
      expect(getComputedStyle(rows[0]).height).toBe('28px');
      expect(getComputedStyle(rows[2]).height).toBe('44px');
    });

    it('open the task panel, as in the reports', async () => {
      const element = await shown(aQuestion());
      const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);

      element.querySelector<HTMLButtonElement>('button.source')!.click();

      expect(navigate).toHaveBeenCalledWith(
        [{ outlets: { panel: ['task', 'KAN-12'] } }],
        expect.objectContaining({ queryParamsHandling: 'preserve' }),
      );
    });

    it('say when the answer names no task found', async () => {
      const element = await shown(aQuestion({ sources: [] }));

      expect(element.querySelector('.sources ul')).toBeNull();
      expect(element.querySelector('.sources .none')?.textContent.trim()).toBe(
        'Nicio sursă: răspunsul nu numește niciun task găsit.',
      );
    });

    it('come with a text only', async () => {
      const element = await shown(aQuestion({ outcome: 'RoundLimit', text: '', sources: [] }));

      expect(element.querySelector('.sources')).toBeNull();
      expect(toggle(element)).not.toBeNull();
    });
  });

  // docs/UI_UX_SPEC.md §7.10 and docs/SPEC.md §28.3 (group 35): what came before "Oprește" stays.
  describe('a stopped answer', () => {
    function note(element: HTMLElement): [string | undefined, string | undefined] {
      return [
        element.querySelector('.note .material-symbols-outlined')?.textContent.trim(),
        element.querySelector('.note span:not(.material-symbols-outlined)')?.textContent.trim(),
      ];
    }

    it('shows its text, its sources and its note', async () => {
      const element = await shown(aQuestion({ outcome: 'Stopped', text: 'Da: **KAN-12** e' }));

      expect(element.querySelector('kb-markdown')?.textContent).toContain('KAN-12 e');
      expect(note(element)).toEqual(['stop_circle', 'Ai oprit răspunsul aici.']);
      expect(element.querySelectorAll('button.source')).toHaveLength(1);
      // The note comes after the text, before the sources.
      expect(element.querySelector('kb-markdown + .note + .sources')).not.toBeNull();
    });

    it('says when it stopped before its first text, without sources', async () => {
      const element = await shown(aQuestion({ outcome: 'Stopped', text: '', sources: [] }));

      expect(element.querySelector('kb-markdown')).toBeNull();
      expect(note(element)).toEqual(['stop_circle', 'Ai oprit răspunsul înainte să înceapă.']);
      expect(element.querySelector('.sources')).toBeNull();
      expect(toggle(element)).not.toBeNull();
    });
  });

  describe('Cum a căutat', () => {
    it('is closed at first, and opens', async () => {
      const element = await shown(aQuestion());

      expect(toggle(element).textContent).toContain('Cum a căutat');
      expect(toggle(element).querySelector('.material-symbols-outlined')?.textContent).toBe(
        'expand_more',
      );
      expect(toggle(element).getAttribute('aria-expanded')).toBe('false');
      expect(toggle(element).getAttribute('aria-controls')).toBe(details(element).id);
      expect(details(element).hidden).toBe(true);

      toggle(element).click();
      await fixture.whenStable();

      expect(toggle(element).getAttribute('aria-expanded')).toBe('true');
      expect(details(element).hidden).toBe(false);

      toggle(element).click();
      await fixture.whenStable();
      expect(details(element).hidden).toBe(true);
    });

    it('lists the searches, the figures and the tokens, and no money', async () => {
      const element = await shown(
        aQuestion({
          figures: [
            {
              kind: 'completed',
              project: 'Kanabol',
              person: null,
              from: '2026-11-01',
              to: '2026-11-30',
              by: 'Week',
            },
          ],
        }),
      );

      const shownDetails = details(element);
      expect(
        Array.from(shownDetails.querySelectorAll('.label'), (label) => label.textContent.trim()),
      ).toEqual(['Căutări', 'Cifre']);
      expect(
        Array.from(shownDetails.querySelectorAll('li'), (line) => line.textContent.trim()),
      ).toEqual([
        '„raport lunar” · 5 găsite',
        'Task-uri finalizate · Kanabol · între 01.11.2026 și 30.11.2026 · pe săptămâni',
      ]);
      expect(shownDetails.querySelector('.model')?.textContent.trim()).toBe('Model: Sonnet 5.5.');
      expect(shownDetails.querySelector('.tokens')?.textContent.trim()).toBe(
        'Tokeni: 12 la căutare, 8.240 citiți, 312 scriși.',
      );
      expect(element.textContent).not.toContain('USD');
      expect(element.textContent).not.toContain('$');
    });

    // Group 34: a duration from similar tasks is a line under "Cifre", with the reports; one the model judged from
    // the description has no figure, so no line.
    it('lists a duration from similar tasks under the figures', async () => {
      const element = await shown(
        aQuestion({
          searches: [],
          figures: [
            {
              kind: 'duration',
              project: null,
              person: null,
              from: null,
              to: null,
              by: null,
              task: 'PORT-12',
              text: null,
              similar: 8,
            },
            {
              kind: 'duration',
              project: null,
              person: null,
              from: null,
              to: null,
              by: null,
              task: null,
              text: 'export lunar în PDF',
              similar: 2,
            },
          ],
        }),
      );

      const shownDetails = details(element);
      expect(
        Array.from(shownDetails.querySelectorAll('.label'), (label) => label.textContent.trim()),
      ).toEqual(['Cifre']);
      expect(
        Array.from(shownDetails.querySelectorAll('li'), (line) => line.textContent.trim()),
      ).toEqual([
        'Durata unui task · PORT-12 · 8 asemănătoare',
        'Durata unui task · „export lunar în PDF” · 2 asemănătoare, prea puține pentru o durată',
      ]);

      const judged = await shown(aQuestion({ searches: [], figures: [] }));
      expect(details(judged).textContent).not.toContain('Durata unui task');
    });

    // Group 33: the model that answered, for anyone who sees the answer; questions from before have none.
    it('names a model that left the list by its id, and none before group 33', async () => {
      const gone = await shown(aQuestion({ model: { id: 'claude-opus-4-8', name: null } }));
      expect(details(gone).querySelector('.model')?.textContent.trim()).toBe(
        'Model: claude-opus-4-8.',
      );

      const before = await shown(aQuestion({ model: null }));
      expect(details(before).querySelector('.model')).toBeNull();
      expect(details(before).querySelector('.tokens')).not.toBeNull();
    });

    it('leaves out the titles of what it did not do', async () => {
      const element = await shown(aQuestion({ searches: [], figures: [] }));

      expect(details(element).querySelector('.label')).toBeNull();
      expect(details(element).querySelector('.tokens')).not.toBeNull();
    });
  });
});
