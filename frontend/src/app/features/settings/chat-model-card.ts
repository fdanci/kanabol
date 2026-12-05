import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { MatButton } from '@angular/material/button';
import { MatOption } from '@angular/material/core';
import { MatSelect } from '@angular/material/select';
import { firstValueFrom } from 'rxjs';
import { correlationIdOf } from '../../core/api/error-interceptor';
import { problemIn } from '../../shared/models/problem-details';
import { Skeleton } from '../../shared/ui/skeleton';
import { Snackbar } from '../../shared/ui/snackbar';
import { ChatModelSettingsDto, SettingsApi } from './settings-api';

type CardState = 'loading' | 'ready' | 'error';

/** A list price, "2,00 USD", with more digits only when the price has them ("0,125 USD"). */
const PRICE = new Intl.NumberFormat('ro-RO', {
  minimumFractionDigits: 2,
  maximumFractionDigits: 4,
});

/**
 * The card "Model de chat" of "Setări generale" (docs/UI_UX_SPEC.md §7.9, docs/SPEC.md §25.2), for settings.manage:
 * the default chat model among those of the server's configuration, with the chosen one's list prices. It reads
 * and saves on its own, apart from the work schedule. Saved, it says so; a change made meanwhile by someone else
 * (409 Settings.ChangedMeanwhile) says so in its own words and reads the card again, as does a model no longer in
 * the list. With the chat off, only that it is off.
 */
@Component({
  selector: 'kb-chat-model-card',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatButton, MatOption, MatSelect, Skeleton],
  templateUrl: './chat-model-card.html',
  styleUrl: './chat-model-card.scss',
})
export class ChatModelCard {
  private readonly api = inject(SettingsApi);
  private readonly snackbar = inject(Snackbar);

  protected readonly state = signal<CardState>('loading');
  protected readonly saving = signal(false);
  private readonly saved = signal<ChatModelSettingsDto | null>(null);
  protected readonly chosen = signal<string | null>(null);
  protected readonly modelError = signal<string | null>(null);

  protected readonly enabled = computed(() => this.saved()?.enabled ?? false);
  protected readonly models = computed(() => this.saved()?.models ?? []);
  protected readonly prices = computed(() => {
    const model = this.models().find((found) => found.id === this.chosen());
    return model
      ? $localize`${PRICE.format(model.inputUsdPerMillionTokens)}:input: USD la intrare și ${PRICE.format(model.outputUsdPerMillionTokens)}:output: USD la ieșire, pe milionul de tokeni.`
      : null;
  });
  protected readonly changed = computed(() => {
    const saved = this.saved();
    return saved !== null && this.chosen() !== null && this.chosen() !== saved.defaultModel;
  });

  constructor() {
    void this.load();
  }

  protected async load(): Promise<void> {
    if (this.saved() === null) {
      this.state.set('loading');
    }
    try {
      this.show(await firstValueFrom(this.api.chatModel()));
      this.state.set('ready');
    } catch {
      if (this.saved() === null) {
        this.state.set('error');
      }
    }
  }

  protected choose(id: string): void {
    this.chosen.set(id);
    this.modelError.set(null);
  }

  protected async save(): Promise<void> {
    const chosen = this.chosen();
    if (!this.changed() || this.saving() || chosen === null) {
      return;
    }
    this.saving.set(true);
    try {
      this.show(await firstValueFrom(this.api.saveChatModel(chosen)));
      this.snackbar.show($localize`Modelul prestabilit a fost salvat.`);
    } catch (error) {
      await this.failed(error);
    } finally {
      this.saving.set(false);
    }
  }

  /**
   * A change made meanwhile, in the card's own words; a model the server no longer lists, under the field; the
   * chat turned off, which the interceptor says. Each reads the card again.
   */
  private async failed(error: unknown): Promise<void> {
    if (!(error instanceof HttpErrorResponse)) {
      return;
    }
    const problem = problemIn(error);
    if (error.status === 409 && problem?.code === 'Settings.ChangedMeanwhile') {
      this.snackbar.error(
        $localize`Modelul a fost schimbat între timp de altcineva.`,
        correlationIdOf(error),
      );
      await this.load();
    } else if (error.status === 400 && problem?.errors !== undefined) {
      await this.load();
      this.modelError.set($localize`Modelul ales nu mai e disponibil. Alege altul.`);
    } else if (error.status === 409) {
      await this.load();
    }
  }

  private show(settings: ChatModelSettingsDto): void {
    this.saved.set(settings);
    this.chosen.set(settings.defaultModel);
    this.modelError.set(null);
  }
}
