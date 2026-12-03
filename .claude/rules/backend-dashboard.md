---
paths:
  - "backend/**/Dashboard/**"
  - "backend/src/Kanabol.Api/Controllers/MeController.cs"
---

## The main panel and my tasks

| Endpoint                                             | Does                                                                                                                                                                                                                                                                                                                                                    | Needs     |
| ---------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | --------- |
| `GET /api/me/summary?weekStart=2026-11-02T00:00:00Z` | `openTasks`, `overdueTasks` (open ones past their deadline), `completedThisWeek` (completed since `weekStart`) and `activeProjects` (open projects the caller is a member of)                                                                                                                                                                           | signed in |
| `GET /api/me/tasks?page=1&pageSize=50&open=true`     | A `Page` of the caller's own tasks, by deadline from the soonest, those without one last, then by key from the newest; the project list's `sort`, `priority`, `overdue`, `search` and `includeArchived`, but no `assigneeId`, and `open=true` for those not completed. Each row is the project list's, with `projectId`, `projectKey` and `projectName` | signed in |

- The caller's own tasks (`TaskQueries.MyTasks`) are those they are assigned to, not archived, in projects not archived where they are still a member, and none for a deactivated account: `projects.view_all` and `projects.manage` widen nothing here, and a task of a project they left, where they stay assigned, doesn't count. Both handlers read them, and the summary counts in one query.
- `weekStart` is the Monday at midnight in the caller's own time, which the browser sends as an instant with its offset; it is required and at most now, or the summary answers 400 on it. The handler turns it into UTC first, since Npgsql writes only UTC to a `timestamptz`.
- Open means `completed_at` null. `overdue` in the list stays the project list's: open past the deadline, outside Gata.
- The project's list and this one share `TaskListRows`: the filters, the rows and the sorts. The key is the project's key, then the number. Ties go by key in the same direction in the project's list, and from the newest whichever the direction here, as the default sort's do.
