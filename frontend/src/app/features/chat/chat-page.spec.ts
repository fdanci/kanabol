import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MATERIAL_ANIMATIONS } from '@angular/material/core';
import { provideRouter } from '@angular/router';
import { Observable, of, throwError } from 'rxjs';
import { Snackbar } from '../../shared/ui/snackbar';
import { ChatApi } from './chat-api';
import { ChatPage } from './chat-page';
import { ChatStatusDto } from './models';

const OPEN: ChatStatusDto = { enabled: true, monthlyLimitReached: false };

/** docs/UI_UX_SPEC.md §7.10 and docs/SPEC.md §24 (group 29): the chat page. */
describe('ChatPage', () => {
  let api: { status: ReturnType<typeof vi.fn> };
  let fixture: ComponentFixture<ChatPage>;

  beforeEach(() => {
    api = { status: vi.fn((): Observable<ChatStatusDto> => of(OPEN)) };
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: ChatApi, useValue: api },
        { provide: Snackbar, useValue: { show: vi.fn(), error: vi.fn() } },
        { provide: MATERIAL_ANIMATIONS, useValue: { animationsDisabled: true } },
      ],
    });
  });

  async function shown(): Promise<HTMLElement> {
    fixture = TestBed.createComponent(ChatPage);
    await settle();
    return fixture.nativeElement as HTMLElement;
  }

  async function settle(): Promise<void> {
    for (let round = 0; round < 3; round++) {
      await Promise.resolve();
      fixture.detectChanges();
      await fixture.whenStable();
    }
  }

  it('has its header, with the way to a new conversation', async () => {
    const page = await shown();

    expect(page.querySelector('h1')?.textContent.trim()).toBe('Chat');
    expect(
      Array.from(page.querySelectorAll('kb-page-header nav li'), (crumb) =>
        crumb.textContent.trim(),
      ),
    ).toEqual(['Acasă', 'Chat']);
    const button = page.querySelector<HTMLAnchorElement>('kb-page-header a[matButton]')!;
    expect(button.textContent).toContain('Conversație nouă');
    expect(button.querySelector('mat-icon')?.textContent.trim()).toBe('add');
    expect(button.getAttribute('href')).toBe('/chat');
  });

  // docs/SPEC.md §24.6: no example questions yet.
  it('starts a new conversation with its empty state, and no example questions', async () => {
    const page = await shown();

    const start = page.querySelector('kb-empty-state')!;
    expect(start.querySelector('.material-symbols-outlined')?.textContent.trim()).toBe('forum');
    expect(start.querySelector('h3')?.textContent.trim()).toBe('Întreabă despre task-uri');
    expect(start.textContent).toContain(
      'Chat-ul caută în task-urile tuturor proiectelor și îți arată pe ce task-uri se sprijină răspunsul.',
    );
    expect(start.querySelector('button')).toBeNull();
  });

  // docs/SPEC.md §24.2: read on entry.
  it('reads the status on entry, and an open chat has no banner', async () => {
    const page = await shown();

    expect(api.status).toHaveBeenCalledTimes(1);
    expect(page.querySelector('kb-banner')).toBeNull();
  });

  it('says when the chat is off', async () => {
    api.status.mockReturnValue(of({ enabled: false, monthlyLimitReached: false }));

    const page = await shown();

    const banner = page.querySelector('kb-banner')!;
    expect(banner.querySelector('.text')?.textContent.trim()).toBe('Chat-ul e oprit.');
    expect(banner.classList).toContain('info');
    expect(banner.querySelector('.icon')?.textContent.trim()).toBe('info');
  });

  it('says when the month reached its limit', async () => {
    api.status.mockReturnValue(of({ enabled: true, monthlyLimitReached: true }));

    const page = await shown();

    const banner = page.querySelector('kb-banner')!;
    expect(banner.querySelector('.text')?.textContent.trim()).toBe(
      'Chat-ul e oprit până luna viitoare: s-a atins limita lunară.',
    );
    expect(banner.classList).toContain('warning');
    expect(banner.querySelector('.icon')?.textContent.trim()).toBe('block');
  });

  it('shows no banner when the status could not be read', async () => {
    api.status.mockReturnValue(throwError(() => new Error('down')));

    const page = await shown();

    expect(page.querySelector('kb-banner')).toBeNull();
  });
});
