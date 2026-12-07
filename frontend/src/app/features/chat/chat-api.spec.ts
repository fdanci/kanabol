import { HttpErrorResponse, HttpEventType, provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  TestRequest,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { HANDLED_CODES, QUIET } from '../../core/api/error-interceptor';
import { ChatApi, serverSentEvents } from './chat-api';
import { ANSWER_ID, CONVERSATION_ID, aConversation, anAnswer, someCosts } from './chat-testing';
import { ChatAnswerEvent } from './models';

/** docs/SPEC.md §24.1: the only caller of the chat's API and of the costs'. */
describe('ChatApi', () => {
  let api: ChatApi;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    api = TestBed.inject(ChatApi);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
  });

  it('reads the status quietly', async () => {
    const reading = firstValueFrom(api.status());

    const request = http.expectOne('/api/chat/status');
    expect(request.request.method).toBe('GET');
    expect(request.request.context.get(QUIET)).toBe(true);
    request.flush({ enabled: true, monthlyLimitReached: false });

    expect(await reading).toEqual({ enabled: true, monthlyLimitReached: false });
  });

  // docs/SPEC.md §24.9: the question, "și arhivatele" and the conversation, nothing more.
  it('sends the question with its choice and its conversation, and shows its errors itself', () => {
    api
      .ask({
        question: 'Ce e cu raportul?',
        includeArchived: true,
        conversationId: CONVERSATION_ID,
      })
      .subscribe();

    const request = http.expectOne('/api/chat/answers');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({
      question: 'Ce e cu raportul?',
      includeArchived: true,
      conversationId: CONVERSATION_ID,
    });
    expect(request.request.context.get(QUIET)).toBe(true);
    request.flush('');
  });

  // docs/SPEC.md §28.6 (group 35): server-sent events, read through HttpClient as they come.
  describe('the answer as it flows', () => {
    const started = `event: started\ndata: {"answerId":"${ANSWER_ID}"}\n\n`;
    const text = 'event: text\ndata: {"text":"Da: KAN-12"}\n\n';

    function asked(): { events: ChatAnswerEvent[]; errors: unknown[]; request: TestRequest } {
      const events: ChatAnswerEvent[] = [];
      const errors: unknown[] = [];
      api.ask({ question: 'Ce e cu raportul?', includeArchived: false }).subscribe({
        next: (event) => events.push(event),
        error: (error: unknown) => errors.push(error),
      });
      return { events, errors, request: http.expectOne('/api/chat/answers') };
    }

    function progress(request: TestRequest, partialText: string): void {
      request.event({
        type: HttpEventType.DownloadProgress,
        loaded: partialText.length,
        partialText,
      });
    }

    it('asks for the events, and gives each as soon as it is whole', () => {
      const { events, request } = asked();
      expect(request.request.headers.get('Accept')).toBe('text/event-stream');
      expect(request.request.responseType).toBe('text');
      expect(request.request.reportDownloadProgress).toBe(true);

      progress(request, started + text.slice(0, 20));
      expect(events).toEqual([{ kind: 'started', answerId: ANSWER_ID }]);

      progress(request, started + text + 'event: reset\ndata: {}\n\n');
      expect(events.slice(1)).toEqual([{ kind: 'text', text: 'Da: KAN-12' }, { kind: 'reset' }]);

      const end = `event: answer\ndata: ${JSON.stringify(anAnswer())}\n\n`;
      request.flush(started + text + 'event: reset\ndata: {}\n\n' + end);
      expect(events.slice(3)).toEqual([{ kind: 'answer', answer: anAnswer() }]);
    });

    it('gives the failure the answer ended with, as its ProblemDetails', () => {
      const { events, request } = asked();

      request.flush(
        started +
          'event: error\ndata: {"status":503,"code":"Chat.ModelFailed","correlationId":"abc123"}\n\n',
      );

      expect(events.at(-1)).toEqual({
        kind: 'error',
        problem: { status: 503, code: 'Chat.ModelFailed', correlationId: 'abc123' },
      });
    });

    // docs/SPEC.md §28.6: a refusal before the stream is its status, whose body came as text.
    it('fails with the ProblemDetails of a question refused before it flows', () => {
      const { events, errors, request } = asked();

      request.flush(JSON.stringify({ status: 409, code: 'Chat.TurnedOff' }), {
        status: 409,
        statusText: 'Conflict',
      });

      expect(events).toEqual([]);
      const error = errors[0] as HttpErrorResponse;
      expect(error.status).toBe(409);
      expect(error.error).toEqual({ status: 409, code: 'Chat.TurnedOff' });
    });
  });

  describe('serverSentEvents', () => {
    it('keeps what follows the last whole event, and skips an event it does not know', () => {
      expect(
        serverSentEvents('event: ping\ndata: {}\n\nevent: text\ndata: {"text":"a"}\n\nevent: te'),
      ).toEqual({ events: [{ kind: 'text', text: 'a' }], rest: 'event: te' });
    });

    it('keeps the empty lines inside a piece of text, which JSON writes as \\n', () => {
      expect(serverSentEvents('event: text\ndata: {"text":"a\\n\\nb"}\n\n').events).toEqual([
        { kind: 'text', text: 'a\n\nb' },
      ]);
    });
  });

  // docs/SPEC.md §28.3: by the id of the answer's first event, quietly.
  it('stops an answer quietly', () => {
    void firstValueFrom(api.stop(ANSWER_ID), { defaultValue: undefined });

    const request = http.expectOne(`/api/chat/answers/${ANSWER_ID}/stop`);
    expect(request.request.method).toBe('POST');
    expect(request.request.context.get(QUIET)).toBe(true);
    request.flush(null, { status: 204, statusText: 'No Content' });
  });

  it('reads the conversations 20 at a time, the first page quietly', () => {
    void firstValueFrom(api.conversations(1));
    const first = http.expectOne((sent) => sent.url === '/api/chat/conversations');
    expect(first.request.method).toBe('GET');
    expect(first.request.params.toString()).toBe('page=1&pageSize=20');
    expect(first.request.context.get(QUIET)).toBe(true);
    first.flush({ items: [], page: 1, pageSize: 20, totalCount: 40 });

    void firstValueFrom(api.conversations(2));
    const more = http.expectOne((sent) => sent.url === '/api/chat/conversations');
    expect(more.request.params.toString()).toBe('page=2&pageSize=20');
    expect(more.request.context.get(QUIET)).toBe(false);
    more.flush({ items: [], page: 2, pageSize: 20, totalCount: 40 });
  });

  it('reads a conversation quietly', async () => {
    const reading = firstValueFrom(api.conversation(CONVERSATION_ID));

    const request = http.expectOne(`/api/chat/conversations/${CONVERSATION_ID}`);
    expect(request.request.method).toBe('GET');
    expect(request.request.context.get(QUIET)).toBe(true);
    request.flush(aConversation());

    expect((await reading).title).toBe('Raportul lunar pentru client');
  });

  it('deletes a conversation, showing itself only one no longer there', () => {
    void firstValueFrom(api.deleteConversation(CONVERSATION_ID));

    const request = http.expectOne(`/api/chat/conversations/${CONVERSATION_ID}`);
    expect(request.request.method).toBe('DELETE');
    expect(request.request.context.get(QUIET)).toBe(false);
    expect(request.request.context.get(HANDLED_CODES)).toEqual(['Chat.ConversationNotFound']);
    request.flush(null, { status: 204, statusText: 'No Content' });
  });

  // docs/SPEC.md §24.7: the API's own period, by month unless asked by day.
  it('reads the costs by month without a parameter, and by day with one', () => {
    void firstValueFrom(api.costs('Month'));
    const byMonth = http.expectOne((sent) => sent.url === '/api/chat/costs');
    expect(byMonth.request.params.keys()).toEqual([]);
    expect(byMonth.request.context.get(QUIET)).toBe(true);
    byMonth.flush(someCosts());

    void firstValueFrom(api.costs('Day'));
    const byDay = http.expectOne((sent) => sent.url === '/api/chat/costs');
    expect(byDay.request.params.toString()).toBe('by=day');
    byDay.flush(someCosts({ by: 'Day' }));
  });
});
