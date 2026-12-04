import { HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { correlationIdOf, errorMessage } from '../../core/api/error-interceptor';
import { problemIn } from '../../shared/models/problem-details';
import { ChatApi } from './chat-api';
import { AskChatRequest, ChatAnswerDto, ChatQuestionDto, ChatStatusDto } from './models';

/**
 * Whether a question can be asked now (docs/SPEC.md §24.2): unknown until the status is read, or when it
 * couldn't be, and then the question itself finds out.
 */
export type ChatAvailability = 'unknown' | 'open' | 'off' | 'limitReached';

/** The conversation of the address: a new one on /chat, a saved one on /chat/:id. */
export type ConversationState = 'new' | 'loading' | 'ready' | 'error' | 'notFound';

/** The question sent, shown in its bubble while its answer is awaited. */
export interface PendingQuestion {
  question: string;
  includeArchived: boolean;
  askedAt: string;
}

/**
 * How a question ended, for the page: answered; refused for a reason the page already shows, the banner (409),
 * the missing conversation (404) or the field's error (400); failed, with what the snackbar says; or left behind,
 * when the person opened another conversation while waiting.
 */
export type AskOutcome =
  | { kind: 'answered'; conversationId: string }
  | { kind: 'blocked' }
  | { kind: 'notFound' }
  | { kind: 'invalid' }
  | { kind: 'failed'; message: string; correlationId: string | null }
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
const REFUSED: Partial<Record<string, ChatStatusDto>> = {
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
  };
}

function isNotFound(error: unknown): boolean {
  return error instanceof HttpErrorResponse && error.status === 404;
}

/**
 * The chat page's state (docs/SPEC.md §24), provided by the page: it ends when the page does, so a new
 * visit starts again from nothing.
 */
@Injectable()
export class ChatStore {
  private readonly api = inject(ChatApi);
  /** Counts the conversations opened, so an answer or a read lands only on the one still open. */
  private opened = 0;

  private readonly status = signal<ChatStatusDto | null>(null);
  private readonly openId = signal<string | null>(null);
  private readonly openTitle = signal<string | null>(null);
  private readonly questionList = signal<ChatQuestionDto[]>([]);
  private readonly loadState = signal<ConversationState>('new');
  private readonly waiting = signal<PendingQuestion | null>(null);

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
  readonly questions = this.questionList.asReadonly();
  readonly state = this.loadState.asReadonly();
  readonly pending = this.waiting.asReadonly();

  /**
   * "Și arhivatele" (docs/SPEC.md §24.5): off at first, it stays as the person set it while on the page, from one
   * conversation to another, and goes in neither the address nor the browser's storage.
   */
  readonly includeArchived = signal(false);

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
    this.questionList.set([]);
    this.waiting.set(null);
    if (id === null) {
      this.loadState.set('new');
    } else if (!UUID.test(id)) {
      this.loadState.set('notFound');
    } else {
      void this.load(id, opened);
    }
  }

  /** "Reîncearcă", after a read that failed. */
  reload(): void {
    const id = this.openId();
    if (id !== null && UUID.test(id)) {
      void this.load(id, ++this.opened);
    }
  }

  /**
   * Sends the question in the open conversation, or in a new one on /chat; the answer comes whole. Whatever
   * fails, the API saved nothing (docs/SPEC.md §23.1), so the conversation gets nothing either.
   */
  async ask(question: string): Promise<AskOutcome> {
    const opened = this.opened;
    const pending: PendingQuestion = {
      question,
      includeArchived: this.includeArchived(),
      askedAt: new Date().toISOString(),
    };
    const id = this.openId();
    const request: AskChatRequest = { question, includeArchived: pending.includeArchived };
    if (id !== null) {
      request.conversationId = id;
    }
    this.waiting.set(pending);
    try {
      const answer = await firstValueFrom(this.api.ask(request));
      if (opened !== this.opened) {
        return { kind: 'left' };
      }
      this.waiting.set(null);
      this.openId.set(answer.conversationId);
      this.questionList.update((questions) => [...questions, saved(pending, answer)]);
      this.loadState.set('ready');
      return { kind: 'answered', conversationId: answer.conversationId };
    } catch (error) {
      if (opened !== this.opened) {
        return { kind: 'left' };
      }
      this.waiting.set(null);
      return this.failure(error);
    }
  }

  private async load(id: string, opened: number): Promise<void> {
    this.loadState.set('loading');
    try {
      const conversation = await firstValueFrom(this.api.conversation(id));
      if (opened === this.opened) {
        this.openTitle.set(conversation.title);
        this.questionList.set(conversation.questions);
        this.loadState.set('ready');
      }
    } catch (error) {
      if (opened === this.opened) {
        this.loadState.set(isNotFound(error) ? 'notFound' : 'error');
      }
    }
  }

  private failure(error: unknown): AskOutcome {
    if (!(error instanceof HttpErrorResponse) || error.status === 0 || error.status === 504) {
      return { kind: 'failed', message: TIMEOUT(), correlationId: null };
    }
    const code = problemIn(error)?.code ?? '';
    const refused = REFUSED[code];
    if (error.status === 409 && refused) {
      // The banner at once, then the status as the API reads it now.
      this.status.set(refused);
      void this.readStatus();
      return { kind: 'blocked' };
    }
    if (error.status === 404) {
      this.openTitle.set(null);
      this.questionList.set([]);
      this.loadState.set('notFound');
      return { kind: 'notFound' };
    }
    if (error.status === 400) {
      return { kind: 'invalid' };
    }
    const message = MODEL_FAILED[code]?.() ?? errorMessage(error);
    return { kind: 'failed', message, correlationId: correlationIdOf(error) };
  }
}
