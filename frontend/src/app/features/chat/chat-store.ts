import { HttpErrorResponse } from '@angular/common/http';
import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';
import { Subscription, firstValueFrom } from 'rxjs';
import { correlationIdOf, errorMessage } from '../../core/api/error-interceptor';
import { AuthStore } from '../../core/auth/auth-store';
import { PERMISSIONS } from '../../core/auth/permissions';
import { ProblemDetails, problemIn } from '../../shared/models/problem-details';
import { ChatApi } from './chat-api';
import {
  AskChatRequest,
  ChatAnswerDto,
  ChatConversationSummaryDto,
  ChatModelDto,
  ChatQuestionDto,
  ChatStatusDto,
} from './models';

/**
 * Whether a question can be asked now (docs/SPEC.md §24.2): unknown until the status is read, or when it
 * couldn't be, and then the question itself finds out.
 */
export type ChatAvailability = 'unknown' | 'open' | 'off' | 'limitReached';

/** The conversation of the address: a new one on /chat, a saved one on /chat/:id. */
export type ConversationState = 'new' | 'loading' | 'ready' | 'error' | 'notFound';

/** The list of conversations, on the left. */
export type ListState = 'loading' | 'ready' | 'error';

/** How a deletion ended: gone, gone already (404), or failed, which the snackbar says. */
export type DeleteOutcome = 'deleted' | 'notFound' | 'failed';

/** The question sent, shown in its bubble while its answer is awaited. */
export interface PendingQuestion {
  question: string;
  includeArchived: boolean;
  askedAt: string;
}

/**
 * How a question ended, for the page: answered, stopped among them, and whether its text flowed; refused for a
 * reason the page already shows, the banner (409), the missing conversation (404) or the field's error (400), the
 * model chosen no longer there among them; failed, with what the snackbar says; lost, when the connection broke
 * after the first text and the server goes on without the page (docs/SPEC.md §28.5); or left behind, when the
 * person opened another conversation while waiting.
 */
export type AskOutcome =
  | { kind: 'answered'; conversationId: string; stopped: boolean; flowed: boolean }
  | { kind: 'blocked' }
  | { kind: 'notFound' }
  | { kind: 'invalid' }
  | { kind: 'modelGone' }
  | { kind: 'failed'; message: string; correlationId: string | null }
  | { kind: 'lost' }
  | { kind: 'left' };

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

const TIMEOUT = () =>
  $localize`N-am primit răspunsul la timp. Întrebarea e tot în câmp: încearcă din nou.`;

/** The model's failures (docs/SPEC.md §20.6), each with its text (docs/UI_UX_SPEC.md §7.10). */
const MODEL_FAILED: Partial<Record<string, () => string>> = {
  'Chat.ModelFailed': () =>
    $localize`Chat-ul n-a răspuns. Întrebarea e tot în câmp: încearcă din nou peste câteva momente.`,
  'Search.ModelFailed': () =>
    $localize`Căutarea n-a răspuns. Întrebarea e tot în câmp: încearcă din nou peste câteva momente.`,
};

/** The status a 409 to a question says, until the status is read again. */
const REFUSED: Partial<Record<string, Pick<ChatStatusDto, 'enabled' | 'monthlyLimitReached'>>> = {
  'Chat.TurnedOff': { enabled: false, monthlyLimitReached: false },
  'Chat.MonthlyLimitReached': { enabled: true, monthlyLimitReached: true },
};

/** The answer as a saved question, as the conversation will read it next time. */
function saved(pending: PendingQuestion, answer: ChatAnswerDto): ChatQuestionDto {
  return {
    id: '',
    question: pending.question,
    includeArchived: pending.includeArchived,
    text: answer.text,
    outcome: answer.outcome,
    sources: answer.sources,
    searches: answer.searches,
    figures: answer.figures,
    tokens: answer.tokens,
    askedAt: pending.askedAt,
    model: answer.model,
  };
}

function isNotFound(error: unknown): boolean {
  return error instanceof HttpErrorResponse && error.status === 404;
}

/** The failure an answer ended with, as the status it would have had without flowing (docs/SPEC.md §28.6). */
function failureIn(problem: ProblemDetails): HttpErrorResponse {
  return new HttpErrorResponse({ status: problem.status ?? 503, error: problem });
}

/** A connection that broke, or a stream that closed before its end: the server finishes the answer by itself. */
function isLost(error: unknown): boolean {
  return error === null || (error instanceof HttpErrorResponse && error.status === 0);
}

/**
 * The chat page's state (docs/SPEC.md §24), provided by the page: it ends when the page does, so a new
 * visit starts again from nothing.
 */
@Injectable()
export class ChatStore {
  private readonly api = inject(ChatApi);
  private readonly auth = inject(AuthStore);
  /** Counts the conversations opened, so an answer or a read lands only on the one still open. */
  private opened = 0;
  /** Counts the reads of the list's first page, so a page more lands only on the list it continues. */
  private listRead = 0;
  /** The answer that flows, by the id its first event gave, for "Oprește"; null before it. */
  private answerId: string | null = null;
  /** The answers being read, this conversation's and those of conversations left, which still end. */
  private readonly streams = new Set<Subscription>();

  private readonly status = signal<ChatStatusDto | null>(null);
  private readonly openId = signal<string | null>(null);
  private readonly openTitle = signal<string | null>(null);
  private readonly openModel = signal<ChatModelDto | null>(null);
  /** The model the person picked in the selector, while on the page; null for the default. */
  private readonly chosenModel = signal<string | null>(null);
  private readonly questionList = signal<ChatQuestionDto[]>([]);
  private readonly loadState = signal<ConversationState>('new');
  private readonly waiting = signal<PendingQuestion | null>(null);
  private readonly flowingText = signal('');
  private readonly stopAsked = signal(false);
  private readonly lostQuestions = signal<PendingQuestion[]>([]);
  private readonly summaries = signal<ChatConversationSummaryDto[]>([]);
  private readonly summariesTotal = signal(0);
  private readonly pagesRead = signal(0);
  private readonly listLoad = signal<ListState>('loading');
  private readonly readingMore = signal(false);

  readonly availability = computed<ChatAvailability>(() => {
    const status = this.status();
    if (status === null) {
      return 'unknown';
    }
    if (!status.enabled) {
      return 'off';
    }
    return status.monthlyLimitReached ? 'limitReached' : 'open';
  });
  /** A chat off or past its limit takes no question; the conversations still read. */
  readonly blocked = computed(
    () => this.availability() === 'off' || this.availability() === 'limitReached',
  );

  readonly conversationId = this.openId.asReadonly();
  readonly title = this.openTitle.asReadonly();
  /** The open conversation's model, which it keeps (docs/SPEC.md §25.4); none on /chat and before group 33. */
  readonly conversationModel = this.openModel.asReadonly();
  readonly questions = this.questionList.asReadonly();
  readonly state = this.loadState.asReadonly();
  readonly pending = this.waiting.asReadonly();
  /** The waiting question's text so far, as it flows (docs/SPEC.md §28); empty before the first piece. */
  readonly flowing = this.flowingText.asReadonly();
  /** "Oprește" was pressed, and the answer ends with what came. */
  readonly stopping = this.stopAsked.asReadonly();
  /** The questions whose connection broke after their first text, until the conversation is read again. */
  readonly lost = this.lostQuestions.asReadonly();

  readonly conversations = this.summaries.asReadonly();
  readonly listState = this.listLoad.asReadonly();
  readonly loadingMore = this.readingMore.asReadonly();
  readonly hasMore = computed(() => this.summaries().length < this.summariesTotal());

  /**
   * "Și arhivatele" (docs/SPEC.md §24.5): off at first, it stays as the person set it while on the page, from one
   * conversation to another, and goes in neither the address nor the browser's storage.
   */
  readonly includeArchived = signal(false);

  /** chat.choose_model, from the token: without it, the page neither shows the selector nor sends a model. */
  readonly canChooseModel = computed(() => this.auth.has(PERMISSIONS.chatChooseModel));
  /** The models a new conversation can take, from the status, in the server's order; none with the chat off. */
  readonly models = computed(() => this.status()?.models ?? []);
  readonly defaultModel = computed(() => this.status()?.defaultModel ?? null);
  /** Whether the search reads the tasks' files too (docs/SPEC.md §26.6), for a new conversation's text. */
  readonly filesInSearch = computed(() => this.status()?.filesInSearch ?? false);
  /**
   * The selector's model (docs/SPEC.md §25.5): the default at first, then the one the person picked, kept from one
   * new conversation to another while on the page, in neither the address nor the browser's storage. A pick no
   * longer in the list, read again after a 400, gives way to the default.
   */
  readonly model = computed<ChatModelDto | null>(() => {
    const models = this.models();
    return (
      models.find((model) => model.id === this.chosenModel()) ??
      models.find((model) => model.id === this.defaultModel()) ??
      models.at(0) ??
      null
    );
  });

  constructor() {
    // Leaving the page doesn't stop an answer (docs/SPEC.md §28.4): its request ends, and the server finishes it.
    inject(DestroyRef).onDestroy(() => {
      for (const stream of this.streams) {
        stream.unsubscribe();
      }
    });
  }

  chooseModel(id: string): void {
    this.chosenModel.set(id);
  }

  /** Read on entry. Not listened to: it changes only when the API restarts or the month reaches the limit. */
  async readStatus(): Promise<void> {
    try {
      this.status.set(await firstValueFrom(this.api.status()));
    } catch {
      // Unknown: the field stays on, and a question that can't be asked gets its 409.
    }
  }

  /**
   * The conversation of the address, none on /chat. The one a first answer just gave its address to is
   * already here; an id that isn't a uuid is not found without asking the API (docs/SPEC.md §24.6).
   */
  open(id: string | null): void {
    if (id !== null && id === this.openId()) {
      return;
    }
    const opened = ++this.opened;
    this.openId.set(id);
    this.openTitle.set(null);
    this.openModel.set(null);
    this.questionList.set([]);
    this.waiting.set(null);
    this.flowingText.set('');
    this.stopAsked.set(false);
    this.answerId = null;
    this.lostQuestions.set([]);
    if (id === null) {
      this.loadState.set('new');
    } else if (!UUID.test(id)) {
      this.loadState.set('notFound');
    } else {
      void this.load(id, opened);
    }
  }

  /**
   * The list's first page, in the API's order, the latest question first (docs/SPEC.md §24.6): on entry, after
   * each answer, whose conversation moves to the top, and after a deletion. A list already shown stays while it is
   * read again, and stays if that read fails.
   */
  async readConversations(): Promise<void> {
    const read = ++this.listRead;
    if (this.listLoad() !== 'ready') {
      this.listLoad.set('loading');
    }
    this.readingMore.set(false);
    try {
      const page = await firstValueFrom(this.api.conversations(1));
      if (read === this.listRead) {
        this.summaries.set(page.items);
        this.summariesTotal.set(page.totalCount);
        this.pagesRead.set(1);
        this.listLoad.set('ready');
        this.titleFrom(page.items);
      }
    } catch {
      if (read === this.listRead && this.listLoad() !== 'ready') {
        this.listLoad.set('error');
      }
    }
  }

  /** "Încarcă mai multe": the next 20, without those the list already has, if some moved meanwhile. */
  async loadMore(): Promise<void> {
    if (this.readingMore() || !this.hasMore()) {
      return;
    }
    const read = this.listRead;
    this.readingMore.set(true);
    try {
      const page = await firstValueFrom(this.api.conversations(this.pagesRead() + 1));
      if (read === this.listRead) {
        const shown = new Set(this.summaries().map((summary) => summary.id));
        this.summaries.update((list) => [
          ...list,
          ...page.items.filter((summary) => !shown.has(summary.id)),
        ]);
        this.summariesTotal.set(page.totalCount);
        this.pagesRead.update((pages) => pages + 1);
      }
    } catch {
      // errorInterceptor has said why.
    } finally {
      if (read === this.listRead) {
        this.readingMore.set(false);
      }
    }
  }

  /**
   * Deletes a conversation for good, with its questions (docs/SPEC.md §23.1), then reads the list again. One
   * already gone is gone the same, and when it is the open one, the page shows it as not found.
   */
  async deleteConversation(id: string): Promise<DeleteOutcome> {
    let outcome: DeleteOutcome = 'deleted';
    try {
      await firstValueFrom(this.api.deleteConversation(id), { defaultValue: undefined });
    } catch (error) {
      if (!isNotFound(error)) {
        return 'failed';
      }
      outcome = 'notFound';
      if (id === this.openId()) {
        this.notFound();
      }
    }
    void this.readConversations();
    return outcome;
  }

  /** "Reîncearcă", after a read that failed. */
  reload(): void {
    const id = this.openId();
    if (id !== null && UUID.test(id)) {
      void this.load(id, ++this.opened);
    }
  }

  /**
   * Sends the question in the open conversation, or in a new one on /chat. Its text flows into `flowing` as the
   * model writes it, and goes again on a reset (docs/SPEC.md §28.6); `firstText` is told of its first piece. At
   * the end, the whole answer joins the conversation. Whatever fails, the API saved nothing (§28.5), so the
   * conversation gets nothing either; but a connection lost after the first text leaves the answer to the server,
   * which saves it, so the question stays in its bubble (§28.4).
   */
  async ask(question: string, firstText?: () => void): Promise<AskOutcome> {
    const opened = this.opened;
    const pending: PendingQuestion = {
      question,
      includeArchived: this.includeArchived(),
      askedAt: new Date().toISOString(),
    };
    const id = this.openId();
    const request: AskChatRequest = { question, includeArchived: pending.includeArchived };
    const model = this.model();
    if (id !== null) {
      request.conversationId = id;
    } else if (this.canChooseModel() && model !== null) {
      // Only a new conversation takes a model; a started one keeps its own (docs/SPEC.md §25.4).
      request.model = model.id;
    }
    this.waiting.set(pending);
    this.flowingText.set('');
    this.stopAsked.set(false);
    this.answerId = null;

    // Events of a conversation left change nothing on the page; its answer still ends, and the list says so.
    const here = (): boolean => opened === this.opened;
    let answer: ChatAnswerDto | null = null;
    let failed: HttpErrorResponse | null = null;
    let wrote = false;
    return new Promise<AskOutcome>((resolve) => {
      const stream = new Subscription();
      this.streams.add(stream);
      const end = (error: unknown): void => {
        this.streams.delete(stream);
        resolve(this.ended(pending, here(), answer, failed ?? error, wrote));
      };
      stream.add(
        this.api.ask(request).subscribe({
          next: (event) => {
            switch (event.kind) {
              case 'started':
                if (here()) {
                  this.answerId = event.answerId;
                  if (this.stopAsked()) {
                    this.sendStop(event.answerId);
                  }
                }
                break;
              case 'text':
                if (here()) {
                  this.flowingText.update((text) => text + event.text);
                  if (!wrote) {
                    firstText?.();
                  }
                }
                wrote = true;
                break;
              case 'reset':
                if (here()) {
                  this.flowingText.set('');
                }
                break;
              case 'answer':
                answer = event.answer;
                break;
              case 'error':
                failed = failureIn(event.problem);
                break;
            }
          },
          error: (error: unknown) => {
            end(error);
          },
          complete: () => {
            end(null);
          },
        }),
      );
    });
  }

  /**
   * "Oprește" (docs/SPEC.md §28.3): the answer ends with what came, and is saved. Before its first event, the stop
   * goes as soon as the answer has its id. A stop that fails, or comes after the end (404), leaves it to its end.
   */
  stop(): void {
    if (this.waiting() === null || this.stopAsked()) {
      return;
    }
    this.stopAsked.set(true);
    if (this.answerId !== null) {
      this.sendStop(this.answerId);
    }
  }

  private sendStop(answerId: string): void {
    this.api.stop(answerId).subscribe({
      error: () => {
        // Ended meanwhile, or the network: the answer comes as it ends.
      },
    });
  }

  private ended(
    pending: PendingQuestion,
    here: boolean,
    answer: ChatAnswerDto | null,
    error: unknown,
    wrote: boolean,
  ): AskOutcome {
    if (!here) {
      if (answer !== null) {
        // Saved in the conversation left: it moves to the top of the list.
        void this.readConversations();
      }
      return { kind: 'left' };
    }
    this.waiting.set(null);
    this.flowingText.set('');
    this.stopAsked.set(false);
    this.answerId = null;
    if (answer !== null) {
      const { conversationId } = answer;
      this.openId.set(conversationId);
      this.openModel.set(answer.model);
      this.questionList.update((questions) => [...questions, saved(pending, answer)]);
      this.loadState.set('ready');
      void this.readConversations();
      return {
        kind: 'answered',
        conversationId,
        stopped: answer.outcome === 'Stopped',
        flowed: wrote,
      };
    }
    if (wrote && isLost(error)) {
      this.lostQuestions.update((questions) => [...questions, pending]);
      return { kind: 'lost' };
    }
    // A stream that closed before its first text is a wait that ended without an answer, as a 504 is.
    return this.failure(error ?? new HttpErrorResponse({ status: 0 }));
  }

  private async load(id: string, opened: number): Promise<void> {
    this.loadState.set('loading');
    try {
      const conversation = await firstValueFrom(this.api.conversation(id));
      if (opened === this.opened) {
        this.openTitle.set(conversation.title);
        this.openModel.set(conversation.model ?? null);
        this.questionList.set(conversation.questions);
        this.loadState.set('ready');
      }
    } catch (error) {
      if (opened === this.opened) {
        this.loadState.set(isNotFound(error) ? 'notFound' : 'error');
      }
    }
  }

  private notFound(): void {
    this.openTitle.set(null);
    this.questionList.set([]);
    this.loadState.set('notFound');
  }

  /** A conversation a first answer just started has its title, which the API gave it, once the list is read. */
  private titleFrom(summaries: ChatConversationSummaryDto[]): void {
    const id = this.openId();
    if (id === null || this.openTitle() !== null || this.loadState() !== 'ready') {
      return;
    }
    const found = summaries.find((summary) => summary.id === id);
    if (found) {
      this.openTitle.set(found.title);
    }
  }

  private failure(error: unknown): AskOutcome {
    if (!(error instanceof HttpErrorResponse) || error.status === 0 || error.status === 504) {
      return { kind: 'failed', message: TIMEOUT(), correlationId: null };
    }
    const problem = problemIn(error);
    const code = problem?.code ?? '';
    const refused = REFUSED[code];
    if (error.status === 409 && refused) {
      // The banner at once, then the status as the API reads it now.
      this.status.update((status) => ({
        models: [],
        defaultModel: null,
        filesInSearch: false,
        ...status,
        ...refused,
      }));
      void this.readStatus();
      return { kind: 'blocked' };
    }
    if (error.status === 404) {
      this.notFound();
      return { kind: 'notFound' };
    }
    if (error.status === 400 && problem?.errors?.['model'] !== undefined) {
      // The model chosen left the server's list: the list as it is now, and the selector on the default.
      void this.readStatus();
      return { kind: 'modelGone' };
    }
    if (error.status === 400) {
      return { kind: 'invalid' };
    }
    const message = MODEL_FAILED[code]?.() ?? errorMessage(error);
    return { kind: 'failed', message, correlationId: correlationIdOf(error) };
  }
}
