---
paths:
  - "frontend/src/app/features/dashboard/**"
  - "frontend/src/app/features/tasks/my-tasks-*"
---

## Main panel

- `/` is `DashboardPage` (`features/dashboard`, docs/UI_UX_SPEC.md §7.2): the h1 "Panou principal" without a breadcrumb, four `kb-stat-tile`s (`shared/ui`: a caption, a 28px/600 navy number and a fixed caption, a clickable card when it has a link, a skeleton for the number until it comes), "Task-urile mele" (8 rows), "Notificări recente" (5) and "Proiectele mele" (280px cards that wrap). The tiles read `GET /api/me/summary` with `weekStart`, the Monday at midnight where the person is (`weekStart()`); "Deschise" leads to `/my-tasks`, "Întârziate" to `/my-tasks?overdue=1`, "Proiecte active" to `/projects`, and "Finalizate" nowhere.
- `DashboardStore` holds each part as a `Section`, read on its own, with its own skeleton, its own error ("Nu am putut încărca sumarul.", "… task-urile.", "… notificările.", "… proiectele.") and "Reîncearcă" for that part only; a section keeps what it shows while it reads again. `DashboardApi` reads `me/summary`, `me/tasks?open=true&pageSize=8` and `projects?mine=true&pageSize=100`; the notifications come through `NotificationsApi`, shown with `kb-notification-line`. The panel listens to nothing on the hub: it reads when it opens, and `TaskChanges.version` makes it read the tiles and the tasks again after a save from the task panel.
- A task row, and a notification, open the task's panel over the panel (`openTaskPanel`); a notification is marked read first, unless it was, and `BellStore.readAgain()` reads the bell's count. A project card goes to its board and shows its owners, a 4px `sky-300` bar with "3 din 12 gata" (finished of open and finished) and its open tasks, in a Romanian ICU plural.
- The feature imports no other feature: its own models describe what it reads, and the project card's `completedTaskCount` comes from the same `GET /api/projects` the projects page reads. Nothing of it is in the first bundle: the route loads `dashboard.routes.ts`, and `kb-stat-tile` is imported only there.
- A component that sets `height: 100%` or a width on a box with padding needs `box-sizing: border-box`: there's no global rule, and the tiles grew past their row without it.
