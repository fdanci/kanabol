import {
  ChangeDetectionStrategy,
  Component,
  Signal,
  computed,
  inject,
  input,
  output,
} from '@angular/core';
import { MatTooltip } from '@angular/material/tooltip';
import { IsActiveMatchOptions, Router, RouterLink, isActive } from '@angular/router';
import { AuthStore } from '../auth/auth-store';
import { NavItem, navigation } from './navigation';

/** An item is the current one on its page and under it, the home page only on itself. */
const UNDER: IsActiveMatchOptions = {
  paths: 'subset',
  queryParams: 'ignored',
  fragment: 'ignored',
  matrixParams: 'ignored',
};
const ONLY: IsActiveMatchOptions = { ...UNDER, paths: 'exact' };

/**
 * The app's version, shown at the foot of the sidebar. The commit a version tags sets it, and the
 * default tag of compose.prod.yaml with it (docs/SPEC.md §13.5).
 */
export const APP_VERSION = '1.3.0';

/**
 * The source list (docs/UI_UX_SPEC.md §6.0.7): groups with a caption title and 28px items, the
 * selected one a tint-100 pill. Collapsed, it keeps only the icons, with their name in a tooltip.
 * What needs a permission the user lacks isn't there, nor a group left empty by it.
 */
@Component({
  selector: 'kb-sidenav',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, MatTooltip],
  host: { '[class.collapsed]': 'collapsed()' },
  template: `
    <nav i18n-aria-label aria-label="Navigare">
      @for (group of groups(); track group.title) {
        <h2 class="title" [class.kb-visually-hidden]="collapsed()">{{ group.title }}</h2>
        <ul>
          @for (item of group.items; track item.link) {
            <li>
              <a
                [routerLink]="item.link"
                [class.active]="item.active()"
                [attr.aria-current]="item.active() ? 'page' : null"
                [matTooltip]="item.label"
                matTooltipPosition="right"
                [matTooltipDisabled]="!collapsed()"
                (click)="navigated.emit()"
              >
                <span class="material-symbols-outlined" aria-hidden="true">{{ item.icon }}</span>
                <span class="label">{{ item.label }}</span>
              </a>
            </li>
          }
        </ul>
      }
    </nav>
    <footer class="version kb-caption" [class.kb-visually-hidden]="collapsed()" i18n>
      Versiunea {{ version }}
    </footer>
  `,
  styleUrl: './sidenav.scss',
})
export class Sidenav {
  readonly collapsed = input(false);
  readonly navigated = output();

  protected readonly version = APP_VERSION;
  private readonly auth = inject(AuthStore);
  private readonly router = inject(Router);

  protected readonly groups = computed(() =>
    navigation()
      .map((group) => ({
        ...group,
        items: group.items
          .filter((item) => !item.permission || this.auth.has(item.permission))
          .map((item) => ({ ...item, active: this.activeOf(item) })),
      }))
      .filter((group) => group.items.length > 0),
  );

  private activeOf(item: NavItem): Signal<boolean> {
    const here = isActive(item.link, this.router, item.link === '/' ? ONLY : UNDER);
    const except = item.except;
    if (except === undefined) {
      return here;
    }
    const under = isActive(except, this.router, UNDER);
    return computed(() => here() && !under());
  }
}
