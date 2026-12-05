---
paths:
  - "frontend/src/app/features/notifications/**"
  - "frontend/src/app/core/notifications/**"
---

## Notifications

- `kb-notification-bell` (`core/notifications`, in the navbar) shows the unread count as a pill badge, `kb-badge` in `_utilities.scss` (docs/UI_UX_SPEC.md §6.0.11, §7.6), none at 0 and "99+" over 99, and opens a 400px `mat-menu` (`kb-menu kb-notifications-menu`; the width is a rule on those two classes in `_utilities.scss`, past Material's 280px): "Marchează toate ca citite", off with nothing unread, the last 10, "Nicio notificare." for none, and "Vezi toate" to `/notifications`. Every action is a `mat-menu-item`, so the arrows reach it; the header's button stops the click so the menu stays open. A row marks its notification read and opens `/tasks/KEY`.
- `BellStore` (root) reads `GET /api/notifications/unread-count` once the user is signed in, unless the password has to change, then loads `Realtime` through `import()` and opens it: each `NotificationCreated` and each reconnection reads the count again, and the menu's list too while it's open. The menu reads its list, quietly, each time it opens. Signing out forgets the count and the list and stops listening; answers of a past session land nowhere.
- The API, its models and the text live in `core/notifications`, since the navbar can't import a feature: `NotificationsApi`, `notificationText` (from the type and the task, without who did it: «KAN-12: Login SSO a depășit deadline-ul», «Ai fost asignat pe …», «Comentariu nou pe …», the API's message for one without a task), `notificationIcon` and `kb-notification-line`, the row both the menu and the page show: the icon, the text, the relative time with the date in its tooltip, and an unread one's 8px dot with a hidden «Necitită». An unread row is on `--kb-tint-100`.
- `NotificationsPage` (`features/notifications`, `/notifications`) shows the same rows in a card, 50 to a page with the List's paginator, `unread=1` («Doar necitite», a `kb-filter-chip`) and `type=` (a select: Toate, Deadline, Asignări, Comentarii) in the address, «Marchează toate ca citite» in its header, «Nicio notificare.» or «Nicio notificare pentru filtrele alese.» with «Șterge filtrele», and «Nu am putut încărca notificările.» with «Reîncearcă». What it marks read it tells `BellStore.readAgain()`.
- A component's inline `styles` are CSS, not SCSS: a `//` comment there breaks the rule after it, and the build only warns. `scripts/check-alerts.sh 3` fails on any build warning but the budget's.
