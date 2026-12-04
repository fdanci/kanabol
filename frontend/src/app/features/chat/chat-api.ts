import { HttpContext } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiClient } from '../../core/api/api-client';
import { QUIET, handledHere } from '../../core/api/error-interceptor';
import { Page } from '../../shared/models/page';
import {
  AskChatRequest,
  ChatAnswerDto,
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

  /** The whole answer, after every round of the model: nginx waits 5 minutes for it (§24.8). */
  ask(request: AskChatRequest): Observable<ChatAnswerDto> {
    return this.api.post<ChatAnswerDto>('/chat/answers', request, { context: quiet() });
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
