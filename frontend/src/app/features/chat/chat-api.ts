import { HttpContext, HttpErrorResponse, HttpEventType } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { EMPTY, Observable, catchError, defer, from, mergeMap, throwError } from 'rxjs';
import { ApiClient } from '../../core/api/api-client';
import { QUIET, handledHere } from '../../core/api/error-interceptor';
import { Page } from '../../shared/models/page';
import { ProblemDetails } from '../../shared/models/problem-details';
import {
  AskChatRequest,
  ChatAnswerDto,
  ChatAnswerEvent,
  ChatConversationDto,
  ChatConversationSummaryDto,
  ChatCostStep,
  ChatCostsDto,
  ChatStatusDto,
} from './models';

/** The list of conversations comes 20 at a time, the API's own page (docs/SPEC.md §24.6). */
export const CONVERSATIONS_PAGE_SIZE = 20;

function quiet(): HttpContext {
  return new HttpContext().set(QUIET, true);
}

/**
 * The whole events in a text of server-sent events (docs/SPEC.md §28.6), and what is left after the last one, which
 * waits for the rest. Each event is an `event:` line and a `data:` line of JSON, and ends with an empty line; one
 * the page doesn't know is skipped.
 */
export function serverSentEvents(text: string): { events: ChatAnswerEvent[]; rest: string } {
  const blocks = text.split('\n\n');
  const rest = blocks.pop() ?? '';
  const events: ChatAnswerEvent[] = [];
  for (const block of blocks) {
    let name = '';
    let data = '';
    for (const line of block.split('\n')) {
      if (line.startsWith('event: ')) {
        name = line.slice('event: '.length);
      } else if (line.startsWith('data: ')) {
        data = line.slice('data: '.length);
      }
    }
    const event = eventOf(name, data);
    if (event !== null) {
      events.push(event);
    }
  }
  return { events, rest };
}

function eventOf(name: string, data: string): ChatAnswerEvent | null {
  switch (name) {
    case 'started':
      return { kind: 'started', answerId: (JSON.parse(data) as { answerId: string }).answerId };
    case 'text':
      return { kind: 'text', text: (JSON.parse(data) as { text: string }).text };
    case 'reset':
      return { kind: 'reset' };
    case 'answer':
      return { kind: 'answer', answer: JSON.parse(data) as ChatAnswerDto };
    case 'error':
      return { kind: 'error', problem: JSON.parse(data) as ProblemDetails };
    default:
      return null;
  }
}

/** A refusal before the answer flows comes as text, the type asked for: its ProblemDetails, read as JSON. */
function withItsProblem(error: unknown): unknown {
  if (!(error instanceof HttpErrorResponse) || typeof error.error !== 'string') {
    return error;
  }
  try {
    return new HttpErrorResponse({
      error: JSON.parse(error.error) as unknown,
      headers: error.headers,
      status: error.status,
      url: error.url ?? undefined,
    });
  } catch {
    return error;
  }
}

/**
 * The only caller of the chat's API and of the costs' (docs/SPEC.md §24.1). The page shows the errors of a
 * question, of a conversation and of the reads itself, with their own texts (docs/UI_UX_SPEC.md §7.10), so those
 * requests are quiet, as is the list's first page. A page more leaves its errors to the snackbar, and a deletion
 * all but a conversation no longer there.
 */
@Injectable({ providedIn: 'root' })
export class ChatApi {
  private readonly api = inject(ApiClient);

  status(): Observable<ChatStatusDto> {
    return this.api.get<ChatStatusDto>('/chat/status', { context: quiet() });
  }

  /**
   * The answer as it flows (docs/SPEC.md §28.6), event by event, as each comes; nginx waits 5 minutes while none
   * does (§24.8). A question refused before the answer fails with its status, as a whole answer did.
   */
  ask(request: AskChatRequest): Observable<ChatAnswerEvent> {
    return defer(() => {
      let read = 0;
      let waiting = '';
      return this.api.stream('/chat/answers', request, { context: quiet() }).pipe(
        mergeMap((event) => {
          const text =
            event.type === HttpEventType.DownloadProgress
              ? event.partialText
              : event.type === HttpEventType.Response
                ? (event.body ?? '')
                : undefined;
          if (text === undefined || text.length <= read) {
            return EMPTY;
          }
          const { events, rest } = serverSentEvents(waiting + text.slice(read));
          read = text.length;
          waiting = rest;
          return from(events);
        }),
        catchError((error: unknown) => throwError(() => withItsProblem(error))),
      );
    });
  }

  /**
   * Stops the answer that flows, by the id its first event gave (docs/SPEC.md §28.3). Quiet: an answer that ended
   * meanwhile is 404, and a stop that fails leaves the answer to its end.
   */
  stop(answerId: string): Observable<null> {
    return this.api.post<null>(`/chat/answers/${answerId}/stop`, null, { context: quiet() });
  }

  /** The first page is quiet, since the list says itself it couldn't read; a page more leaves it to the snackbar. */
  conversations(page: number): Observable<Page<ChatConversationSummaryDto>> {
    return this.api.get<Page<ChatConversationSummaryDto>>('/chat/conversations', {
      params: { page, pageSize: CONVERSATIONS_PAGE_SIZE },
      context: page === 1 ? quiet() : undefined,
    });
  }

  conversation(id: string): Observable<ChatConversationDto> {
    return this.api.get<ChatConversationDto>(`/chat/conversations/${id}`, { context: quiet() });
  }

  deleteConversation(id: string): Observable<void> {
    return this.api.delete(`/chat/conversations/${id}`, {
      context: handledHere('Chat.ConversationNotFound'),
    });
  }

  /** The API's own period: the last 12 months, or this month by day. */
  costs(by: ChatCostStep): Observable<ChatCostsDto> {
    return this.api.get<ChatCostsDto>('/chat/costs', {
      params: by === 'Day' ? { by: 'day' } : {},
      context: quiet(),
    });
  }
}
