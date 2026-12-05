import { HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { HarnessLoader } from '@angular/cdk/testing';
import { TestbedHarnessEnvironment } from '@angular/cdk/testing/testbed';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MATERIAL_ANIMATIONS } from '@angular/material/core';
import { MatSelectHarness } from '@angular/material/select/testing';
import { NEVER, Observable, of, throwError } from 'rxjs';
import { Snackbar } from '../../shared/ui/snackbar';
import { ChatModelCard } from './chat-model-card';
import { ChatModelSettingsDto, SettingsApi } from './settings-api';

const MODELS: ChatModelSettingsDto = {
  enabled: true,
  models: [
    {
      id: 'claude-haiku-5-5',
      name: 'Haiku 5.5',
      inputUsdPerMillionTokens: 0.1,
      outputUsdPerMillionTokens: 0.5,
    },
    {
      id: 'claude-sonnet-5-5',
      name: 'Sonnet 5.5',
      inputUsdPerMillionTokens: 2,
      outputUsdPerMillionTokens: 10,
    },
    {
      id: 'claude-opus-5-5',
      name: 'Opus 5.5',
      inputUsdPerMillionTokens: 4,
      outputUsdPerMillionTokens: 20,
    },
  ],
  defaultModel: 'claude-sonnet-5-5',
};

function failure(status: number, body: object): HttpErrorResponse {
  return new HttpErrorResponse({
    status,
    error: body,
    headers: new HttpHeaders({ 'X-Correlation-Id': 'abc123' }),
  });
}

/** docs/UI_UX_SPEC.md §7.9 and docs/SPEC.md §25.2 (group 33): the card "Model de chat" of "Setări generale". */
describe('ChatModelCard', () => {
  let api: { chatModel: ReturnType<typeof vi.fn>; saveChatModel: ReturnType<typeof vi.fn> };
  let snackbar: { show: ReturnType<typeof vi.fn>; error: ReturnType<typeof vi.fn> };
  let fixture: ComponentFixture<ChatModelCard>;
  let overlay: HarnessLoader;

  beforeEach(() => {
    api = {
      chatModel: vi.fn((): Observable<ChatModelSettingsDto> => of(MODELS)),
      saveChatModel: vi.fn((defaultModel: string) => of({ ...MODELS, defaultModel })),
    };
    snackbar = { show: vi.fn(), error: vi.fn() };
    TestBed.configureTestingModule({
      providers: [
        { provide: SettingsApi, useValue: api },
        { provide: Snackbar, useValue: snackbar },
        { provide: MATERIAL_ANIMATIONS, useValue: { animationsDisabled: true } },
      ],
    });
  });

  async function shown(): Promise<HTMLElement> {
    fixture = TestBed.createComponent(ChatModelCard);
    overlay = TestbedHarnessEnvironment.documentRootLoader(fixture);
    await settle();
    return card();
  }

  async function settle(): Promise<void> {
    for (let round = 0; round < 3; round++) {
      await Promise.resolve();
      fixture.detectChanges();
      await fixture.whenStable();
    }
  }

  function card(): HTMLElement {
    return fixture.nativeElement as HTMLElement;
  }

  function text(selector: string): string | undefined {
    return card().querySelector(selector)?.textContent.trim().replace(/\s+/g, ' ');
  }

  function save(): HTMLButtonElement | undefined {
    return [...card().querySelectorAll<HTMLButtonElement>('button')].find(
      (button) => button.textContent.trim() === 'Salvează',
    );
  }

  async function select(): Promise<MatSelectHarness> {
    return overlay.getHarness(
      MatSelectHarness.with({ selector: '[aria-labelledby~="kb-chat-model-label"]' }),
    );
  }

  async function choose(name: string): Promise<void> {
    await (await select()).clickOptions({ text: name });
    await settle();
  }

  it('shows the models in the server order, the default chosen, its list prices and Salvează off', async () => {
    await shown();

    expect(text('h2')).toBe('Model de chat');
    expect(text('.lead')).toBe(
      'Modelul cu care răspunde chat-ul când omul nu alege altul. Se aplică la conversațiile noi; cele începute își păstrează modelul.',
    );
    expect(text('.kb-form-label')).toBe('Model prestabilit');
    expect(await (await select()).getValueText()).toBe('Sonnet 5.5');
    await (await select()).open();
    expect(
      await Promise.all((await (await select()).getOptions()).map((option) => option.getText())),
    ).toEqual(['Haiku 5.5', 'Sonnet 5.5', 'Opus 5.5']);
    await (await select()).close();
    expect(text('.prices')).toBe(
      '2,00 USD la intrare și 10,00 USD la ieșire, pe milionul de tokeni.',
    );
    expect(text('.kb-form-help')).toBe('Modelele se schimbă din configurația serverului.');
    expect(save()?.disabled).toBe(true);
  });

  it('shows the prices of the model chosen, and saves it', async () => {
    await shown();

    await choose('Haiku 5.5');
    expect(text('.prices')).toBe(
      '0,10 USD la intrare și 0,50 USD la ieșire, pe milionul de tokeni.',
    );
    expect(save()?.disabled).toBe(false);
    save()!.click();
    await settle();

    expect(api.saveChatModel).toHaveBeenCalledWith('claude-haiku-5-5');
    expect(snackbar.show).toHaveBeenCalledWith('Modelul prestabilit a fost salvat.');
    expect(save()?.disabled).toBe(true);
  });

  it('turns Salvează off again when the default is chosen back', async () => {
    await shown();

    await choose('Opus 5.5');
    await choose('Sonnet 5.5');

    expect(save()?.disabled).toBe(true);
  });

  // The interceptor's text for that code is the schedule's: the card says its own and reads itself again.
  it('says a change made meanwhile in its own words, and reads the card again', async () => {
    api.saveChatModel.mockReturnValue(
      throwError(() =>
        failure(409, { code: 'Settings.ChangedMeanwhile', correlationId: 'abc123' }),
      ),
    );
    await shown();
    api.chatModel.mockReturnValue(of({ ...MODELS, defaultModel: 'claude-opus-5-5' }));

    await choose('Haiku 5.5');
    save()!.click();
    await settle();

    expect(snackbar.error).toHaveBeenCalledWith(
      'Modelul a fost schimbat între timp de altcineva.',
      'abc123',
    );
    expect(api.chatModel).toHaveBeenCalledTimes(2);
    expect(await (await select()).getValueText()).toBe('Opus 5.5');
    expect(save()?.disabled).toBe(true);
  });

  it('says when the model chosen is no longer in the list, and reads the list again', async () => {
    api.saveChatModel.mockReturnValue(
      throwError(() => failure(400, { errors: { defaultModel: ['Not in the list.'] } })),
    );
    await shown();
    api.chatModel.mockReturnValue(of({ ...MODELS, models: MODELS.models.slice(1) }));

    await choose('Haiku 5.5');
    save()!.click();
    await settle();

    expect(text('#kb-chat-model-error')).toBe('Modelul ales nu mai e disponibil. Alege altul.');
    expect(await (await select()).getValueText()).toBe('Sonnet 5.5');
    expect(snackbar.error).not.toHaveBeenCalled();
  });

  it('reads the card again when the chat was turned off meanwhile', async () => {
    api.saveChatModel.mockReturnValue(
      throwError(() => failure(409, { code: 'Chat.TurnedOff', correlationId: 'abc123' })),
    );
    await shown();
    api.chatModel.mockReturnValue(of({ enabled: false, models: [], defaultModel: null }));

    await choose('Haiku 5.5');
    save()!.click();
    await settle();

    expect(text('.lead')).toBe('Chat-ul e oprit din configurația serverului.');
  });

  it('says only that the chat is off, without a field or a button, when it is', async () => {
    api.chatModel.mockReturnValue(of({ enabled: false, models: [], defaultModel: null }));

    await shown();

    expect(text('h2')).toBe('Model de chat');
    expect(text('.lead')).toBe('Chat-ul e oprit din configurația serverului.');
    expect(card().querySelector('mat-select')).toBeNull();
    expect(save()).toBeUndefined();
  });

  it('shows a skeleton while it loads', async () => {
    api.chatModel.mockReturnValue(NEVER);

    await shown();

    expect(card().querySelector('section')?.getAttribute('aria-busy')).toBe('true');
    expect(card().querySelectorAll('kb-skeleton').length).toBeGreaterThan(0);
  });

  it('says when it could not be read, and reads it again', async () => {
    api.chatModel.mockReturnValue(throwError(() => failure(500, {})));
    await shown();

    expect(text('.lead')).toBe('Nu am putut încărca modelul de chat.');
    api.chatModel.mockReturnValue(of(MODELS));
    [...card().querySelectorAll<HTMLButtonElement>('button')]
      .find((button) => button.textContent.trim() === 'Reîncearcă')!
      .click();
    await settle();

    expect(await (await select()).getValueText()).toBe('Sonnet 5.5');
  });
});
