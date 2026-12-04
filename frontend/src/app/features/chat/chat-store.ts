import { Injectable, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { ChatApi } from './chat-api';
import { ChatStatusDto } from './models';

/**
 * Whether a question can be asked now (docs/SPEC.md §24.2): unknown until the status is read, or when it
 * couldn't be, and then the question itself finds out.
 */
export type ChatAvailability = 'unknown' | 'open' | 'off' | 'limitReached';

/**
 * The chat page's state (docs/SPEC.md §24), provided by the page: it ends when the page does, so a new
 * visit starts again from nothing.
 */
@Injectable()
export class ChatStore {
  private readonly api = inject(ChatApi);

  private readonly status = signal<ChatStatusDto | null>(null);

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

  /** Read on entry. Not listened to: it changes only when the API restarts or the month reaches the limit. */
  async readStatus(): Promise<void> {
    try {
      this.status.set(await firstValueFrom(this.api.status()));
    } catch {
      // Unknown: the field stays on, and a question that can't be asked gets its 409.
    }
  }
}
