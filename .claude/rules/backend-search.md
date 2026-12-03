---
paths:
  - "backend/**/Search/**"
  - "backend/**/Embeddings/**"
  - "backend/src/Kanabol.Api/Controllers/SearchController.cs"
  - "database/**"
---

## Search

| Endpoint                 | Does                                                                                                                                                                                                     | Needs      |
| ------------------------ | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------- |
| `POST /api/search/tasks` | The tasks nearest in meaning to `question`, nearest first, each with its `distance`, and the `tokens` the question used. Filters: `projectId`, `assigneeId`, `from`, `to`, `includeArchived` and `limit` | `chat.use` |

- A POST with the question in the body: nginx's access log keeps the addresses, and no text sent to the model goes in a log. Each search also records the question's call in `embedding_calls` (purpose `Search`), before searching.
- `question` is 1 to 1000 characters without hidden ones, `limit` 1 to 50 (10 by default), and `[from, to)` is on the task's `created_at`, or on `completed_at` with `date: "Completed"`, which leaves out every task that isn't finished; given both, `to` comes after `from`. An unknown `projectId` answers 404 `Project.NotFound`; `assigneeId` can be anyone, as in the reports.
- `includeArchived` brings archived tasks and the tasks of archived projects, for anyone with `chat.use`, without `tasks.archive`. Without it, both stay out.
- The filters are LINQ in `TaskFinder`, the one search behind this endpoint and behind the chat's tool. `ITaskSearch` (`TaskSearch` in Infrastructure, the only layer that knows pgvector) puts them in the same SQL, as `task_id IN (SELECT …)`, and orders by `embedding <=> @vector`. Only the vectors of `Embeddings:Model` count, and a task without one yet is found after the worker's next run.
- With the vectorization off it answers 409 `Search.TurnedOff`. When the model doesn't answer, 503 `Search.ModelFailed` (`ErrorType.Unavailable`), with nothing searched and no call recorded.
- API tests search through `ApiFixture.Searching`, a second API on the same database with the vectorization on, `ApiFixture.EmbeddingModel` as its model and no `EmbeddingsWorker`. The shared API keeps the vectorization off, as by default.
