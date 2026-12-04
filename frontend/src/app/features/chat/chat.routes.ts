import { Routes, UrlMatchResult, UrlSegment } from '@angular/router';
import { ChatCostsPage } from './chat-costs-page';
import { ChatPage } from './chat-page';

/**
 * /chat and /chat/:id as one route, so the page stays when a new conversation gets its address after its first
 * answer, and from one conversation to another (docs/SPEC.md §24.3, §24.5).
 */
export function conversationMatcher(segments: UrlSegment[]): UrlMatchResult | null {
  if (segments.length === 0) {
    return { consumed: [] };
  }
  if (segments.length === 1) {
    return { consumed: segments, posParams: { id: segments[0] } };
  }
  return null;
}

/** /chat and /chat/:id, for chat.use (docs/SPEC.md §24.1): app.routes.ts holds the permission. */
export const CHAT_ROUTES: Routes = [{ matcher: conversationMatcher, component: ChatPage }];

/** /chat/costs, for chat.costs (docs/SPEC.md §24.7), before /chat in app.routes.ts, so "costs" isn't an id. */
export const CHAT_COSTS_ROUTES: Routes = [{ path: '', component: ChatCostsPage }];
