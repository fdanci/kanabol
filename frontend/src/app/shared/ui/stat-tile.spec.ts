import { ChangeDetectionStrategy, Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { StatTile } from './stat-tile';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [StatTile],
  template: `
    <kb-stat-tile
      class="linked"
      label="Întârziate"
      [value]="overdue()"
      caption="după deadline"
      link="/my-tasks"
      [queryParams]="{ overdue: 1 }"
    />
    <kb-stat-tile
      class="plain"
      label="Finalizate săptămâna asta"
      [value]="1234"
      caption="de luni încoace"
    />
    <kb-stat-tile class="text" label="Lead time mediu" [value]="lead()" caption="mediana 1 z 2 h" />
    <kb-stat-tile
      class="warned"
      label="Rămas"
      value="0,00 USD"
      caption="chat-ul e oprit până luna viitoare"
      captionIcon="block"
      [danger]="true"
    />
  `,
})
class Host {
  readonly overdue = signal<number | null>(3);
  readonly lead = signal<number | string | null>('2 z 4 h');
}

/** docs/UI_UX_SPEC.md §7.2: a card with a caption, a 28px number and a caption, a link when it leads somewhere. */
describe('StatTile', () => {
  async function render(): Promise<{
    host: Host;
    element: HTMLElement;
    detect: () => Promise<void>;
  }> {
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    return {
      host: fixture.componentInstance,
      element: fixture.nativeElement as HTMLElement,
      detect: () => fixture.whenStable(),
    };
  }

  it('shows the label, the number and the caption under it', async () => {
    const { element } = await render();
    const tile = element.querySelector('.plain')!;

    expect(tile.querySelector('.label')?.textContent.trim()).toBe('Finalizate săptămâna asta');
    expect(tile.querySelector('.value')?.textContent.trim()).toBe('1.234');
    expect(tile.querySelector('.caption')?.textContent.trim()).toBe('de luni încoace');
  });

  it('is a link with its query when it leads somewhere, and a plain card when not', async () => {
    const { element } = await render();

    const link = element.querySelector<HTMLAnchorElement>('.linked a.tile');
    expect(link?.getAttribute('href')).toBe('/my-tasks?overdue=1');
    expect(link?.textContent).toContain('Întârziate');
    expect(element.querySelector('.plain a')).toBeNull();
    expect(element.querySelector('.plain div.tile')).not.toBeNull();
  });

  // The tile keeps its shape while the number is on its way (docs/UI_UX_SPEC.md §6.8).
  it('shows a skeleton in place of the number until it comes', async () => {
    const { host, element, detect } = await render();
    host.overdue.set(null);
    await detect();
    const tile = element.querySelector('.linked')!;

    expect(tile.querySelector('.value kb-skeleton')).not.toBeNull();
    expect(tile.querySelector('.label')?.textContent.trim()).toBe('Întârziate');

    host.overdue.set(0);
    await detect();
    expect(tile.querySelector('.value')?.textContent.trim()).toBe('0');
  });

  // The reports show durations and rates as text (docs/UI_UX_SPEC.md §7.8).
  it('shows a text as it is, in place of a number', async () => {
    const { host, element, detect } = await render();
    const tile = element.querySelector('.text')!;

    expect(tile.querySelector('.value')?.textContent.trim()).toBe('2 z 4 h');

    host.lead.set('–');
    await detect();
    expect(tile.querySelector('.value')?.textContent.trim()).toBe('–');
  });

  // docs/UI_UX_SPEC.md §7.11: a caption that warns, with its icon.
  it('says a warning in its caption, with an icon a screen reader skips', async () => {
    const { element } = await render();
    const caption = element.querySelector('.warned .caption')!;

    expect(caption.querySelector('.material-symbols-outlined')?.textContent).toBe('block');
    expect(caption.textContent.replace('block', '').trim()).toBe(
      'chat-ul e oprit până luna viitoare',
    );
    expect(caption.classList).toContain('danger');
    expect(caption.querySelector('.material-symbols-outlined')?.getAttribute('aria-hidden')).toBe(
      'true',
    );
    expect(element.querySelector('.plain .caption')?.classList).not.toContain('danger');
    expect(element.querySelector('.plain .caption .material-symbols-outlined')).toBeNull();
  });
});
