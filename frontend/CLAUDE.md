# Frontend

Angular 22 single page application.

## Connecting to the backend

The frontend calls `/api` and `/hubs` on its own origin, in development and in production, so there is no CORS anywhere. `src/environments/environment.ts` holds only those two paths, and the same build runs everywhere.

- In development, `npm start` uses `proxy.conf.json` to send both to the API on http://localhost:5200, with WebSockets for `/hubs`. Start the API first: `backend/CLAUDE.md` says how.
- In Docker and production, `nginx.conf` and `nginx.prod.conf` do the same, sending them to the `api` service. nginx waits 60 seconds for the API, except on `/api/chat/answers`, where a chat answer can go quiet while the model asks for tools and it waits 5 minutes (`docs/SPEC.md` §24.8), and passes the answer's pieces on at once, without buffering them (§28.6).
- nginx sends the security headers of `docs/SPEC.md` §13.2 from `nginx-app.conf`, at server level and with `always`: an `add_header` inside a `location` would drop them all there. `nginx.prod.conf` adds HSTS on 443 only. The CSP allows scripts from this origin only, so `index.html` holds no inline script: the production build doesn't inline critical CSS (`inlineCritical: false` in `angular.json`), whose stylesheet waits on `media="print"` for an inline script to switch it. Styles may be inline (`style-src 'unsafe-inline'`), as Angular and Material put them. `scripts/check-hardening.sh 1` checks all of it on the image.
- Feature code calls the API through `ApiClient` (`core/api`), in a `<feature>-api.ts`, never through `HttpClient` directly.

## Commands

Run from `frontend/`:

- Serve: `npm start` (serves on http://localhost:4200)
- Test: `npm test -- --watch=false`
- Build: `npm run build`
- Lint: `npm run lint`
- Check formatting: `npx prettier --check .`
- Extract the texts for translation: `npx ng extract-i18n --output-path <folder>`. Romanian is the source language, and v1 has no other.
- Every group has its acceptance checks in `scripts/check-<group>.sh [task-number...]`, run from the repo root. `.claude/rules/frontend-checks.md` says which of their tasks are the frontend's and what they need.

## How a request goes

- `correlationInterceptor` gives each API request an `X-Correlation-Id`. `errorInterceptor` shows a failed request in the error snackbar, with the end of that id, and passes the error on. It leaves a 401 to the session and a 400 with field errors to the form. A request that shows its own errors sets the `QUIET` context token, and one that shows only some codes itself, such as an email already taken under its field, passes `handledHere('User.EmailTaken')` as its context. A quiet caller that has its own texts for some statuses, such as the chat's question, shows the rest as the interceptor would, with `errorMessage` and `correlationIdOf`. The refusals of `docs/SPEC.md` §4.4 have Romanian messages in `BY_CODE`.
- `authInterceptor` sends the access token. On a 401 it waits for one refresh, shared with whatever failed at the same time, and sends the request once more. If the session is over, the user goes to the login page.
- `AuthStore` keeps the access token in memory only, never in storage. At startup it gets a new one from the refresh cookie, before the first page. Tabs take turns to refresh, through `navigator.locks`: two tabs sending the same cookie at once would look like a stolen token to the API and end the session. The cookie is the browser's, shared by every tab, so after someone else signs in elsewhere a refresh here answers for them: when its token's `sub` isn't the signed-in user, this tab ends its session instead of acting as them.
- `authGuard` opens a page to someone signed in, and only the password change page while `mustChangePassword` is on. `permissionGuard` is a `canMatch`: without the permission, the route after it on the same path matches and shows the 403 page at the address asked for. `withPermission` in `app.routes.ts` adds both.
- `connectionInterceptor` sends the tab's hub connection id in `X-Connection-Id`, from `TabConnection`, when it has one (`.claude/rules/frontend-realtime.md`).
- `Logger` is the only code that writes to the console. `GlobalErrorHandler` logs what nobody caught. In production the Logger also hands warnings and errors to `ClientLogs`, which sends them to `POST /api/client-logs` for Seq: gathered for 5 seconds, at most 10 a minute, quietly, and only while signed in, since a 401 there would end on the login page.

## UI

`docs/UI_UX_SPEC.md` decides how everything looks and behaves. Read the section for what you're building.

- Components only use `var(--kb-*)`, never hex values, in inline styles too. Material takes its colors from the theme in `src/styles.scss`.
- White text and checkmarks only go on `--kb-fill-accent` and `--kb-fill-danger`. `--kb-accent-600` and `--kb-danger-600` get lighter in dark, to read on the cards, and white text on them falls below AA there.
- No `::ng-deep`, and no rules on Material's own classes. Material is styled through the `mat.*-overrides` mixins in `src/styles.scss`, and our classes go on the host elements.
- Buttons: `matButton="filled"` with `kb-default` once per surface, or with `kb-danger` for destructive actions; `matButton="outlined"` with `kb-bezel`; plain `matButton` for text. No `elevated` or `tonal`. They're 32px; `kb-regular` brings one to 28px and `kb-sm` to 24px.
- Forms use `kb-field` on a plain `input` or `textarea`, in `kb-form-group` rows of `kb-form-row` with a `kb-form-label`, and `kb-field-error` under a field. `mat-form-field` is only for a one-field quick create.
- Menus take `class="kb-menu"`, and a destructive item `class="kb-menu-danger"`. Dialogs are sheets by default (`MAT_DIALOG_DEFAULT_OPTIONS` in `app.config.ts`), with a width from `SHEET_WIDTH`. `Confirmation.ask` asks before anything that can't be undone, and `Confirmation.discardChanges` before unsaved changes are lost. A sheet with a form calls `askBeforeClosing(ref, changed, confirmation)`, so Esc and a click beside it ask first.
- Tables are a `mat-table` with `kb-table`, inside a `kb-table-card`, with `kb-table-row` on each `mat-row` for the zebra and `kb-row-actions` on the ⋮ button, which shows on hover. A `mat-paginator` under it offers 25, 50 and 100, with the Romanian labels of `PaginatorLabels`, which the component that shows it provides itself: `providers: [providePaginatorLabels()]`. Provided in `app.config.ts`, the paginator, and the `mat-select` and forms it brings, went into the first bundle (`scripts/check-hardening.sh 5` refuses a paginator without it).
- A select in a form is a `mat-select` with `class="kb-field kb-select"` and `panelClass="kb-menu"`, labelled by `aria-labelledby`.
- Lists of the API come in a `Page<T>` (`shared/models/page.ts`). The password policy is in `shared/models/password-policy.ts`.
- Icons inside Material components are `<mat-icon>`, which draws with the self-hosted Material Symbols at the size its place gives it. Elsewhere a `span.material-symbols-outlined` with its own `font-size` is fine.
- Feedback on an action goes through `Snackbar` (`show`, and `error` with the correlation id). Lasting context goes in a `kb-banner`.
- Shared pieces live in `shared/ui`: `kb-banner` (another icon when asked, such as `block`), `kb-chip`, `kb-empty-state`, `kb-skeleton`, `kb-upload-zone`, `kb-avatar`, `kb-avatar-stack` (the people of a task, overlapping, at most three and "+N", every name in its tooltip and `aria-label`), `kb-page-header`, `kb-lockup`, `kb-segmented-nav` for the views of one thing, as router links in the page header, told apart by their query when they share an address (`?by=day`), `kb-stat-tile`, a number on the main panel or a text such as a duration in the reports, with a `danger` caption and its `captionIcon` for a warning, and `kb-chart`, the reports' bars. Pages start with a `kb-page-header`. `Section` (`shared/section.ts`) is a part of a page read on its own, with its own state, which the main panel and the reports share.
- A sheet's fields are `Field`s (`shared/ui/field.ts`): the value, the problem the form finds once the field was left or the form sent, and the one the API found, until the value changes.
- A filter toggle is a `button.kb-filter-chip` with `aria-pressed`.
- Times go through the `relativeTime` pipe, with `fullDate` in a tooltip (docs/UI_UX_SPEC.md §11): relative under 7 days, the date after that.
- An effect that starts a load wraps it in `untracked`, or the signals the load reads start it again, without end.
- Fonts and icons are self-hosted, because the app runs on the LAN. Nothing comes from Google Fonts or a CDN.
- The first bundle, what `index.html` loads, is 708 kB after group 29 (707 kB after groups 22 and 23, 706 kB after group 19, from 893 kB), under its 750 kB budget, the error at 1 MB (`docs/SPEC.md` §6.2): the shell's own Material (sidenav, menu, buttons, tooltips, the snackbar and the overlay under them) and the dialog, whose defaults `MatDialog` reads from the root injector. Nothing else of Material goes in: `ThemeToggle`, the only slide toggle, sets its defaults itself and the navbar loads it with `@defer (on idle)` (`mat-menu` makes its content with the navbar, so it's there before anyone opens the menu), and the paginators' labels come with their pages. `npx ng build --stats-json` writes `dist/kanabol/browser-stats.json`, whose `outputs` say what each file holds; `scripts/check-hardening.sh 5` prints the Initial total.
- Text is in Romanian, in sentence case, and goes through `i18n`: the `i18n` attribute in templates, `$localize` in code. Dates and numbers format as `ro-RO`.
- Under `prefers-reduced-motion: reduce`, a rule at the end of `styles.scss` takes every transition to 0 ms, Material's and ours (docs/UI_UX_SPEC.md §8); `kb-skeleton` stops its shimmer itself, and the board neither slides nor pulses. Nothing may wait for a `transitionend`, which a transition of 0 ms never sends; Material skips its own animations under reduce.
- The sidebar's version is `APP_VERSION` (`core/layout/sidenav.ts`). The commit a version tags sets it, and the default tag of `compose.prod.yaml` with it (docs/SPEC.md §13.5); `scripts/check-docker.sh 3` fails when the two differ, and `scripts/release.sh` refuses a tag that isn't that version.
- Everything on a page is in a landmark: the navbar is the `banner`, the sidebar's links its `nav` and the version its `footer`, the page `main`. An `aria-label` goes only on an element with a role (`role="img"` on an icon that says something), and a field's `aria-describedby` names its error only while the error is on the page.
- `axe-core` is a dev dependency for the UI review, run by hand in a browser on every screen of docs/UI_UX_SPEC.md §7, in both themes; `docs/ui-review.md` has what it found and the screenshots are in `docs/screens/`. The app never imports it. `--kb-text-500` (#697078, #8692ae in dark) passes 4.5:1 at the `caption` size on every background it's on, and the dark `--kb-sky-300` (#3b6cc7) under `text-900` on the Owner chip, since group 20; `--kb-chart-2` keeps #3d6fc9 in dark. A change of tokens means axe-core again and the screenshots taken again, with the same data (`scripts/demo-data.sh`).

## Access rules

- Hiding something in the UI is not access control: the backend enforces permissions.
- Show or hide based on permissions, never role names: `*kbHasPermission="'users.manage'"`, with the names in `PERMISSIONS` (`core/auth/permissions.ts`).

## Feature notes

How each feature's pages, stores and components work is in `.claude/rules/`, one file a feature. Claude Code loads a file when it reads or edits something under that file's `paths`; before changing a feature from anywhere else, read its file. A new feature gets a file there, with its own `paths`, not a section here: this file holds only what every frontend session needs.

- Real time: `.claude/rules/frontend-realtime.md`
- Projects: `.claude/rules/frontend-projects.md`
- Tasks: `.claude/rules/frontend-tasks.md`
- Board: `.claude/rules/frontend-board.md`
- Notifications: `.claude/rules/frontend-notifications.md`
- Main panel: `.claude/rules/frontend-dashboard.md`
- Reports: `.claude/rules/frontend-reports.md`
- Chat: `.claude/rules/frontend-chat.md`
- Settings: `.claude/rules/frontend-settings.md`
- What each check script needs: `.claude/rules/frontend-checks.md`
