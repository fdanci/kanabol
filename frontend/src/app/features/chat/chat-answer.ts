import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { MatTooltip } from '@angular/material/tooltip';
import { Router } from '@angular/router';
import { openTaskPanel } from '../../shared/task-panel';
import { Chip } from '../../shared/ui/chip';
import { Markdown } from '../../shared/ui/markdown';
import { figuresLine, foundInLine, modelLine, searchLine, tokensLine } from './chat-details';
import { ChatQuestionDto } from './models';

let nextId = 0;

/**
 * An answer (docs/UI_UX_SPEC.md §7.10, docs/SPEC.md §24.3 and §24.4): its text through kb-markdown, the note of an
 * answer that isn't whole, a stopped one's among them (group 35), its sources, always, each opening the task's
 * panel, with where it was found when a comment or a file matched (group 30), and "Cum a căutat", closed at first,
 * with the searches, the figures, the model that answered (group 33) and the tokens. No money.
 */
@Component({
  selector: 'kb-chat-answer',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Chip, Markdown, MatTooltip],
  template: `
    @if (hasText()) {
      <kb-markdown class="text" [text]="question().text" />
    }
    @switch (question().outcome) {
      @case ('CutShort') {
        <p class="kb-caption note">
          <span class="material-symbols-outlined" aria-hidden="true">content_cut</span>
          <span i18n>Răspunsul a fost tăiat: a ajuns la lungimea maximă.</span>
        </p>
      }
      @case ('RoundLimit') {
        <p class="kb-caption note">
          <span class="material-symbols-outlined" aria-hidden="true">info</span>
          <span i18n
            >N-am ajuns la un răspuns în numărul de căutări permis. Încearcă o întrebare mai
            precisă.</span
          >
        </p>
      }
      @case ('Refused') {
        <p class="kb-caption note">
          <span class="material-symbols-outlined" aria-hidden="true">info</span>
          <span i18n>Modelul a refuzat să răspundă la această întrebare.</span>
        </p>
      }
      @case ('Stopped') {
        <p class="kb-caption note">
          <span class="material-symbols-outlined" aria-hidden="true">stop_circle</span>
          @if (hasText()) {
            <span i18n>Ai oprit răspunsul aici.</span>
          } @else {
            <span i18n>Ai oprit răspunsul înainte să înceapă.</span>
          }
        </p>
      }
    }

    @if (hasText()) {
      <div class="sources">
        <p [id]="id + '-sources'" class="kb-caption label" i18n>Surse</p>
        @if (question().sources.length > 0) {
          <ul [attr.aria-labelledby]="id + '-sources'">
            @for (source of question().sources; track source.id) {
              <li>
                <button
                  type="button"
                  class="source"
                  [class.found]="source.foundIn"
                  (click)="open(source.key)"
                >
                  <span class="key">{{ source.key }}</span>
                  <span class="line">
                    <span class="title" [matTooltip]="source.title">{{ source.title }}</span>
                    <span class="kb-caption project">{{ source.projectName }}</span>
                    @if (source.archived) {
                      <kb-chip kind="archived" i18n>Arhivat</kb-chip>
                    }
                  </span>
                  @if (source.foundIn; as foundIn) {
                    <span class="kb-caption where">
                      <span class="material-symbols-outlined" aria-hidden="true">{{
                        foundIn.kind === 'File' ? 'attach_file' : 'chat_bubble'
                      }}</span>
                      <span class="where-text" [matTooltip]="foundInLine(foundIn)">{{
                        foundInLine(foundIn)
                      }}</span>
                    </span>
                  }
                </button>
              </li>
            }
          </ul>
        } @else {
          <p class="kb-caption none" i18n>Nicio sursă: răspunsul nu numește niciun task găsit.</p>
        }
      </div>
    }

    <button
      type="button"
      class="toggle"
      [class.open]="detailsOpen()"
      [attr.aria-expanded]="detailsOpen()"
      [attr.aria-controls]="id + '-details'"
      (click)="detailsOpen.set(!detailsOpen())"
    >
      <span class="material-symbols-outlined" aria-hidden="true">expand_more</span>
      <span i18n>Cum a căutat</span>
    </button>
    <div [id]="id + '-details'" class="kb-caption details" [hidden]="!detailsOpen()">
      @if (searches().length > 0) {
        <p class="label" i18n>Căutări</p>
        <ul>
          @for (search of searches(); track $index) {
            <li>{{ search }}</li>
          }
        </ul>
      }
      @if (figures().length > 0) {
        <p class="label" i18n>Cifre</p>
        <ul>
          @for (figure of figures(); track $index) {
            <li>{{ figure }}</li>
          }
        </ul>
      }
      @if (model(); as model) {
        <p class="model">{{ model }}</p>
      }
      <p class="tokens">{{ tokens() }}</p>
    </div>
  `,
  styleUrl: './chat-answer.scss',
})
export class ChatAnswer {
  readonly question = input.required<ChatQuestionDto>();

  private readonly router = inject(Router);

  protected readonly id = `kb-chat-answer-${String(++nextId)}`;
  protected readonly detailsOpen = signal(false);

  /**
   * Only a whole answer, one cut short and one stopped after its first text have a text, and so sources (docs/SPEC.md
   * §28.3).
   */
  protected readonly hasText = computed(() => {
    const { outcome, text } = this.question();
    return (
      outcome === 'Answered' || outcome === 'CutShort' || (outcome === 'Stopped' && text !== '')
    );
  });
  protected readonly searches = computed(() => this.question().searches.map(searchLine));
  protected readonly figures = computed(() => this.question().figures.map(figuresLine));
  /** The model that answered, which anyone who sees the answer sees; none before group 33. */
  protected readonly model = computed(() => {
    const model = this.question().model;
    return model ? modelLine(model) : null;
  });
  protected readonly tokens = computed(() => tokensLine(this.question().tokens));
  protected readonly foundInLine = foundInLine;

  /** The task's panel, which reads it with the person's own access (docs/SPEC.md §24.4). */
  protected open(key: string): void {
    void openTaskPanel(this.router, key);
  }
}
