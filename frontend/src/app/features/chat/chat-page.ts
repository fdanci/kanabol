import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  afterNextRender,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButton, MatIconButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { MatMenu, MatMenuContent, MatMenuItem, MatMenuTrigger } from '@angular/material/menu';
import { MatTooltip } from '@angular/material/tooltip';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { RelativeTimePipe, fullDate } from '../../shared/pipes/relative-time-pipe';
import { Banner } from '../../shared/ui/banner';
import { Chip } from '../../shared/ui/chip';
import { Confirmation } from '../../shared/ui/confirm-dialog';
import { EmptyState } from '../../shared/ui/empty-state';
import { Markdown } from '../../shared/ui/markdown';
import { Crumb, PageHeader } from '../../shared/ui/page-header';
import { Skeleton } from '../../shared/ui/skeleton';
import { Snackbar } from '../../shared/ui/snackbar';
import { ChatAnswer } from './chat-answer';
import { modelName } from './chat-details';
import { ChatStore } from './chat-store';
import { ChatConversationSummaryDto } from './models';

/** The API's limit on a question (docs/SPEC.md §20.1), and where the counter starts. */
export const QUESTION_MAX = 1000;
const COUNTER_FROM = 900;

/** The field grows from 2 rows to 8, then scrolls: 20px a row, its padding and its border. */
const FIELD_MAX_HEIGHT = 8 * 20 + 12 + 2;

/** What the page says under a question whose connection broke after its first text (docs/UI_UX_SPEC.md §7.10). */
const LOST = () =>
  $localize`S-a pierdut legătura cu serverul. Răspunsul se termină acolo și apare în conversație: reîncarcă pagina peste puțin.`;

/**
 * "Chat" (docs/UI_UX_SPEC.md §7.10, docs/SPEC.md §24), for chat.use: /chat is a new conversation and /chat/:id
 * a saved one, one route, so the page stays from one to the other. It reads the chat's status on entry; a chat
 * that is off or past its monthly limit has its banner and takes no question. A question shows in its bubble at
 * once, with "Caută în task-uri…" until its first text, then the answer grows under it as the model writes it,
 * and "Oprește" stands where "Trimite" was until the end (group 35, docs/SPEC.md §28); if it fails, it goes back
 * into the field. With chat.choose_model, a new conversation's model is chosen before its first question, and a
 * started one shows its own (group 33, docs/SPEC.md §25.5).
 */
@Component({
  selector: 'kb-chat-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    Banner,
    ChatAnswer,
    Chip,
    EmptyState,
    Markdown,
    MatButton,
    MatIcon,
    MatIconButton,
    MatMenu,
    MatMenuContent,
    MatMenuItem,
    MatMenuTrigger,
    MatTooltip,
    NgTemplateOutlet,
    PageHeader,
    RelativeTimePipe,
    RouterLink,
    Skeleton,
  ],
  providers: [ChatStore],
  templateUrl: './chat-page.html',
  styleUrl: './chat-page.scss',
})
export class ChatPage {
  protected readonly store = inject(ChatStore);
  private readonly router = inject(Router);
  private readonly snackbar = inject(Snackbar);
  private readonly confirmation = inject(Confirmation);
  private readonly injector = inject(Injector);

  private readonly field = viewChild<ElementRef<HTMLTextAreaElement>>('field');
  private readonly scroller = viewChild<ElementRef<HTMLElement>>('scroller');
  private readonly room = viewChild<ElementRef<HTMLElement>>('room');

  protected readonly heading = $localize`Chat`;
  protected readonly crumbs: Crumb[] = [
    { label: $localize`Acasă`, link: '/' },
    { label: $localize`Chat` },
  ];
  protected readonly startTitle = $localize`Întreabă despre task-uri`;
  protected readonly notFoundTitle = $localize`Conversația nu există`;
  protected readonly loadFailed = $localize`Nu am putut încărca conversația.`;
  protected readonly fullDate = fullDate;
  protected readonly modelName = modelName;
  protected readonly max = QUESTION_MAX;
  protected readonly modelHint = $localize`Modelul se alege înainte de prima întrebare.`;
  protected readonly lostNote = LOST();

  /** The address's conversation id, null on /chat. */
  private routeId: string | null = null;

  protected readonly draft = signal('');
  protected readonly fieldError = signal<string | null>(null);
  /** What the live region says: the wait, then the answer's coming (docs/UI_UX_SPEC.md §7.10). */
  protected readonly announcement = signal('');

  protected readonly asking = computed(() => this.store.pending() !== null);
  protected readonly fieldOff = computed(() => this.store.blocked() || this.asking());
  protected readonly counted = computed(() => this.draft().length >= COUNTER_FROM);
  protected readonly canSend = computed(
    () =>
      this.draft().trim().length > 0 &&
      !this.fieldOff() &&
      (this.store.state() === 'new' || this.store.state() === 'ready'),
  );
  /** The selector, with chat.choose_model, on /chat before the first answer, while the status lists models. */
  protected readonly choosingModel = computed(
    () =>
      this.store.canChooseModel() &&
      this.store.state() === 'new' &&
      this.store.conversationId() === null &&
      this.store.model() !== null,
  );
  protected readonly modelLabel = computed(() => {
    const model = this.store.model();
    return model ? $localize`Modelul de chat: ${modelName(model)}:model:` : '';
  });
  /** Once the conversation has its model, the person who could choose it reads it instead. */
  protected readonly modelNote = computed(() => {
    const model = this.store.conversationModel();
    return this.store.canChooseModel() && !this.choosingModel() && model !== null
      ? $localize`Model: ${modelName(model)}:model:`
      : null;
  });
  protected readonly describedBy = computed(() =>
    this.fieldError() === null ? 'kb-chat-hints' : 'kb-chat-question-error kb-chat-hints',
  );

  constructor() {
    void this.store.readStatus();
    void this.store.readConversations();
    inject(ActivatedRoute)
      .paramMap.pipe(takeUntilDestroyed(inject(DestroyRef)))
      .subscribe((params) => {
        this.opened(params.get('id'));
      });
  }

  /** "1 întrebare", "3 întrebări", "20 de întrebări": Romanian puts "de" from 20 on, except after 1–19 of a hundred. */
  protected questionCount(count: number): string {
    if (count === 1) {
      return $localize`1 întrebare`;
    }
    const rest = count % 100;
    return count >= 20 && (rest === 0 || rest >= 20)
      ? $localize`${String(count)}:count: de întrebări`
      : $localize`${String(count)}:count: întrebări`;
  }

  protected actionsLabel(summary: ChatConversationSummaryDto): string {
    return $localize`Acțiuni pentru ${summary.title}:title:`;
  }

  /** After its confirmation, since it is for good (docs/SPEC.md §24.6); the open one leaves the page on /chat. */
  protected async remove(summary: ChatConversationSummaryDto): Promise<void> {
    const sure = await this.confirmation.ask({
      title: $localize`Ștergi conversația «${summary.title}:title:»?`,
      message: $localize`Întrebările și răspunsurile ei se șterg definitiv.`,
      confirmLabel: $localize`Șterge`,
      icon: 'delete',
      destructive: true,
    });
    if (!sure) {
      return;
    }
    const outcome = await this.store.deleteConversation(summary.id);
    if (outcome === 'deleted') {
      this.snackbar.show($localize`Conversația a fost ștearsă.`);
      if (summary.id === this.routeId) {
        void this.router.navigate(['/chat']);
      }
    }
  }

  protected typed(value: string): void {
    this.draft.set(value);
    this.fieldError.set(null);
    this.resize();
  }

  /** Enter sends and Shift+Enter makes a new line; an Enter that ends a composed character (IME) does neither. */
  protected enter(event: Event): void {
    const key = event as KeyboardEvent;
    if (key.shiftKey || key.isComposing) {
      return;
    }
    key.preventDefault();
    void this.send();
  }

  protected async send(): Promise<void> {
    if (!this.canSend()) {
      return;
    }
    const written = this.draft();
    this.fieldError.set(null);
    this.draft.set('');
    this.afterRender(() => {
      this.resize();
      this.clearRoom();
      this.scrollToEnd();
    });
    this.announcement.set($localize`Caută în task-uri…`);

    // The page keeps the answer's start in sight: it scrolls there once, at the first text, and the text then grows
    // under it without the page following (docs/UI_UX_SPEC.md §7.10). Nothing is said while it flows.
    const outcome = await this.store.ask(written.trim(), () => {
      this.afterRender(() => {
        this.scrollToFlowing();
      });
    });
    switch (outcome.kind) {
      case 'left':
        return;
      case 'answered':
        this.announcement.set(
          outcome.stopped ? $localize`Răspuns oprit.` : $localize`Răspuns primit.`,
        );
        if (this.routeId === null) {
          this.routeId = outcome.conversationId;
          void this.router.navigate(['/chat', outcome.conversationId], { replaceUrl: true });
        }
        this.afterRender(() => {
          if (!outcome.flowed) {
            this.scrollToLastAnswer();
          }
          this.focusField();
        });
        return;
      case 'lost':
        // The question stays in its bubble with its note, and the field stays empty: the server saves the answer.
        this.announcement.set(LOST());
        this.afterRender(() => {
          this.focusField();
        });
        return;
      default:
        this.announcement.set('');
        this.draft.set(written);
        if (outcome.kind === 'invalid') {
          this.fieldError.set(
            $localize`Întrebarea are caractere care nu se văd. Scoate-le și trimite din nou.`,
          );
        } else if (outcome.kind === 'modelGone') {
          this.fieldError.set($localize`Modelul ales nu mai e disponibil. Alege altul.`);
        } else if (outcome.kind === 'failed') {
          this.snackbar.error(outcome.message, outcome.correlationId);
        }
        this.afterRender(() => {
          this.resize();
          this.clearRoom();
          this.focusField();
        });
    }
  }

  /**
   * "Oprește", from the moment of sending. The second click of a double click on "Trimite" lands on it, and is
   * no stop.
   */
  protected stop(event: MouseEvent): void {
    if (event.detail > 1) {
      return;
    }
    this.store.stop();
  }

  /**
   * Another conversation from the address. The field empties, as on "Conversație nouă" (docs/SPEC.md §24.6),
   * except after a conversation not found, whose question was kept for the person to send elsewhere.
   */
  private opened(id: string | null): void {
    const changed = id !== this.routeId;
    const kept = this.store.state() === 'notFound';
    this.routeId = id;
    if (!changed && id !== null) {
      return;
    }
    this.store.open(id);
    if (!kept) {
      this.draft.set('');
    }
    this.fieldError.set(null);
    this.announcement.set('');
    this.afterRender(() => {
      this.resize();
      this.clearRoom();
    });
  }

  private resize(): void {
    const field = this.field()?.nativeElement;
    if (!field) {
      return;
    }
    field.style.height = 'auto';
    field.style.height = `${String(Math.min(field.scrollHeight + 2, FIELD_MAX_HEIGHT))}px`;
  }

  /** The question just sent, with its wait, in sight. */
  private scrollToEnd(): void {
    const scroller = this.scroller()?.nativeElement;
    if (scroller) {
      scroller.scrollTop = scroller.scrollHeight;
    }
  }

  /**
   * At the first text, its question at the top, with the answer's start under it, and room below for the text to
   * grow into (docs/UI_UX_SPEC.md §7.10). Without the room, a conversation that ends with the answer's first line
   * can't scroll that far, and the text grows out of sight. The room stays until the next question, so the whole
   * answer replacing the flowing one at its end doesn't move the page.
   */
  private scrollToFlowing(): void {
    const scroller = this.scroller()?.nativeElement;
    const room = this.room()?.nativeElement;
    const exchanges = scroller?.querySelectorAll<HTMLElement>('.exchange');
    const exchange = exchanges?.[exchanges.length - 1];
    if (!scroller || !room || !exchange) {
      return;
    }
    room.style.height = '0';
    const top =
      scroller.scrollTop +
      exchange.getBoundingClientRect().top -
      scroller.getBoundingClientRect().top -
      16;
    const missing = top + scroller.clientHeight - scroller.scrollHeight;
    room.style.height = `${String(Math.max(0, missing))}px`;
    scroller.scrollTop = top;
  }

  private clearRoom(): void {
    const room = this.room()?.nativeElement;
    if (room) {
      room.style.height = '0';
    }
  }

  /** The start of the answer, not its end (docs/UI_UX_SPEC.md §7.10). */
  private scrollToLastAnswer(): void {
    const scroller = this.scroller()?.nativeElement;
    const answers = scroller?.querySelectorAll<HTMLElement>('.answer');
    const answer = answers?.[answers.length - 1];
    if (scroller && answer) {
      scroller.scrollTop +=
        answer.getBoundingClientRect().top - scroller.getBoundingClientRect().top - 16;
    }
  }

  /** The field was off while waiting, which took the focus from it: it goes back, unless it went elsewhere. */
  private focusField(): void {
    const active = document.activeElement;
    if (active === null || active === document.body) {
      this.field()?.nativeElement.focus();
    }
  }

  private afterRender(done: () => void): void {
    afterNextRender(done, { injector: this.injector });
  }
}
