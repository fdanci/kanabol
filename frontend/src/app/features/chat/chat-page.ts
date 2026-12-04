import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { MatButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { Banner } from '../../shared/ui/banner';
import { EmptyState } from '../../shared/ui/empty-state';
import { Crumb, PageHeader } from '../../shared/ui/page-header';
import { ChatStore } from './chat-store';

/**
 * "Chat" (docs/UI_UX_SPEC.md §7.10, docs/SPEC.md §24), for chat.use: /chat is a new conversation. It reads the
 * chat's status on entry, and a chat that is off or past its monthly limit has its banner.
 */
@Component({
  selector: 'kb-chat-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Banner, EmptyState, MatButton, MatIcon, PageHeader, RouterLink],
  providers: [ChatStore],
  templateUrl: './chat-page.html',
  styleUrl: './chat-page.scss',
})
export class ChatPage {
  protected readonly store = inject(ChatStore);

  protected readonly heading = $localize`Chat`;
  protected readonly crumbs: Crumb[] = [
    { label: $localize`Acasă`, link: '/' },
    { label: $localize`Chat` },
  ];
  protected readonly startTitle = $localize`Întreabă despre task-uri`;

  constructor() {
    void this.store.readStatus();
  }
}
