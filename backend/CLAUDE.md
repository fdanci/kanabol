# Backend

.NET 10 API with controllers, PostgreSQL 17 and EF Core.

## Commands

Run from `backend/`:

- Build: `dotnet build Kanabol.sln`
- Run: `dotnet run --project src/Kanabol.Api --launch-profile http` (serves on http://localhost:5200)
- Lint: `dotnet build Kanabol.sln -warnaserror` (analyzers; add `--no-incremental` if nothing changed since the last build)
- Check formatting: `dotnet format Kanabol.sln --verify-no-changes`
- Test: `dotnet test Kanabol.sln`, with Docker Desktop running: the tests start their own PostgreSQL 17 in a container, so they don't need the local database.
- Test back and front together, from the repo root: `scripts/test-all.sh`
- Tests in `Kanabol.Api.Tests` can read what a real request logged through `Api.Factory.Logs`.
- A test API is stopped twice when it's disposed, by `WebApplicationFactory` and by `Program`'s own `app.RunAsync()`, which can dispose it in between (dotnet/aspnetcore#40271). So a hosted service's `StopAsync` has to work again after its `Dispose`: `ApiFactoryTests` forces that order on the whole API.
- Run the structure checks, from the repo root: `scripts/check-backend.sh [task-number...]`. They need a PostgreSQL whose user may create databases, and each run works in its own databases and drops them. The connection string comes from `KANABOL_CHECK_DB`, or else from the `ConnectionStrings:Default` user secret.
- Every group has its acceptance checks in `scripts/check-<group>.sh [task-number...]`, run from the repo root. `.claude/rules/backend-checks.md` says what each of them needs, and the head of each script what its tasks check.

## Migrations

Run `dotnet tool restore` once after cloning, which installs the `dotnet-ef` version the repo pins. Then, from `backend/`:

- Add one: `dotnet ef migrations add <Name> -p src/Kanabol.Infrastructure -s src/Kanabol.Api -o Persistence/Migrations`
- Read its SQL before committing: `dotnet ef migrations script -p src/Kanabol.Infrastructure -s src/Kanabol.Api`
- Apply them by hand: `dotnet ef database update -p src/Kanabol.Infrastructure -s src/Kanabol.Api`

The API applies them itself on startup while `Database:MigrateOnStartup` is true, which is the default.

## Local database

The API needs a PostgreSQL 17 on `localhost:5432`, built with ICU, with a `kanabol` user that may create databases: the first migration creates the `kanabol` database. Without Seq, the API still runs and drops its logs for Seq.

- `task_items.title`, `users.display_name`, `users.email`, `projects.name` and `roles.name` have the `ro-x-icu` collation (`Collations.Romanian`, migration `AddRomanianCollation`), which `initdb` makes on a server built with ICU, as the official images, the database image built on `postgres:17.11-alpine3.24` (`database/Dockerfile`) and the portable Windows build are. Every `ORDER BY` on them, `upper()` included, puts Ă, Â, Î, Ș and Ț in their Romanian place, and their `upper()` and `lower()` change every letter, Ș included, where the `C` collation changed A to Z only; their unique indexes are built with it. Queries never name a collation.
- Npgsql retries a command that fails on a dead connection (`EnableRetryOnFailure()`), so the first request after a restart of PostgreSQL answers as usual: EF logs the failed command as an error and the retry as information. A transaction opened by hand has to run through `db.Database.CreateExecutionStrategy()`, which refuses one opened outside it; `TaskNumbers` holds the only one.

`docker compose up postgres seq` from the repo root provides both PostgreSQL and Seq. Before the first time, copy `.env.example` to `.env` and fill it in, with the same database password as in the `ConnectionStrings:Default` secret below. Nothing else may hold port 5432.

Seq's UI is on http://localhost:5341. Each new Seq volume needs its retention set once: `SEQ_ADMIN_PASSWORD=<password> scripts/seq-retention.sh`, which makes Seq delete logs after 30 days. The password is the one you hashed for `SEQ_ADMIN_HASH`.

Set these once per machine, from `backend/`:

- `dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Database=kanabol;Username=kanabol;Password=<password>" --project src/Kanabol.Api`
- `dotnet user-secrets set "Jwt:Secret" "<at least 32 characters>" --project src/Kanabol.Api`
- `dotnet user-secrets set "Admin:InitialPassword" "<at least 10 characters>" --project src/Kanabol.Api`

The vectorization is off unless turned on, and then it needs the Azure deployment's values (`docs/SPEC.md` §19.4). Only on a machine that should call Azure:

- `dotnet user-secrets set "Embeddings:Azure:Endpoint" "https://<resource>.cognitiveservices.azure.com/" --project src/Kanabol.Api`
- `dotnet user-secrets set "Embeddings:Azure:Deployment" "<the deployment's name>" --project src/Kanabol.Api`
- `dotnet user-secrets set "Embeddings:Azure:ApiKey" "<the key, from the Azure portal>" --project src/Kanabol.Api`
- `Embeddings:Model` (the model the deployment runs, such as `text-embedding-3-small`), its price `Embeddings:UsdPerMillionTokens` (`0.025` for that model, `docs/SPEC.md` §23.3) and `Embeddings:Enabled=true` aren't secret: `appsettings.Development.local.json`.

The chat is off unless turned on, and then it needs the vectorization on as well, at least one model with its effort and prices, the prompt cache's included, and the key of the Claude API (`docs/SPEC.md` §20.6, §23.3, §23.7 and §25.1). Only on a machine that should call the chat model:

- `dotnet user-secrets set "Chat:Anthropic:ApiKey" "<the key, from the Claude Console>" --project src/Kanabol.Api`
- `Chat:Models`, the list of chat models (`docs/SPEC.md` §25.1), each with its `Id` (such as `claude-opus-5-5`), `Name` (`Opus 5.5`), `Effort` (`medium`) and prices `InputUsdPerMillionTokens`, `OutputUsdPerMillionTokens`, `CacheWriteUsdPerMillionTokens` and `CacheReadUsdPerMillionTokens` (`4`, `20`, `5` and `0.2` for that model), the monthly limit `Chat:MonthlyLimitUsd` and `Chat:Enabled=true` aren't secret: `appsettings.Development.local.json`, where `Chat:Models` is a JSON array. The first model answers until the default can be chosen. A new model needs its own prices.

The first start creates the permissions, the `Admin` role and the admin user `admin@kanabol.local`, who has to change that password at first login. Later starts don't need the password, and they bring the permissions in line with `Permissions.All` in the code.

## Configuration

- Shared values are in `appsettings.json`, and values for one environment in `appsettings.Development.json` and `appsettings.Production.json`.
- Development secrets go in user secrets, never in a file.
- Local overrides that aren't secret go in `src/Kanabol.Api/appsettings.Development.local.json`, which git ignores. It's only read in Development, and it wins over everything else.
- The API refuses to start if `Jwt:Secret` (at least 32 characters), `Storage:Root` or the connection string is missing, if a new database has no `Admin:InitialPassword` (at least 10 characters), or if `Alerts:OverdueCheckInterval` is under a minute or over a day, if `Auth:RefreshTokenCleanupInterval` is under an hour or over 30 days, or if `Schedule:TimeZone` is a zone the system doesn't know. With `Embeddings:Enabled` true, it also refuses to start without `Embeddings:Model`, `Embeddings:UsdPerMillionTokens` above 0, `Embeddings:Azure:Endpoint` (an https address, or an http one on this machine only: localhost, 127.0.0.0/8 or ::1, where the key in its header doesn't leave it), `Embeddings:Azure:Deployment` and `Embeddings:Azure:ApiKey`, or with `Embeddings:Interval` outside a minute to a day or `Embeddings:BatchSize` outside 1 to 2048; off, none of them is checked. `Embeddings:FilesEnabled` true needs `Embeddings:Enabled` true, and `Embeddings:MaxFileChunks` from 1 to 1000. The messages name the setting, never its value.

In Docker and production, settings come from environment variables: `.claude/rules/backend-configuration.md` has the table.

## Access rules

- Code checks permissions, never role names.
- Visibility across all projects comes from the global `projects.view_all` permission, not from a role.
- `chat.use` (group 25, the Admin has it) is for the search by meaning and, from step 2, the chat. It reads over every project on its own, without `projects.view_all`, so it's for whoever may see everything. The search asks for it, from the token (`docs/SPEC.md` §19.6). The roles screen has it in a group of its own, Chat (group 26).
- `chat.costs` (group 28, the Admin has it) is for what the chat and the vectorization have cost, and the monthly limit. It shows no text of any question. `GET /api/chat/costs`, the cost calculator, asks for it, on `ChatCostsController`. The roles screen has it under `chat.use`, in the Chat group.
- `chat.choose_model` (group 33, the Admin has it) chooses the chat model of a new conversation, read from the token in `AskChatCommandHandler`; alone it opens nothing, since `ChatController` asks `chat.use`. Without it, a question goes to the default model. The roles screen has it between `chat.use` and `chat.costs`.
- Access is checked on every request. The frontend only hides what isn't available.
- `[HasPermission(Permissions.X)]` on an action or a controller closes it to tokens without that permission, with a 403 `Auth.PermissionRequired`. Several of them all have to hold.
- `IProjectAccess` answers from the database, about the user it's asked about, and refuses deactivated users. It doesn't check that the project exists, so a handler loads the project or task first.
- Tests reach paths no real endpoint has yet through sample controllers in the test project. `scripts/check-permissions.sh` makes sure they aren't in what ships.

## Feature notes

What each feature's endpoints do, its rules and its pitfalls are in `.claude/rules/`, one file a feature. Claude Code loads a file when it reads or edits something under that file's `paths`; before changing a feature from anywhere else, read its file. A new feature gets a file there, with its own `paths`, not a section here: this file holds only what every backend session needs.

- Users and roles: `.claude/rules/backend-users-roles.md`
- Projects: `.claude/rules/backend-projects.md`
- Board columns: `.claude/rules/backend-board-columns.md`
- Tasks: `.claude/rules/backend-tasks.md`
- Notifications: `.claude/rules/backend-notifications.md`
- The main panel and my tasks: `.claude/rules/backend-dashboard.md`
- Reports: `.claude/rules/backend-reports.md`
- Search: `.claude/rules/backend-search.md`
- Chat: `.claude/rules/backend-chat.md`
- General settings: `.claude/rules/backend-settings.md`
- Comments and attachments: `.claude/rules/backend-comments-attachments.md`
- Real time: `.claude/rules/backend-realtime.md`
- Browser logs: `.claude/rules/backend-client-logs.md`
- Authentication: `.claude/rules/backend-authentication.md`
- The environment variables: `.claude/rules/backend-configuration.md`
- What each check script needs: `.claude/rules/backend-checks.md`
