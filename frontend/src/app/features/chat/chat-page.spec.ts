import { HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { Location } from '@angular/common';
import { TestBed } from '@angular/core/testing';
import { MATERIAL_ANIMATIONS } from '@angular/material/core';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { Observable, Subject, of, throwError } from 'rxjs';
import { Snackbar } from '../../shared/ui/snackbar';
import { ChatApi } from './chat-api';
import { ChatPage } from './chat-page';
import { CHAT_ROUTES } from './chat.routes';
import { CONVERSATION_ID, aConversation, aQuestion, anAnswer } from './chat-testing';
import { AskChatRequest, ChatAnswerDto, ChatConversationDto, ChatStatusDto } from './models';

const OPEN: ChatStatusDto = { enabled: true, monthlyLimitReached: false };
const LATE = 'N-am primit răspunsul la timp. Întrebarea e tot în câmp: încearcă din nou.';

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
    conversation: ReturnType<typeof vi.fn>;
  };
  let snackbar: { show: ReturnType<typeof vi.fn>; error: ReturnType<typeof vi.fn> };
  let harness: RouterTestingHarness;

  beforeEach(() => {
    api = {
      status: vi.fn((): Observable<ChatStatusDto> => of(OPEN)),
      ask: vi.fn((): Observable<ChatAnswerDto> => of(anAnswer())),
      conversation: vi.fn((): Observable<ChatConversationDto> => of(aConversation())),
    };
    snackbar = { show: vi.fn(), error: vi.fn() };
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'chat', children: CHAT_ROUTES }]),
        { provide: ChatApi, useValue: api },
        { provide: Snackbar, useValue: snackbar },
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

  function send(): HTMLButtonElement {
    return page().querySelector<HTMLButtonElement>('button.send')!;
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
    expect(start.textContent).toContain(
      'Chat-ul caută în task-urile tuturor proiectelor și îți arată pe ce task-uri se sprijină răspunsul.',
    );
    expect(start.querySelector('button')).toBeNull();
    expect(api.conversation).not.toHaveBeenCalled();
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
      api.status.mockReturnValue(of({ enabled: false, monthlyLimitReached: false }));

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
      api.status.mockReturnValue(of({ enabled: true, monthlyLimitReached: true }));

      await shown();

      expect(banner()).toBe('Chat-ul e oprit până luna viitoare: s-a atins limita lunară.');
      const element = page().querySelector('kb-banner')!;
      expect(element.classList).toContain('warning');
      expect(element.querySelector('.icon')?.textContent.trim()).toBe('block');
      expect(field().disabled).toBe(true);
    });

    // docs/SPEC.md §24.2: the old conversations still read.
    it('leaves a saved conversation to read when the chat is off', async () => {
      api.status.mockReturnValue(of({ enabled: false, monthlyLimitReached: false }));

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
        'Fiecare întrebare e de sine stătătoare: chat-ul nu ține minte ce ai întrebat înainte.',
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
      const answer = new Subject<ChatAnswerDto>();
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
      expect(send().disabled).toBe(true);
      expect(send().querySelector('.spinner')).not.toBeNull();
      expect(page().querySelector('kb-empty-state')).toBeNull();

      answer.next(anAnswer());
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
      expect(send().querySelector('.spinner')).toBeNull();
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
      api.ask.mockReturnValue(of(anAnswer({ text: 'Al doilea răspuns.' })));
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
      const answer = new Subject<ChatAnswerDto>();
      api.ask.mockReturnValue(answer);
      await shown(`/chat/${CONVERSATION_ID}`);
      await type('Și altceva?');
      send().click();
      await settle();

      await harness.navigateByUrl('/chat');
      await settle();
      expect(page().querySelector('.waiting')).toBeNull();
      expect(field().disabled).toBe(false);

      answer.next(anAnswer({ text: 'Răspuns rămas în urmă.' }));
      answer.complete();
      await settle();

      expect(bubbles()).toEqual([]);
      expect(TestBed.inject(Location).path()).toBe('/chat');
      expect(page().querySelector('[aria-live=polite]')?.textContent.trim()).toBe('');
    });
  });

  // docs/SPEC.md §24.3: the four outcomes, as answered and as saved.
  describe('the outcomes', () => {
    async function answered(changes: Partial<ChatAnswerDto>): Promise<HTMLElement> {
      api.ask.mockReturnValue(of(anAnswer(changes)));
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
      api.status
        .mockReturnValueOnce(of(OPEN))
        .mockReturnValue(of({ enabled: false, monthlyLimitReached: false }));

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
      api.status.mockReturnValue(of({ enabled: false, monthlyLimitReached: false }));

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
});
