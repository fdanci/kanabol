import { HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { Location } from '@angular/common';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { MatTooltip } from '@angular/material/tooltip';
import { MATERIAL_ANIMATIONS } from '@angular/material/core';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { Observable, Subject, of, throwError } from 'rxjs';
import { AuthStore } from '../../core/auth/auth-store';
import { PERMISSIONS } from '../../core/auth/permissions';
import { Page } from '../../shared/models/page';
import { Confirmation } from '../../shared/ui/confirm-dialog';
import { Snackbar } from '../../shared/ui/snackbar';
import { ChatApi } from './chat-api';
import { ChatPage } from './chat-page';
import { CHAT_ROUTES } from './chat.routes';
import {
  ANSWER_ID,
  CONVERSATION_ID,
  HAIKU,
  OPUS,
  OTHER_CONVERSATION_ID,
  SONNET,
  aConversation,
  aQuestion,
  aSummary,
  anAnswer,
  answerEvents,
} from './chat-testing';
import {
  AskChatRequest,
  ChatAnswerDto,
  ChatAnswerEvent,
  ChatConversationDto,
  ChatConversationSummaryDto,
  ChatStatusDto,
} from './models';

const OPEN: ChatStatusDto = {
  enabled: true,
  monthlyLimitReached: false,
  models: [HAIKU, SONNET, OPUS],
  defaultModel: SONNET.id,
  filesInSearch: false,
};
const OFF: ChatStatusDto = {
  enabled: false,
  monthlyLimitReached: false,
  models: [],
  defaultModel: null,
  filesInSearch: false,
};
const LATE = 'N-am primit răspunsul la timp. Întrebarea e tot în câmp: încearcă din nou.';

function aPage(
  items: ChatConversationSummaryDto[],
  totalCount = items.length,
  page = 1,
): Page<ChatConversationSummaryDto> {
  return { items, page, pageSize: 20, totalCount };
}

function failure(status: number, code?: string, correlationId?: string): HttpErrorResponse {
  return new HttpErrorResponse({
    status,
    error: code ? { code, correlationId } : null,
    headers: new HttpHeaders(),
  });
}

/** docs/UI_UX_SPEC.md §7.10 and docs/SPEC.md §24 (group 29): the chat page. */
describe('ChatPage', () => {
  let api: {
    status: ReturnType<typeof vi.fn>;
    ask: ReturnType<typeof vi.fn>;
    stop: ReturnType<typeof vi.fn>;
    conversation: ReturnType<typeof vi.fn>;
    conversations: ReturnType<typeof vi.fn>;
    deleteConversation: ReturnType<typeof vi.fn>;
  };
  let confirmation: { ask: ReturnType<typeof vi.fn> };
  let snackbar: { show: ReturnType<typeof vi.fn>; error: ReturnType<typeof vi.fn> };
  let held: Set<string>;
  let harness: RouterTestingHarness;

  beforeEach(() => {
    api = {
      status: vi.fn((): Observable<ChatStatusDto> => of(OPEN)),
      ask: vi.fn((): Observable<ChatAnswerEvent> => answerEvents()),
      stop: vi.fn((): Observable<void> => of(undefined)),
      conversation: vi.fn((): Observable<ChatConversationDto> => of(aConversation())),
      conversations: vi.fn((): Observable<Page<ChatConversationSummaryDto>> =>
        of(aPage([aSummary()])),
      ),
      deleteConversation: vi.fn((): Observable<void> => of(undefined)),
    };
    confirmation = { ask: vi.fn(() => Promise.resolve(true)) };
    snackbar = { show: vi.fn(), error: vi.fn() };
    held = new Set([PERMISSIONS.chatUse]);
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'chat', children: CHAT_ROUTES }]),
        { provide: ChatApi, useValue: api },
        { provide: Snackbar, useValue: snackbar },
        { provide: Confirmation, useValue: confirmation },
        { provide: AuthStore, useValue: { has: (permission: string) => held.has(permission) } },
        { provide: MATERIAL_ANIMATIONS, useValue: { animationsDisabled: true } },
      ],
    });
  });

  async function shown(url = '/chat'): Promise<HTMLElement> {
    harness = await RouterTestingHarness.create();
    await harness.navigateByUrl(url, ChatPage);
    await settle();
    return page();
  }

  async function settle(): Promise<void> {
    for (let round = 0; round < 3; round++) {
      await Promise.resolve();
      harness.fixture.detectChanges();
      await harness.fixture.whenStable();
    }
  }

  function page(): HTMLElement {
    return harness.routeNativeElement!;
  }

  function field(): HTMLTextAreaElement {
    return page().querySelector<HTMLTextAreaElement>('#kb-chat-question')!;
  }

  /** "Trimite", which "Oprește" replaces while a question waits for its answer. */
  function send(): HTMLButtonElement {
    return page().querySelector<HTMLButtonElement>('.controls button.send')!;
  }

  function stopButton(): HTMLButtonElement | null {
    return page().querySelector<HTMLButtonElement>('.controls button.stop');
  }

  async function type(text: string): Promise<void> {
    field().value = text;
    field().dispatchEvent(new Event('input'));
    await settle();
  }

  async function press(init: KeyboardEventInit): Promise<KeyboardEvent> {
    const event = new KeyboardEvent('keydown', { key: 'Enter', cancelable: true, ...init });
    field().dispatchEvent(event);
    await settle();
    return event;
  }

  function sent(): AskChatRequest {
    return api.ask.mock.lastCall![0] as AskChatRequest;
  }

  function bubbles(): string[] {
    return Array.from(page().querySelectorAll('.bubble'), (bubble) => bubble.textContent.trim());
  }

  function banner(): string | undefined {
    return page().querySelector('kb-banner .text')?.textContent.trim();
  }

  it('has its header, with the way to a new conversation', async () => {
    await shown();

    expect(page().querySelector('h1')?.textContent.trim()).toBe('Chat');
    expect(
      Array.from(page().querySelectorAll('kb-page-header nav li'), (crumb) =>
        crumb.textContent.trim(),
      ),
    ).toEqual(['Acasă', 'Chat']);
    const button = page().querySelector<HTMLAnchorElement>('kb-page-header a[matButton]')!;
    expect(button.textContent).toContain('Conversație nouă');
    expect(button.querySelector('mat-icon')?.textContent.trim()).toBe('add');
    expect(button.getAttribute('href')).toBe('/chat');
  });

  // docs/SPEC.md §24.6: no example questions yet.
  it('starts a new conversation with its empty state, and no example questions', async () => {
    await shown();

    const start = page().querySelector('kb-empty-state')!;
    expect(start.querySelector('.material-symbols-outlined')?.textContent.trim()).toBe('forum');
    expect(start.querySelector('h3')?.textContent.trim()).toBe('Întreabă despre task-uri');
    expect(start.textContent.replace(/\s+/g, ' ')).toContain(
      'Chat-ul caută în task-urile tuturor proiectelor, cu comentariile lor, și îți arată pe ce task-uri se sprijină răspunsul.',
    );
    // Group 34: after it, that a task's difficulty and duration can be asked.
    expect(Array.from(start.querySelectorAll('p'), (line) => line.textContent.trim()).at(-1)).toBe(
      'Poți întreba și cât de greu e un task sau cât ar dura.',
    );
    expect(start.querySelector('button')).toBeNull();
    expect(api.conversation).not.toHaveBeenCalled();
  });

  // Group 30: the files are named only when the server searches them (docs/SPEC.md §26.6).
  it('names the files in the empty state when the search reads them', async () => {
    api.status.mockReturnValue(of({ ...OPEN, filesInSearch: true }));
    await shown();

    const start = page().querySelector('kb-empty-state')!;
    expect(start.textContent.replace(/\s+/g, ' ')).toContain(
      'Chat-ul caută în task-urile tuturor proiectelor, cu comentariile și fișierele lor, și îți arată pe ce task-uri se sprijină răspunsul.',
    );
    expect(Array.from(start.querySelectorAll('p'), (line) => line.textContent.trim()).at(-1)).toBe(
      'Poți întreba și cât de greu e un task sau cât ar dura.',
    );
  });

  describe('the status', () => {
    // docs/SPEC.md §24.2: read on entry.
    it('is read on entry, and an open chat has no banner', async () => {
      await shown();

      expect(api.status).toHaveBeenCalledTimes(1);
      expect(page().querySelector('kb-banner')).toBeNull();
      expect(field().disabled).toBe(false);
    });

    it('says when the chat is off, and the field takes no question', async () => {
      api.status.mockReturnValue(of(OFF));

      await shown();
      await type('Ce e cu raportul?');

      expect(banner()).toBe('Chat-ul e oprit.');
      const element = page().querySelector('kb-banner')!;
      expect(element.classList).toContain('info');
      expect(element.querySelector('.icon')?.textContent.trim()).toBe('info');
      expect(field().disabled).toBe(true);
      expect(send().disabled).toBe(true);
    });

    it('says when the month reached its limit', async () => {
      api.status.mockReturnValue(of({ ...OPEN, monthlyLimitReached: true }));

      await shown();

      expect(banner()).toBe('Chat-ul e oprit până luna viitoare: s-a atins limita lunară.');
      const element = page().querySelector('kb-banner')!;
      expect(element.classList).toContain('warning');
      expect(element.querySelector('.icon')?.textContent.trim()).toBe('block');
      expect(field().disabled).toBe(true);
    });

    // docs/SPEC.md §24.2: the old conversations still read.
    it('leaves a saved conversation to read when the chat is off', async () => {
      api.status.mockReturnValue(of(OFF));

      await shown(`/chat/${CONVERSATION_ID}`);

      expect(bubbles()).toEqual(['Avem vreun task despre raportul lunar?']);
      expect(field().disabled).toBe(true);
    });

    it('shows no banner when it could not be read', async () => {
      api.status.mockReturnValue(throwError(() => new Error('down')));

      await shown();

      expect(page().querySelector('kb-banner')).toBeNull();
      expect(field().disabled).toBe(false);
    });
  });

  describe('the field', () => {
    it('has its hidden label, its placeholder and, always, the two notes under it', async () => {
      await shown();

      expect(page().querySelector('label[for="kb-chat-question"]')?.textContent.trim()).toBe(
        'Întrebarea',
      );
      expect(field().placeholder).toBe('Întreabă despre task-uri și proiecte…');
      expect(field().rows).toBe(2);
      expect(field().getAttribute('aria-describedby')).toBe('kb-chat-hints');
      expect(
        Array.from(page().querySelectorAll('#kb-chat-hints p'), (note) => note.textContent.trim()),
      ).toEqual([
        'Chat-ul ține minte ultimele 5 întrebări din conversația aceasta.',
        'Enter trimite. Shift+Enter face rând nou.',
      ]);
      expect(send().textContent).toContain('Trimite');
      expect(send().querySelector('mat-icon')?.textContent.trim()).toBe('send');
    });

    it('sends nothing empty or only spaces', async () => {
      await shown();

      expect(send().disabled).toBe(true);
      await type('   \n  ');
      expect(send().disabled).toBe(true);
      await press({});

      expect(api.ask).not.toHaveBeenCalled();
    });

    // docs/SPEC.md §24.3 (decided 2026-12-04): Enter sends, Shift+Enter makes a new line.
    it('sends on Enter, and not on Shift+Enter or while composing a character', async () => {
      await shown();
      await type('Ce e cu raportul?');

      const newLine = await press({ shiftKey: true });
      const composing = await press({ isComposing: true });
      expect(newLine.defaultPrevented).toBe(false);
      expect(composing.defaultPrevented).toBe(false);
      expect(api.ask).not.toHaveBeenCalled();

      const enter = await press({});
      expect(enter.defaultPrevented).toBe(true);
      expect(api.ask).toHaveBeenCalledTimes(1);
    });

    it('takes 1000 characters at most, and counts them from 900', async () => {
      await shown();

      expect(field().getAttribute('maxlength')).toBe('1000');
      await type('a'.repeat(899));
      expect(page().querySelector('.count')).toBeNull();

      await type('a'.repeat(950));
      expect(page().querySelector('.count')?.textContent.trim()).toBe('950/1000');
    });
  });

  describe('a question', () => {
    it('goes without a conversation on /chat, shows in its bubble while waiting, then gets its answer', async () => {
      const answer = new Subject<ChatAnswerEvent>();
      api.ask.mockReturnValue(answer);
      await shown();
      await type('  Avem vreun task despre raportul lunar?  ');

      send().click();
      await settle();

      expect(sent()).toEqual({
        question: 'Avem vreun task despre raportul lunar?',
        includeArchived: false,
      });
      expect(bubbles()).toEqual(['Avem vreun task despre raportul lunar?']);
      expect(page().querySelector('.waiting')?.textContent.trim()).toBe('Caută în task-uri…');
      expect(page().querySelector('[aria-live=polite]')?.textContent.trim()).toBe(
        'Caută în task-uri…',
      );
      expect(field().value).toBe('');
      expect(field().disabled).toBe(true);
      // Group 35: "Oprește" where "Trimite" was, from the moment of sending, without a spinner.
      expect(send()).toBeNull();
      expect(stopButton()!.textContent).toContain('Oprește');
      expect(stopButton()!.querySelector('mat-icon')?.textContent.trim()).toBe('stop');
      expect(stopButton()!.disabled).toBe(false);
      expect(page().querySelector('.spinner')).toBeNull();
      expect(page().querySelector('kb-empty-state')).toBeNull();

      answer.next({ kind: 'started', answerId: ANSWER_ID });
      answer.next({ kind: 'answer', answer: anAnswer() });
      answer.complete();
      await settle();

      expect(page().querySelector('.waiting')).toBeNull();
      expect(page().querySelector('.answer kb-markdown')?.textContent).toContain(
        'KAN-12 e despre raportul lunar.',
      );
      expect(page().querySelector('.answer strong')?.textContent).toBe('KAN-12');
      expect(page().querySelector('[aria-live=polite]')?.textContent.trim()).toBe(
        'Răspuns primit.',
      );
      expect(field().disabled).toBe(false);
      expect(stopButton()).toBeNull();
      expect(send().textContent).toContain('Trimite');
    });

    // docs/SPEC.md §24.3: the address becomes the conversation's, and the page stays.
    it('gives a new conversation its address, without asking the API for it', async () => {
      await shown();
      await type('Avem vreun task despre raportul lunar?');

      send().click();
      await settle();

      expect(TestBed.inject(Location).path()).toBe(`/chat/${CONVERSATION_ID}`);
      expect(api.conversation).not.toHaveBeenCalled();
      expect(api.status).toHaveBeenCalledTimes(1);
      expect(bubbles()).toEqual(['Avem vreun task despre raportul lunar?']);
    });

    it('goes with its conversation on /chat/:id, after the questions already asked', async () => {
      api.ask.mockReturnValue(answerEvents(anAnswer({ text: 'Al doilea răspuns.' })));
      await shown(`/chat/${CONVERSATION_ID}`);
      await type('Și altceva?');

      send().click();
      await settle();

      expect(sent()).toEqual({
        question: 'Și altceva?',
        includeArchived: false,
        conversationId: CONVERSATION_ID,
      });
      expect(bubbles()).toEqual(['Avem vreun task despre raportul lunar?', 'Și altceva?']);
      expect(page().querySelectorAll('.answer kb-markdown')[1].textContent).toContain(
        'Al doilea răspuns.',
      );
    });

    it('leaves an answer behind when another conversation was opened meanwhile', async () => {
      const answer = new Subject<ChatAnswerEvent>();
      api.ask.mockReturnValue(answer);
      await shown(`/chat/${CONVERSATION_ID}`);
      await type('Și altceva?');
      send().click();
      await settle();

      await harness.navigateByUrl('/chat');
      await settle();
      expect(page().querySelector('.waiting')).toBeNull();
      expect(field().disabled).toBe(false);
      expect(stopButton()).toBeNull();

      // Its text no longer lands here (group 35), and its end reads the list again, where it moves up.
      answer.next({ kind: 'started', answerId: ANSWER_ID });
      answer.next({ kind: 'text', text: 'Răspuns rămas ' });
      await settle();
      expect(page().querySelector('.answer')).toBeNull();
      answer.next({ kind: 'answer', answer: anAnswer({ text: 'Răspuns rămas în urmă.' }) });
      answer.complete();
      await settle();

      expect(bubbles()).toEqual([]);
      expect(TestBed.inject(Location).path()).toBe('/chat');
      expect(page().querySelector('[aria-live=polite]')?.textContent.trim()).toBe('');
      expect(api.conversations).toHaveBeenCalledTimes(2);
    });
  });

  // docs/UI_UX_SPEC.md §7.10 and docs/SPEC.md §28 (group 35): the text grows as the model writes it.
  describe('the answer as it flows', () => {
    let answer: Subject<ChatAnswerEvent>;

    beforeEach(() => {
      answer = new Subject<ChatAnswerEvent>();
      api.ask.mockReturnValue(answer);
    });

    async function asked(url = '/chat'): Promise<void> {
      await shown(url);
      await type('Ce e cu raportul?');
      send().click();
      await settle();
    }

    async function comes(...events: ChatAnswerEvent[]): Promise<void> {
      for (const event of events) {
        answer.next(event);
      }
      await settle();
    }

    async function ends(...events: ChatAnswerEvent[]): Promise<void> {
      for (const event of events) {
        answer.next(event);
      }
      answer.complete();
      await settle();
    }

    function flowing(): HTMLElement | null {
      return page().querySelector<HTMLElement>('.exchange div.answer');
    }

    function announced(): string | undefined {
      return page().querySelector('[aria-live=polite]')?.textContent.trim();
    }

    it('grows under the question, busy and unannounced, then is whole at its end', async () => {
      await asked();
      await comes({ kind: 'started', answerId: ANSWER_ID });
      expect(page().querySelector('.waiting')?.textContent.trim()).toBe('Caută în task-uri…');

      await comes({ kind: 'text', text: 'Da: **KAN-12** e ' });

      expect(page().querySelector('.waiting')).toBeNull();
      expect(flowing()!.getAttribute('aria-busy')).toBe('true');
      expect(flowing()!.querySelector('kb-markdown strong')?.textContent).toBe('KAN-12');
      expect(announced()).toBe('Caută în task-uri…');
      expect(field().disabled).toBe(true);
      expect(stopButton()).not.toBeNull();

      await comes({ kind: 'text', text: 'despre raportul lunar.' });
      expect(flowing()!.textContent).toContain('KAN-12 e despre raportul lunar.');
      expect(page().querySelector('.sources')).toBeNull();

      await ends({ kind: 'answer', answer: anAnswer() });

      expect(flowing()).toBeNull();
      expect(page().querySelector('[aria-busy=true]')).toBeNull();
      expect(page().querySelector('kb-chat-answer kb-markdown')?.textContent).toContain(
        'KAN-12 e despre raportul lunar.',
      );
      expect(page().querySelector('kb-chat-answer .sources')).not.toBeNull();
      expect(announced()).toBe('Răspuns primit.');
      expect(stopButton()).toBeNull();
      expect(TestBed.inject(Location).path()).toBe(`/chat/${CONVERSATION_ID}`);
    });

    // docs/UI_UX_SPEC.md §7.10: the answer's start stays in sight, and the text grows under it. jsdom has no
    // layout: the conversation is 820px tall in a scroller of 500px, at its end, its last question 760px down.
    it('takes the question to the top at the first text, with room under it, until the next question', async () => {
      await asked();
      const scroller = page().querySelector<HTMLElement>('.questions')!;
      const room = (): HTMLElement => scroller.querySelector<HTMLElement>('.room')!;
      Object.defineProperty(scroller, 'clientHeight', { get: () => 500 });
      Object.defineProperty(scroller, 'scrollHeight', {
        get: () => 820 + (parseFloat(room().style.height) || 0),
      });
      Object.defineProperty(scroller, 'scrollTop', { value: 320, writable: true });
      const rect = vi
        .spyOn(Element.prototype, 'getBoundingClientRect')
        .mockImplementation(function (this: Element) {
          const exchanges = scroller.querySelectorAll('.exchange');
          const last = exchanges[exchanges.length - 1];
          const top = this === scroller ? 100 : this === last ? 860 - scroller.scrollTop : 0;
          return { top } as DOMRect;
        });
      try {
        await comes({ kind: 'started', answerId: ANSWER_ID }, { kind: 'text', text: 'Da: ' });

        // 760px down, less 16px: 744. At its end, the conversation scrolls to 320 only: it needs 424px more.
        expect(scroller.scrollTop).toBe(744);
        expect(room().style.height).toBe('424px');
        await comes({ kind: 'text', text: 'KAN-12 e despre raportul lunar.' });
        expect(scroller.scrollTop).toBe(744);

        await ends({ kind: 'answer', answer: anAnswer() });
        expect(room().style.height).toBe('424px');
        expect(scroller.scrollTop).toBe(744);

        api.ask.mockReturnValue(new Subject<ChatAnswerEvent>());
        await type('Și altceva?');
        send().click();
        await settle();
        expect(room().style.height).toBe('0px');
      } finally {
        rect.mockRestore();
      }
    });

    // docs/SPEC.md §28.1: text before a round that asks for tools isn't the answer.
    it('takes the text away on a reset, and waits again', async () => {
      await asked();
      await comes({ kind: 'started', answerId: ANSWER_ID }, { kind: 'text', text: 'Mă uit' });

      await comes({ kind: 'reset' });

      expect(flowing()).toBeNull();
      expect(page().querySelector('.waiting')?.textContent.trim()).toBe('Caută în task-uri…');
      await comes({ kind: 'text', text: 'Da.' });
      expect(flowing()!.textContent.trim()).toBe('Da.');
    });

    describe('Oprește', () => {
      it('stops the answer by its id, once, and the answer ends with what came and its note', async () => {
        await asked();
        await comes({ kind: 'started', answerId: ANSWER_ID }, { kind: 'text', text: 'Da: ' });

        stopButton()!.click();
        await settle();

        expect(api.stop).toHaveBeenCalledExactlyOnceWith(ANSWER_ID);
        expect(stopButton()!.disabled).toBe(true);

        await ends({ kind: 'answer', answer: anAnswer({ outcome: 'Stopped', text: 'Da: ' }) });

        expect(page().querySelector('kb-chat-answer .note')?.textContent).toContain(
          'Ai oprit răspunsul aici.',
        );
        expect(announced()).toBe('Răspuns oprit.');
        expect(send()).not.toBeNull();
        expect(field().value).toBe('');
      });

      it('waits for the answer to have its id when pressed at once', async () => {
        await asked();

        stopButton()!.click();
        await settle();
        expect(api.stop).not.toHaveBeenCalled();

        await comes({ kind: 'started', answerId: ANSWER_ID });
        expect(api.stop).toHaveBeenCalledExactlyOnceWith(ANSWER_ID);

        await ends({ kind: 'answer', answer: anAnswer({ outcome: 'Stopped', text: '' }) });
        expect(page().querySelector('kb-chat-answer .note')?.textContent).toContain(
          'Ai oprit răspunsul înainte să înceapă.',
        );
        expect(announced()).toBe('Răspuns oprit.');
      });

      it('takes no stop from the second click of a double click on Trimite', async () => {
        await asked();
        await comes({ kind: 'started', answerId: ANSWER_ID });

        stopButton()!.dispatchEvent(new MouseEvent('click', { bubbles: true, detail: 2 }));
        await settle();

        expect(api.stop).not.toHaveBeenCalled();
        expect(stopButton()!.disabled).toBe(false);
      });

      it('leaves the answer to its end when the stop fails', async () => {
        api.stop.mockReturnValue(throwError(() => failure(404, 'Chat.AnswerNotFound')));
        await asked();
        await comes({ kind: 'started', answerId: ANSWER_ID });

        stopButton()!.click();
        await settle();
        await ends({ kind: 'answer', answer: anAnswer() });

        expect(snackbar.error).not.toHaveBeenCalled();
        expect(announced()).toBe('Răspuns primit.');
      });
    });

    // docs/SPEC.md §28.4: leaving the page ends the request, not the answer.
    it('does not stop the answer when the page goes', async () => {
      await asked();
      await comes({ kind: 'started', answerId: ANSWER_ID }, { kind: 'text', text: 'Da: ' });

      harness.fixture.destroy();

      expect(answer.observed).toBe(false);
      expect(api.stop).not.toHaveBeenCalled();
      expect(snackbar.error).not.toHaveBeenCalled();
    });

    // docs/SPEC.md §28.5 (decided 2026-12-07): as before the text flowed.
    it('puts the question back when the model fails midway, and the text goes', async () => {
      await asked();
      await comes({ kind: 'started', answerId: ANSWER_ID }, { kind: 'text', text: 'Da: ' });

      await ends({
        kind: 'error',
        problem: { status: 503, code: 'Chat.ModelFailed', correlationId: 'abc123' },
      });

      expect(flowing()).toBeNull();
      expect(bubbles()).toEqual([]);
      expect(field().value).toBe('Ce e cu raportul?');
      expect(field().disabled).toBe(false);
      expect(snackbar.error).toHaveBeenCalledWith(
        'Chat-ul n-a răspuns. Întrebarea e tot în câmp: încearcă din nou peste câteva momente.',
        'abc123',
      );
      expect(TestBed.inject(Location).path()).toBe('/chat');
    });

    // docs/UI_UX_SPEC.md §7.10 (confirmed 2026-12-07): the server finishes and saves it.
    it('keeps the question with its note when the connection breaks after the first text', async () => {
      await asked();
      await comes({ kind: 'started', answerId: ANSWER_ID }, { kind: 'text', text: 'Da: ' });

      answer.error(failure(0));
      await settle();

      const note =
        'S-a pierdut legătura cu serverul. Răspunsul se termină acolo și apare în conversație: reîncarcă pagina peste puțin.';
      expect(flowing()).toBeNull();
      expect(bubbles()).toEqual(['Ce e cu raportul?']);
      expect(page().querySelector('.lost .material-symbols-outlined')?.textContent).toBe(
        'cloud_off',
      );
      expect(page().querySelector('.lost')?.textContent).toContain(note);
      expect(announced()).toBe(note);
      expect(field().value).toBe('');
      expect(field().disabled).toBe(false);
      expect(send()).not.toBeNull();
      expect(snackbar.error).not.toHaveBeenCalled();

      // A conversation read again shows it as the server saved it.
      await harness.navigateByUrl(`/chat/${CONVERSATION_ID}`);
      await settle();
      expect(page().querySelector('.lost')).toBeNull();
    });

    it('says the same when the stream closes before its end', async () => {
      await asked();
      await comes({ kind: 'started', answerId: ANSWER_ID }, { kind: 'text', text: 'Da: ' });

      await ends();

      expect(bubbles()).toEqual(['Ce e cu raportul?']);
      expect(page().querySelector('.lost')).not.toBeNull();
    });

    it('puts the question back when the connection breaks before the first text', async () => {
      await asked();
      await comes({ kind: 'started', answerId: ANSWER_ID });

      await ends();

      expect(bubbles()).toEqual([]);
      expect(page().querySelector('.lost')).toBeNull();
      expect(field().value).toBe('Ce e cu raportul?');
      expect(snackbar.error).toHaveBeenCalledWith(LATE, null);
    });
  });

  // docs/SPEC.md §24.3: the four outcomes, as answered and as saved.
  describe('the outcomes', () => {
    async function answered(changes: Partial<ChatAnswerDto>): Promise<HTMLElement> {
      api.ask.mockReturnValue(answerEvents(anAnswer(changes)));
      await shown();
      await type('Ce e cu raportul?');
      send().click();
      await settle();
      return page().querySelector<HTMLElement>('.answer')!;
    }

    it('shows a whole answer without a note', async () => {
      const answer = await answered({ outcome: 'Answered' });

      expect(answer.querySelector('kb-markdown')).not.toBeNull();
      expect(answer.querySelector('.note')).toBeNull();
    });

    it('shows the start of an answer cut short, and says so', async () => {
      const answer = await answered({ outcome: 'CutShort', text: 'Începutul răspunsului' });

      expect(answer.querySelector('kb-markdown')?.textContent).toContain('Începutul răspunsului');
      expect(answer.querySelector('.note')?.textContent).toContain(
        'Răspunsul a fost tăiat: a ajuns la lungimea maximă.',
      );
      expect(answer.querySelector('.note .material-symbols-outlined')?.textContent).toBe(
        'content_cut',
      );
    });

    it('says when the searches allowed ran out, without a text', async () => {
      const answer = await answered({ outcome: 'RoundLimit', text: '' });

      expect(answer.querySelector('kb-markdown')).toBeNull();
      expect(answer.querySelector('.note')?.textContent).toContain(
        'N-am ajuns la un răspuns în numărul de căutări permis. Încearcă o întrebare mai precisă.',
      );
      expect(answer.querySelector('.note .material-symbols-outlined')?.textContent).toBe('info');
    });

    it('says when the model refused, without a text', async () => {
      const answer = await answered({ outcome: 'Refused', text: '' });

      expect(answer.querySelector('kb-markdown')).toBeNull();
      expect(answer.querySelector('.note')?.textContent).toContain(
        'Modelul a refuzat să răspundă la această întrebare.',
      );
    });

    it('shows a saved question the same way', async () => {
      api.conversation.mockReturnValue(
        of(
          aConversation({
            questions: [
              aQuestion({ outcome: 'CutShort', text: 'Început' }),
              aQuestion({ outcome: 'Refused', text: '' }),
            ],
          }),
        ),
      );

      await shown(`/chat/${CONVERSATION_ID}`);

      const answers = page().querySelectorAll('.answer');
      expect(answers[0].querySelector('kb-markdown')?.textContent).toContain('Început');
      expect(answers[0].querySelector('.note')?.textContent).toContain('Răspunsul a fost tăiat');
      expect(answers[1].querySelector('kb-markdown')).toBeNull();
      expect(answers[1].querySelector('.note')?.textContent).toContain('Modelul a refuzat');
    });
  });

  // docs/SPEC.md §24.3: at any error the question stays in the field, and the conversation gets nothing.
  describe('the errors of a question', () => {
    async function failed(error: unknown, url = '/chat'): Promise<void> {
      api.ask.mockReturnValue(throwError(() => error));
      await shown(url);
      await type('Ce e cu raportul?');
      send().click();
      await settle();
    }

    function kept(): void {
      expect(field().value).toBe('Ce e cu raportul?');
      expect(field().disabled).toBe(false);
      expect(bubbles()).toEqual([]);
      expect(page().querySelector('.waiting')).toBeNull();
    }

    it('says when the chat model did not answer, with the code', async () => {
      await failed(failure(503, 'Chat.ModelFailed', 'abc123'));

      kept();
      expect(snackbar.error).toHaveBeenCalledWith(
        'Chat-ul n-a răspuns. Întrebarea e tot în câmp: încearcă din nou peste câteva momente.',
        'abc123',
      );
      expect(TestBed.inject(Location).path()).toBe('/chat');
    });

    it('says when the search did not answer', async () => {
      await failed(failure(503, 'Search.ModelFailed', 'abc123'));

      kept();
      expect(snackbar.error).toHaveBeenCalledWith(
        'Căutarea n-a răspuns. Întrebarea e tot în câmp: încearcă din nou peste câteva momente.',
        'abc123',
      );
    });

    it('says when nginx did not get the answer in time', async () => {
      await failed(failure(504));

      kept();
      expect(snackbar.error).toHaveBeenCalledWith(LATE, null);
    });

    it('says the same when the network failed', async () => {
      await failed(failure(0));

      kept();
      expect(snackbar.error).toHaveBeenCalledWith(LATE, null);
    });

    it('says what the interceptor would of any other failure', async () => {
      await failed(failure(500, 'Some.Failure', 'abc123'));

      kept();
      expect(snackbar.error).toHaveBeenCalledWith(
        'A apărut o eroare pe server. Reîncearcă, iar dacă se repetă, trimite codul administratorului.',
        'abc123',
      );
    });

    it('shows a refused question under the field, without the snackbar', async () => {
      await failed(
        new HttpErrorResponse({ status: 400, error: { errors: { Question: ['Hidden.'] } } }),
      );

      kept();
      expect(page().querySelector('#kb-chat-question-error')?.textContent.trim()).toBe(
        'Întrebarea are caractere care nu se văd. Scoate-le și trimite din nou.',
      );
      expect(field().getAttribute('aria-invalid')).toBe('true');
      expect(field().getAttribute('aria-describedby')).toBe('kb-chat-question-error kb-chat-hints');
      expect(snackbar.error).not.toHaveBeenCalled();

      await type('Ce e cu raportul');
      expect(page().querySelector('#kb-chat-question-error')).toBeNull();
    });

    // docs/SPEC.md §24.2: the banner, and the status read again.
    it('brings the banner when the chat was turned off meanwhile', async () => {
      api.status.mockReturnValueOnce(of(OPEN)).mockReturnValue(of(OFF));

      await failed(failure(409, 'Chat.TurnedOff'));

      expect(banner()).toBe('Chat-ul e oprit.');
      expect(api.status).toHaveBeenCalledTimes(2);
      expect(field().value).toBe('Ce e cu raportul?');
      expect(field().disabled).toBe(true);
      expect(snackbar.error).not.toHaveBeenCalled();
    });

    it('brings the banner when the month reached its limit meanwhile', async () => {
      api.status.mockReturnValueOnce(of(OPEN)).mockReturnValue(throwError(() => new Error('down')));

      await failed(failure(409, 'Chat.MonthlyLimitReached'));

      expect(banner()).toBe('Chat-ul e oprit până luna viitoare: s-a atins limita lunară.');
      expect(field().value).toBe('Ce e cu raportul?');
      expect(snackbar.error).not.toHaveBeenCalled();
    });

    it('shows a conversation that no longer exists, keeping the question', async () => {
      await failed(failure(404, 'Chat.ConversationNotFound'), `/chat/${CONVERSATION_ID}`);

      expect(page().querySelector('kb-empty-state h3')?.textContent.trim()).toBe(
        'Conversația nu există',
      );
      expect(field().value).toBe('Ce e cu raportul?');
      expect(send().disabled).toBe(true);
      expect(snackbar.error).not.toHaveBeenCalled();
    });
  });

  // docs/SPEC.md §24.5 (decided 2026-12-04): a chip by the field, off at first.
  describe('Și arhivatele', () => {
    function chip(): HTMLButtonElement {
      return page().querySelector<HTMLButtonElement>('.options .kb-filter-chip')!;
    }

    function archivedMarks(): string[] {
      return Array.from(page().querySelectorAll('.when kb-chip'), (mark) =>
        mark.textContent.trim(),
      );
    }

    it('is off at first, and the question goes without the archived ones', async () => {
      await shown();

      expect(chip().textContent.trim()).toBe('Și arhivatele');
      expect(chip().getAttribute('aria-pressed')).toBe('false');
      await type('Ce e cu raportul?');
      send().click();
      await settle();

      expect(sent().includeArchived).toBe(false);
      expect(archivedMarks()).toEqual([]);
    });

    it('sends the question with the archived ones once on, and says so under it', async () => {
      api.ask.mockReturnValue(new Subject());
      await shown();

      chip().click();
      await settle();
      expect(chip().getAttribute('aria-pressed')).toBe('true');
      await type('Ce e cu raportul?');
      send().click();
      await settle();

      expect(sent().includeArchived).toBe(true);
      expect(archivedMarks()).toEqual(['cu arhivate']);
      expect(chip().disabled).toBe(true);
    });

    it('stays as set from one conversation to another, outside the address and the storage', async () => {
      await shown(`/chat/${CONVERSATION_ID}`);
      chip().click();
      await settle();

      await harness.navigateByUrl('/chat');
      await settle();

      expect(chip().getAttribute('aria-pressed')).toBe('true');
      expect(TestBed.inject(Location).path()).toBe('/chat');
      expect(localStorage.length).toBe(0);
      expect(sessionStorage.length).toBe(0);
    });

    it('takes nothing while the chat takes no question', async () => {
      api.status.mockReturnValue(of(OFF));

      await shown();

      expect(chip().disabled).toBe(true);
    });

    it('marks a saved question asked with the archived ones', async () => {
      api.conversation.mockReturnValue(
        of(
          aConversation({
            questions: [aQuestion({ includeArchived: true }), aQuestion({ question: 'Fără' })],
          }),
        ),
      );

      await shown(`/chat/${CONVERSATION_ID}`);

      const whens = page().querySelectorAll('.when');
      expect(whens[0].querySelector('kb-chip')?.textContent.trim()).toBe('cu arhivate');
      expect(whens[0].querySelector('kb-chip')?.classList).toContain('archived');
      expect(whens[1].querySelector('kb-chip')).toBeNull();
    });
  });

  // docs/SPEC.md §25.5 and docs/UI_UX_SPEC.md §7.10 (group 33): the model is chosen before the first question.
  describe('the model', () => {
    function selector(): HTMLButtonElement | null {
      return page().querySelector<HTMLButtonElement>('.options button.model');
    }

    function note(): HTMLElement | null {
      return page().querySelector<HTMLElement>('.model-note');
    }

    function choices(): HTMLButtonElement[] {
      return Array.from(document.querySelectorAll<HTMLButtonElement>('[role="menuitemradio"]'));
    }

    async function choose(name: string): Promise<void> {
      selector()!.click();
      await settle();
      choices()
        .find((choice) => choice.textContent.includes(name))!
        .click();
      await settle();
    }

    async function ask(question = 'Ce e cu raportul?'): Promise<void> {
      await type(question);
      send().click();
      await settle();
    }

    beforeEach(() => {
      held.add(PERMISSIONS.chatChooseModel);
    });

    it('is not offered without chat.choose_model, and the question goes to the default', async () => {
      held.delete(PERMISSIONS.chatChooseModel);
      await shown();

      expect(selector()).toBeNull();
      await ask();

      expect(sent().model).toBeUndefined();
      expect(note()).toBeNull();
      expect(page().querySelector('.answer .model')?.textContent.trim()).toBe('Model: Sonnet 5.5.');
    });

    it("starts on the default, named in its label, with the models in the server's order", async () => {
      await shown();

      expect(selector()!.textContent).toContain('Sonnet 5.5');
      expect(selector()!.getAttribute('aria-label')).toBe('Modelul de chat: Sonnet 5.5');
      selector()!.click();
      await settle();

      // Each starts with its check icon, hidden but for the chosen one.
      expect(
        choices().map((choice) =>
          choice.textContent
            .replace(/^\s*check/, '')
            .replace(/\s+/g, ' ')
            .trim(),
        ),
      ).toEqual(['Haiku 5.5', 'Sonnet 5.5 prestabilit', 'Opus 5.5']);
      expect(choices().map((choice) => choice.getAttribute('aria-checked'))).toEqual([
        'false',
        'true',
        'false',
      ]);
      expect(choices()[1].querySelector('mat-icon')?.classList.contains('hidden')).toBe(false);
      expect(choices()[0].querySelector('mat-icon')?.classList.contains('hidden')).toBe(true);
    });

    it('sends the one chosen with the first question, then shows it as text', async () => {
      api.ask.mockReturnValue(answerEvents(anAnswer({ model: OPUS })));
      await shown();

      await choose('Opus 5.5');
      expect(selector()!.getAttribute('aria-label')).toBe('Modelul de chat: Opus 5.5');
      await ask();

      expect(sent().model).toBe(OPUS.id);
      expect(selector()).toBeNull();
      expect(note()?.textContent.trim()).toBe('Model: Opus 5.5');
      const tooltip = harness.fixture.debugElement
        .query(By.css('.model-note'))
        .injector.get(MatTooltip);
      expect(tooltip.message).toBe('Modelul se alege înainte de prima întrebare.');
    });

    it("sends no model with a later question, which goes to the conversation's", async () => {
      await shown();
      await ask();
      await ask('Și mai departe?');

      expect(sent().conversationId).toBe(CONVERSATION_ID);
      expect(sent().model).toBeUndefined();
    });

    it('stays chosen from one new conversation to another, outside the address and the storage', async () => {
      await shown();
      await choose('Haiku 5.5');

      await harness.navigateByUrl(`/chat/${CONVERSATION_ID}`);
      await settle();
      await harness.navigateByUrl('/chat');
      await settle();

      expect(selector()!.textContent).toContain('Haiku 5.5');
      expect(TestBed.inject(Location).path()).toBe('/chat');
      expect(localStorage.length).toBe(0);
      expect(sessionStorage.length).toBe(0);
    });

    it("shows a saved conversation's model as text, and nothing for one from before", async () => {
      await shown(`/chat/${CONVERSATION_ID}`);

      expect(selector()).toBeNull();
      expect(note()?.textContent.trim()).toBe('Model: Sonnet 5.5');

      api.conversation.mockReturnValue(
        of(
          aConversation({
            id: OTHER_CONVERSATION_ID,
            model: null,
            questions: [aQuestion({ model: null })],
          }),
        ),
      );
      await harness.navigateByUrl(`/chat/${OTHER_CONVERSATION_ID}`);
      await settle();

      expect(note()).toBeNull();
      expect(page().querySelector('.answer .model')).toBeNull();
    });

    it('names a model that left the list by its id', async () => {
      api.conversation.mockReturnValue(
        of(aConversation({ model: { id: 'claude-opus-4-8', name: null } })),
      );

      await shown(`/chat/${CONVERSATION_ID}`);

      expect(note()?.textContent.trim()).toBe('Model: claude-opus-4-8');
    });

    it('is disabled with the rest of the row when the month reached its limit', async () => {
      api.status.mockReturnValue(of({ ...OPEN, monthlyLimitReached: true }));

      await shown();

      expect(selector()!.disabled).toBe(true);
    });

    it('is not there with the chat off, which lists no model', async () => {
      api.status.mockReturnValue(of(OFF));

      await shown();

      expect(selector()).toBeNull();
    });

    // A 400 on model: the model left the server's list since the status was read.
    it('says when the one chosen is no longer there, keeps the question and reads the list again', async () => {
      api.ask.mockReturnValue(
        throwError(
          () =>
            new HttpErrorResponse({
              status: 400,
              error: { errors: { model: ['Not in the list.'] } },
            }),
        ),
      );
      await shown();
      await choose('Opus 5.5');
      api.status.mockReturnValue(of({ ...OPEN, models: [HAIKU, SONNET] }));

      await ask();

      expect(field().value).toBe('Ce e cu raportul?');
      expect(page().querySelector('#kb-chat-question-error')?.textContent.trim()).toBe(
        'Modelul ales nu mai e disponibil. Alege altul.',
      );
      expect(snackbar.error).not.toHaveBeenCalled();
      expect(api.status).toHaveBeenCalledTimes(2);
      expect(selector()!.textContent).toContain('Sonnet 5.5');
    });
  });

  describe('a saved conversation', () => {
    it('reads it, with its title and its questions in order', async () => {
      api.conversation.mockReturnValue(
        of(
          aConversation({
            questions: [aQuestion({ question: 'Prima?' }), aQuestion({ question: 'A doua?' })],
          }),
        ),
      );

      await shown(`/chat/${CONVERSATION_ID}`);

      expect(api.conversation).toHaveBeenCalledWith(CONVERSATION_ID);
      expect(page().querySelector('h2.title')?.textContent.trim()).toBe(
        'Raportul lunar pentru client',
      );
      expect(bubbles()).toEqual(['Prima?', 'A doua?']);
      expect(page().querySelector('kb-empty-state')).toBeNull();
    });

    it('shows a skeleton while it loads', async () => {
      api.conversation.mockReturnValue(new Subject());

      await shown(`/chat/${CONVERSATION_ID}`);

      expect(page().querySelector('[aria-busy=true] kb-skeleton')).not.toBeNull();
      expect(send().disabled).toBe(true);
    });

    it('says when it could not be read, and reads it again', async () => {
      api.conversation.mockReturnValueOnce(throwError(() => failure(500)));

      await shown(`/chat/${CONVERSATION_ID}`);

      expect(page().querySelector('kb-empty-state h3')?.textContent.trim()).toBe(
        'Nu am putut încărca conversația.',
      );
      const retry = [...page().querySelectorAll('button')].find(
        (button) => button.textContent.trim() === 'Reîncearcă',
      )!;
      retry.click();
      await settle();

      expect(api.conversation).toHaveBeenCalledTimes(2);
      expect(bubbles()).toEqual(['Avem vreun task despre raportul lunar?']);
    });

    // docs/SPEC.md §24.6: not found, the same for one deleted, someone else's, or not a uuid.
    it('shows one the API does not find', async () => {
      api.conversation.mockReturnValue(throwError(() => failure(404, 'Chat.ConversationNotFound')));

      await shown(`/chat/${CONVERSATION_ID}`);

      const state = page().querySelector('kb-empty-state')!;
      expect(state.querySelector('.material-symbols-outlined')?.textContent.trim()).toBe(
        'search_off',
      );
      expect(state.querySelector('h3')?.textContent.trim()).toBe('Conversația nu există');
      expect(state.textContent).toContain('Poate a fost ștearsă.');
      expect(state.querySelector('a')?.getAttribute('href')).toBe('/chat');
    });

    it('shows an address that is no uuid as not found, without asking the API', async () => {
      await shown('/chat/nu-e-un-id');

      expect(page().querySelector('kb-empty-state h3')?.textContent.trim()).toBe(
        'Conversația nu există',
      );
      expect(api.conversation).not.toHaveBeenCalled();
    });

    it('starts a new one from there, with an empty field', async () => {
      await shown(`/chat/${CONVERSATION_ID}`);
      await type('O ciornă');

      await harness.navigateByUrl('/chat');
      await settle();

      expect(page().querySelector('kb-empty-state h3')?.textContent.trim()).toBe(
        'Întreabă despre task-uri',
      );
      expect(field().value).toBe('');
      expect(api.status).toHaveBeenCalledTimes(1);
    });
  });
  // docs/SPEC.md §24.6, docs/UI_UX_SPEC.md §7.10: the list on the left.
  describe('the list of conversations', () => {
    function rows(): HTMLElement[] {
      return [...page().querySelectorAll<HTMLElement>('.list li.row')];
    }

    function meta(row: HTMLElement): string {
      return row.querySelector('.row-meta')!.textContent.replace(/\s+/g, ' ').trim();
    }

    async function openMenu(row: HTMLElement): Promise<void> {
      row.querySelector<HTMLButtonElement>('.kb-row-actions')!.click();
      await settle();
    }

    function menuItem(): HTMLButtonElement {
      return document.querySelector<HTMLButtonElement>('.kb-menu .kb-menu-danger')!;
    }

    it('reads its first page on entry, each row with its title, its time and its questions', async () => {
      api.conversations.mockReturnValue(
        of(
          aPage([
            aSummary(),
            aSummary({ id: OTHER_CONVERSATION_ID, title: 'Login SSO', questionCount: 3 }),
          ]),
        ),
      );

      await shown();

      expect(api.conversations).toHaveBeenCalledWith(1);
      expect(page().querySelector('#kb-chat-list')?.textContent.trim()).toBe('Conversații');
      expect(rows().map((row) => row.querySelector('.row-title')?.textContent.trim())).toEqual([
        'Raportul lunar pentru client',
        'Login SSO',
      ]);
      expect(meta(rows()[0])).toMatch(/ · 1 întrebare$/);
      expect(meta(rows()[1])).toMatch(/ · 3 întrebări$/);
      expect(rows()[1].querySelector('a')?.getAttribute('href')).toBe(
        `/chat/${OTHER_CONVERSATION_ID}`,
      );
      expect(rows()[0].querySelector('.kb-row-actions')?.getAttribute('aria-label')).toBe(
        'Acțiuni pentru Raportul lunar pentru client',
      );
      expect(page().querySelector('.list [aria-current=page]')).toBeNull();
    });

    it('counts the questions as Romanian does, with "de" from 20 on', async () => {
      api.conversations.mockReturnValue(
        of(
          aPage(
            [19, 20, 101, 120].map((questionCount, index) =>
              aSummary({ id: String(index), questionCount }),
            ),
          ),
        ),
      );

      await shown();

      expect(rows().map((row) => meta(row).split(' · ')[1])).toEqual([
        '19 întrebări',
        '20 de întrebări',
        '101 întrebări',
        '120 de întrebări',
      ]);
    });

    it('marks the open conversation', async () => {
      await shown(`/chat/${CONVERSATION_ID}`);

      expect(rows()[0].classList).toContain('open');
      expect(rows()[0].querySelector('a')?.getAttribute('aria-current')).toBe('page');
    });

    it('opens a conversation from its row', async () => {
      api.conversations.mockReturnValue(
        of(aPage([aSummary({ id: OTHER_CONVERSATION_ID, title: 'Login SSO' })])),
      );
      api.conversation.mockReturnValue(
        of(aConversation({ id: OTHER_CONVERSATION_ID, title: 'Login SSO' })),
      );
      await shown();

      rows()[0].querySelector('a')!.click();
      await settle();

      expect(TestBed.inject(Location).path()).toBe(`/chat/${OTHER_CONVERSATION_ID}`);
      expect(api.conversation).toHaveBeenCalledWith(OTHER_CONVERSATION_ID);
      expect(page().querySelector('h2.title')?.textContent.trim()).toBe('Login SSO');
    });

    it('says when there is none yet', async () => {
      api.conversations.mockReturnValue(of(aPage([])));

      await shown();

      expect(page().querySelector('.list .empty')?.textContent.trim()).toBe(
        'Nicio conversație încă.',
      );
      expect(page().querySelector('.list .more')).toBeNull();
    });

    it('shows five skeleton rows while it loads', async () => {
      api.conversations.mockReturnValue(new Subject());

      await shown();

      expect(page().querySelectorAll('.list [aria-busy=true] .row')).toHaveLength(5);
    });

    it('says when it could not be read, and reads it again', async () => {
      api.conversations.mockReturnValueOnce(throwError(() => failure(500)));

      await shown();

      const state = page().querySelector('.list .list-state')!;
      expect(state.textContent).toContain('Nu am putut încărca conversațiile.');
      state.querySelector('button')!.click();
      await settle();

      expect(api.conversations).toHaveBeenCalledTimes(2);
      expect(rows()).toHaveLength(1);
    });

    it('loads 20 more while there are, without one it already shows', async () => {
      const first = Array.from({ length: 20 }, (_, index) => aSummary({ id: `a${String(index)}` }));
      api.conversations
        .mockReturnValueOnce(of(aPage(first, 22)))
        .mockReturnValueOnce(
          of(
            aPage([aSummary({ id: 'a19' }), aSummary({ id: 'b1' }), aSummary({ id: 'b2' })], 22, 2),
          ),
        );
      await shown();

      const more = page().querySelector<HTMLButtonElement>('.list .more')!;
      expect(more.textContent.trim()).toBe('Încarcă mai multe');
      more.click();
      await settle();

      expect(api.conversations).toHaveBeenLastCalledWith(2);
      expect(rows()).toHaveLength(22);
      expect(page().querySelector('.list .more')).toBeNull();
    });

    // docs/SPEC.md §24.3: its order is the last question's.
    it('is read again after an answer, and gives the new conversation its title', async () => {
      api.conversations
        .mockReturnValueOnce(of(aPage([])))
        .mockReturnValue(
          of(aPage([aSummary({ title: 'Avem vreun task despre raportul lunar?' })])),
        );
      await shown();
      await type('Avem vreun task despre raportul lunar?');

      send().click();
      await settle();

      expect(api.conversations).toHaveBeenCalledTimes(2);
      expect(rows()).toHaveLength(1);
      expect(rows()[0].classList).toContain('open');
      expect(page().querySelector('h2.title')?.textContent.trim()).toBe(
        'Avem vreun task despre raportul lunar?',
      );
    });

    describe('the deletion', () => {
      it('asks first, then deletes, says so and reads the list again', async () => {
        await shown();

        await openMenu(rows()[0]);
        expect(menuItem().textContent).toContain('Șterge conversația');
        expect(menuItem().querySelector('mat-icon')?.textContent.trim()).toBe('delete');
        menuItem().click();
        await settle();

        expect(confirmation.ask).toHaveBeenCalledWith({
          title: 'Ștergi conversația «Raportul lunar pentru client»?',
          message: 'Întrebările și răspunsurile ei se șterg definitiv.',
          confirmLabel: 'Șterge',
          icon: 'delete',
          destructive: true,
        });
        expect(api.deleteConversation).toHaveBeenCalledWith(CONVERSATION_ID);
        expect(snackbar.show).toHaveBeenCalledWith('Conversația a fost ștearsă.');
        expect(api.conversations).toHaveBeenCalledTimes(2);
        expect(TestBed.inject(Location).path()).toBe('/chat');
      });

      it('deletes nothing when not confirmed', async () => {
        confirmation.ask.mockResolvedValue(false);
        await shown();

        await openMenu(rows()[0]);
        menuItem().click();
        await settle();

        expect(api.deleteConversation).not.toHaveBeenCalled();
      });

      it('takes the page to /chat when it was the open one', async () => {
        await shown(`/chat/${CONVERSATION_ID}`);

        await openMenu(rows()[0]);
        menuItem().click();
        await settle();

        expect(TestBed.inject(Location).path()).toBe('/chat');
        expect(page().querySelector('kb-empty-state h3')?.textContent.trim()).toBe(
          'Întreabă despre task-uri',
        );
      });

      it('shows the open one as not found when it was gone already', async () => {
        api.deleteConversation.mockReturnValue(
          throwError(() => failure(404, 'Chat.ConversationNotFound')),
        );
        await shown(`/chat/${CONVERSATION_ID}`);

        await openMenu(rows()[0]);
        menuItem().click();
        await settle();

        expect(page().querySelector('kb-empty-state h3')?.textContent.trim()).toBe(
          'Conversația nu există',
        );
        expect(snackbar.show).not.toHaveBeenCalled();
        expect(api.conversations).toHaveBeenCalledTimes(2);
      });

      it('leaves the list as it was when it failed', async () => {
        api.deleteConversation.mockReturnValue(throwError(() => failure(500)));
        await shown(`/chat/${CONVERSATION_ID}`);

        await openMenu(rows()[0]);
        menuItem().click();
        await settle();

        expect(snackbar.show).not.toHaveBeenCalled();
        expect(api.conversations).toHaveBeenCalledTimes(1);
        expect(TestBed.inject(Location).path()).toBe(`/chat/${CONVERSATION_ID}`);
      });
    });
  });
});
