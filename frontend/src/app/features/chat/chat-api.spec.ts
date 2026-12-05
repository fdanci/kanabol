import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { HANDLED_CODES, QUIET } from '../../core/api/error-interceptor';
import { ChatApi } from './chat-api';
import { CONVERSATION_ID, aConversation, anAnswer, someCosts } from './chat-testing';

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
  it('sends the question with its choice and its conversation, and shows its errors itself', async () => {
    const asking = firstValueFrom(
      api.ask({
        question: 'Ce e cu raportul?',
        includeArchived: true,
        conversationId: CONVERSATION_ID,
      }),
    );

    const request = http.expectOne('/api/chat/answers');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({
      question: 'Ce e cu raportul?',
      includeArchived: true,
      conversationId: CONVERSATION_ID,
    });
    expect(request.request.context.get(QUIET)).toBe(true);
    request.flush(anAnswer());

    expect((await asking).conversationId).toBe(CONVERSATION_ID);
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
