# SPEC — Kanabol (Kanban pe steroizi)

> Specificație tehnică pentru prima versiune. Produsul și regulile de business sunt în vault-ul Obsidian (`_Overview.md`, `_Architecture.md`, `Decisions/`). Acest fișier stabilește **cum** construim: arhitectură, pattern-uri, convenții, loguri, teste, lint, Docker și pipeline-ul local de commit.
>
> Stare: v2.11 — 2026-12-07, cu regulile grupului 35, răspunsul care curge pe ecran, în §28, scrise înaintea codului, în afară de modelul citit în bucăți, scris odată cu el (§28.2); v2.10, tot din 2026-12-07, a schimbat ordinea duratei din grupul 34 după hotărârile lui Florin din aceeași zi, în §27: modelul o apreciază întâi din descrierea task-ului, cu două cifre, iar `estimate_task` vine doar când descrierea nu ajunge; v2.9 (2026-12-06) a adus regulile grupului 34, dificultatea și durata unui task ca unealtă în chat, în §27, scrise înaintea codului; v2.8 (2026-12-05) a adus regulile pasului 6 al chat-ului cu RAG, lărgire și măsurare, în §26; v2.7 (2026-12-05) a adus regulile grupului 33, mai multe modele de chat, în §25; v2.6 (2026-12-04) a adus pasul 5 al chat-ului cu RAG, pagina de chat și pagina de costuri, în §24, v2.5 (2026-12-01) pasul 4, conversațiile și costurile, în §23, v2.4, tot din 2026-12-01, a adus aliasurile pentru numele oamenilor, în §22, v2.3 pasul 3 al chat-ului cu RAG, în §21, v2.2 (2026-11-26) pasul 2, în §20, iar v2.1 (2026-11-22) pasul 1, în §19. De la v2.0 (2026-11-13) spec-ul ține doar regulile: arhitectură, pattern-uri, convenții, loguri, teste, lint, Docker și pipeline. Cum e implementat fiecare lucru se vede în cod, în teste și în capul scripturilor `scripts/check-*.sh`. Istoricul e în git (`git log -- docs/SPEC.md`); v1.34 e ultima versiune cu detaliile de implementare ale fiecărui grup.
>
> Cum se ține la zi: un gol mic îl hotărăște cine implementează și îl scrie în mesajul commit-ului, fără să-l adauge aici. O regulă de aici se schimbă în același commit cu codul care o schimbă. La Florin ajung doar deciziile de produs, adică ce vede sau ce poate face un utilizator.

---

## 0. Rezumatul deciziilor

| Subiect | Decizie |
|---|---|
| Nume | **Kanabol** — namespace C# `Kanabol`, prefix Angular `kb`, repo `kanabol`, DB `kanabol` |
| Backend | .NET 10 (LTS), ASP.NET Core, **Clean Architecture + CQRS light** (fără MediatR) |
| ORM | EF Core 10, **code first**, PostgreSQL 17 (Npgsql), naming `snake_case` |
| API | Controllers REST + OpenAPI/Swagger, ProblemDetails pentru erori |
| Auth | Utilizatori proprii, JWT access (15 min) + refresh token rotit (7 zile, cookie HttpOnly) |
| Autorizare | Permisiuni (nu roluri) la nivel de aplicație, **un singur rol per utilizator** + rol pe proiect (`Owner`/`Member`) |
| Ștergere task | **Arhivare** (`archived_at` + global query filter), restaurabilă de admin; niciodată hard delete |
| Alerte | **Doar in-app** (notificări + SignalR); fără email în v1 și fără abstracție pregătită pentru el |
| Productivitate | 3 metrici: task-uri finalizate pe perioadă, lead/cycle time, întârziate + rata de respectare a deadline-ului |
| WIP limit | Nu în v1 |
| Frontend | Angular 22, standalone, **Signals + servicii** (fără store extern), Angular Material + CDK |
| Real-time | SignalR din v1, un singur hub cu grupuri per proiect și per utilizator, alimentat de domain events |
| i18n | Cod/DB/API în engleză, UI în română prin `@angular/localize` (sursă `ro`) |
| Loguri | **Serilog** structurat (JSON) → consolă + **Seq** în Docker, `CorrelationId` pe fiecare request |
| Teste back | xUnit + NSubstitute + FluentAssertions + Testcontainers (Postgres real) |
| Teste front | Vitest (builder Angular), `*.spec.ts` lângă fișier |
| Lint back | `.editorconfig` + analizoare .NET (`TreatWarningsAsErrors`), `dotnet format` |
| Lint front | ESLint flat config (angular-eslint + typescript-eslint strict) + Prettier |
| Atașamente | Disc local în volum Docker, în spatele `IFileStorage` |
| Docker | Multi-stage Dockerfiles, `compose.yaml` (postgres, seq, api, web/nginx) |
| Git | Feature branches → `dev` → `main`, Conventional Commits, **Husky + lint-staged** cu verificări rapide pe orice branch; suita completă rulează în workflow-ul GitHub, iar gate-ul întreg rulează acolo doar la push pe `main`, când intră `dev` (§14) |
| Deploy | Server Linux, Docker Compose, nginx servește SPA + proxy către API |
| TLS | Certificat **self-signed** (CA proprie), terminat în nginx, importat o dată în browserele colegilor |
| Căutare după înțeles | Vectori în PostgreSQL-ul aplicației, prin **`pgvector`**; modelele AI doar în spatele unor interfețe, oprite implicit (§19) |
| Chat | Un model de chat scrie răspunsul doar din ce întorc uneltele; uneltele le execută aplicația, care stabilește și sursele; modelul nu atinge baza; oprit implicit (§20) |
| Cifre în chat | Cifrele vin doar din interogările fixe ale aplicației, cerute de model ca unelte: cele patru rapoarte și o numărătoare a task-urilor de acum; modelul nu numără și nu scrie SQL (§21) |
| Nume în chat | Numele oamenilor pleacă la modelul de chat ca aliasuri, puse și scoase de aplicație într-un singur loc, bucla de unelte; uneltele nu știu de ele, iar omul primește răspunsul cu numele adevărate (§22) |
| Conversații și costuri în chat | Întrebările se salvează în conversații pe care le vede doar cine le-a purtat; din grupul 30, ultimele 5 întrebări ale conversației pleacă la model ca istoric (§26.7); fiecare apel la un model își scrie costul în dolari, cu prețul de atunci, iar o limită lunară pe toată aplicația oprește doar chat-ul; instrucțiunile și uneltele se citesc din cache-ul de prompt al furnizorului (§23) |
| Pagina de chat | O pagină cu lista conversațiilor și conversația deschisă, pentru `chat.use`, și una de costuri, pentru `chat.costs`; răspunsul curge pe ecran din grupul 35, cu „Oprește” (§28), iar starea chat-ului (oprit, limita atinsă) vine din API, fără sume (§24) |
| Modelele de chat | Mai multe modele, în configurația serverului, fiecare cu prețurile și efortul lui; Adminul alege modelul prestabilit, iar cine are `chat.choose_model` alege altul înainte de prima întrebare a unei conversații, care și-l păstrează; costurile se văd și pe modele, limita rămâne una (§25) |
| Durata în chat | Durata realistă a unui task o socotește aplicația, din timpul lucrat la task-urile terminate care seamănă cu el, găsite cu căutarea după înțeles: mediana și intervalul, nimic sub 3 task-uri; dificultatea, de la 1 la 5, o dă modelul în răspuns; nimic nu se ține pe task (§27) |
| Răspunsul care curge | Textul răspunsului curge pe pagină din ultima rundă, cu sursele și cifrele la capăt; „Oprește” îl taie și îl salvează, cu tokenii scriși plătiți, iar plecarea de pe pagină nu-l oprește: serverul îl termină și îl salvează (§28) |

---

## 1. Scop și limite

Task manager intern, tip Jira-light: utilizatori + RBAC, proiecte, task-uri cu prioritate, kanban configurabil cu drag & drop, comentarii + atașamente, istoric modificări, alerte deadline, productivitate per dezvoltator/proiect. Fără integrări externe, fără mobil, fără LLM în v1. După v1.2, un chat care răspunde din datele aplicației se construiește pe pași, cu modelele AI ca singura integrare externă; regulile lui sunt în §19, §20, §21, §22, §23 și §24.

Constrângeri care au ghidat deciziile:
- **Un singur dezvoltator**, timp limitat → preferăm convenții clare și puțin ceremonial față de flexibilitate maximă.
- **Intern, o singură instanță** → fără multi-tenancy, fără scalare orizontală în v1 (dar fără decizii care o blochează).
- **Trebuie să convingă** → calitate vizibilă: rapid, fără bug-uri, loguri bune.

---

## 2. Stack și versiuni

| Componentă | Versiune | Motiv |
|---|---|---|
| .NET SDK | 10.0 (LTS, suport până nov. 2028) | LTS curent |
| EF Core + Npgsql | 10.x | pereche cu .NET 10 |
| PostgreSQL | 17.11, pe Alpine 3.24, cu `pgvector` 0.8.7 | stabil, suportat de Npgsql 10; imagine proprie, `database/Dockerfile` (§19.1) |
| Node.js | 22 LTS | cerut de Angular 22 |
| Angular | 22.x | curent (iunie 2026); upgrade la 24 LTS când apare |
| Angular Material + CDK | 22.x | aceeași versiune cu Angular |
| Seq | ultimul `datalust/seq` | gratuit pentru un singur utilizator |

Pachete NuGet cheie: `Npgsql.EntityFrameworkCore.PostgreSQL`, `Pgvector.EntityFrameworkCore` 0.3.0 (tipurile și distanțele `pgvector` în EF, prin `UseVector()`, §19.1), `Azure.AI.OpenAI` 2.1.0 (ultima stabilă; doar în Infrastructure, pentru `AzureEmbeddingModel`, §19.3), `Anthropic` 13.14.0 (SDK-ul oficial al Claude API; doar în Infrastructure, pentru `AnthropicChatModel`, §20.6), `Microsoft.ML.Tokenizers` 3.0.0 și `Microsoft.ML.Tokenizers.Data.Cl100kBase` (doar în Infrastructure: numără tokenii ca modelele OpenAI, ca un text lung să fie scurtat la limita lor, §19.5), `PdfPig` 0.1.16 (textul PDF-urilor, în namespace-ul `UglyToad.PdfPig`, licență Apache 2.0; doar în Infrastructure, pentru `FileText`, §26.4), `EFCore.NamingConventions`, `FluentValidation`, `Serilog.AspNetCore`, `Serilog.Sinks.Seq`, `Microsoft.AspNetCore.Authentication.JwtBearer`, `Swashbuckle.AspNetCore`, `Scrutor` (decoratori), `Testcontainers.PostgreSql`, `Respawn`, `xunit`, `NSubstitute`, `FluentAssertions`, `Microsoft.AspNetCore.SignalR.Client` (doar în `Kanabol.Api.Tests`, ca testele să se conecteze la hub ca un browser; decis 2026-11-07).

Pachete npm cheie: `@angular/*`, `@angular/material`, `@angular/cdk`, `@angular/localize`, `@microsoft/signalr`, `diff` (jsdiff, doar în chunk-ul task-urilor, pentru diferența descrierii din istoric, §4.4), `chart.js` 4.6.1 (fără wrapper Angular: un component `kb-chart` peste `<canvas>`, pentru rapoarte, cu doar piesele barelor înregistrate; grupul 18), `angular-eslint`, `typescript-eslint`, `prettier`, `vitest`, `husky`, `lint-staged`, `@commitlint/cli`, `@commitlint/config-conventional`. Fără pachet de markdown: descrierile și comentariile trec prin parserul propriu din `shared/ui/markdown-parser.ts` și `kb-markdown` (§16).

**Evităm**: MediatR și AutoMapper (ambele au trecut pe licență comercială în 2025), Moq (incidentul SponsorLink), Karma (abandonat de Angular), NgRx clasic (prea mult boilerplate pentru un singur dev).

---

## 3. Structura repo

```
kanabol/
├── .editorconfig                 # comun pentru C#, TS, JSON, YAML
├── .gitignore
├── .gitattributes                # eol=lf pentru scripturi
├── .husky/                       # hook-uri git (vezi §14)
├── .lintstagedrc.json
├── .prettierignore
├── commitlint.config.js
├── package.json                  # doar tooling de repo (husky, lint-staged, commitlint, prettier)
├── compose.yaml                  # servicii comune
├── compose.override.yaml         # dev (porturi expuse, volume locale) — încărcat automat
├── compose.prod.yaml             # prod (nginx, fără porturi inutile)
├── .env.example
├── database/
│   └── Dockerfile                # PostgreSQL cu pgvector, construit de compose și de teste (§19.1)
├── scripts/
│   ├── setup.sh                  # instalare tooling + git config (rulat o dată după clone)
│   ├── verify.sh                 # ce rulează hook-ul: lint + teste
│   ├── test-all.sh               # suita completă back + front
│   ├── require-docker.sh         # oprește cu mesaj clar când Docker e oprit
│   ├── make-certs.sh             # CA proprie + certificatul serverului (§13.4)
│   ├── seq-retention.sh          # retenția de 30 de zile în Seq, o dată per volum
│   └── check-*.sh                # verificările de acceptanță ale grupurilor din Tasks.md (§14.7)
├── docs/
│   ├── SPEC.md                   # acest fișier
│   ├── UI_UX_SPEC.md             # spec-ul vizual, copie a notei din vault
│   ├── tls.md                    # cum se importă CA-ul pe stațiile colegilor
│   ├── images/                   # imaginile din UI_UX_SPEC.md
│   └── adr/                      # copii ale deciziilor din Obsidian, numerotate
├── CLAUDE.md                     # indică spre vault + SPEC; reguli de git
├── .claude/
│   └── rules/                    # notele pe funcționalități: backend-*.md și frontend-*.md, fiecare cu `paths:`
├── backend/
│   ├── CLAUDE.md                 # comenzi de build/run/test/migrare pentru backend
│   ├── Kanabol.sln
│   ├── Directory.Build.props     # setări comune tuturor proiectelor
│   ├── Directory.Packages.props  # versiuni de pachete centralizate
│   ├── Dockerfile
│   ├── src/
│   │   ├── Kanabol.Domain/
│   │   ├── Kanabol.Application/
│   │   ├── Kanabol.Infrastructure/
│   │   └── Kanabol.Api/
│   └── tests/
│       ├── Kanabol.Domain.Tests/
│       ├── Kanabol.Application.Tests/
│       └── Kanabol.Api.Tests/      # integrare: WebApplicationFactory + Testcontainers
└── frontend/
    ├── CLAUDE.md                 # comenzi serve/test/lint pentru frontend
    ├── angular.json
    ├── package.json
    ├── eslint.config.js
    ├── .prettierrc
    ├── .lintstagedrc.json        # lint-staged pentru frontend (§14.5)
    ├── proxy.conf.json           # ng serve → API local
    ├── Dockerfile
    ├── nginx-app.conf            # ce au comun dev și prod (§13.2)
    ├── nginx.conf                # dev: portul 80
    ├── nginx.prod.conf           # prod: 443, plus redirect de pe 80
    └── src/
```

Numele proiectului e **Kanabol**: namespace C# `Kanabol.*`, proiect Angular `kanabol` (prefix selector `kb`), imagini Docker `kanabol-api` / `kanabol-web`.

Fiecare nivel are un `CLAUDE.md` scurt, cu comenzi și reguli locale (deja existent). Cel din root trimite spre vault și spre `docs/SPEC.md`; `backend/CLAUDE.md` și `frontend/CLAUDE.md` se actualizează pe măsură ce apar comenzi noi (teste, migrări, lint) — ele sunt „cheat sheet”-ul, SPEC-ul e motivația. Țin doar ce îi trebuie oricărei sesiuni pe partea lor și rămân sub 200 de rânduri.

Notele unei funcționalități (endpoint-urile ei, regulile, capcanele) stau în `.claude/rules/`, într-un fișier al ei, `backend-<nume>.md` sau `frontend-<nume>.md`, care începe cu `paths:`: Claude Code îl încarcă doar când citește sau schimbă un fișier de sub acele căi. Un fișier fără `paths:` s-ar încărca în fiecare sesiune, deci fiecare îl are. O funcționalitate nouă primește un fișier acolo, nu o secțiune în `CLAUDE.md`. „Notele backend-ului” din `scripts/check-*.sh` înseamnă `backend/CLAUDE.md` împreună cu fișierele `backend-*.md`, citite ca unul singur; la fel pentru frontend.

---

## 4. Backend — arhitectură

### 4.1 Clean Architecture, patru proiecte

```
Kanabol.Api ──────────► Kanabol.Application ◄────── Kanabol.Infrastructure
                              │
                              ▼
                        Kanabol.Domain
```

Regula dependențelor: săgețile merg doar spre interior. `Domain` nu referă nimic. `Application` referă doar `Domain`. `Infrastructure` implementează interfețele din `Application`. `Api` le leagă pe toate prin DI.

| Proiect | Conține | Nu conține |
|---|---|---|
| **Domain** | Entități, value objects, enum-uri, domain events, excepții de domeniu, reguli invariante (metode pe entități) | EF, HTTP, DI, orice pachet extern |
| **Application** | Commands/Queries + handlere, DTO-uri, validatoare FluentValidation, interfețe (`IAppDbContext`, `IFileStorage`, `IClock`, `ICurrentUser`, `IBoardNotifier`), `Result<T>`, autorizare la nivel de proiect | Implementări de infrastructură |
| **Infrastructure** | `AppDbContext`, configurări EF, migrări, `FileStorage` pe disc, JWT, hashing parole, `SystemClock`, background jobs (alerte) | Logică de business |
| **Api** | Controllers, filtre, middleware (correlation id, exception handler), `Program.cs`, autorizare pe permisiuni, SignalR hubs și notifier-ul lor (`HubBoardNotifier` peste `IHubContext`, §9; Infrastructure nu poate depinde de Api; decis 2026-11-07) | Logică de business, acces direct la DbContext |

### 4.2 CQRS light (fără MediatR)

Fiecare caz de utilizare e o clasă `Command` sau `Query` cu un handler dedicat. Controllers injectează handlerul direct — fără dispatcher, fără reflecție.

```csharp
// Application/Abstractions/Messaging/
public interface ICommand<TResult> { }
public interface IQuery<TResult> { }

public interface ICommandHandler<in TCommand, TResult> where TCommand : ICommand<TResult>
{
    Task<Result<TResult>> Handle(TCommand command, CancellationToken ct);
}

public interface IQueryHandler<in TQuery, TResult> where TQuery : IQuery<TResult>
{
    Task<Result<TResult>> Handle(TQuery query, CancellationToken ct);
}
```

```csharp
// Application/Features/Tasks/Commands/MoveTask/
public sealed record MoveTaskCommand(Guid TaskId, Guid TargetColumnId, int Position) : ICommand<Unit>;

public sealed class MoveTaskCommandValidator : AbstractValidator<MoveTaskCommand> { ... }

public sealed class MoveTaskCommandHandler(
    IAppDbContext db,
    ICurrentUser currentUser,
    IProjectAccess projectAccess,
    IClock clock) : ICommandHandler<MoveTaskCommand, Unit>
{
    public async Task<Result<Unit>> Handle(MoveTaskCommand cmd, CancellationToken ct)
    {
        var task = await db.TaskItems
            .Include(t => t.History)
            .FirstOrDefaultAsync(t => t.Id == cmd.TaskId, ct);
        if (task is null) return TaskErrors.NotFound(cmd.TaskId);

        var access = await projectAccess.EnsureRealMemberAsync(task.ProjectId, currentUser.Id, ct); // orice schimbare cere apartenența reală (§4.4)
        if (access.IsFailure) return access.Error;

        task.MoveTo(cmd.TargetColumnId, cmd.Position, currentUser.Id, clock.UtcNow); // ridică TaskMovedEvent
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}
```

Reguli:
- Un handler = o tranzacție = un `SaveChangesAsync`. `DbContext` este Unit of Work; **nu** facem Repository generic peste EF (abstracție inutilă). `IAppDbContext` expune doar `DbSet`-urile și `SaveChangesAsync`. Excepția: crearea unui task își ia numărul prin `ITaskNumbers.SaveNewTaskAsync`, care deschide singură tranzacția (§5.1).
- Queries citesc cu `AsNoTracking()` și proiectează direct în DTO (`Select(t => new TaskItemDto(...))`). Fără a încărca entități pentru citire.
- Validarea de **formă** (câmpuri obligatorii, lungimi) stă în `AbstractValidator<T>` și rulează printr-un decorator de handler (Scrutor). Validarea de **business** (ex. „nu poți atribui unui non-membru”) stă în entitate sau handler și întoarce `Result.Failure`.
- Mapping manual (constructor de DTO sau metodă statică `FromEntity`). Fără AutoMapper.

### 4.3 Pattern-uri folosite în backend

| Pattern | Unde | De ce |
|---|---|---|
| **Result pattern** | `Application` returnează `Result<T>` cu `Error(Code, Message, ErrorType)` | Erorile așteptate (not found, forbidden, conflict) nu sunt excepții; API le mapează la ProblemDetails |
| **Domain events** | Entitățile acumulează `IDomainEvent`; un `SaveChangesInterceptor` le publică după commit | Decuplează istoricul, alertele, SignalR de handlere |
| **Decorator** (prin Scrutor) | `ValidationDecorator<TCommand>`, `LoggingDecorator` în jurul handlerelor | Cross-cutting fără MediatR pipeline |
| **Options pattern** | `JwtOptions`, `StorageOptions`, `AlertsOptions` cu `ValidateDataAnnotations().ValidateOnStart()` | Config tipată, eșuează la pornire dacă lipsește ceva |
| **Strategy** | `IPasswordHasher`, `IFileStorage` | Înlocuibile fără a atinge Application |
| **Aggregate** (ușor) | `TaskItem` deține `Comments`, `Attachments`, `History`; `Project` deține `Members`, `Columns` | Invariantele se aplică într-un singur loc |
| **Specification** | **nu** în v1 | Filtrele de query stau în handler; dacă apar duplicate, extragem metode de extensie `IQueryable` |
| **Background service** | `OverdueTasksWorker : BackgroundService` cu `PeriodicTimer`, în `Infrastructure`, pornit după migrații: la pornire și apoi la fiecare `Alerts:OverdueCheckInterval` rulează `NotifyOverdueTasksCommand` din `Application`, într-un scope propriu. O alertă pe task și pe om, o singură dată; o rulare care pică e logată și nu oprește worker-ul | Alerte deadline in-app, fără scheduler extern |
| **Domain event handlers** pentru notificări | `TaskAssignedEvent` → `Notification(TaskAssigned)` pentru cei nou adăugați, fără cel care face schimbarea; `CommentAddedEvent` → `Notification(CommentAdded)` pentru asignații și creatorul task-ului care sunt membri activi, fără autor; ambele → `NotificationCreatedEvent` → SignalR `user:{id}`. `Message` e în engleză, ca API-ul | Clopoțelul e util din prima zi, nu doar la întârzieri |

### 4.4 Autorizare

**Nivel aplicație — permisiuni.** Codul verifică permisiuni, niciodată nume de roluri. Lista inițială (constante în `Kanabol.Domain.Authorization.Permissions`):

```
users.manage        roles.manage        projects.create
projects.view_all   projects.manage     tasks.create
tasks.archive       reports.view        settings.manage
columns.manage      chat.use            chat.costs
chat.choose_model
```

`chat.use` (grupul 25) e a căutării după sens și, din pasul 2, a chat-ului. Citește singură peste toate proiectele, fără `projects.view_all`, deci se dă doar cui are voie să vadă tot (§19.6). Din pasul 3 dă în chat și cifrele rapoartelor, fără `reports.view`; pagina Rapoarte și endpoint-urile ei rămân cu `reports.view` (§21.3).

`chat.costs` (grupul 28) arată cât au costat chat-ul și vectorizarea și limita lunară. Nu arată textul niciunei întrebări, doar apeluri, tokeni și dolari, din `GET /api/chat/costs` (§23.4). Adminul o are prin seed; un alt rol o primește doar dacă i-o dă cineva.

`chat.choose_model` (grupul 33) alege modelul de chat la o conversație nouă, din token (§25.4); cine are doar `chat.use` întreabă cu modelul prestabilit. Merge doar împreună cu `chat.use`: singură nu deschide nicio rută. Adminul o are prin seed; pe ecranul rolurilor stă între `chat.use` și `chat.costs` (§25.7).

`tasks.create` se verifică pe lângă apartenența la proiect: creezi task-uri doar în proiectele în care ești membru și doar dacă rolul tău are permisiunea (UI §7.4). Apartenența e cea reală, un rând în `project_members`, nu cea derivată din `projects.view_all` sau `projects.manage`: cine administrează un proiect străin se adaugă întâi ca membru. Un rol poate deci vedea un proiect fără să poată adăuga task-uri în el.

**Schimbarea unui task.** Orice schimbare a unui task (titlu, descriere, asignați, prioritate, deadline, mutare, arhivare) cere aceeași apartenență reală ca la creare: rând în `project_members` și cont activ (`IProjectAccess.EnsureRealMemberAsync`). `projects.view_all` și `projects.manage` citesc, dar schimbă abia după ce se adaugă ca membri. Restaurarea cere `tasks.archive` (pe endpoint, din token) și să vadă proiectul, ca un admin să restaureze fără să intre în proiect. Într-un proiect arhivat orice schimbare primește 409 `Project.Archived`.

**Regulile fiecărui endpoint** (task-uri, coloane și board, coloanele fixe, estimarea, pauza și întoarcerea înaintea lui „În lucru”, timpul lucrat, „Arhivate”, setările generale, comentarii și atașamente, istoric, notificări, panoul principal) sunt în cod și în testele lui. Tabelele endpoint-urilor sunt în `.claude/rules/backend-*.md`, câte un fișier pe funcționalitate (§3), iar regulile de produs în `_Overview.md` și `Decisions/` din vault („Coloane fixe pe board”, „Timp lucrat în programul de lucru”). Două reguli de autorizare de ținut minte: coloanele le schimbă ownerul, `projects.manage` sau un membru real cu `columns.manage`, iar pe un task arhivat comentariile, fișierele și istoricul se văd doar cu `tasks.archive`.

**Un utilizator are exact un rol** (`users.role_id`, NOT NULL). Rolul grupează permisiuni (`role_permissions`). Dacă cineva are nevoie de drepturi combinate, adminul creează un rol nou — nu atribuim mai multe roluri aceleiași persoane. Schimbarea rolului invalidează refresh token-urile utilizatorului (permisiunile din JWT se reîmprospătează la următorul login/refresh).

Permisiunile ajung în JWT ca claims `permission`. Pe API: `[HasPermission(Permissions.ProjectsViewAll)]` — un `IAuthorizationPolicyProvider` custom construiește politica `Permission:<name>` la cerere, fără să le înregistrăm pe fiecare în `Program.cs`.

**Cine poate da ce.** Nimeni nu dă mai mult decât are. Un rol se creează, se editează sau se șterge doar de cineva care are toate permisiunile lui, cele vechi și cele noi (403 `Role.PermissionsBeyondYours`). Un utilizator primește, la creare sau la schimbarea rolului, doar un rol ale cărui permisiuni le are apelantul (403 `User.RoleBeyondYours`), iar nimeni nu editează, nu mută în alt rol și nu dezactivează pe cineva care are permisiuni în plus față de el (403 `User.PermissionsBeyondYours`). Altfel `users.manage` singur ar duce la `Admin`, iar `roles.manage` ar putea goli rolul cuiva aflat mai sus, ca apoi să-l dezactiveze. `GET /api/users/assignable-roles` întoarce rolurile pe care apelantul le poate da. Adminul are toate permisiunile, deci limita nu-l atinge.

**Cont dezactivat sau retrogradat.** Administrarea utilizatorilor și a rolurilor nu se încrede în token: `CurrentPermissions` recitește din baza de date utilizatorul și permisiunile lui la fiecare cerere (401 `Auth.SessionEnded` dacă e dezactivat, 403 `Auth.PermissionRequired` dacă permisiunea a dispărut, 403 `Auth.PasswordChangeRequired` dacă `MustChangePassword` e activ, de pildă după o resetare), iar dezactivarea și resetarea parolei închid sesiunile (refresh token-urile sunt revocate). Celelalte endpoint-uri se bazează pe claims din access token, deci un cont dezactivat, retrogradat sau cu parola resetată le mai poate apela până expiră token-ul, cel mult 15 minute (§4.5). Acceptat așa în v1, pe 2026-11-05.

**Reactivare și resetare de parolă.** Amândouă cer `users.manage` și respectă limita de mai sus (403 `User.PermissionsBeyondYours`). `POST /api/users/{id}/activate` readuce utilizatorul cu rolul și parola de dinainte, fără sesiune nouă. `POST /api/users/{id}/reset-password` primește o parolă inițială (politica din §4.5), pune `MustChangePassword = true`, golește `failed_login_attempts` și `locked_until` și revocă refresh token-urile, într-o singură salvare; pe un cont dezactivat e permisă și nu-l reactivează. Nimeni nu-și resetează propria parolă pe calea asta (403 `User.OwnPasswordReset`): `change-password` cere parola curentă tocmai ca un access token furat să nu poată prelua contul.

**Nivel proiect — rol pe proiect.** `ProjectMember(ProjectId, UserId, ProjectRole)` cu `ProjectRole = Owner | Member`. Verificat în handler prin `IProjectAccess`:
- `EnsureMemberAsync(projectId, userId)` — trece dacă e membru **sau** are `projects.view_all` **sau** `projects.manage` (cine poate administra orice proiect îl poate și vedea).
- `EnsureOwnerAsync(projectId, userId)` — trece dacă e owner **sau** are `projects.manage`.

Refuzul e un 403 ProblemDetails: `code: Auth.PermissionRequired` pentru o permisiune lipsă (numele permisiunii apare doar în log, la `Warning`, nu în răspuns), `Project.MemberRequired` / `Project.OwnerRequired` pentru rolul pe proiect, `Column.ManagerRequired` pentru cine nu poate schimba coloanele. `IProjectAccess` răspunde din baza de date, despre `userId`-ul primit, nu din claims: refuză utilizatorii dezactivați, nu verifică dacă proiectul există (handlerul răspunde 404 înainte) și păstrează owner-ii unui proiect arhivat.

**Owner dezactivat.** Dezactivarea unui cont nu se refuză pentru proiectele lui: un admin poate dezactiva pe cineva care pleacă fără să-i predea întâi fiecare proiect. Token-ul încă valid al unui owner dezactivat nu mai deschide proiectul (`IProjectAccess` refuză conturile dezactivate, 403), iar el rămâne în lista de membri cu chip-ul „Dezactivat”. „Mereu un owner” înseamnă un owner **activ**: `RemoveMember` și `ChangeMemberRole` numără doar ownerii activi care rămân, deci un owner nu poate ieși sau coborî la membru când singurul alt owner e dezactivat (409 `Project.LastOwner`); handlerul dă entității id-urile membrilor activi. Un proiect rămas fără owner activ prin dezactivare se administrează prin `projects.manage`, care adaugă întâi un owner nou.

Invariante:
- `Project` are mereu cel puțin un owner activ (verificat în `Project.RemoveMember` / `ChangeMemberRole`, cu id-urile membrilor activi de la handler; §4.4 „Owner dezactivat”). La cereri simultane ține `xmin`-ul proiectului: o schimbare a membrilor salvează și proiectul (`AuditingInterceptor`), deci din doi owneri care se scot unul pe altul în același timp al doilea primește 409 `Project.ChangedMeanwhile` și nu schimbă nimic (§5.3).
- Rolul `Admin` (`is_system = true`) nu poate fi șters, redenumit sau lipsit de permisiuni.
- Ultimul utilizator cu rolul `Admin` nu poate primi alt rol și nu poate fi dezactivat (verificat în handlerele `ChangeUserRole` și `DeactivateUser`, prin `LastAdminGuard`). O numărare nu ajunge când cererile se suprapun: `Role.HoldersVersion` crește de câte ori cineva pleacă din rol și e concurrency token, la fel `users.role_id` și `users.is_active`, deci a doua din două salvări simultane, sau una făcută pe o citire veche, primește 409 `User.ChangedMeanwhile`.
- Utilizatorii nu se șterg, se dezactivează (`is_active = false`): rămân referențiați din istoric, comentarii și rapoarte.

### 4.5 Autentificare

**Token-uri**

- `POST /api/auth/login` → access token JWT (15 min, în body) + refresh token (7 zile) în cookie `refresh_token`: `HttpOnly; Secure; SameSite=Strict; Path=/api/auth`.
- Access token-ul are claims `sub`, `permission` (câte unul pe permisiune) și `must_change_password`, doar când e cazul. E semnat HS256 și se validează fără toleranță de ceas.
- `POST /api/auth/refresh` rotește refresh token-ul (cel vechi devine invalid; refolosirea unuia invalidat revocă toată familia — detecție de furt). Două cereri simultane cu același token contează tot ca refolosire: `revoked_at` e concurrency token, deci a doua salvare nu mai găsește rândul.
- `POST /api/auth/logout` revocă familia sesiunii curente și șterge cookie-ul. Răspunde 204 și fără cookie.
- Login, refresh și logout sunt anonime, pentru că sunt tot ce-i rămâne unui client cu access token-ul expirat. Cookie-ul dovedește cine cheamă, iar `SameSite=Strict` îl ține departe de alte site-uri.
- Refresh token-urile se stochează hash-uite (SHA-256) în `refresh_tokens`. Curățarea: `RefreshTokensCleanupWorker` în Infrastructure, ca `OverdueTasksWorker` (după `DatabaseInitializer`, la pornire și apoi la fiecare `Auth:RefreshTokenCleanupInterval`, implicit o zi, cel puțin o oră; `Auth:RefreshTokenCleanupEnabled` false în testele API-ului), un singur `DELETE` pe rândurile expirate sau revocate de peste 30 de zile, cu numărul șters în log.
- Frontend ține access token-ul **doar în memorie** (semnal în `AuthStore`), niciodată în `localStorage`.
- SignalR primește token-ul prin query string `access_token` la handshake (standard), citit doar sub `/hubs` și doar când numele lui e în adresă exact cum a fost trimis (ASP.NET decodează `access%5Ftoken` în același nume, pe care redactarea din §8.1 nu l-ar vedea); sub `/api` nu deschide nimic. O conexiune se închide când îi expiră token-ul (`CloseOnAuthenticationExpiration`, `Close` cu `allowReconnect`), iar clientul se reconectează cu unul proaspăt, reîmprospătat când mai are cel mult 30 s, socotite din durata lui (`exp` minus `iat`) de la primire, nu din ceasul calculatorului, pe care API-ul, fără toleranță, l-ar prinde nesincronizat.
- Cookie-ul de refresh e al browserului, comun tab-urilor: când `sub`-ul token-ului primit la refresh nu e utilizatorul autentificat în tab (altcineva a intrat în cont în alt tab), tab-ul își încheie sesiunea.

**Parole**

- `Microsoft.AspNetCore.Identity.PasswordHasher<User>` (PBKDF2, fără pachetul Identity complet).
- Politică: minim 10 caractere, maxim 256 (ca nimeni să nu pună serverul să hash-uiască un body întreg) și în afara listei `Features/Auth/common-passwords.txt`.
- `POST /api/auth/change-password` cere parola curentă, iar cea nouă trebuie să difere. Revocă toate refresh token-urile și pornește o sesiune nouă pentru dispozitivul curent, într-o singură salvare, apoi răspunde ca login-ul.
- O parolă curentă greșită e 400 pe câmpul `currentPassword`, nu 401, la care frontend-ul ar încerca un refresh, și se numără la lockout.
- Cât timp `MustChangePassword` e activ, token-ul deschide doar endpoint-urile publice și pe cele marcate `[AllowedBeforePasswordChange]` (`change-password` și `me`). Restul răspund 403 `Auth.PasswordChangeRequired`.

**Login refuzat**

- Un singur răspuns, 401 `Auth.InvalidCredentials`, pentru parolă greșită și pentru cont inexistent, dezactivat sau blocat, cu același timp de răspuns. Motivul real apare doar în loguri.
- Lockout: 15 minute după 10 eșecuri (`failed_login_attempts`, `locked_until`). Contorul crește într-un singur `UPDATE` pe rândul curent, ca încercările trimise simultan să nu se suprascrie.
- Rate limiting pe `/api/auth/login`: 5 încercări / minut / IP (`AddRateLimiter`, fixed window), cu răspuns 429 ProblemDetails `Auth.TooManyLoginAttempts` și `Retry-After`.
- Adresa clientului vine din `X-Forwarded-For`, doar pentru conexiuni din rețele private, unde stă nginx. nginx suprascrie header-ul pe `/api/` și pe `/hubs/`, deci clientul nu-și poate alege adresa (§13.2).

**Restul**

- `GET /api/auth/me` întoarce utilizatorul și permisiunile, citite din DB, nu din token.
- Orice controller cere un utilizator autentificat, dacă nu are `[AllowAnonymous]` (`MapControllers().RequireAuthorization()`), deci un atribut uitat închide endpoint-ul, nu-l deschide.

### 4.6 Erori

- Handlere: `Result.Failure(Error)` cu `ErrorType ∈ { Validation, NotFound, Conflict, Forbidden, Unauthorized, Failure, Unavailable }`. `Unavailable` (grupul 25) e pentru un serviciu de care cererea are nevoie și care n-a răspuns, cum e modelul de vectorizare (§19.6): merită încercat din nou.
- Controllers: extensie `result.ToActionResult()` → 200/201/204 sau `ProblemDetails` cu 400/404/409/403/401/503.
- Excepții neașteptate: `IExceptionHandler` global → 500 ProblemDetails cu `traceId` și `correlationId`, logate la `Error`. Detaliile excepției nu ies din API în prod.
- Validation → 400 cu `ValidationProblemDetails` (`errors: { field: [messages] }`).

---

## 5. Model de domeniu și EF Core (code first)

### 5.1 Entități principale

```
Role ──< RolePermission >── Permission
Role ──< User ──< RefreshToken
User ──< ProjectMember >── Project ──< BoardColumn
Project ──< TaskItem ──< Comment
                     ├──< Attachment
                     ├──< TaskHistoryEntry
                     ├──< Notification (overdue etc.)
                     └──< TaskEmbedding (vectorii, §19.2)
```

- `User`: `Email` (unic, păstrat cu litere mici), `DisplayName`, `PasswordHash`, `RoleId` (exact un rol; concurrency token, §4.4), `IsActive` (și el concurrency token, §4.4), `FailedLoginAttempts`, `LockedUntil?`, `MustChangePassword`.
- `Role`: `Name` (unic indiferent de majuscule, `ux_roles_lower_name`), `IsSystem` (true doar pentru `Admin`), `HoldersVersion` (crește când cineva pleacă din rol; concurrency token care ține invarianta ultimului `Admin`, §4.4), permisiuni prin `role_permissions`.
- `Project`: `Name`, `Key` (prefixul cheilor de task: 2–5 litere A–Z, scrise cu majuscule, unic și printre proiectele arhivate, `ux_projects_key`, ex. `KAN`; nu se schimbă după creare; 409 `Project.KeyTaken`), `Description?` (cel mult 2.000 de caractere, cu rânduri noi și tab-uri), `NextTaskNumber` (contorul din care se alocă numerele de task), `ArchivedAt?`, `ArchivedById?`; deține `Members` și `Columns` (la creare cele patru coloane fixe, Backlog / În lucru / În pauză / Gata, §4.4; până la grupul 22 erau De făcut / În lucru / Gata cu `is_done`).
- `TaskItem` (nu `Task`, ca să nu se bată cu `System.Threading.Tasks.Task`): `Number` (unic în proiect, alocat crescător la creare dintr-un singur `UPDATE projects SET next_task_number = next_task_number + 1 … RETURNING`, în tranzacția creării), `Title` (cel mult 300 de caractere), `Description` (markdown de bază, stocat ca text, cel mult 20.000 de caractere), `Priority` (enum `Low|Medium|High|Critical`), `DueDate?`, `Assignees` (oricâți membri activi ai proiectului, în tabela `task_assignees`), `ColumnId`, `Position`, `CompletedAt?`, `ArchivedAt?`, `ArchivedById?`, `EstimatedMinutes?` (15–60.000), `WorkedSeconds`, `WorkStartedAt?`, `PauseReason?` (cel mult 500 de caractere) și `ReturnReason?` (cel mult 500 de caractere, din grupul 32: motivul întoarcerii înaintea lui „În lucru”, ținut cât task-ul stă în coloana în care a fost întors). Cheia afișată e `{Project.Key}-{Number}`, ex. `KAN-123`. Numărul rămâne și după arhivare, nu se refolosește.
- `BoardColumn`: `Name`, `Position`, `Kind` (`Backlog | InProgress | Paused | Done | Custom`, ca text; din grupul 22 în locul lui `IsDone`, §4.4 „Coloanele fixe”; intrarea unui task în coloana `Done` setează `CompletedAt`, ieșirea îl anulează). Fără WIP limit în v1.
- `TaskHistoryEntry`: `Field`, `OldValue`, `NewValue`, `ChangedById`, `ChangedAt`. Entitatea `TaskItem` o adaugă singură în metodele de modificare (`Rename`, `ChangeDescription`, `MoveTo`, `Assign`, `SetPriority`, `SetDueDate`, `Archive`, `Restore`) — istoricul e garantat, nu depinde de handler. O valoare care nu se schimbă nu scrie nimic, iar crearea nu scrie istoric.
- `Notification`: `UserId`, `Type` (enum `TaskOverdue|TaskAssigned|CommentAdded`), `TaskId?`, `Message`, `CreatedAt`, `ReadAt?`. Cine le produce e în §4.3: worker-ul pentru `TaskOverdue`, handlerele de domain events pentru celelalte două. Livrate exclusiv in-app (listă + clopoțel + push prin SignalR). **Nu** definim `IEmailSender` sau alt canal în v1; dacă apare nevoia, se adaugă atunci ca un consumer suplimentar al acelorași domain events.
- `WorkSchedule` (grupul 22): programul de lucru, un singur rând în `work_schedules`: `WorkDays` (zilele ISO, `work_days` ca text, „1,2,3,4,5”), `StartTime` și `EndTime` (`start_time`, `end_time`, de tip `time`), `UpdatedAt`, `UpdatedById?`; migrarea îl pune cu luni–vineri, 08:30–16:30 (§4.4 „Setările generale”).
- `TaskEmbedding` (grupul 25, `Domain/Search`): vectorul unui text din task, în `task_embeddings`: `TaskId` (cascadă: rândul pleacă odată cu task-ul), `Source` (enum `Task`, `Comment` sau `File`, ca text), `CommentId` și `AttachmentId` (cascadă, din pasul 6) și `Chunk`, `Content` (textul trimis la model), `Embedding` (în Domain o listă de `float`, în bază `vector` fără lungime fixă, prin conversia din configurația EF), `Model` (numele modelului, nu al deployment-ului), `EmbeddedAt`. Se face prin `OfTask`, `OfComment` sau `OfFile`, iar `ck_task_embeddings_source` ține coloanele fiecărei surse. Un rând pe textul task-ului (`ux_task_embeddings_task_id`, parțial), pe comentariu (`ux_task_embeddings_comment_id`) și pe bucată de fișier (`ux_task_embeddings_attachment_id_chunk`); §26.5. `Replace` îl reface pentru alt text sau alt model.
- `AttachmentText` (grupul 30, `Domain/Search`): ce a dat citirea unui fișier pentru căutare, în `attachment_texts`, un rând pe fișier citit: `AttachmentId` (unic, cascadă), `State` (`Read`, `NoText`, `Unreadable`, ca text), `Chunks`, `IsCut`, `ReadAt`. Nu ține niciun text; §26.4, §26.5. Distanța în LINQ: `EF.Property<Vector>(row, "Embedding").CosineDistance(intrebare)`, cu întrebarea ca `Vector` într-o variabilă locală (ca `float[]` ar pleca drept `real[]`, pe care `<=>` nu-l primește); §19.2.
- `EmbeddingCall` (grupul 25, `Domain/Search`): un apel la modelul de vectorizare, în `embedding_calls`, fără legătură cu alte tabele: `Purpose` (enum `Vectorization|Search`, ca text: vectorizarea task-urilor sau întrebarea unei căutări, §19.6), `Model` (numele modelului, ca lângă vectori), `TextCount` (cel puțin 1), `Tokens` (cât a numărat modelul pe tot apelul, cel puțin 0), `CostUsd` (cât a costat, în dolari, ca `numeric` fără limită de cifre; gol pe rândurile de dinainte de pasul 4, §23.3), `CalledAt`. Niciun text. Pentru calculatorul de costuri din pasul 4; §19.5.
- `ChatCall` (grupul 26, `Domain/Chat`): un apel la care modelul de chat a răspuns, în `chat_calls`, fără legătură cu alte tabele: `Model` (modelul care a răspuns, pentru că el dă prețul), tokenii despărțiți după preț, cel puțin 0 și fără să se suprapună: `InputTokens` (citiți la prețul de intrare), `OutputTokens`, `CacheWriteTokens` și `CacheReadTokens` (scriși în cache-ul de prompt al furnizorului și citiți din el, din pasul 4; 0 pe rândurile de dinainte, §23.7), `CostUsd` (cât a costat, ca la `EmbeddingCall`, §23.3), `CalledAt`. Niciun text. Pentru calculatorul de costuri din pasul 4; §20.7.
- `ChatConversation` (grupul 28, `Domain/Chat`): întrebări de chat salvate împreună, în `chat_conversations`: `UserId` (cine a început-o, singurul care o vede; cheie străină restrictivă, pentru că utilizatorii nu se șterg), `Title` (începutul primei întrebări, pe un rând, cel mult 80 de caractere, tăiat la ultimul cuvânt întreg, cu „…”), `StartedAt`, `LastAskedAt` (momentul celei mai noi întrebări; indexul `ix_chat_conversations_user_id_last_asked_at` dă lista cuiva, cele mai noi întâi), `Model?` (din grupul 33, id-ul modelului la care merg întrebările ei, ca `text`, gol pe cele de dinainte; `Add` refuză o întrebare pe alt model, iar `MoveTo` o mută pe modelul prestabilit, §25.4). Începe cu prima întrebare, care îi dă și modelul. Se șterge definitiv, cu întrebările ei; §23.1.
- `ChatQuestion` (grupul 28, `Domain/Chat`): o întrebare a unei conversații, cu ce a primit omul, în `chat_questions`: `ConversationId` (cascadă), `Question` (cel mult 1.000 de caractere, ca cererea de chat), `IncludeArchived`, `Answer` (gol la `RoundLimit` și `Refused`, și la un `Stopped` oprit înainte de text), `Outcome` (enum `Answered|CutShort|RoundLimit|Refused|Stopped`, ca text, mutat din Application în Domain; `Stopped` din grupul 35, §28.3), `Sources`, `Searches` și `Figures` (listele JSON din răspuns, cu numele adevărate, în coloane `jsonb`; Domain cere să fie liste, iar baza refuză un text care nu e JSON; `jsonb` păstrează conținutul, nu și ordinea cheilor), `SearchTokens`, `InputTokens` (tot ce a citit modelul de chat, și din cache-ul de prompt, §23.2), `OutputTokens`, `CostUsd` (suma apelurilor întrebării, ca `numeric` fără limită de cifre; gol pe întrebările salvate înaintea prețurilor, §23.2), `AskedAt`, `Model?` (din grupul 33, id-ul modelului cu care a fost pusă, ca `text`; cerut la una nouă, gol pe cele de dinainte, §25.4). §23.1–§23.3.
- `ChatSettings` (grupul 33, `Domain/Chat`): setările chat-ului din „Setări generale”, un singur rând în `chat_settings`, ca `work_schedules`, sub `ChatSettings.TheId`: `DefaultModel?` (id-ul modelului prestabilit ales de Admin, ca `text`, gol până la prima alegere), `UpdatedAt?`, `UpdatedById?`, cu `xmin` ca versiune. Migrarea `AddChatModels` îl pune fără model; §25.2.

**Arhivare, nu ștergere.** `DELETE /api/tasks/{id}` arhivează (`ArchivedAt = now`), nu șterge rânduri. Global query filter `HasQueryFilter(t => t.ArchivedAt == null)` pe `TaskItem`; comentariile, atașamentele și istoricul rămân intacte și intră în rapoarte. Admin (permisiunea `tasks.archive`) vede task-urile arhivate cu `?includeArchived=true` (handler cu `IgnoreQueryFilters()`) și le poate restaura (`POST /api/tasks/{id}/restore`). Nu există hard delete în API; curățarea fizică (dacă va fi vreodată nevoie) e o operațiune de DBA, nu o funcție de produs. Proiectele urmează aceeași regulă (`archived_at` pe `projects`).

### 5.1.1 Productivitate (feature `Reports`)

Nu e entitate; sunt trei queries read-only, filtrabile pe interval (`from`, `to`), pe proiect și pe utilizator. Pagina globală de rapoarte cere `reports.view`. Owner-ul unui proiect le vede fără permisiune, dar doar pentru proiectul lui, din tab-ul „Rapoarte” al paginii de proiect (UI §7.3): query-urile acceptă deci fie `reports.view`, fie owner pe `projectId`-ul din filtru, care devine obligatoriu în al doilea caz.

| Metrică | Definiție | Sursă |
|---|---|---|
| **Task-uri finalizate** | Număr de task-uri cu `completed_at` în interval, grupate pe asignat și pe proiect; serie pe săptămână/lună. Un task cu mai mulți asignați se numără la fiecare dintre ei, deci totalul pe oameni poate depăși totalul pe proiect, ceea ce pagina spune | `task_items.completed_at`, `task_assignees` |
| **Lead time / cycle time** | Lead: `completed_at − created_at`. Cycle: de la prima intrare a task-ului în „În lucru” până la `completed_at`; un task care n-a trecut prin ea pornește de la `created_at`. Plus timp mediu per coloană. Raportate ca medie și mediană | `task_history_entries` cu `field = 'ColumnId'` (reconstruim intervalele de ședere per coloană) |
| **Deadline** | Task-uri întârziate (`due_date < now` și neterminate), task-uri finalizate după deadline, rata de respectare = finalizate la timp / finalizate cu deadline | `due_date`, `completed_at` |

Toate exclud task-urile arhivate înainte de finalizare. Calculul se face în EF cu proiecții și `GroupBy`; dacă query-ul pe istoric devine lent, se materializează într-o tabelă `task_column_stays` (`task_id, column_id, entered_at, left_at`) întreținută din evenimentul `TaskMovedEvent` — decizie amânată până apar date reale.

Endpoint-urile sunt sub `/api/reports` (`completed`, `cycle-time`, `deadlines`, `work-time`), cu `from` și `to` obligatorii (cel mult 366 de zile), `projectId`, `userId` și `granularity`. Le citește cine are `reports.view`; fără ea, doar ownerul unui proiect, cu `projectId` dat. Clientul le arată în `features/reports/`, cu `kb-chart` din `shared/ui/` peste `chart.js`, încărcat cu `@defer` (UI §7.8).

### 5.2 Entitate de bază și audit

```csharp
public abstract class Entity
{
    public Guid Id { get; protected set; } = Guid.CreateVersion7(); // UUID v7: ordonabil în timp, index-friendly
    private readonly List<IDomainEvent> _domainEvents = [];
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents;
    protected void Raise(IDomainEvent e) => _domainEvents.Add(e);
    public void ClearDomainEvents() => _domainEvents.Clear();
}

public abstract class AuditableEntity : Entity
{
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedById { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public Guid? UpdatedById { get; set; }
}
```

Un `AuditingInterceptor : SaveChangesInterceptor` completează câmpurile de audit. Arhivarea (§5.1) e explicită pe `TaskItem` și `Project` prin `IArchivable { ArchivedAt, ArchivedById }` + global query filter, nu un soft delete generic pe toate entitățile — comentariile și istoricul nu se arhivează separat, ele urmează task-ul.

### 5.3 Configurare EF

- Un fișier `IEntityTypeConfiguration<T>` per entitate în `Infrastructure/Persistence/Configurations/`, aplicate cu `ApplyConfigurationsFromAssembly`. **Fără** data annotations pe entități (Domain rămâne curat).
- `UseNpgsql(...).UseSnakeCaseNamingConvention()` → toate tabelele/coloanele/indexurile în `snake_case` automat.
- Concurență optimistă: `builder.Property<uint>("Version").IsRowVersion()` pe `TaskItem`, `Project`, `BoardColumn` (mutările pe kanban concurente se rezolvă cu 409). Npgsql o mapează pe `xmin`; `UseXminAsConcurrencyToken` nu mai există în Npgsql 10. Separat, `IsConcurrencyToken()` pe `Role.HoldersVersion`, `User.RoleId` și `User.IsActive` (invarianta ultimului `Admin`, §4.4) și pe `RefreshToken.RevokedAt` (rotirea refresh token-ului, §4.5). O schimbare a membrilor salvează și proiectul, iar una a asignaților și task-ul, ca `xmin`-ul lor să prindă cererile simultane (409 `Project.ChangedMeanwhile`, `Task.ChangedMeanwhile`).
- Crearea unui task e singura salvare dintr-o tranzacție deschisă explicit (`ITaskNumbers`, §4.2). `DomainEventsInterceptor` ține evenimentele unei salvări făcute într-o tranzacție deschisă până la prima salvare de după commit, pe care `TaskNumbers` o face imediat, goală, ca nimeni să nu afle de un task necomis.
- Enum-uri stocate ca `text` (`HasConversion<string>()`) — lizibile în DB și în Seq, sigure la reordonare.
- Toate datele în `timestamptz` (`DateTimeOffset` în C#). Serverul lucrează în UTC; frontend-ul afișează local.
- `string` → `varchar(n)` explicit cu `HasMaxLength`; `Description` și `Comment.Body` → `text`.
- Migrări în `Infrastructure/Persistence/Migrations/`, nume descriptive: `20261104120000_AddTaskHistory`. Generate cu `dotnet ef migrations add <Name> -p src/Kanabol.Infrastructure -s src/Kanabol.Api`.
- Colația: migrarea `AddRomanianCollation` pune colația ICU `ro-x-icu` a PostgreSQL-ului (vine din `initdb` când serverul e construit cu ICU, cum sunt imaginile oficiale și imaginea bazei, construită peste `postgres:17.11-alpine3.24` (§19.1), deci fără `CREATE COLLATION`) prin `UseCollation("ro-x-icu")` în configurările EF, pe coloanele de text după care se sortează: `task_items.title`, `users.display_name`, `users.email`, `projects.name` și `roles.name`. Orice `OrderBy` pe ele, inclusiv `upper(display_name)` din §4.4, ordonează atunci Ă, Â, Î, Ș și Ț la locul lor, fără `.Collate()` în query-uri; indexurile pe acele coloane se refac cu colația.
- Reziliență la conexiune: `EnableRetryOnFailure()` pe Npgsql, ca prima cerere după un restart al PostgreSQL să nu mai dea 500 (`57P01` dintr-o conexiune moartă din pool, văzut de `check-release.sh` 1 în grupul 19b). Tranzacția explicită din `TaskNumbers` (§4.2) trece prin `CreateExecutionStrategy().ExecuteAsync`, ca strategia să nu refuze tranzacțiile deschise de mână; restul salvărilor nu se schimbă.
- Aplicare: în dev și prod la pornire (`Database:MigrateOnStartup=true`), suficient pentru o singură instanță. Dacă apar mai multe instanțe, trecem la `dotnet ef migrations bundle` rulat ca job separat.
- Seed: un `Admin` inițial (parolă din config/env la prima pornire, forțat schimbată la primul login) + permisiunile din constante, sincronizate la pornire (permisiunile noi din cod apar în DB automat).

---

## 6. Frontend — arhitectură

### 6.1 Structură

```
frontend/src/app/
├── app.config.ts            # providers: router, http (interceptors), animations, localize
├── app.routes.ts            # rute lazy per feature
├── app.ts / app.html        # shell
├── core/                    # o singură instanță, importat doar în app.config
│   ├── auth/                # AuthStore, auth-interceptor, auth-guard, permission-guard
│   ├── api/                 # ApiClient (base URL), error-interceptor, correlation-interceptor
│   ├── realtime/            # SignalR connection service
│   ├── notifications/       # NotificationsApi, modele, notificationText, kb-notification-line, BellStore, kb-notification-bell: navbar-ul nu importă un feature (grupul 17)
│   ├── logging/             # Logger, GlobalErrorHandler
│   └── layout/              # shell, navbar, sidenav
├── shared/                  # reutilizabil, fără stare; section.ts: Section, o parte a unei pagini citită separat, a panoului și a rapoartelor (grupul 18)
│   ├── ui/                  # componente prezentaționale generice (confirm-dialog, empty-state, stat-tile, chart, ...)
│   ├── pipes/
│   ├── directives/          # hasPermission
│   └── models/              # tipuri comune (Page<T>, ProblemDetails)
└── features/
    ├── auth/                # login, change-password
    ├── users/
    ├── roles/
    ├── projects/
    ├── board/               # kanban: board-page, column, task-card, cdk drag & drop
    ├── tasks/               # task-detail, comments, attachments, history, my-tasks-page, my-tasks-store și task-table, tabelul comun al listei și al „Task-urilor mele” (grupul 17a)
    ├── notifications/      # doar pagina, store-ul ei și rutele (grupul 17)
    ├── dashboard/           # panoul principal (grupul 17a)
    ├── settings/            # „Setări generale”: pagina programului de lucru, pentru settings.manage (grupul 22)
    ├── reports/             # pagina de rapoarte (report-filters, durations, report-csv), încărcată și de ruta „Rapoarte” a proiectului (grupul 18)
    └── chat/                # pagina de chat, pentru chat.use, și pagina de costuri, pentru chat.costs (grupul 29, §24)
```

Fiecare feature: `<feature>.routes.ts`, `<feature>-api.ts` (HTTP), `<feature>-store.ts` (state cu signals), `models.ts`, componente. Feature-urile nu se importă între ele direct; ce e comun urcă în `shared/`. Singura excepție e la nivel de rută: `projects.routes.ts` încarcă leneș (`loadComponent`) pagina de rapoarte din `features/reports/` pentru tab-ul „Rapoarte” al proiectului, cu proiectul fixat; componenta rămâne în chunk-ul ei, nu în bundle-ul inițial. Paginile placeholder (`PlaceholderPage` din `core/layout/pages.ts`, `features/projects/project-placeholder.ts`) au dispărut odată cu ultimele rute reale (grupul 18).

### 6.2 Pattern-uri folosite în frontend

| Pattern | Cum |
|---|---|
| **Smart / presentational** | `*-page` (container) injectează store-ul și pasează date prin `input()`/`output()`; componentele de sub nu injectează servicii de date |
| **Store per feature cu Signals** | `@Injectable({ providedIn: 'root' }) class BoardStore` cu `signal` privat + `computed` public + metode (`load`, `moveTask`). Fără NgRx |
| **Resource API pentru citiri** | `resource()` / `httpResource()` pentru încărcări dependente de un parametru (ex. board-ul proiectului curent); stare `loading/error` gratis |
| **Optimistic update** | Mutarea unui card actualizează semnalul imediat, apoi apelează API; la eroare face rollback și arată snackbar |
| **Facade API** | `*-api.ts` este singurul loc cu `HttpClient` pentru feature; întoarce `Observable<Dto>` tipat. `HttpClient` merge prin XHR (`withXhr()` în `app.config.ts`), nu prin fetch, ca upload-ul să-și raporteze progresul (§10; decis 2026-11-08) |
| **Interceptori funcționali** | `authInterceptor` (Bearer + refresh la 401, o singură dată, cu coadă; refresh-ul e serializat și între taburi cu `navigator.locks`, altfel două taburi pornite odată declanșează detecția de refolosire din §4.5), `correlationInterceptor` (`X-Correlation-Id`), `errorInterceptor` (ProblemDetails → mesaj) |
| **Route guards funcționali** | `authGuard`, `permissionGuard('projects.view_all')` |
| **Directivă `*kbHasPermission`** | Ascunde elemente din UI; **nu** e securitate, backend-ul verifică oricum |
| **`@defer`** | Pentru widget-uri grele (rapoarte, editor de descriere). Ce nu e nevoie la pornire stă în chunk-uri lazy; bugetul bundle-ului inițial din `angular.json` e 750 kB (avertisment) și 1 MB (eroare) |
| **OnPush peste tot** | Cu signals nu e nevoie de `ChangeDetectorRef`; setat ca default în `angular.json` → `schematics` |
| **Zoneless** | Default în Angular 21+ pentru proiecte noi; repo-ul e deja fără `zone.js`. Nu adăugăm niciodată `zone.js` înapoi |
| **`provideBrowserGlobalErrorListeners()`** | Deja în `app.config.ts`; `GlobalErrorHandler` (§8.3) se înregistrează ca `ErrorHandler` lângă el |

### 6.3 Kanban

`@angular/cdk/drag-drop`: `cdkDropListGroup` pe board, `cdkDropList` pe coloană, `cdkDrag` pe card. La `drop` → `BoardStore.moveTask(taskId, targetColumnId, index)` → `PATCH /api/tasks/{id}/position`. SignalR primește `TaskMoved` de la alți utilizatori și aplică în store (ignorat dacă provine de la propriul `connectionId`).

### 6.4 i18n

`@angular/localize`, locale sursă `ro`, texte în template cu atributul `i18n`. Extragere cu `ng extract-i18n`. Un singur build `ro` în v1; `en` se adaugă prin fișier `messages.en.xlf` fără schimbări de cod. Datele/numerele formatate cu pipe-uri Angular în `ro-RO`.

---

## 7. Convenții de naming

### 7.1 C#

| Element | Convenție | Exemplu |
|---|---|---|
| Namespace | `Kanabol.<Layer>.<Folder>` (file-scoped) | `Kanabol.Application.Features.Tasks.Commands.MoveTask` |
| Clase, records, enum, metode, proprietăți | PascalCase | `TaskItem`, `MoveTo()` |
| Interfețe | `I` + PascalCase | `IAppDbContext` |
| Câmpuri private | `_camelCase` | `_domainEvents` |
| Parametri, locale | camelCase | `targetColumnId` |
| Constante | PascalCase | `Permissions.ProjectsViewAll` |
| Metode async | sufix `Async` doar în interfețe de infrastructură; handlerele au `Handle` | `SaveChangesAsync`, `Handle` |
| Commands / Queries | `<Verb><Noun>Command` / `Get<Noun>[By…]Query` | `CreateTaskCommand`, `GetBoardQuery` |
| Handlere | `<Command>Handler` | `CreateTaskCommandHandler` |
| Validatoare | `<Command>Validator` | `CreateTaskCommandValidator` |
| DTO-uri (răspuns) | `<Noun>Dto`, `<Noun>SummaryDto` | `TaskItemDto` |
| Request body API | `<Verb><Noun>Request` | `CreateTaskRequest` |
| Domain events | `<Noun><PastTenseVerb>Event` | `TaskMovedEvent` |
| Erori | clasă statică `<Noun>Errors` | `TaskErrors.NotFound(id)` |
| Configurări EF | `<Entity>Configuration` | `TaskItemConfiguration` |
| Teste | `<Metodă>_<Scenariu>_<Rezultat>` | `Handle_WhenUserIsNotMember_ReturnsForbidden` |
| Fișiere | un tip public per fișier, numele fișierului = numele tipului | |

### 7.2 Bază de date (PostgreSQL)

| Element | Convenție | Exemplu |
|---|---|---|
| Tabele | `snake_case`, plural | `task_items`, `project_members` |
| Coloane | `snake_case` | `due_date`, `created_at` |
| PK | `id` (uuid v7) | |
| FK | `<entitate>_id` | `project_id`, `assigned_by_id` |
| Indexuri | `ix_<tabel>_<coloane>` (generat de EF) | `ix_task_items_project_id_column_id` |
| Unique | `ux_<tabel>_<coloane>` | `ux_users_email`, `ux_roles_lower_name` (pe `lower(name)`, creat cu SQL în migrare), `ux_projects_key`, `ux_task_items_project_id_number` |
| FK constraint | `fk_<tabel>_<tabel_referit>_<coloană>` (generat) | |
| Timestamp-uri | `timestamptz`, sufix `_at` | `completed_at` |
| Booleans | prefix `is_`/`has_` | `is_done`, `is_active` |
| Enum-uri | `text` | `priority = 'High'` |
| Join tables | numele ambelor entități | `role_permissions`, `project_members`, `task_assignees` |
| Arhivare | `archived_at`, `archived_by_id` | pe `task_items`, `projects` |

### 7.3 API REST

| Element | Convenție | Exemplu |
|---|---|---|
| Base path | `/api` (fără versiune în v1; `/api/v2` doar dacă e nevoie) | |
| Resurse | plural, kebab-case | `/api/projects/{id}/board-columns` |
| Acțiuni non-CRUD | sub-resursă sau verb explicit ca ultimul segment | `PATCH /api/tasks/{id}/position`, `POST /api/auth/refresh` |
| JSON | camelCase (default System.Text.Json) | `dueDate` |
| Paginare | `?page=1&pageSize=50` → `Page<T> { items, page, pageSize, totalCount }` | |
| Sortare / filtrare | `?sort=dueDate:desc&assigneeId=…` | |
| Coduri | 200 citire/update, 201 + `Location` creare, 204 ștergere, 4xx ProblemDetails | |
| SignalR hubs | `/hubs/board` | |
| Headers | `X-Correlation-Id` (in/out) | |

### 7.4 Angular / TypeScript

Urmăm style guide-ul Angular v20+ (fără sufixe `.component`/`.service` în numele fișierelor), cu descriptori acolo unde clarifică rolul:

| Element | Fișier | Clasă / simbol |
|---|---|---|
| Componentă | `task-card.ts` / `.html` / `.scss` | `TaskCard`, selector `kb-task-card` |
| Pagină (smart) | `board-page.ts` | `BoardPage` |
| Store | `board-store.ts` | `BoardStore` |
| API service | `tasks-api.ts` | `TasksApi` |
| Alte servicii | `logger.ts`, `realtime.ts` | `Logger`, `Realtime` |
| Guard / interceptor | `auth-guard.ts`, `auth-interceptor.ts` | `authGuard`, `authInterceptor` |
| Directive | `has-permission.ts` | `HasPermission`, selector `[kbHasPermission]` |
| Pipe | `relative-time-pipe.ts` | `RelativeTimePipe`, name `relativeTime` |
| Modele | `models.ts` per feature | `interface TaskItemDto` (oglindesc DTO-urile din API) |
| Rute | `<feature>.routes.ts` | `export const BOARD_ROUTES: Routes` |
| Teste | `task-card.spec.ts` | `describe('TaskCard')` |
| Variabile / funcții | camelCase; signals fără prefix/sufix | `tasks = signal<TaskItemDto[]>([])` |
| Constante globale | UPPER_SNAKE | `API_BASE_URL` |
| Inputs / outputs | `input()`, `output()` funcționale; outputs fără prefix `on` | `moved = output<MoveEvent>()` |
| Prefix selector | `kb` | |

### 7.5 Git

- Branch-uri: `feature/<kebab>`, `fix/<kebab>`, `chore/<kebab>`, `docs/<kebab>`.
- Commits: **Conventional Commits**, în engleză: `feat(board): drag and drop between columns`. Scopes: `api`, `web`, `db`, `auth`, `board`, `tasks`, `infra`, `ci`, `docs`. Verificat de `commitlint` în hook-ul `commit-msg`.
- Tag-uri de release: `v0.1.0` (SemVer).
- Mesajele de commit și PR-urile **nu menționează Claude** și nu conțin `Co-Authored-By` sau altă atribuire AI (regulă din `CLAUDE.md`).

---

## 8. Loguri

### 8.1 Backend — Serilog

- **Structurate**: message templates cu proprietăți numite, niciodată interpolare (analizorul CA2254 forțează asta). `Log.Information("Task {TaskId} moved to column {ColumnId} by {UserId}", …)`.
- **Destinații**: consolă (format lizibil în dev, JSON compact în prod — Docker le strânge) + **Seq** (`http://seq:5341`). Seq ține 30 de zile (setat o dată per volum, cu `scripts/seq-retention.sh`; retenția stă în volum).
- **Enrichers**: `FromLogContext`, `WithEnvironmentName`, `WithMachineName`, plus proprii: `CorrelationId`, `UserId`, `RequestPath`.
- **Request logging**: `app.UseSerilogRequestLogging()` — o linie per request cu metodă, path, status, durată. Înlocuiește logurile verbose ASP.NET.
- **Un logger al API-ului, nu cel static** (grupul 25): `UseSerilog(..., preserveStaticLogger: true)`, iar request logging-ul primește explicit loggerul din DI, pentru că altfel ar scrie în `Log.Logger`, care rămâne gol. Cu loggerul static, al doilea API pornit în același proces, cum fac testele căutării, lua logurile primului.
- **Niveluri**:

| Sursă | Dev | Prod |
|---|---|---|
| Default | Debug | Information |
| `Microsoft.AspNetCore` | Information | Warning |
| `Microsoft.EntityFrameworkCore.Database.Command` | Information (vezi SQL-ul) | Warning |
| `Kanabol.*` | Debug | Information |

- **Ce logăm**: fiecare command executat (nume, durata, succes/eșec — din `LoggingDecorator`), autentificări reușite/eșuate (cu `UserId`/email, fără parolă), permisiuni refuzate, job-urile de alerte (câte task-uri procesate), erori neașteptate cu stack trace.
- **Ce NU logăm**: parole, token-uri (nici hash-ul), conținutul atașamentelor, body-ul complet al request-urilor. Dacă e nevoie de debugging pe body, se activează explicit și temporar în dev. Token-ul din query string-ul hub-ului ar ajunge în „Request starting” al ASP.NET (Development scrie adresa întreagă) și în orice intrare cu adresa: `AccessTokenRedaction`, un enricher Serilog, ascunde valoarea lui `access_token` în orice proprietate a unei intrări, iar logul clientului SignalR trece prin `Logger` cu token-ul ascuns; nginx nu ține access log pe `/hubs/` (§13.2), error log-ul lui și redirect-ul de pe portul 80 rămân cum sunt. Redactarea intră și în valorile structurate (liste, obiecte, dicționare), recursiv.
- **Loguri ≠ audit**: istoricul task-urilor stă în DB (`task_history_entries`), e feature de produs. Seq e pentru operare/debugging.

```json
// appsettings.json (fragment)
"Serilog": {
  "Using": ["Serilog.Sinks.Console", "Serilog.Sinks.Seq"],
  "MinimumLevel": {
    "Default": "Information",
    "Override": {
      "Microsoft.AspNetCore": "Warning",
      "Microsoft.EntityFrameworkCore.Database.Command": "Warning"
    }
  },
  "Enrich": ["FromLogContext", "WithEnvironmentName", "WithMachineName"],
  "WriteTo": [
    { "Name": "Console" },
    { "Name": "Seq", "Args": { "serverUrl": "http://seq:5341" } }
  ]
}
```

### 8.2 Correlation ID

Middleware `CorrelationIdMiddleware` (primul în pipeline): citește `X-Correlation-Id` din request sau generează un GUID, îl pune în `HttpContext.Items`, în `LogContext` și în header-ul de răspuns. Frontend-ul generează unul per request (`crypto.randomUUID()`) și îl afișează în mesajele de eroare („Cod eroare: …”) ca utilizatorul să-l poată raporta. SignalR: `connectionId` logat ca proprietate.

### 8.3 Frontend

- `Logger` (`core/logging`): `debug/info/warn/error`; în dev scrie în consolă; în prod `warn`+`error` se trimit la `POST /api/client-logs` (batch, cu `correlationId`, URL, user agent) ca să apară în Seq alături de cele de backend.
- Limita de 10 intrări pe minut e în browser: ce trece peste ea se numără și vine ca `dropped` în batch-ul următor, pe care serverul îl loghează ca warning. Serverul nu numără cererile pe minut; primește cel mult 10 intrări într-un batch, doar `warn` și `error`, cu lungimi limitate (mesaj 4.000, URL 2.000, detalii 16.000, correlation id 100 de caractere) și răspunde 204. O limită pe adresă la server se adaugă doar dacă apare nevoia.
- Trimite doar un utilizator autentificat, ca orice controller, și nu cât timp `MustChangePassword` e activ: erorile din pagina de login și din schimbarea obligatorie a parolei rămân în consola browserului, nu ajung în Seq. Browserul nici nu trimite fără sesiune, ca un 401 să nu-l ducă la login.
- `GlobalErrorHandler` (`ErrorHandler` Angular): prinde erorile neprinse → `Logger.error` + snackbar generic.
- Fără `console.log` în cod comis (regulă ESLint `no-console: ["error", { allow: ["warn", "error"] }]`; Logger-ul are excepție).

---

## 9. Real-time (SignalR)

- Hub `BoardHub` la `/hubs/board`, autorizat cu JWT, doar peste WebSockets: la long polling și la Server-Sent Events fiecare cerere poate aduce un token proaspăt și muta expirarea, deci cine era scos dintr-un proiect l-ar auzi fără sfârșit. Clientul apelează `JoinProject(projectId)` → grup `project:{id}`; serverul verifică accesul prin `IProjectAccess` (membru, `projects.view_all` sau `projects.manage`, cont activ; un proiect inexistent nu e căutat), iar `LeaveProject(projectId)` îl scoate din grup. Un refuz e răspunsul cu codul `Project.MemberRequired`, nu o excepție, ca SignalR să nu-l scrie ca `Error`, și un warning în log; join-urile și refuzurile se loghează cu `UserId`, `ProjectId` și `ConnectionId` (§8.2).
- Evenimente către client: `TaskCreated`, `TaskMoved`, `TaskUpdated`, `TaskArchived`, `TaskRestored`, `CommentAdded` (grup `project:{id}`), `NotificationCreated` (grup `user:{id}`, payload `{ notificationId }`, pentru oricine a primit notificarea, oricine a făcut-o; conexiunea intră automat în grupul propriu; alimentează clopoțelul din navbar; decis 2026-11-07).
- Sursa: domain events → `IDomainEventHandler<TaskMovedEvent>` în Application → `IBoardNotifier` (interfață în Application, implementată în Api peste `IHubContext<BoardHub>`). Handlerele de domeniu nu știu de SignalR. `TaskAssignedEvent` trimite și el `TaskUpdated`, cu `field = Assignees`, pentru că schimbarea asignaților nu ridică `TaskUpdatedEvent`; `CommentAdded` vine din `CommentAddedEvent` (grupul 15), cu `commentId` pe lângă câmpurile comune, iar un atașament urcat sau șters trimite `TaskUpdated` cu `field = Attachments`, pentru numărul de pe card; board-ul se recitește în liniște la amândouă, iar panoul deschis nu ascultă nici acum.
- Payload-uri mici: fiecare eveniment poartă `taskId`, `projectId`, `byUserId` și `originConnectionId`; `TaskMoved` și `columnId` și `position`, ca board-ul să mute cardul local cu animația din UI §7.4; `TaskUpdated` și `field` (`Title`, `Description`, `Priority`, `DueDate`, `Assignees`, `Attachments` sau, din grupul 22, `EstimatedMinutes`). Din grupul 23, orice schimbare a coloanelor unui proiect (adăugare, redenumire, mutare, ștergere) trimite grupului proiectului `ColumnsChanged`, cu `projectId`, `byUserId` și `originConnectionId`, iar board-urile se recitesc în liniște, ca la `TaskUpdated`. La `TaskCreated`, `TaskUpdated`, `TaskArchived` și `TaskRestored` board-ul se recitește în liniște, cu un `GET /api/projects/{id}/board`, și pulsează cardul schimbat; la reconectare face re-join și se recitește, pentru ce a pierdut. O creare cu asignați trimite `TaskCreated` și `TaskUpdated` cu `Assignees`, deci celelalte board-uri se recitesc de două ori, acceptat. În v1 ascultă doar board-ul, nu Lista și nu panoul.
- Propria conexiune: clientul pune id-ul conexiunii lui în header-ul `X-Connection-Id` pe fiecare cerere API; un context de cerere scoped în Application, lângă `ICurrentUser`, îl dă handlerelor, care îl pun în payload ca `originConnectionId`, iar `BoardStore` ignoră un eveniment doar când `originConnectionId` e al tab-ului lui și `byUserId` e utilizatorul autentificat: id-urile conexiunilor se văd în payload-uri de toți membrii proiectului, deci un id luat de la altul nu ascunde nimic. Header-ul trece doar ca id de SignalR (litere, cifre, `-` și `_`, cel mult 64 de caractere, trimis o dată), altfel e nul. Fără conexiune header-ul lipsește, `originConnectionId` e nul și nimeni nu ignoră nimic.
- Client: `Realtime` service (`core/realtime`) cu `HubConnectionBuilder`, reconectare automată, re-join la reconectare; store-urile se abonează. Conexiunea se deschide la primul board deschis și ține cât sesiunea; SignalR stă în chunk-ul board-ului (`TabConnection` ține id-ul pentru interceptor), ca bundle-ul inițial să nu crească. Clopoțelul (grupul 17) cheamă `Realtime` după autentificare, ca grupul propriu să existe și fără board deschis, printr-un `import()` dinamic al modulului (`Realtime.open()`, conexiunea fără proiect; grupul 17), ca SignalR să rămână în afara bundle-ului inițial, în chunk-ul pe care îl împarte cu board-ul; la `NotificationCreated` și la reconectare clopoțelul recitește numărul necitit și, dacă meniul e deschis, lista; la ieșirea din cont uită tot.
- Limite: cel mult 8 proiecte pe conexiune (`Hub.TooManyProjects`), iar după 5 refuzuri conexiunea se închide. Scoaterea din proiect scoate conexiunile omului din grupul proiectului, iar schimbarea rolului și dezactivarea i le închid (`IRealtimeAccess`, chemat din handler-e). Trimiterile trec printr-un canal cu un singur consumator (`BoardOutbox`, citit de `BoardSender`), ca ordinea să rămână și cererea care a făcut schimbarea să nu aștepte socket-ul nimănui.

---

## 10. Atașamente

- `IFileStorage { SaveAsync(stream, fileName, ct) → StoredFile(Key, Size, ContentType); OpenReadAsync(key); DeleteAsync(key) }`.
- Implementare v1: `LocalFileStorage` → `/data/attachments/{yyyy}/{MM}/{guid}{ext}` (volum Docker). Metadatele (`FileName`, `ContentType`, `Size`, `StorageKey`, `UploadedById`) în `attachments`.
- Limite: 25 MB/fișier (25 × 1.048.576 de octeți), listă albă de extensii din `Storage:AllowedExtensions` (implicit pdf, png, jpg, jpeg, gif, txt, md, csv, xlsx, docx, zip), numele original nu ajunge niciodată pe disc. Lista e o singură valoare cu virgule, `Storage__AllowedExtensions=pdf,png` în compose, care înlocuiește toată lista implicită; extensiile se iau o dată fiecare, fără spații și fără punct, în litere mici, în ordinea dată. API-ul nu pornește fără nicio extensie, nici cu o listă pe indici (`Storage__AllowedExtensions__0=exe`, forma de dinaintea grupului 16), pe care legarea la o singură valoare ar ignora-o în tăcere; mesajul de la pornire dă forma cea nouă. Urcă un membru real pe un task deschis, un fișier pe cerere, prin `POST /api/tasks/{id}/attachments`, în câmpul `file`; `DELETE /api/attachments/{id}` șterge rândul și apoi fișierul, pentru cine l-a urcat sau pentru `tasks.archive` (§4.4; decis 2026-11-07).
- Refuzul e 400 pe `file`: fără fișier, cu două, în alt câmp, cu un nume gol, de peste 255 de caractere sau cu caractere de control, peste limită sau cu o extensie din afara listei. Numele păstrează doar ce vine după ultimul `/` sau `\`; extensia e ce vine după ultimul punct, în orice majuscule (`arhiva.tar.gz` e `gz`). Cererea poate avea cu 1 MB mai mult decât fișierul; peste asta API-ul nu citește formularul și răspunde același 400 (nginx oprește peste 30 MB cu 413, §13.2). Tipul conținutului vine din extensie, nu de la browser. Un fișier rămas pe disc după ce rândul lui a dispărut e un warning în log.
- Download prin `GET /api/attachments/{id}` cu verificarea accesului la task; `Content-Disposition: attachment` cu numele original și `X-Content-Type-Options: nosniff`. Token-ul fiind în memorie, pagina citește fișierul ca blob prin `HttpClient` și îl salvează printr-un link pe care îl apasă ea, nu printr-un `<a href>` simplu; upload-ul își raportează progresul prin XHR (§6.2; decis 2026-11-08).

---

## 11. Teste

### 11.1 Backend

| Proiect | Testează | Cum | Viteză |
|---|---|---|---|
| `Kanabol.Domain.Tests` | Invariante pe entități (`TaskItem.MoveTo` adaugă istoric, `Project` nu rămâne fără owner) | xUnit pur, fără DI | ms |
| `Kanabol.Application.Tests` | Handlere end-to-end pe **Postgres real** | Testcontainers (`PostgreSqlContainer`) într-un `ICollectionFixture` partajat; `Respawn` resetează tabelele între teste; `ICurrentUser`/`IClock`/`IBoardNotifier` cu NSubstitute | ~5-10 s pornire container, apoi ms/test |
| `Kanabol.Api.Tests` | Endpoint-uri: auth, autorizare pe permisiuni, ProblemDetails, SignalR handshake | `WebApplicationFactory<Program>` + același container | idem |

Motiv pentru Postgres real și nu InMemory/SQLite: `xmin`, `timestamptz`, `snake_case` și comportamentul tranzacțiilor diferă; testele pe InMemory dau încredere falsă.

Convenții: `FluentAssertions` (`result.IsSuccess.Should().BeTrue()`), un `TestDataBuilder` per aggregate (`new TaskItemBuilder().InProject(p).AssignedTo(u).Build()`), fără `[Fact]` care depind de ordine. Fișier `tests/Directory.Build.props` cu `IsPackable=false`, `IsTestProject=true`.

Țintă de acoperire: nu impunem procent; impunem că fiecare handler de command are cel puțin un test de succes și unul de refuz de acces.

### 11.2 Frontend

- Vitest prin builder-ul Angular (`@angular/build:unit-test`), `*.spec.ts` lângă fișier, jsdom.
- Store-urile se testează fără TestBed (sunt clase cu signals); API-urile cu `provideHttpClientTesting`; componentele prezentaționale cu `TestBed` + harness-uri Material (`@angular/material/<x>/testing`).
- `ng test` în watch local; `ng test --no-watch` în hook.
- E2E (Playwright): nu în v1; se adaugă când există flux de login + board stabil.

---

## 12. Lint și formatare

### 12.1 Comun — `.editorconfig` (rădăcina repo)

Fișierul e în rădăcina repo-ului: `.editorconfig`.

### 12.2 Backend — `Directory.Build.props`

Fișierul: `backend/Directory.Build.props`.

Verificare: `dotnet format --verify-no-changes` (stil) + `dotnet build -warnaserror` (analizoare). Fără StyleCop — analizoarele .NET + `.editorconfig` sunt suficiente și nu necesită pachet extra. În `Kanabol.Domain` și `Kanabol.Application` adăugăm regulă de arhitectură prin test (`NetArchTest.Rules`): `Domain` nu referă `Microsoft.EntityFrameworkCore`; `Application` nu referă `Infrastructure`.

### 12.3 Frontend — ESLint + Prettier

Regulile ESLint sunt în `frontend/eslint.config.js` (flat config).

`.prettierrc`: `{ "printWidth": 100, "singleQuote": true, "trailingComma": "all", "overrides": [{ "files": "*.html", "options": { "parser": "angular" } }] }`.

`tsconfig.json`: `strict: true`, `noImplicitOverride`, `noPropertyAccessFromIndexSignature`, `noImplicitReturns`, `noFallthroughCasesInSwitch`, `angularCompilerOptions.strictTemplates: true`.

---

## 13. Docker

### 13.1 `backend/Dockerfile`

Fișierul: `backend/Dockerfile`.

Restore separat de sursă → cache-ul Docker nu reface restore la fiecare schimbare de cod. Testele **nu** rulează în Dockerfile (rulează în hook); imaginea e doar runtime. Tot în hook rulează și analizoarele: la publish sunt oprite, pentru că regulile lor stau în `.editorconfig` din rădăcină, în afara contextului de build. Imaginea `aspnet` n-are nici `wget`, nici `curl`, așa că `wget` se instalează pentru healthcheck.

### 13.2 `frontend/Dockerfile`

Fișierul: `frontend/Dockerfile`.

nginx are trei fișiere. Ce au comun dev și prod stă în `nginx-app.conf`, inclus din `nginx.conf` (dev) și din `nginx.prod.conf`, pe care `compose.prod.yaml` îl montează peste `nginx.conf`. Headerele stau la nivel de server în `nginx-app.conf`, nu în `location`-uri, unde `add_header` le-ar pierde pe cele de sus: `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: strict-origin-when-cross-origin`, `Permissions-Policy` fără cameră, microfon și geolocation, și CSP `default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; font-src 'self'; connect-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'; object-src 'none'` (Angular și Material injectează stiluri inline; un nonce ar cere `sub_filter` în nginx și rămâne pentru mai târziu); HSTS `max-age=31536000`, fără preload, doar în `nginx.prod.conf`, pe 443. Fiecare `add_header` are `always`, ca și paginile de eroare să le aibă, iar build-ul de producție are `optimization.styles.inlineCritical: false`, pentru că CSP-ul blochează scriptul inline al inlinierii.

Fișierele sunt în `frontend/`: `nginx-app.conf`, `nginx.conf` și `nginx.prod.conf`.

nginx așteaptă răspunsul API-ului 60 de secunde, cât e implicit, cu o excepție: `/api/chat/answers`, unde răspunsul de chat poate tăcea cât modelul cere unelte, rundă după rundă, așteaptă 5 minute (`proxy_read_timeout 300s`, §24.8). Din grupul 35, tot acolo trimite bucățile răspunsului pe loc, fără să le adune (`proxy_buffering off`, §28.6). E un `location` exact pus în cel al lui `/api/`, ca să-i moștenească headerele și mărimea body-ului; `proxy_pass` nu se moștenește, deci se scrie din nou.

Același origin pentru SPA și API (prin nginx) → fără CORS în prod, cookie-ul de refresh funcționează cu `SameSite=Strict`.

Un login trimis prin calea hub-ului (`/hubs/#/../../api/auth/login`, cu ținta lăsată cum e scrisă) nu ocolește limita de încercări din §4.5: răspunsul e 429, de la limită, sau 400, când nginx sau API-ul refuză ținta cu `#` înainte de orice login (pe mașinile GitHub; pe mașina de lucru răspunsul e 429). `check-docker.sh` 2 ia oricare dintre cele două și pică pe 401 sau pe orice altceva, adică pe un login trecut pe acolo.

### 13.3 Compose

`compose.yaml` (comun):

```yaml
services:
  postgres:
    build: ./database
    image: kanabol-postgres:17.11-pgvector0.8.7
    environment:
      POSTGRES_DB: kanabol
      POSTGRES_USER: kanabol
      POSTGRES_PASSWORD: ${POSTGRES_PASSWORD}
    volumes: [pgdata:/var/lib/postgresql/data]
    healthcheck:
      test: ["CMD-SHELL", "pg_isready -U kanabol -d kanabol"]
      interval: 5s
      timeout: 3s
      retries: 10

  seq:
    image: datalust/seq:latest
    environment:
      ACCEPT_EULA: "Y"
      SEQ_FIRSTRUN_ADMINPASSWORDHASH: ${SEQ_ADMIN_HASH}
    volumes: [seqdata:/data]

  api:
    build: ./backend
    environment:
      ASPNETCORE_ENVIRONMENT: ${ASPNETCORE_ENVIRONMENT:-Production}
      ConnectionStrings__Default: Host=postgres;Database=kanabol;Username=kanabol;Password=${POSTGRES_PASSWORD}
      Jwt__Secret: ${JWT_SECRET}
      # Needed only when the database is new: that first start creates the admin user.
      Admin__InitialPassword: ${ADMIN_INITIAL_PASSWORD}
      Serilog__WriteTo__1__Args__serverUrl: http://seq:5341
      Storage__Root: /data/attachments
      # The allowed extensions have a default in appsettings.json; override the whole list here as Storage__AllowedExtensions=pdf,png (one value, commas; group 16)
      # The overdue check runs every 15 minutes by default: Alerts__OverdueCheckInterval=00:05:00 changes it, Alerts__OverdueCheckEnabled=false stops it (group 17)
      # The refresh token cleanup runs once a day by default: Auth__RefreshTokenCleanupInterval=01:00:00 changes it (1 hour to 30 days), Auth__RefreshTokenCleanupEnabled=false stops it (group 19)
      # The work schedule's time zone is Europe/Bucharest by default: Schedule__TimeZone=Europe/Vienna changes it (group 22)
      Database__MigrateOnStartup: "true"
      # Vectorization, for the search by meaning, is off unless EMBEDDINGS_ENABLED=true in .env, which then needs the five after it (docs/SPEC.md §19.4 and §23.3, groups 25 and 28)
      Embeddings__Enabled: ${EMBEDDINGS_ENABLED:-false}
      Embeddings__Model: ${EMBEDDINGS_MODEL:-}
      Embeddings__UsdPerMillionTokens: ${EMBEDDINGS_USD_PER_MILLION_TOKENS:-}
      Embeddings__Azure__Endpoint: ${EMBEDDINGS_AZURE_ENDPOINT:-}
      Embeddings__Azure__Deployment: ${EMBEDDINGS_AZURE_DEPLOYMENT:-}
      Embeddings__Azure__ApiKey: ${EMBEDDINGS_AZURE_API_KEY:-}
      # The chat is off unless CHAT_ENABLED=true in .env, which then needs the vectorization on, at least one model, the monthly limit and the key (docs/SPEC.md §20.6, §23.5 and §25.1, groups 26, 28 and 33)
      Chat__Enabled: ${CHAT_ENABLED:-false}
      # Three slots for the chat models, CHAT_MODEL_1_* to CHAT_MODEL_3_*, each with the id, the name the pages show, the effort and the four prices, the prompt cache's included (§23.3, §23.7 and §25.3); a slot left empty is no model, one filled by half stops the start, a fourth model needs a slot of its own here
      Chat__Models__0__Id: ${CHAT_MODEL_1_ID:-}
      Chat__Models__0__Name: ${CHAT_MODEL_1_NAME:-}
      Chat__Models__0__Effort: ${CHAT_MODEL_1_EFFORT:-}
      Chat__Models__0__InputUsdPerMillionTokens: ${CHAT_MODEL_1_INPUT_USD_PER_MILLION_TOKENS:-}
      Chat__Models__0__OutputUsdPerMillionTokens: ${CHAT_MODEL_1_OUTPUT_USD_PER_MILLION_TOKENS:-}
      Chat__Models__0__CacheWriteUsdPerMillionTokens: ${CHAT_MODEL_1_CACHE_WRITE_USD_PER_MILLION_TOKENS:-}
      Chat__Models__0__CacheReadUsdPerMillionTokens: ${CHAT_MODEL_1_CACHE_READ_USD_PER_MILLION_TOKENS:-}
      Chat__Models__1__Id: ${CHAT_MODEL_2_ID:-}
      Chat__Models__1__Name: ${CHAT_MODEL_2_NAME:-}
      Chat__Models__1__Effort: ${CHAT_MODEL_2_EFFORT:-}
      Chat__Models__1__InputUsdPerMillionTokens: ${CHAT_MODEL_2_INPUT_USD_PER_MILLION_TOKENS:-}
      Chat__Models__1__OutputUsdPerMillionTokens: ${CHAT_MODEL_2_OUTPUT_USD_PER_MILLION_TOKENS:-}
      Chat__Models__1__CacheWriteUsdPerMillionTokens: ${CHAT_MODEL_2_CACHE_WRITE_USD_PER_MILLION_TOKENS:-}
      Chat__Models__1__CacheReadUsdPerMillionTokens: ${CHAT_MODEL_2_CACHE_READ_USD_PER_MILLION_TOKENS:-}
      Chat__Models__2__Id: ${CHAT_MODEL_3_ID:-}
      Chat__Models__2__Name: ${CHAT_MODEL_3_NAME:-}
      Chat__Models__2__Effort: ${CHAT_MODEL_3_EFFORT:-}
      Chat__Models__2__InputUsdPerMillionTokens: ${CHAT_MODEL_3_INPUT_USD_PER_MILLION_TOKENS:-}
      Chat__Models__2__OutputUsdPerMillionTokens: ${CHAT_MODEL_3_OUTPUT_USD_PER_MILLION_TOKENS:-}
      Chat__Models__2__CacheWriteUsdPerMillionTokens: ${CHAT_MODEL_3_CACHE_WRITE_USD_PER_MILLION_TOKENS:-}
      Chat__Models__2__CacheReadUsdPerMillionTokens: ${CHAT_MODEL_3_CACHE_READ_USD_PER_MILLION_TOKENS:-}
      Chat__MonthlyLimitUsd: ${CHAT_MONTHLY_LIMIT_USD:-}
      Chat__Anthropic__ApiKey: ${CHAT_ANTHROPIC_API_KEY:-}
    volumes: [attachments:/data/attachments]
    depends_on:
      postgres: { condition: service_healthy }
      seq: { condition: service_started }

  web:
    build: ./frontend
    depends_on: [api]

volumes:
  pgdata:
  seqdata:
  attachments:
```

`compose.override.yaml` (dev, încărcat automat de `docker compose up`):

```yaml
# Development settings, which docker compose loads by itself. Usually only the first two services
# run here, with the API and Angular on the host: docker compose up postgres seq
services:
  postgres:
    ports: ["127.0.0.1:5432:5432"]

  seq:
    # Inside the container, 80 serves the UI and takes logs, while 5341 only takes logs.
    # So both the UI and the local API's logs use localhost:5341.
    ports: ["127.0.0.1:5341:80"]

  api:
    ports: ["127.0.0.1:8080:8080"]

  web:
    ports: ["127.0.0.1:4200:80"]
```

Porturile sunt legate de `127.0.0.1`, deci rămân pe mașina dezvoltatorului. În dev obișnuit **nu** pornim `api` și `web` din Docker: rulăm `docker compose up postgres seq`, apoi `dotnet watch --launch-profile http` (API pe `http://localhost:5200`, profilul existent) și `ng serve` local (hot reload, debugger).

`frontend/proxy.conf.json` trimite `/api` și `/hubs` către API-ul local, deci SPA-ul și API-ul sunt pe același origin și în dev — **nu avem CORS nicăieri**:

```json
{
  "/api": { "target": "http://localhost:5200", "secure": false },
  "/hubs": { "target": "http://localhost:5200", "secure": false, "ws": true }
}
```

Porturi, pe scurt: API local `5200`, API în container `8080`, Angular dev `4200`, nginx `80/443`, Seq `5341`, Postgres `5432`.

`compose.prod.yaml`, pornit cu `docker compose -f compose.yaml -f compose.prod.yaml up -d`:

```yaml
# Production: docker compose -f compose.yaml -f compose.prod.yaml up -d
# It runs tagged images and builds none: scripts/release.sh builds all three. KANABOL_VERSION picks another
# tag than the default one of api and web.
# The default is the version of this commit: the commit a version tags sets it here, on both images, and
# in APP_VERSION (frontend/src/app/core/layout/sidenav.ts), docs/SPEC.md §13.5. The database's tag is
# compose.yaml's.
services:
  postgres:
    build: !reset null
    restart: unless-stopped

  seq:
    restart: unless-stopped

  api:
    build: !reset null
    image: kanabol-api:${KANABOL_VERSION:-v1.0.0}
    restart: unless-stopped

  web:
    build: !reset null
    image: kanabol-web:${KANABOL_VERSION:-v1.0.0}
    restart: unless-stopped
    ports: ["80:80", "443:443"]
    volumes:
      - ./certs:/etc/nginx/certs:ro
      - ./frontend/nginx.prod.conf:/etc/nginx/conf.d/default.conf:ro
```

Expune doar `web`, pe 443 și pe 80 ca redirect către HTTPS, fără niciun build, nici al bazei, cu imagini tag-uite: `release.sh` le construiește pe toate trei (§13.5). `KANABOL_VERSION` alege alt tag decât cel implicit, care e versiunea commit-ului (§13.5; `v0.1.2` la grupul 21, `v1.0.0` din 2026-11-10); `.env.example` nu mai numește o versiune.

Seq își păstrează retenția în volum, deci fiecare volum nou are nevoie o dată de `SEQ_ADMIN_PASSWORD=<parola> scripts/seq-retention.sh` (§8.1).

În producție Seq n-are port publicat: `seq-retention.sh` rulează de pe server la adresa containerului, iar interfața se vede printr-un tunel SSH; `docs/deploy.md` dă comenzile. După un restart al PostgreSQL API-ul reia singur conexiunile moarte din pool (§5.3, grupul 20); `docs/deploy.md` nu cere repornirea lui `api`, iar `check-collation.sh` 2 verifică că n-o cere.

### 13.4 TLS self-signed

Fără certificat de la IT: generăm o **CA proprie** o singură dată și semnăm cu ea certificatul serverului. Colegii importă doar CA-ul (un singur fișier, o singură dată); certificatul serverului se poate reînnoi fără să-i deranjăm.

```sh
scripts/make-certs.sh kanabol.local kanabol 10.0.0.10   # numele și IP-urile reale ale serverului
```

Scriptul rulează pe server și scrie în `certs/` (în `.gitignore`). Prima rulare creează CA-ul, valabil 10 ani. Rulările următoare păstrează CA-ul și refac doar certificatul serverului, valabil 825 de zile, deci colegii nu mai importă nimic.

- `ca.crt` se distribuie colegilor (`docs/tls.md` spune cum se importă pe Windows și în Firefox). `ca.key` nu părăsește serverul.
- `nginx.prod.conf` (§13.2) are blocul `listen 443 ssl` și redirectul de pe 80.
- Cu HTTPS valid în browser, cookie-ul de refresh rămâne `Secure; SameSite=Strict` ca în spec; nu facem excepții pentru HTTP. Browserele bazate pe Chromium îl acceptă și pe `http://localhost`, deci merge și în dev.
- Dacă IT-ul oferă mai târziu un certificat, se înlocuiesc doar `server.crt`/`server.key` — nimic în cod.

`.env.example` documentează `POSTGRES_PASSWORD`, `JWT_SECRET`, `SEQ_ADMIN_HASH`, `ADMIN_INITIAL_PASSWORD` și, opțional, `KANABOL_VERSION`. `.env` e în `.gitignore`.

---

### 13.5 Livrare

- `scripts/backup.sh`, rulat pe server din cron: `pg_dump -Fc` prin `docker compose exec`, plus un tar al volumului de atașamente printr-un container alpine, în `backups/kanabol-AAAA-LL-ZZ/`; păstrează 14 zile; nu scrie nicio parolă în log. `scripts/restore.sh` întoarce un backup într-un stack oprit. `docs/backup.md` dă linia de cron și pașii restaurării.
- `scripts/release.sh vX.Y.Z` construiește și tag-uiește `kanabol-api` și `kanabol-web` (§13.3) și pune tag-ul git. Construiește și imaginea bazei, `kanabol-postgres`, cu tag-ul din `compose.yaml` (§19.1), dar doar când s-a schimbat `database/`, pe care îl recunoaște după eticheta cu arborele git al folderului. Altfel fiecare construire ar da o imagine nouă, iar `compose up` ar reporni PostgreSQL la fiecare versiune. `docs/deploy.md` dă pașii serverului: `.env`, `make-certs.sh`, `compose up`, `seq-retention.sh`, cron-ul de backup, `ca.crt` după `docs/tls.md`, actualizarea la o versiune nouă. Instalarea pe server, `ca.crt` la colegi și `compose up` sunt ale lui Florin, după `docs/deploy.md`.
- Verificarea UI (UI §15): capturi ale fiecărui ecran din UI §7, light și dark, la 1440×900, PNG în `docs/screens/` (`7.2-panou-light.png`), dintr-o bază cu date de probă; contrastul cu `axe-core` (dependență de dev) pe fiecare ecran, în ambele teme, cu rezultatele și reparațiile în `docs/ui-review.md`; `prefers-reduced-motion` verificat că oprește tranzițiile și shimmer-ul; ce pică și nu se repară pe loc intră în Blocked cu propunere.
- Fără registry de imagini: serverul are clona repo-ului, iar `release.sh vX.Y.Z` rulează pe el după `git pull`. Pașii sunt în `docs/deploy.md` și `docs/backup.md`; datele demonstrative vin din `scripts/demo-data.sh`, prin API.
- Versiunea: commit-ul pe care îl etichetează o versiune pune acea versiune în `APP_VERSION` (`frontend/src/app/core/layout/sidenav.ts`) și în tag-ul implicit al ambelor imagini din `compose.prod.yaml`; `release.sh` refuză un tag care nu se potrivește cu ele. Capturile din `docs/screens/` nu se refac pentru un număr de versiune.

---

## 14. Pipeline la commit și CI

Cerință: hook-urile rulează **aceleași verificări rapide pe orice branch**, `main` inclus, pe mașina dezvoltatorului. Suita întreagă (`scripts/test-all.sh`) și gate-ul întreg (§14.7) rulează în workflow-ul GitHub Actions al repo-ului (`docs/ci.md`); local, suita se rulează de mână. Până la v1.33 (2026-11-12) suita întreagă rula în hook-uri la commit, la merge și la push pe `main`, cu Docker Desktop pornit; Florin a mutat-o în CI, pentru că un merge în `main` ținea minute întregi și pica pe mașina de lucru sub încărcare.

Branch-uri: fiecare task se lucrează pe un branch `feature/<kebab>` (sau `fix/`, `chore/`, `docs/`, §7.5) pornit din `dev`. Când un grup din `Tasks.md` e gata și treapta scurtă din CI e verde pe branch-ul lui (§14.7), branch-ul intră în `dev`; aici fast-forward e permis, pentru că fiecare commit a trecut deja prin `pre-commit`. `dev` intră în `main` mereu cu `--no-ff`, ca merge commit-ul să treacă prin hook, iar **push-ul lui pe `main` rulează gate-ul întreg pe GitHub** (§14.7; decis 2026-11-13: gate-ul întreg nu rulează altundeva și nu se pornește de mână înainte de merge). Un tag de versiune se pune doar pe un `main` al cărui gate e verde. `main` conține deci doar grupuri terminate, iar `dev` e locul unde se adună munca dintre două merge-uri în `main`.

### 14.1 Tooling

`package.json` din rădăcina repo-ului e doar pentru hook-uri (husky, lint-staged, commitlint, prettier); nu e al frontend-ului.

`npm install` la rădăcină (rulat de `scripts/setup.sh`) instalează hook-urile din `.husky/`. Hook-urile sunt în repo, deci orice clonă le primește. `prettier` e aici pentru Markdown și YAML din rădăcină, iar `.prettierignore` îl ține departe de `docs/SPEC.md` și de copiile din vault (`docs/UI_UX_SPEC.md`, `docs/adr/`).

### 14.2 Hook-uri

Hook-urile sunt în `.husky/`: `pre-commit` și `pre-merge-commit` rulează `scripts/verify.sh` (`git merge --no-ff` creează un commit, dar nu cheamă `pre-commit`), iar `commit-msg` rulează commitlint.

Nu există hook `pre-push` (scos în v1.33): plasa de siguranță pentru un commit făcut cu `--no-verify` e gate-ul pe care workflow-ul îl rulează la push pe `main` (§14.7).

### 14.3 `scripts/verify.sh`

Scriptul: `scripts/verify.sh`. Rulează lint-staged pe fișierele din index, apoi, după ce atinge commit-ul, build-ul backend-ului cu testele de domeniu, specurile frontend-ului sau amândouă, în paralel.

La un merge, `git diff --cached` are tot ce aduce merge-ul, deci un merge al lui `dev` în `main` construiește backend-ul și rulează testele de domeniu dacă aduce ceva din `backend/`, și specurile dacă aduce ceva din `frontend/`. Testele de Application și Api, care au nevoie de Docker, rulează doar în suita întreagă. `scripts/require-docker.sh` nu mai e chemat de niciun hook: rămâne pentru rularea suitei de mână (`scripts/require-docker.sh && scripts/test-all.sh`), unde oprește cu un mesaj clar când Docker e oprit.

### 14.4 `scripts/test-all.sh`

```sh
#!/bin/sh
set -e
cd "$(git rev-parse --show-toplevel)"
echo "▶ backend: build + all tests (Testcontainers needs Docker running)"
dotnet build backend/Kanabol.sln -warnaserror --nologo -v q
dotnet test backend/Kanabol.sln --no-build --nologo -v q
echo "▶ frontend: lint + tests"
cd frontend
npx ng lint
npx ng test --no-watch
echo "✔ all green"
```

### 14.5 `.lintstagedrc.json`

`.lintstagedrc.json` din rădăcină formatează C#-ul cu `dotnet format` și fișierele `md` și `yaml` cu prettier; `frontend/.lintstagedrc.json`, separat, rulează eslint și prettier din `frontend/`, cu configurațiile de acolo.

### 14.6 Reguli de git care fac hook-urile de încredere

`scripts/setup.sh`, rulat după clone (se poate rula din nou), instalează pachetele, pornește hook-urile și setează `branch.main.mergeOptions` pe `--no-ff`.

Observații:
- **Fast-forward nu rulează niciun hook** — de aceea forțăm `--no-ff` pe `main`. Merge commit-ul trece prin `pre-merge-commit` → `verify.sh` → verificările rapide ale lui `main`, iar push-ul lui pornește gate-ul în workflow. Pe `dev` nu forțăm nimic: un merge fast-forward acolo aduce doar commit-uri care au trecut deja prin `pre-commit`.
- `core.hooksPath` rămâne `.husky/_`, cum îl setează husky 9; nu-l suprascriem.
- Testele de integrare au nevoie de **Docker** (Testcontainers), deci doar suita întreagă: în workflow, unde Docker e pe mașină, și de mână, cu Docker Desktop pornit. Hook-urile nu mai au nevoie de Docker pe niciun branch.
- `git commit --no-verify` rămâne posibil (git nu poate interzice); gate-ul din workflow, la push pe `main`, e plasa de siguranță.
- Durata: pe orice branch, `main` inclus, limita e 60 s: la primele măsurători un commit care atinge și backend, și frontend dura 21–22 s, unul pe o singură parte 14–18 s (`check-pipeline.sh` 6 o verifică pe commit-uri reale). Limita a fost 40 s până la v1.34: cu suita de acum, un commit pe ambele părți ține 36 s pe mașina de lucru liniștită, 42–46 s pe una încărcată și 45 s pe mașinile GitHub, deci stătea la marginea ei; `check-pipeline.sh` 6 cere 60 s. De la v1.33 cele două părți rulează în paralel (§14.3): pe mașinile GitHub, unul după altul, commit-ul pe ambele părți ținea 45–46 s. Limita merge-ului în `main` (90 s pe 2026-11-06, 150 s pe 2026-11-07, 180 s pe 2026-11-09, 210 s pe 2026-11-10) a dispărut în v1.33, odată cu suita din hook-uri: merge-ul face acum aceleași verificări rapide. Ultimele măsurători, cu suita în hook: 142 s în gate și 179 s la merge-ul real după grupul 21 (d2439a3).
- Pe Windows, hook-urile rulează prin `sh` din Git for Windows; scripturile sunt POSIX sh (fără bash-isme) și au `eol=lf` prin `.gitattributes`.

### 14.7 Verificări de acceptanță

Fiecare grup din `Tasks.md` are verificările lui în `scripts/check-*.sh`. Nu rulează în hook-uri. Rulează în workflow-ul GitHub (`docs/ci.md`), pe o clonă curată, în două trepte. Local nu se cere nicio rulare: treapta locală a grupului a ieșit pe 2026-11-13, pentru că repeta pe mașina de lucru, cu Docker, ce face CI-ul la fiecare push.

- **Treapta scurtă**, la fiecare push pe `dev` sau pe un branch de lucru: `check-tests.sh`, `check-lint.sh` și fiecare `check-*.sh` schimbat de push (§14.8). Un grup e gata și intră în `dev` când treapta scurtă e verde pe ultimul lui commit. Un script atins de grup, dar neschimbat, rulează abia la gate-ul întreg.
- **Gate-ul întreg**: o clonă proaspătă, `scripts/setup.sh` și toate scripturile `check-*.sh`. Rulează în workflow-ul GitHub (`docs/ci.md`), nu local, și doar la push pe `main`, adică atunci când `dev` intră în `main`, pe merge commit (decis 2026-11-13: fără pornire de mână înainte de merge, fără `[full gate]` și fără o regulă aparte până la prima rulare verde). Un tag de versiune (§13.5) se pune doar pe un `main` al cărui gate e verde; un gate roșu se repară în `dev`, care intră din nou în `main`.

Contraprobele din capul unui script le rulează de mână cine schimbă scriptul, când îl schimbă.

Gate-ul întreg îl rulează `scripts/gate.sh` (local `scripts/gate.sh --fresh <branch> <clonă> <loguri>`, în CI pe bucăți, `docs/ci.md`). Munca pe care scripturile o repetau (build-ul, formatarea, lint-ul, build-ul de producție și suita întreagă) o face o dată `scripts/gate-prepare.sh`; un script o refolosește doar când gate-ul i-o cere (`KANABOL_GATE_CACHE`), pentru aceeași comandă, pe același arbore. Contraprobele, API-ul real și Docker-ul rulează mereu de-adevăratelea.

- `check-tests.sh`, `check-auth.sh`, `check-permissions.sh`, `check-users.sh`, `check-admin.sh`, `check-projects.sh`, `check-tasks.sh`, `check-board.sh`, `check-assignees.sh`, `check-realtime.sh`, `check-comments.sh`, `check-history.sh`, `check-alerts.sh`, `check-dashboard.sh`, `check-reports.sh`, `check-hardening.sh`, `check-search.sh`, `check-chat.sh`, `check-chat-page.sh`, `check-chat-models.sh`, `check-chat-measure.sh`, `check-backlog-return.sh`, `check-chat-estimate.sh`, `check-chat-stream.sh`, `check-release.sh` și `check-docker.sh` au nevoie de Docker pornit (`check-pipeline.sh` nu, de la v1.33).
- `check-backend.sh`, `check-auth.sh`, `check-permissions.sh`, `check-users.sh`, `check-admin.sh`, `check-projects.sh`, `check-tasks.sh`, `check-board.sh`, `check-assignees.sh`, `check-realtime.sh`, `check-comments.sh`, `check-history.sh`, `check-alerts.sh`, `check-dashboard.sh`, `check-reports.sh`, `check-hardening.sh`, `check-search.sh`, `check-chat.sh`, `check-chat-page.sh`, `check-chat-models.sh`, `check-chat-measure.sh`, `check-backlog-return.sh`, `check-chat-estimate.sh` și `check-chat-stream.sh` au nevoie de un PostgreSQL cu extensia `pgvector` instalată (migrarea `AddVectorExtension` o activează, §19.1), al cărui utilizator poate crea baze de date, din `KANABOL_CHECK_DB` sau din user secret-ul `ConnectionStrings:Default`. Lucrează în baze proprii și le șterg la final.
- `check-docker.sh 5` are nevoie de porturile 5432, 5341 și 5200 libere.
- Ce verifică fiecare task al unui script și de ce are nevoie (Docker, PostgreSQL, Node sau doar pachetele) scrie în capul scriptului.

### 14.8 CI (GitHub Actions)

`.github/workflows/ci.yml` rulează exact `scripts/test-all.sh` și scripturile `check-*.sh`, fără duplicare de logică; `docs/ci.md` spune ce rulează când și cum se citește un eșec.

- **Când**: la push pe `dev`, `feature/*`, `fix/*` și `chore/*` treapta scurtă: `check-tests.sh`, `check-lint.sh` și fiecare `check-*.sh` schimbat de push (scriptul grupului nu se poate ghici în CI; pentru un branch nou, față de `dev`); la push pe `main`, și doar atunci, gate-ul întreg (decis 2026-11-13; fără pornire de mână prin `workflow_dispatch` și fără `[full gate]` în subiectul ultimului commit, cu care gate-ul a rulat pe `chore/gate-speed`). `scripts/ci-plan.sh` alege și împarte.
- **Cum, pe ce mașină și cum se citește un eșec**: în `docs/ci.md`. Pe scurt: doar `ubuntu-latest` (repo-ul e public, deci gratuit), un job `prepare` care face o dată munca comună și joburi `check (…)` în paralel, prin `scripts/gate.sh`.
- **Siguranța**: doar acțiunile oficiale (`actions/checkout`, `actions/setup-dotnet`, `actions/setup-node`, `actions/cache`, `actions/upload-artifact`), fixate pe commit, cu versiunea în comentariu; permisiunea `contents: read`; niciun secret: logurile sunt publice, iar valorile de test vin din scripturi și `.env.example` sau sunt generate în job.
- **Limitele de timp** din scripturi (commit-urile sub 60 s din `check-pipeline.sh` 6, §14.6) rămân cum sunt; dacă nu țin pe mașinile GitHub, timpul măsurat și o propunere merg în Blocked.

---

## 15. Configurare și secrete

- `appsettings.json` (valori comune) + `appsettings.Development.json` (loguri verbose, Swagger). Fără CORS: în dev `proxy.conf.json`, în prod nginx — același origin peste tot.
- Secrete în dev: `dotnet user-secrets` (`Jwt:Secret`, `ConnectionStrings:Default`, `Admin:InitialPassword` și, doar cu vectorizarea pornită, `Embeddings:Azure:Endpoint`, `Embeddings:Azure:Deployment`, `Embeddings:Azure:ApiKey`, §19.4, iar doar cu chat-ul pornit, `Chat:Anthropic:ApiKey`, §20.6). Override-uri locale **nesecrete** pot sta în `appsettings.Development.local.json` (deja în `.gitignore`), încărcat explicit în `Program.cs` după cel standard. Modelele, cu prețurile lor (§23.3), și lista modelelor de chat (§25.1) nu sunt secrete: în dev stau acolo. În Docker/prod: variabile de mediu (`__` ca separator).
- Toate opțiunile tipate (`JwtOptions` etc.) cu `[Required]` și `ValidateOnStart()` → aplicația refuză să pornească cu config incompletă, nu eșuează la primul request.
- Frontend: `environment.ts` conține doar `apiBaseUrl` (`/api`) și `hubsBaseUrl` (`/hubs`); același build pentru toate mediile, nginx face restul.

---

## 16. Securitate de bază (checklist v1)

- [x] HTTPS terminat în nginx cu CA proprie + certificat self-signed (§13.4); `ca.crt` importat pe stațiile colegilor; HTTP doar redirect. Verificat: `check-docker.sh` (TLS și redirectul de pe 80) și `check-hardening.sh` 1; `ca.crt` la colegi e al lui Florin, la instalare (grupul 19b, 2026-11-09).
- [x] `HSTS`, `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, `Permissions-Policy` și CSP-ul din §13.2 (grupul 19; decis 2026-11-09). Verificat: `check-hardening.sh` 1 (grupul 19b, 2026-11-09).
- [x] Rate limiting pe login; lockout 15 min după 10 eșecuri consecutive (câmp `locked_until` pe `users`). Verificat: testele de auth și `check-auth.sh` pe API-ul real (grupul 19b, 2026-11-09).
- [x] Parole: minim 10 caractere, verificate contra unei liste scurte de parole comune. Verificat: `check-auth.sh` (lista `common-passwords.txt` și refuzul unei parole comune) (grupul 19b, 2026-11-09).
- [x] Refresh token rotit, revocare la logout, la schimbarea parolei, la dezactivare și la resetarea parolei de către admin. Parola proprie se schimbă doar cu cea curentă, niciodată prin endpoint-ul de resetare (§4.4). Verificat: testele de auth și `check-auth.sh` (rotirea, logout-ul, schimbarea parolei), `check-users.sh` (dezactivarea, resetarea de către admin, parola proprie), `check-realtime.sh` (un refresh pentru altcineva închide sesiunea) (grupul 19b, 2026-11-09).
- [x] Validare de input în toate commands cu date de verificat (FluentValidation); EF parametrizat → fără SQL injection. Verificat o dată, de mână (grupul 19b, 2026-11-09): 17 commands n-au validator și toate au doar id-uri (legate tipat, deci 400 la unul greșit), nimic sau un deadline trecut în UTC; singurul SQL scris de mână din `backend/src` e în `TaskNumbers`, interpolat, deci cu parametri. `check-release.sh` 5 (grupul 20) verifică validatorii de fiecare dată.
- [x] Atașamente: extensii permise, dimensiune max, nume generat, `Content-Disposition: attachment`, nu se execută niciodată din `wwwroot`. Verificat: `check-comments.sh` 2; API-ul nu servește fișiere statice (nici `UseStaticFiles`, nici `wwwroot`), atașamentele stau în `Storage:Root`, în afara rădăcinii lui nginx, verificat de mână (grupul 19b, 2026-11-09).
- [x] Backend verifică permisiunea și accesul la proiect la fiecare request; UI doar ascunde. Verificat: `check-permissions.sh`, `check-users.sh` și „un străin primește 403” în scriptul fiecărui grup (grupul 19b, 2026-11-09).
- [x] Markdown-ul din descrieri și comentarii se randează în client prin parserul propriu (`shared/ui/markdown-parser.ts`, `kb-markdown`), care citește textul într-un arbore randat prin template-uri, deci nimic nu ajunge în pagină ca HTML: HTML-ul brut e eliminat, linkurile merg doar la http, https și mailto, cu `rel="noopener noreferrer"` și `target="_blank"`; niciodată `innerHTML` sau `bypassSecurityTrust*` (`check-tasks.sh` 7 le refuză). Sintaxa: paragrafe cu rânduri noi, titluri `#`–`###`, bold, italic, cod inline și blocuri, liste, citate, linii, linkuri și adrese scrise ca atare. Fără `marked` sau `DOMPurify`. Verificat: `check-tasks.sh` 7 (grupul 19b, 2026-11-09).
- [x] Health endpoint `/health` fără date sensibile; Swagger doar în Development. Verificat: `check-backend.sh` (`/health` 200 în Production, Swagger 404 acolo); `/health` răspunde doar `Healthy`, ca text, verificat de mână (grupul 19b, 2026-11-09).
- [x] Backup zilnic `pg_dump` (cron pe server) + volumul de atașamente. Verificat: `check-release.sh` 1 (`backup.sh` și `restore.sh` pe un stack de probă); cron-ul de pe server e al lui Florin, după `docs/backup.md` (grupul 19b, 2026-11-09).

---

## 17. Decizii (ADR) de adăugat în vault

Pe lângă cele două existente (`RBAC pe două niveluri`, `Un singur repo`), decizia de acum produce câte o notă în `Decisions/`:

1. Clean Architecture + CQRS light fără MediatR
2. Utilizatori proprii + JWT cu refresh rotit (nu Identity, nu AD)
3. Angular Signals + servicii, fără NgRx; Angular Material
4. Serilog + Seq pentru loguri; istoricul de task-uri e în DB, nu în loguri
5. Postgres real în teste (Testcontainers), nu InMemory
6. Husky + lint-staged; suita completă la commit/merge pe `main`, `--no-ff` obligatoriu (de la 2026-11-13, partea despre suita pe `main` e înlocuită de decizia „Suita întreagă și gate-ul în GitHub Actions”, `docs/adr/0020`: suita și gate-ul rulează pe GitHub)
7. SignalR din v1, alimentat de domain events
8. Atașamente pe disc în spatele `IFileStorage`
9. Fără MediatR / AutoMapper / Moq / Karma (motivele din §2)
10. Un singur rol per utilizator (`users.role_id`), nu many-to-many
11. Arhivare în loc de ștergere pentru task-uri și proiecte
12. Alerte doar in-app în v1, fără canal de email pregătit
13. TLS cu CA proprie + certificat self-signed, nu certificat de la IT
14. Productivitate = finalizate / lead & cycle time / deadline; fără story points

Format recomandat pentru fiecare: `Decizie / Motiv / Alternative / Legate`, ca cele existente.

---

## 18. Întrebări deschise

Toate întrebările din v1.0 au fost închise pe 2026-11-04 (vezi §0 și §17). Rămân pentru momentul implementării, fără impact pe arhitectură:

- Hostname-ul/IP-ul intern al serverului (le primește `scripts/make-certs.sh`, §13.4).
- Intervalul `OverdueTasksWorker`: 15 min implicit, configurabil prin `Alerts:OverdueCheckInterval` (§4.3; decis 2026-11-08).
- Lista de extensii permise la atașamente.

---

## 19. Chat cu RAG — pasul 1: `pgvector` și vectorizarea

Chat-ul răspunde la întrebări despre proiecte și task-uri din datele aplicației: caută task-urile după înțeles, iar un model de chat scrie răspunsul din ele. Se construiește pe pași. Pasul 1 e temelia: vectorii în bază, vectorizarea task-urilor și o căutare de probă. Chat-ul propriu-zis vine din pasul 2 (§20). Deciziile: „Vectori în PostgreSQL prin pgvector” (`docs/adr/0021`) și „Modele AI în spatele unei interfețe” (`docs/adr/0022`).

Regulile de aici sunt noi. Secțiunile existente pe care le ating (§2 pachetele, §3 structura, §4.4 permisiunile, §13.3 compose, §15 secretele) se schimbă în același commit cu codul lor, nu înainte.

### 19.1 Baza de date

- **Imagine proprie.** `postgres:17-alpine` nu are `pgvector`. Baza rulează pe o imagine construită din `database/Dockerfile`: o bază fixată la versiune (`postgres:17.11-alpine3.24`, nu eticheta `17-alpine`, care se mută) și `pgvector` la o versiune fixată, construit din sursă, fără `-march=native`.
- **Aceeași imagine peste tot:** compose, teste (Testcontainers o construiește din același Dockerfile), server. Pe server o construiește `release.sh`, nu `compose up` (§13.5). Scripturile `check-*.sh` din CI folosesc PostgreSQL-ul instalat pe mașină, cu pachetul `pgvector` al distribuției (`postgresql-17-pgvector`).
- **Ordinea românească rămâne.** Imaginea păstrează sistemul de bază (Alpine), ca `ro-x-icu` să nu se schimbe sub o bază existentă. Testele de colație trec neschimbate pe ea.
- **Extensia o activează o migrare**, `AddVectorExtension`, cu `DROP EXTENSION` la întoarcere: Npgsql scoate doar adnotarea. EF folosește tipurile ei prin `UseVector()`, care îi dă contextului un `NpgsqlDataSource` propriu, cu pool propriu, pe care `NpgsqlConnection.ClearAllPools()` nu-l golește. Restaurarea are nevoie de extensie în baza în care restaurează.
- **Fără index pe vectori** până în pasul 6. Căutarea filtrează întâi pe coloane, cu indecșii obișnuiți, apoi calculează distanța doar pe rândurile rămase. Rezultatul e exact; un index HNSW ar fi aproximativ și ar filtra după ce caută vecinii.

### 19.2 Tabela vectorilor

- `task_embeddings`: un rând pentru textul task-ului și, din pasul 6, câte unul pe comentariu și pe bucată de fișier (§26.5), cu textul vectorizat, vectorul, numele modelului care l-a făcut și momentul. Rândul se șterge odată cu task-ul, cu comentariul sau cu fișierul lui.
- În pasul 1 singura sursă e task-ul: titlul și descrierea, ca un singur text. Comentariile și fișierele vin în pasul 6 (§26.3, §26.4).
- Coloana vectorului e `vector` fără lungime fixă: lungimea e a modelului, iar fiecare rând își ține modelul.
- Filtrele (proiect, asignați, perioadă, arhivat) nu se copiază în tabelă. Se iau prin `task_id` din tabelele existente.
- Task-urile arhivate se vectorizează și ele, pentru că pot intra în căutare la cerere.
- Domain nu depinde de pachetul `Pgvector`. În Domain vectorul e o listă de `float`, iar conversia o face configurația EF. Un test de arhitectură ține regula.

### 19.3 Modelul de vectorizare

- **O interfață în Application**, `IEmbeddingModel`: primește o listă de texte și întoarce vectorii, în aceeași ordine, și tokenii consumați. Implementările stau în Infrastructure: Azure acum, un model local în pasul 6. Application nu referă niciun pachet Azure sau OpenAI; un test de arhitectură ține regula.
- **Niciun test nu cheamă un model real.** CI-ul nu are secrete (§14.8). Testele folosesc un model fals, care dă același vector pentru același text, și vectori dați de test când au nevoie de texte apropiate ca sens. Clientul Azure se testează pe un răspuns fals, fără rețea. O probă pe modelul real, `AzureEmbeddingModelProbe`, se rulează de mână, cu `KANABOL_AZURE_PROBE=1` și secretele `Embeddings:Azure` din user-secrets; altfel e sărită, deci în CI e mereu sărită.
- **Modelul și deployment-ul sunt setări separate.** Apelul la Azure numește deployment-ul, iar lângă vector se scrie numele modelului, ca o redenumire a deployment-ului să nu refacă vectorii.

### 19.4 Configurare și secrete

- Vectorizarea e **oprită implicit** (`Embeddings:Enabled = false`). Oprită, aplicația pornește fără nicio cheie și nu cheamă niciun model.
- Pornită, setările ei se validează la pornire, ca restul opțiunilor (§15): `Embeddings:Model` (numele modelului, fără valoare implicită), `Embeddings:UsdPerMillionTokens` (prețul modelului, §23.3), `Embeddings:Interval` (între un minut și o zi, 5 minute implicit), `Embeddings:BatchSize` (1–2048, 64 implicit) și `Embeddings:Azure:Endpoint` (o adresă https; http doar pe mașina însăși, `localhost`, `127.0.0.1` sau `::1`, unde cheia nu iese de pe ea, ca pentru înlocuitorul lui Azure din `check-search.sh`), `Embeddings:Azure:Deployment`, `Embeddings:Azure:ApiKey`. Oprită, niciuna nu se verifică. `Embeddings:FilesEnabled` (oprită implicit, §26.4) cere vectorizarea pornită, iar `Embeddings:MaxFileChunks` (1–1000, 100 implicit) se verifică doar cu ea pornită. Mesajele de validare numesc setarea, niciodată valoarea. În compose vin din `.env` (`EMBEDDINGS_ENABLED`, celelalte cinci și `EMBEDDINGS_FILES_ENABLED`, comentate în `.env.example`).
- Cheia stă în `dotnet user-secrets` în dev și în `.env` în Docker. Niciodată în git, în loguri sau în răspunsuri.

### 19.5 Vectorizarea

- Un command, `EmbedTasksCommand`, ia task-urile fără vector, cele cu textul schimbat și cele vectorizate cu alt model decât cel din configurație, apoi, la fel, comentariile (§26.3) și, cu fișierele pornite, bucățile de fișier făcute de alt model, din textul ținut în rândul lor, și fișierele necitite încă (§26.4). Ce trebuie refăcut se află în SQL, comparând textul ținut cu textul compus acum de aceeași expresie care îl trimite la model (`TaskText`: titlul, un rând gol și descrierea). Comparația ia colația titlului, `ro-x-icu`, care e deterministă, deci compară octeții: și o literă mare sau o diacritică schimbată refac vectorul.
- Lucrează în loturi ordonate după id-ul task-ului, apoi după al comentariului, cu un apel la model și o salvare pe lot. Un lot căzut nu strică loturile salvate înainte, iar command-ul se oprește la el cu eroarea `Embeddings.ModelFailed`. Oprită vectorizarea, command-ul întoarce `Embeddings.TurnedOff` fără să atingă baza.
- Un text mai lung decât limita modelului nu se trimite așa cum e, ca să nu cadă tot lotul: se trimite doar începutul lui, până la limită, iar logul numește task-ul sau comentariul. Limita și numărarea sunt ale modelului (`IEmbeddingModel.Fit`): pentru modelele OpenAI, 8191 de tokeni, numărați cu tokenizer-ul lor, `cl100k_base`. În tabelă rămâne textul întreg, ca task-ul să nu fie retrimis la fiecare rulare.
- Un worker, `EmbeddingsWorker`, cheamă command-ul după modelul `OverdueTasksWorker`: pornit după migrații, la pornire și apoi la fiecare `Embeddings:Interval`, în loturi de `Embeddings:BatchSize`, într-un scope propriu. O rulare căzută se loghează, iar următoarea reia de la primul task rămas. Cu vectorizarea oprită nu face nimic, deci e oprit implicit. Dacă API-ul se oprește în mijlocul unei rulări, rularea se anulează fără să fie logată ca o eroare, iar loturile salvate rămân.
- Fiecare apel la care modelul a răspuns scrie câți tokeni a consumat, pentru calculatorul de costuri din pasul 4. Scrie un rând în `embedding_calls`, cu scopul (`Vectorization`; întrebarea căutării vine cu §19.6), numele modelului, câte texte au plecat, tokenii, costul lor (din pasul 4, §23.3) și momentul. Rândul nu ține niciun text. Se salvează imediat după răspuns, înaintea vectorilor, ca apelul să fie numărat și când vectorii lui nu se pot salva. Un apel căzut nu are rând, pentru că n-a întors tokeni.
- **Logurile nu țin textele trimise la model** și nici vectorii. Țin cifre: câte texte, câte ale task-urilor, ale comentariilor și ale bucăților de fișier, câte fișiere au fost citite, câte loturi, câți tokeni, cât a durat. Un fișier e numit doar după id.

### 19.6 Căutarea de probă

- Un endpoint primește un text și filtre opționale (proiect, om, perioadă, „și arhivatele”) și întoarce task-urile cele mai apropiate, cu distanța. Întrebarea se vectorizează cu același model ca task-urile.
- **`POST /api/search/tasks`**, nu `GET`, cu întrebarea în body: nginx ține în access log adresa întreagă, iar logurile nu țin niciun text trimis la model (§19.5). Și fiecare căutare scrie apelul ei la model, deci nu e doar o citire.
- **Body-ul:** `question` (1–1000 de caractere, fără caractere ascunse), `projectId`, `assigneeId`, `from` și `to` (data creării task-ului în `[from, to)`; date amândouă, `to` vine după `from`), `includeArchived` și `limit` (1–50, implicit 10). Un `projectId` care nu există dă 404 `Project.NotFound`. `assigneeId` poate fi oricine, ca în rapoarte.
- **Răspunsul:** `tasks`, cele mai apropiate întâi, fiecare cu `id`, `key`, `title`, `projectId`, `projectKey`, `projectName`, `archived`, `distance` și, din pasul 6, `foundIn` (§26.6), plus `tokens`, câți tokeni a consumat întrebarea. Un task apare o singură dată, cu distanța textului lui cel mai apropiat.
- **„Și arhivatele”** aduce task-urile arhivate și pe cele din proiectele arhivate. Fără ea, rămân pe dinafară amândouă. O are oricine are `chat.use`, fără `tasks.archive` (decis 2026-11-25).
- În căutare intră doar vectorii modelului din configurație. Vectorii a două modele nu se compară. Un task fără vector încă, de exemplu unul creat de curând, apare după următoarea rulare a worker-ului.
- Distanța e cea cosinus (`<=>`): 0 pentru același sens, mai mare cu cât textele se depărtează.
- **O singură interogare.** Filtrele sunt LINQ în Application, iar `ITaskSearch` din Infrastructure, singurul strat care știe de pgvector, le pune în același SQL: `task_id IN (SELECT …)`, cea mai mică distanță `embedding <=> @vector` pe task (`GROUP BY task_id`), ordonate după ea și `task_id`, apoi, pentru fiecare dintre ele, rândul cu acea distanță, într-o subinterogare `LATERAL`, ca să se știe ce s-a potrivit (§26.6). Întrebarea pleacă drept `Vector`, dintr-o variabilă locală: ca `float[]` ar pleca drept `real[]`, pe care `<=>` nu-l primește.
- **Apelul întrebării** se scrie în `embedding_calls`, cu scopul `Search`, înainte de căutare, ca să fie numărat orice ar urma.
- **Erorile:** cu vectorizarea oprită, 409 `Search.TurnedOff`. Dacă modelul nu răspunde, 503 `Search.ModelFailed`; atunci nu se caută nimic și nu se scrie niciun apel.
- **Permisiunea `chat.use`** cere căutarea și, din pasul 2, chat-ul. Dă singură citire peste toate proiectele, fără `projects.view_all`, deci se dă doar cui are voie să vadă tot. Regula „nimeni nu dă mai mult decât are” (§4.4) se aplică și ei. Se citește din token, ca `reports.view`.
- **Datele de probă:** `scripts/search-data.sh` rulează întâi `scripts/demo-data.sh`, apoi adaugă prin API proiectele a cinci echipe ale unei firme și site-ul ei vechi, arhivat, cu cele 263 de task-uri din `scripts/search-data.txt`. Sunt scrise cum scriu oamenii: unele doar cu titlu, unele fără diacritice, iar aceleași idei revin în alte proiecte, cu alte cuvinte. Scriptul nu cheamă modelul, vectorii îi face worker-ul. Toate task-urile primesc data creării de la rulare, deci filtrul pe perioadă nu se poate judeca pe ele.
- **Verificările pasului:** `scripts/check-search.sh` (§14.7). Pe API-ul real, clientul Azure vorbește prin HTTP cu un înlocuitor al lui Azure, în Node, deci nicio verificare și nicio rulare din CI nu cheamă Azure. Proba pe Azure-ul real rămâne de mână, cu `KANABOL_AZURE_PROBE=1`.

### 19.7 Pentru pașii următori

- **Textul scris de oameni e date, nu instrucțiuni.** Ce scrie cineva într-un task sau într-un comentariu nu schimbă ce face modelul de chat.
- **Cifrele nu vin din căutare.** Pentru totaluri, modelul de chat primește unelte peste rapoartele existente, niciodată SQL scris de el.

---

## 20. Chat cu RAG — pasul 2: primul răspuns

Pasul 2 pune un model de chat peste căutarea din pasul 1: o întrebare primește un răspuns scris din task-urile găsite, cu sursele lui. E doar API, chemat din Swagger. Uneltele pentru cifre vin în pasul 3, conversațiile și costurile în pasul 4, iar pagina în pasul 5. Deciziile: „Modele AI în spatele unei interfețe” (`docs/adr/0022`) și „Modelul de chat prin Claude API” (`docs/adr/0023`).

Regulile de aici sunt noi și sunt scrise înaintea codului. Secțiunile existente pe care le ating (§2 pachetele, §3 structura, §4.6 erorile, §5.1 entitățile, §13.3 compose, §15 secretele) se schimbă în același commit cu codul lor, ca la §19. Ce rămâne de ales la implementare e numit în subsecțiunea lui și intră aici odată cu codul care îl alege.

### 20.1 O întrebare, un răspuns

- Fiecare întrebare a fost de sine stătătoare până la pasul 6. Din pasul 4, întrebarea cu răspuns se salvează într-o conversație; din pasul 6, la o întrebare într-o conversație începută pleacă întâi ultimele 5 întrebări ale ei, cu răspunsurile lor, ca istoric (§26.7).
- Răspunsul e scris doar din ce întorc uneltele. În pasul 2 e o singură unealtă, căutarea task-urilor după înțeles.
- Cere `chat.use`, din token, ca și căutarea (§19.6).
- Întrebarea vine în body-ul unui `POST`, din același motiv ca la căutare: adresa ajunge în access log, iar textele trimise la un model nu ajung în niciun log. Ruta e `POST /api/chat/answers`, cu `question` (1–1000 de caractere, fără caractere ascunse), `includeArchived`, din pasul 4 `conversationId`, opțional (§23.1), și din grupul 33 `model`, opțional, doar la o conversație nouă și doar cu `chat.choose_model` (§25.4).

### 20.2 Bucla de unelte

- Aplicația trimite modelului instrucțiunile ei, întrebarea omului și descrierea uneltelor. Modelul întoarce textul final sau o cerere de unealtă, cu parametrii completați de el. Aplicația execută unealta, îi trimite rezultatul și cheamă modelul din nou, până la un răspuns sau până la limita de runde.
- **Modelul nu atinge baza.** El cere, iar aplicația execută, în codul ei. Nu primește SQL, nu primește o conexiune și nu hotărăște ce are voie să vadă. Permisiunile, filtrele și limitele rămân ale aplicației.
- **Limite pe fiecare cerere:** câte runde de unelte, câți tokeni are răspunsul și cât e așteptat modelul. Sunt setări (§20.6): `Chat:MaxToolRounds` (1–20, 5 implicit), `Chat:MaxAnswerTokens` (256–16000, 4096 implicit, cu tot cu gândirea modelului) și `Chat:Timeout` (între 5 secunde și 5 minute, un minut implicit, pentru un apel la model). Când modelul cere unelte și după ultima rundă permisă, cererea aceea nu se mai execută, iar omul primește un răspuns fără text, încheiat ca `RoundLimit`, cu căutările făcute până atunci.
- Bucla stă în Application, într-un command, și nu știe ce furnizor e în spatele interfeței.

### 20.3 Unealta de căutare

- **Aceeași căutare** ca la `POST /api/search/tasks` (§19.6): aceeași interogare și aceleași reguli pentru vectori și arhivate. Nu e o a doua implementare.
- **Textul căutării îl scrie modelul**, din întrebarea omului, și poate căuta de mai multe ori pentru o întrebare. Proba pe modelul real a arătat că o întrebare vagă ratează task-ul, iar una care numește lucrul îl găsește.
- **Parametrii modelului:** textul, proiectul (cheie sau nume), omul (nume), perioada și câte rezultate. Modelul nu primește și nu trimite id-uri.
- **Proiectul și omul se caută în bază.** O valoare negăsită se întoarce modelului ca negăsită, cu numele apropiate, niciodată sărită în tăcere: o căutare fără filtrul cerut ar răspunde la altă întrebare.
- **Perioada:** modelul alege, după întrebare, între data creării și data finalizării task-ului, iar răspunsul spune ce dată a folosit (decis 2026-11-26). Modelul scrie zile întregi (`from`, `to`, amândouă incluse), în fusul orar al programului de lucru. Un task neterminat n-are dată de finalizare, deci rămâne în afara oricărei perioade de finalizare. Endpoint-ul de căutare primește aceeași alegere, în câmpul `date` (`Created` implicit, sau `Completed`).
- **„Și arhivatele” nu e parametru al modelului.** O alege omul, în cerere, iar unealta o aplică la fiecare căutare a cererii.
- **Ce întoarce:** datele task-ului, nu doar titlul: cheia, titlul, descrierea, proiectul, coloana, asignații, când a fost creat și terminat, dacă e arhivat. Din pasul 6, la un task găsit după un comentariu sau un fișier, și `found_in`, cu textul potrivit (§26.6); la celelalte, nimic în plus.
- **Distanța nu e prag.** Nicio căutare nu taie rezultatele după distanță: în probă, cea mai mică distanță a fost a unui rezultat greșit. Modelul primește rezultatele și judecă el.
- **Cât pleacă la model:** 5 task-uri dacă nu cere altfel, cel mult 10; descrierea, tăiată la 500 de caractere; fără distanță și fără id-uri. Fiecare rezultat se plătește din nou ca intrare la fiecare rundă următoare.
- **Argumente care nu se pot citi** (fără text de căutat, o zi scrisă altfel, o perioadă întoarsă) se întorc modelului ca greșeală a cererii, cu ce e greșit, fără să se caute nimic. Căutarea oprită sau modelul de vectorizare care nu răspunde opresc tot răspunsul.

### 20.4 Răspunsul

- **Textul**, în română.
- **Sursele:** doar task-urile pe care răspunsul le numește și pe care o unealtă a cererii chiar le-a întors (decis 2026-11-26; din pasul 3, orice unealtă, nu doar căutarea, §21.6). Le stabilește aplicația, din rezultatele uneltelor, nu modelul: o cheie pe care modelul o scrie fără s-o fi primit nu ajunge sursă.
- **Sursele, unde au fost găsite** (din pasul 6): `foundIn`, ca la căutare (§26.6).
- **Filtrele folosite:** proiectul, omul, perioada cu felul datei, arhivatele, pentru fiecare căutare (`searches`), cu câte task-uri a găsit, câte dintr-un comentariu și câte dintr-un fișier (`inComments`, `inFiles`, din pasul 6). Din pasul 3, și cifrele cerute, cu filtrele lor (`figures`, §21.6).
- **Tokenii:** ai căutărilor și ai modelului de chat, la intrare și la ieșire. La intrare, tot ce a citit modelul, și ce a citit din cache-ul de prompt sau a scris în el (§23.7).
- **Conversația** (`conversationId`, din pasul 4): cea în care s-a salvat întrebarea (§23.1).
- **Modelul** (`model`, din grupul 33): cel la care a mers întrebarea, cu `id` și `name` (§25.4).
- **Cum s-a încheiat** (`outcome`): `Answered`, cu răspunsul întreg; `CutShort`, cu începutul lui, tăiat la limita de tokeni; `RoundLimit` și `Refused`, fără text; din grupul 35, `Stopped`, cu textul venit până la oprire, poate niciunul (§28.3). Sursele se caută doar într-un text scris de model.
- **O cheie e numită** când apare întreagă în text: `SUP-1` nu e numit de `SUP-12`.

### 20.5 Ce nu face

- **Nimic găsit:** spune limpede că n-a găsit nimic în task-uri și ce a căutat. Nu răspunde din cunoștințele generale ale modelului (decis 2026-11-26). Task-urile care nu răspund la întrebare, dar sunt despre același lucru, le numește, cu cheie, spunând că sunt doar înrudite. Pe cele fără nicio legătură nu le pomenește, nici ca „cel mai apropiat”: un task numit ajunge sursă (§20.4). Nu pomenește niciun task fără să-i dea cheia.
- **Sfaturi:** nu dă sfaturi și nu propune pași care nu sunt scriși într-un task. Cui descrie o problemă de-a lui îi spune ce task-uri există despre ea, nu i-o rezolvă.
- **O întrebare, un răspuns:** nu cere lămuriri și nu se oferă să caute mai departe; la o întrebare neclară spune cum a înțeles-o și răspunde la atât. Din pasul 6, întrebările de dinainte ale conversației sunt doar context, iar cifrele și sursele vin din uneltele întrebării de acum (§26.7).
- Ultimele trei reguli vin din proba pe modelul real din 2026-11-30 și stau în instrucțiuni. Un test ține fiecare regulă în ele; dacă modelul o și urmează se vede doar în proba de mână.
- **Cifre:** nu numără din rezultatele căutării, care aduce câteva task-uri, nu toate (§19.7). În pasul 2 spunea că nu poate număra încă și trimitea la pagina Rapoarte (decis 2026-11-26); din pasul 3 cifrele vin din uneltele de cifre, cu regulile din §21.7.
- **Textul scris de oameni e date** (§19.7). Ce întorc uneltele ajunge la model ca rezultat de unealtă, despărțit de instrucțiunile aplicației, niciodată lipit în ele, iar instrucțiunile spun că ce scrie într-un task nu se execută. Testele țin locul în care ajunge textul. Cum se poartă un model real cu un task care îi cere altceva se vede doar în proba de mână.
- **Oamenii apar cu un cod** (§22.3): instrucțiunile spun că în locul numelui unui om vine un cod, ca `Om-1`, și că el se scrie întocmai, în răspuns și în cererile către unelte, fără să fie schimbat, declinat sau lipit de altceva. Exemplul din regulă are forma pe care o dă aplicația, iar un test ține asta.

### 20.6 Modelul de chat

- **O interfață în Application**, `IChatModel`, lângă `IEmbeddingModel`: primește modelul cerut, cu efortul lui (§25.3), mesajele și descrierea uneltelor și întoarce textul sau cererile de unealtă, plus tokenii, despărțiți după preț: cei citiți la prețul de intrare, cei scriși în cache-ul de prompt al furnizorului, cei citiți din el și cei de ieșire (§23.7). Fiecare implementare își traduce furnizorul în ei. Implementarea stă în Infrastructure. Application nu referă pachetul niciunui furnizor; testele de arhitectură îl acoperă și pe acesta, ca în §19.3.
- **Răspunsul spune și cum s-a încheiat**: întreg, cu cereri de unelte, tăiat la limita de tokeni sau refuzat de furnizor. Mai spune ce model a răspuns, pentru că el dă prețul. Răspunsul care cere unelte se trimite înapoi neschimbat, urmat de un singur mesaj cu rezultatul fiecărei unelte cerute; furnizorul refuză o conversație care nu respectă asta, iar modelul fals din teste o refuză la fel.
- **Furnizorul** e, momentan, Claude API, cu modelele din `Chat:Models` (§25.1): Haiku 5.5, Sonnet 5.5 și Opus 5.5. Până la grupul 33 a fost doar `claude-opus-5-5` (`docs/adr/0023`), ales fără comparația de mână cu alți candidați: prețul la intrare și la ieșire, chemarea de unelte, data de retragere a modelului și româna. Interfața nu depinde de alegere: o singură implementare servește toate modelele, iar fiecare cerere îl numește pe al ei.
- **Niciun test nu cheamă un model real** (§19.3). Testele folosesc un model fals, care răspunde după scenariul dat de test: cere o unealtă, apoi scrie un răspuns. Clientul furnizorului, `AnthropicChatModel`, se testează pe răspunsuri false, fără rețea. Proba pe modelele reale, `AnthropicChatModelProbe`, se rulează de mână, pe fiecare model din `Chat:Models` (§25.3), cu `KANABOL_CLAUDE_PROBE=1` și cheia din user-secrets; altfel e sărită, deci în CI e mereu sărită.
- **Un apel** are cel mult `Chat:Timeout` și se reia o singură dată la un eșec care poate trece (limita de cereri, serviciul supraîncărcat). Orice eșec ajunge la aplicație ca `ChatFailedException`, cu statusul în mesaj, niciodată cu conversația sau cu cheia. Un refuz al furnizorului nu e eșec: e un răspuns încheiat ca refuzat, iar cererea nu se reia pe alt model.
- **Oprit implicit** (`Chat:Enabled = false`). Oprit, aplicația pornește fără nicio cheie de chat și nu cheamă niciun model de chat. Pornit, cere și vectorizarea pornită (§19.4), pentru că fără ea n-are ce căuta. Setările lui se validează la pornire doar când e pornit, ca restul opțiunilor (§15): `Chat:Models` (cel puțin un model, fiecare cu id-ul, numele, efortul și cele patru prețuri ale lui, ale cache-ului de prompt incluse, fără valori implicite, pentru că modelul dă prețul, §23.3 și §25.1), `Chat:MonthlyLimitUsd` (limita lunară, §23.5), limitele din §20.2, `Chat:Anthropic:ApiKey` și `Chat:Anthropic:Endpoint` (adresa API-ului, implicit cea reală; https, sau http doar către mașina locală, pentru înlocuitorul din verificări). Mesajele de validare numesc setarea, cu locul ei în listă la modele (`Chat:Models:0:Name`), niciodată valoarea. În compose vin din `.env`: `CHAT_ENABLED`, cele trei locuri ale modelelor, `CHAT_MODEL_1_*` … `CHAT_MODEL_3_*` (§25.1), `CHAT_MONTHLY_LIMIT_USD` și `CHAT_ANTHROPIC_API_KEY` (§13.3).
- Cheia stă unde stă și cea de vectorizare (§19.4): `dotnet user-secrets` în dev și `.env` în Docker. Niciodată în git, în loguri sau în răspunsuri.
- **Erorile** urmează căutarea (§19.6): cu chat-ul oprit, 409 `Chat.TurnedOff`; cu limita lunară atinsă, 409 `Chat.MonthlyLimitReached` (§23.5); dacă modelul nu răspunde, 503 `Chat.ModelFailed`.

### 20.7 Tokenii și logurile

- Fiecare apel la care modelul de chat a răspuns își scrie tokenii, despărțiți după preț, pentru că au prețuri diferite (§20.6), și, din pasul 4, costul (§23.3). Rândul se scrie imediat după răspuns, ca la vectorizare (§19.5), și nu ține niciun text. Căutările cererii își scriu apelurile ca până acum, cu scopul `Search`. Apelurile de chat se scriu într-o tabelă a lor, `chat_calls` (§5.1), pentru că au mai multe numere de tokeni și niciun scop. Se scrie și apelul care a atins limita de runde: modelul a răspuns, deci e plătit.
- La fiecare rundă modelul primește din nou tot ce s-a spus până atunci: instrucțiunile, întrebarea, cererile lui și rezultatele. Tokenii de intrare cresc deci cu fiecare rundă, iar limita de runde e și o limită de cost. Instrucțiunile și uneltele, aceleași la fiecare rundă, se citesc din cache-ul de prompt, mult mai ieftin (§23.7).
- **Logurile nu țin** întrebarea, răspunsul, cererile de unealtă sau rezultatele lor (§19.5). Țin cifre: câte runde, câte căutări, câți tokeni (și câți dintre ei s-au citit din cache-ul de prompt sau s-au scris în el, §23.7), cât a durat, și id-ul modelului întrebat (§25.4).

### 20.8 Verificările pasului

- `scripts/check-chat.sh` (§14.7), pe API-ul real, cu un înlocuitor al modelului de chat, în Node, care cere unealta și apoi răspunde, ca înlocuitorul lui Azure din `check-search.sh`. Nicio verificare și nicio rulare din CI nu cheamă un model real.
- **Pasul e gata când**, din Swagger: o întrebare despre task-uri primește un răspuns cu surse care există; una fără nimic potrivit primește „n-am găsit”; una cu cifre primește trimiterea la Rapoarte; un task cu instrucțiuni în descriere nu schimbă ce face chat-ul. Testele trec fără nicio cheie.

---

## 21. Chat cu RAG — pasul 3: cifrele

Pasul 3 îi dă modelului de chat unelte pentru cifre și pentru un task numit după cheie. O întrebare cu cifre primește cifrele pe care le arată și pagina Rapoarte, din aceleași interogări, nu din căutare (§19.7). Rămâne doar API, chemat din Swagger, cu o întrebare și un răspuns (§20.1). Conversațiile și costurile vin în pasul 4, iar pagina în pasul 5.

Regulile de aici au fost scrise înaintea codului. Secțiunile existente pe care le ating (§4.4 permisiunile, §20.4 răspunsul, §20.5 regula cifrelor) s-au schimbat în același commit cu codul lor, ca la §19 și §20, iar ce rămăsese de ales la implementare e scris acum în subsecțiunea lui.

### 21.1 Uneltele

- **Interogări fixe.** Fiecare unealtă de cifre rulează o interogare a aplicației, scrisă în codul ei, cu filtrele cerute de model. Modelul nu scrie SQL și nu numără el: cere, iar aplicația execută (§20.2).
- **Aceleași interogări ca pagina Rapoarte** (§5.1.1), nu o a doua implementare. Pe aceleași filtre, chat-ul și pagina dau aceleași cifre.

| Unealta | Ce întoarce | De unde |
|---|---|---|
| Căutarea | Task-urile apropiate ca înțeles de un text | Pasul 2 (§20.3) |
| Task-uri terminate | Câte s-au terminat într-o perioadă: totalul, pe om, pe proiect, pe săptămâni sau luni | Raportul `completed` |
| Durate | Lead time și cycle time, ca medie și mediană, și timpul pe coloane | Raportul `cycle-time` |
| Termene | Câte sunt depășite, câte s-au terminat târziu și câte la timp | Raportul `deadlines` |
| Timp lucrat | Estimat față de lucrat, abaterea, pe om, pe proiect, și task-urile care au depășit | Raportul `work-time` |
| Numărătoarea | Câte task-uri sunt acum, pe proiecte și pe coloane | Interogare nouă (§21.4) |
| Task-ul după cheie | Un task, cu datele lui | Interogarea existentă (§21.5) |
| Durata unui task | Mediana și intervalul timpului lucrat la task-urile terminate care seamănă cu el, raportul față de estimare și durata din estimarea lui | Căutarea și timpul lucrat al rapoartelor (§27, grupul 34) |

- **Unealta se alege după nume**, dintr-o listă de unelte înregistrate în aplicație, toate în spatele aceleiași interfețe, `IChatTool`. Bucla nu știe ce face fiecare: îi dă modelului definiția fiecăreia, o alege pe cea numită de cerere și trimite rezultatul înapoi. O unealtă pe care aplicația n-o are se întoarce modelului ca rezultat eșuat, cu numele celor care există, fără să oprească cererea.
- **Modelul primește cinci unelte**, în ordinea asta: `search_tasks`, `get_report`, `count_tasks`, `get_task` și, din grupul 34, `estimate_task` (§27.1). Alegerea omului pentru arhivate ajunge la fiecare, din cerere, niciodată dintr-un argument al modelului; uneltele de cifre n-o folosesc (§21.2, §21.4), în afară de durată, care o aplică task-urilor asemănătoare (§27.2).
- **O singură unealtă pentru rapoarte**, `get_report`, cu raportul ca parametru (`report`), nu câte una pentru fiecare. Proiectul, omul și perioada sunt aceleași la toate patru, iar descrierea lor s-ar plăti de patru ori la fiecare apel: pe textele schițate, cam 710 tokeni pentru una singură, față de cam 1.540 pentru patru (§21.8). Are toate cele patru rapoarte: `completed`, `cycle_time`, `deadlines` și `work_time`.
- **Citirea unui raport e una singură**, într-o clasă a lui (`CompletedReport`, `CycleTimeReport`, `DeadlinesReport`, `WorkTimeReport`), pe care o cheamă și handler-ul endpoint-ului, după ce verifică accesul, și unealta.
- **Ce are fiecare în plus:** timpul pe coloane vine doar cu un proiect, ca pe pagină; task-urile cu termenul depășit sunt starea de acum, oricare ar fi perioada; la timpul lucrat vin și task-urile care și-au depășit estimarea, cel mult 20, cu cheie și titlu.

### 21.2 Parametrii și perioada

- **Proiectul și omul** se dau ca la căutare (§20.3): proiectul prin cheie sau nume, omul prin nume, niciodată prin id. Se caută în bază, într-un singur loc pentru toate uneltele. O valoare negăsită se întoarce modelului ca negăsită, cu numele apropiate, fără să se ruleze nimic.
- **Perioada** e în zile întregi, `from` și `to` amândouă incluse, în fusul orar al programului de lucru, ca la căutare.
- **Fără perioadă în întrebare:** ultimele 30 de zile, cu ziua de azi, cum se deschide pagina Rapoarte (decis 2026-11-30). O pune aplicația când modelul nu dă una, iar rezultatul uneltei spune perioada folosită și că a pus-o aplicația. Ziua de azi e cea din fusul programului de lucru. Doar cu prima zi, perioada ține până azi; doar cu ultima, sunt cele 30 de zile de până la ea.
- **Răspunsul spune mereu perioada** și filtrele cifrelor. O cifră fără perioada ei nu se poate verifica pe pagina Rapoarte.
- **Cel mult 366 de zile**, cât primesc rapoartele (§5.1.1). O cerere pe care raportul o refuză (o perioadă prea lungă, `from` după `to`) se întoarce modelului ca rezultat, cu ce e greșit, nu ca eroare a cererii de chat.
- **Seria** e pe săptămâni sau pe luni (`by`), la task-urile terminate și la termene, cum o au rapoartele. Vine doar când modelul o cere, adică atunci când întrebarea e despre evoluția în timp; fără `by`, rezultatul n-are serie. Pe săptămâni are cel mult 26 de perioade, o jumătate de an: o perioadă mai lungă se dă pe luni, cel mult 13, iar rezultatul spune că aplicația a schimbat pasul. Fiecare perioadă a ei e numită după ziua de pe ceasul cu care a început perioada cerută, deci săptămâna de după schimbarea orei începe tot lunea.
- **„Și arhivatele” nu schimbă cifrele.** Uneltele de rapoarte numără ce numără rapoartele (§5.1.1): și task-urile arhivate după ce au fost terminate, și pe cele din proiectele arhivate. Un proiect arhivat poate fi deci numit în cerere, orice ar fi ales omul la arhivate.

### 21.3 Accesul

- **`chat.use` ajunge pentru cifre** (decis 2026-11-30). Uneltele nu cer `reports.view` și nu se uită la rolul pe proiect. E regula de la căutare (§19.6): permisiunea chat-ului dă citire peste toate proiectele, deci se dă doar cui are voie să vadă tot.
- **Pagina Rapoarte și endpoint-urile `/api/reports` nu se schimbă:** cer în continuare `reports.view` sau un owner al proiectului cerut (§5.1.1). Cine are doar `chat.use` primește cifre în chat, dar nu deschide pagina.
- Regula de acces rămâne a aplicației, în codul ei. Modelul nu hotărăște ce are voie să vadă cel care întreabă (§20.2).
- **Unde stă fiecare verificare:** `chat.use` se cere pe endpoint-ul chat-ului, din token. Unealta de rapoarte nu trece prin `ReportAccess`, verificarea endpoint-urilor `/api/reports`: citește raportul direct, din clasa lui (§21.1). Testele țin amândouă părțile, pentru fiecare dintre cele patru rapoarte: cine are doar `chat.use` primește cifrele tuturor proiectelor de la unealtă și e refuzat de endpoint-ul raportului.

### 21.4 Numărătoarea

- **De ce există:** cele patru rapoarte numără ce s-a terminat, cât a durat, termenele și timpul lucrat. Niciunul nu spune câte task-uri sunt acum, deci „câte task-uri are echipa X?” n-ar primi o cifră.
- **Ce numără** (decis 2026-11-30): task-urile de acum, pe proiecte și pe coloane, cu filtru de proiect și de om. Nu are perioadă: e starea din momentul întrebării.
- **Cum:** o interogare nouă a aplicației, fixă și doar de citire, cu filtre, ca rapoartele.
- **Deschis** înseamnă neterminat: în orice coloană în afară de „Gata”. **Terminat** înseamnă în „Gata” și încă pe board. Rezultatul le dă pe amândouă, ca „câte task-uri are echipa X?” să primească un răspuns limpede.
- **Arhivatele nu se numără**, nici task-urile arhivate, nici proiectele arhivate, orice ar fi ales omul la „și arhivatele”: un proiect arhivat nu mai are nimic în lucru, ca la task-urile cu termenul depășit (§5.1.1). Un proiect arhivat numit în cerere se întoarce deci ca negăsit.
- **Pe prioritate** se numără doar task-urile deschise, de la cea mai mare, și doar prioritățile care au ceva.
- **Unealta** e `count_tasks`, cu proiectul și omul ca singuri parametri. Proiectul cerut apare și când n-are niciun task: zero e un răspuns. Rezultatul are marginile din §21.8: cel mult 20 de proiecte, cele cu mai multe task-uri deschise întâi, iar din fiecare doar coloanele care au ceva.

### 21.5 Task-ul după cheie

- **Peste interogarea existentă** a task-ului după cheie, ca `SUP-12`.
- **Ce ajunge la model** (decis 2026-11-30): cheia, titlul, descrierea, proiectul, coloana, prioritatea, asignații, termenul, estimarea, timpul lucrat, când a fost creat și terminat, dacă e arhivat. Fără comentarii, fără istoric, fără atașamente și fără motivul pauzei, care e tot text scris de oameni. Comentariile vin în pasul 6. Un test ține lista: un câmp în plus îl pică.
- **Unealta** e `get_task`, cu cheia ca singur parametru. Cheia se caută cum o caută pagina task-ului, în orice scriere, iar task-ul se citește cu citirea panoului de detalii. `chat.use` ajunge, fără să fii membru al proiectului (§21.3); endpoint-ul task-ului rămâne al membrilor.
- **O cheie negăsită** se întoarce modelului ca negăsită. **Un task arhivat**, sau unul dintr-un proiect arhivat, vine doar cu „și arhivatele”, pe care o alege omul, în cerere (§20.3). Fără ea, modelul află doar că task-ul e arhivat, ca răspunsul să poată spune de ce nu-l arată, și nimic din el.
- **Descrierea e date** (§19.7): un task adus după cheie nu schimbă ce face chat-ul, orice ar scrie în el.
- **Descrierea** pleacă întreagă până la 4.000 de caractere. Una mai lungă, care poate avea până la 20.000, e tăiată acolo, iar rezultatul spune că a fost tăiată. La căutare, unde vin mai multe task-uri odată, descrierea pleacă tăiată la 500.

### 21.6 Răspunsul

- **Sursele:** task-urile pe care răspunsul le numește și pe care le-a întors orice unealtă a cererii: căutarea, task-ul după cheie, lista depășirilor de la timpul lucrat. Le stabilește tot aplicația, din rezultatele uneltelor (§20.4). Fiecare unealtă îi dă buclei, pe lângă textul pentru model, task-urile din el; un răspuns poate avea deci surse fără nicio căutare. O unealtă care doar numără nu dă niciun task.
- **Cifrele nu au surse**, pentru că un raport nu e un task. Răspunsul endpoint-ului spune în schimb, în `figures`, ce cifre a primit modelul, în ordinea în care le-a cerut, ca pagina din pasul 5 să le poată arăta. Fiecare are `kind` (`completed`, `cycle_time`, `deadlines` sau `work_time` pentru un raport, `tasks_now` pentru numărătoarea task-urilor de acum, `duration` pentru durata unui task, §27.5), `project` și `person`, cu numele găsite, `from` și `to`, zile întregi amândouă incluse, și `by`, pasul seriei. Ce n-a fost dat e `null`: numărătoarea n-are perioadă, iar un raport fără serie n-are `by`. Durata are în plus `task`, cheia întrebată, sau `text`, task-ul descris de model, și `similar`, câte task-uri asemănătoare au intrat; celelalte le au `null`. O cerere care n-a rulat nimic, cu un nume negăsit sau cu argumente greșite, nu apare, ca la căutări. La limita de runde, cifrele primite până atunci rămân în răspuns.
- **Tokenii** se scriu ca până acum (§20.7). Uneltele de cifre nu cheamă modelul de vectorizare, deci nu adaugă tokeni de căutare.

### 21.7 Ce nu face

- **Nu numără din rezultatele căutării.** O cifră din răspuns vine doar dintr-o unealtă de cifre. Căutarea aduce câteva task-uri, nu toate (§19.7).
- **O cifră pe care nicio unealtă n-o dă:** spune că n-o are. Nu o estimează și nu o compune din altele. Singura excepție e durata unui task, apreciată din descrierea lui (§27.3, decis 2026-12-07).
- **Spune de unde e fiecare cifră:** perioada și filtrele ei, proiectul și omul. Când perioada a pus-o aplicația, spune că întrebarea n-a dat una (§21.2).
- **Nu recalculează:** cifrele, duratele și procentele le spune cum le-a primit (§21.8).
- **Alege unealta după întrebare:** căutarea pentru task-uri după subiect, task-ul după cheie când întrebarea numește una, numărătoarea pentru câte sunt acum, rapoartele pentru ce s-a întâmplat într-o perioadă și, din grupul 34, durata din task-urile asemănătoare, când descrierea unui task nu ajunge ca să-i aprecieze durata (§27.6).
- **Un task arhivat pe care nu l-a primit** rămâne nespus: spune doar că e arhivat (§21.5).
- **Regula cifrelor din §20.5**, trimiterea la pagina Rapoarte, e înlocuită de cele de mai sus. Celelalte reguli din §20.5 rămân.
- Regulile stau în instrucțiuni, iar un test ține fiecare regulă în ele. Dacă modelul o și urmează se vede doar în proba de mână.
- **De văzut la proba pe modelul real:** cât calculează modelul singur peste cifrele primite, ca diferențe și procente.

### 21.8 Costul, datele și logurile

- **Fiecare unealtă își adaugă descrierea la fiecare apel** (§20.7). La sfârșitul pasului 2, primul apel al unei întrebări lua cam 1.830 de tokeni: instrucțiunile, singura unealtă și întrebarea. Se măsoară din nou, cu uneltele noi, pe modelul real. Până atunci tokenii unei descrieri se estimează din lungimea ei: adăugarea regulilor din 2026-11-30 a arătat cam 2,2 caractere la un token pentru textul românesc. După estimarea asta, cele patru unelte iau cam 1.780 de tokeni, iar instrucțiunile cu regulile pasului 3 cam 1.190, deci primul apel al unei întrebări urcă spre 3.200 de tokeni. Unealta duratei și regulile ei (§27) adaugă, după aceeași estimare, cam 650, iar ordinea duratei din 2026-12-07, încă vreo 400.
- **Rezultatul unei unelte de cifre e scurt:** cifrele, perioada și filtrele folosite. Fiecare rezultat se plătește din nou la fiecare rundă următoare (§20.7), deci are margini: seria doar la cerere și cel mult 26 de săptămâni (§21.2); o listă pe oameni sau pe proiecte are cel mult 20 de rânduri, primele în ordinea raportului, iar rezultatul spune câte au rămas pe dinafară; ce nu e (un filtru nedat, o durată fără nimic de măsurat) nu se scrie deloc. Un an întreg cerut pe săptămâni a scăzut așa de la peste 2.000 de caractere la sub 700, iar un test ține marginea.
- **Duratele și procentele pleacă în cuvinte**, rotunjite cum le rotunjește pagina Rapoarte, nu în secunde: „5 zile 2 h” pentru timpul de pe calendar, „2 h 30 min” pentru timpul lucrat, care e în orele programului și nu ajunge niciodată la zile, „75 %” și „+42 %”. Modelul nu convertește nimic, deci răspunsul spune ce arată și pagina. Ce nu se poate măsura lipsește, nu e zero.
- **Ce pleacă la furnizorul modelului**, pe lângă ce pleca în pasul 2: cifrele rapoartelor, cu numele proiectelor din ele și cu aliasuri în locul numelor oamenilor (§22). Comentariile și istoricul nu pleacă.
- **Logurile** rămân fără întrebare, răspuns, cereri de unealtă și rezultate (§20.7). Țin cifre: câte cereri a primit fiecare unealtă, după numele ei din cod. Un nume inventat de model se numără ca `unknown`, fără să fie scris: ar putea repeta ce a scris un om.

### 21.9 Verificările pasului

- **Niciun test nu cheamă un model real** (§19.3). Modelul fals din teste cere uneltele noi după scenariul dat de test.
- `scripts/check-chat.sh` are task-urile 4 și 5 pentru pasul 3, pe API-ul real, cu același înlocuitor al modelului de chat. Înlocuitorul alege unealta după cuvintele întrebării: cere fiecare dintre cele patru rapoarte, numărătoarea și un task după cheie. Cifrele pe care le primește se compară cu `/api/reports`, pe aceleași zile și același proiect, iar numărătoarea cu tabelele. Mai verifică: perioada pusă de aplicație e ultimele 30 de zile; o întrebare cu cifre nu face nicio căutare; task-ul adus după cheie și cel care și-a depășit estimarea ajung surse; un task arhivat vine doar la cerere; logul numără cererile fiecărei unelte și nu ține niciun text.
- **Datele de probă pentru cifre:** `scripts/report-data.sql`, rulat după `scripts/search-data.sh`, pe o bază de probă. Datele de probă se fac prin API (§19.6), unde timpul nu trece: fiecare task e creat și terminat în clipa rulării, deci duratele sunt de câteva secunde și niciun task n-are timp lucrat. Scriptul scrie un trecut direct în tabele, pentru 60 de task-uri ale celor cinci proiecte de probă: terminate în ultimele 36 de zile, cu mutările în istoric, cu estimări și timp lucrat, unele peste estimare, cu termene respectate și depășite, plus 15 task-uri deschise cu termenul trecut. Titlurile și descrierile rămân neatinse, deci niciun task nu se vectorizează din nou. Nu e pentru o bază cu munca reală a unei echipe.
- **Un câmp cu același nume înseamnă același lucru la toate uneltele.** Proba cu înlocuitorul a arătat de ce: `tasks` era o listă la căutare și un număr la rapoarte, și înlocuitorul a picat pe el. Numărul task-urilor terminate dintr-un raport se numește `finished_tasks`.
- **Pasul e gata când**, din Swagger: câte o întrebare pentru fiecare raport primește cifrele pe care le arată și pagina Rapoarte, pe aceleași filtre; „câte task-uri are echipa X?” primește o cifră; o întrebare despre un task numit după cheie îl aduce, fără să-i urmeze instrucțiunile din descriere; o întrebare fără perioadă spune că a folosit ultimele 30 de zile; cine are doar `chat.use` primește cifre. Testele trec fără nicio cheie.

---

## 22. Chat cu RAG — aliasuri pentru numele oamenilor

Numele oamenilor nu pleacă la modelul de chat. Aplicația pune în locul fiecăruia un alias, ca `Om-3`, iar în răspunsul către om pune numele la loc. Furnizorul modelului vede astfel cifre și task-uri despre „Om-3”, nu despre un om anume. Regulile vin între pașii 3 și 4 ai chat-ului și trebuie să fie în cod înainte ca chat-ul să fie pornit pe datele reale ale unei echipe. Rămâne doar API, chemat din Swagger, cu o întrebare și un răspuns (§20.1).

Regulile de aici au fost scrise înaintea codului. Secțiunile existente pe care le ating (§20.5 regulile din instrucțiuni, §21.8 ce pleacă la furnizor) se schimbă în același commit cu codul lor, ca la §19, §20 și §21: §21.8 s-a schimbat odată cu bucla, iar §20.5 odată cu regula din instrucțiuni.

### 22.1 Unde se face

- **Într-un singur loc, în bucla de unelte** (§20.2). Toate textele spre model și dinspre el trec pe acolo:

| Textul | Direcția | Ce se face |
|---|---|---|
| Întrebarea omului | spre model | numele devine alias |
| Rezultatul fiecărei unelte | spre model | numele devine alias |
| Argumentele unei cereri de unealtă | de la model | aliasul devine nume, înainte ca unealta să ruleze |
| Răspunsul | de la model | aliasul devine nume |

- **Uneltele nu se schimbă** și nu știu de aliasuri: primesc nume și întorc nume. O unealtă nouă e acoperită fără nicio schimbare.
- **Ce a scris modelul într-o rundă** se trimite înapoi la runda următoare neschimbat, cu aliasuri (§20.2). Doar copia argumentelor dată uneltei primește numele.
- **`searches`, `figures` și sursele** din răspunsul endpoint-ului vin din aplicație, nu prin model (§20.4, §21.6), deci au numele adevărate.
- **Modelul de vectorizare** primește textul unei căutări cu numele adevărate, chiar dacă modelul de chat a scris un alias în el: vectorii task-urilor sunt făcuți din texte cu nume (§19).

### 22.2 Ce nume se înlocuiesc

- **Doar numele oamenilor** (decis 2026-12-01). Numele proiectelor, cheile task-urilor și coloanele pleacă cum sunt: modelul are nevoie de numele proiectelor ca să lege întrebarea de un proiect (§20.3).
- **Numele afișat, întreg, al fiecărui utilizator**, activ sau nu (decis 2026-12-01), oriunde apare într-un text care pleacă, cu litere mari sau mici, cu sau fără diacritice, ca la căutarea numelor (§20.3).
- **Sigur, în câmpurile scrise de aplicație:** asignații unui task, rândurile pe om din rapoarte, filtrul de om, lista de oameni oferită când un nume nu e găsit. Acolo stă exact numele afișat.
- **Doar o încercare, în textul liber:** întrebarea, titlurile și descrierile. Un prenume singur, o poreclă, un nume declinat și numele oricui nu e utilizator trec cum sunt scrise.
- **Un nume e prins doar întreg:** „Ana Pop” nu e prins în „Ana Popescu”. Numele mai lungi se caută întâi.

### 22.3 Aliasul

- **Forma:** `Om-1`, `Om-2`, în ordinea în care numele apar în cererea curentă. Un nume are același alias până la sfârșitul cererii.
- **Numerotarea începe de la capăt la fiecare cerere.** „Om-1” din două cereri nu e același om, deci cererile nu pot fi legate între ele după alias.
- **Aliasul ține locul unui nume, nu al unui cont.** Doi utilizatori cu același nume au același alias, iar unealta îi întoarce ca negăsiți, ca până acum (§20.3).
- **La întoarcere** se înlocuiesc doar aliasurile date în cererea asta. Un alias pe care modelul l-a inventat rămâne cum l-a scris.
- **Instrucțiunile** spun că oamenii apar cu un cod și că el se scrie întocmai, în răspuns și în cererile către unelte, fără să fie schimbat sau declinat: „lui Om-1”, nu „Om-1-ului”. Altfel numele nu mai poate fi pus la loc, iar o unealtă ar primi un om pe care nu-l găsește. Un test ține regula în ele (§20.5).
- **Mereu pornit** când chat-ul e pornit, fără o setare care să-l oprească.

### 22.4 Ce nu face

- **Nu ascunde textul task-urilor.** Căutarea răspunde chiar din el (§19.7).
- **Nu prinde nume din afara listei de utilizatori**, ca numele unui client scris într-o descriere.
- **Nu schimbă nimic la modelul de vectorizare** (§19).
- **Nu ține aliasurile între cereri.** Pasul 4 nu trimitea istoricul la model, deci nu era nimic de ținut (§23.1). Din pasul 6 istoricul pleacă, dar trece la fiecare cerere prin aliasurile cererii, numerotate de la începutul lui, deci tot nu se ține nicio legătură între alias și nume (§26.7).
- **Un nume afișat care e și cuvânt obișnuit**, ca „Administrator”: cuvântul dintr-un text liber devine și el alias, deci modelul nu-i mai vede înțelesul în locul acela, iar omul îl primește înapoi ca nume. E o limită știută, ținută de un test care spune ce se întâmplă.
- **Un text care conține deja ceva de forma aliasului**, scris de un om, pleacă la model cu o altă cratimă, care arată la fel. Așa nu e aliasul nimănui, iar omul îl primește înapoi cum a fost scris. Un test ține regula.
- **Un nume afișat de o singură literă** nu primește alias.

### 22.5 Costul, datele și logurile

- **Niciun apel în plus** la modelul de chat. Numele utilizatorilor se citesc o dată la fiecare cerere.
- **Regula din instrucțiuni** se plătește la fiecare apel (§20.7). La proba pasului 3 pe modelul real, primul apel al unei întrebări a citit cam 3.300 de tokeni, față de cei 3.200 estimați în §21.8. Regula nouă are cam 200 de caractere, deci cam 90 de tokeni după estimarea din §21.8: primul apel urcă spre 3.400. Se măsoară în proba de mână.
- **Ce pleacă la furnizorul modelului:** ce pleca și în pasul 3 (§21.8), cu aliasuri în locul numelor întregi ale utilizatorilor, în întrebare și în rezultatul fiecărei unelte.
- **Logurile** rămân fără texte (§20.7). Nu țin nici nume, nici aliasuri, nici legătura dintre ele. Linia de încheiere a unei cereri spune doar câte nume au plecat ca aliasuri.

### 22.6 Verificările

- **Niciun test nu cheamă un model real** (§19.3). Modelul fals din teste ține ce a primit, iar testele buclei caută acolo numele utilizatorilor.
- `scripts/check-chat.sh` primește un task pentru aliasuri, pe API-ul real, cu același înlocuitor al modelului de chat, care scrie tot ce primește: acolo nu apare niciun nume de utilizator; răspunsul către om are numele; cifra unui raport pe om e aceeași ca fără aliasuri.
- **Gata când:** la o întrebare cu un nume întreg, cu un raport pe oameni și cu o căutare, niciun nume de utilizator nu ajunge la model; răspunsul, `figures`, `searches` și sursele au numele adevărate; la un nume negăsit, lista oferită ajunge la model ca aliasuri și la om ca nume; într-o probă de mână pe modelul real, modelul scrie aliasul întocmai, iar răspunsul se citește firesc cu numele puse la loc. Testele trec fără nicio cheie.

---

## 23. Chat cu RAG — pasul 4: conversații și costuri

Pasul 4 salvează fiecare întrebare cu răspunsul ei, într-o conversație pe care o vede doar cine a purtat-o, și ține socoteala banilor: costul fiecărui apel la un model, un calculator care îl arată și o limită lunară care oprește chat-ul. Rămâne doar API, chemat din Swagger; pagina vine în pasul 5.

Regulile de aici au fost scrise înaintea codului. Secțiunile existente pe care le ating (§4.6 erorile, §5.1 entitățile, §13.3 compose, §15 secretele, §20.1 și §20.6) se schimbă în același commit cu codul lor, ca la §19–§22. Permisiunea `chat.costs` e deja în §4.4. Ce rămâne de ales la implementare e numit în subsecțiunea lui și intră aici odată cu codul care îl alege.

### 23.1 Conversațiile

- **Istoricul nu pleca la model** (decis 2026-12-01). Din pasul 6 pleacă, cu ultimele 5 întrebări ale conversației (decis 2026-12-05, §26.7). Nu se ține nicio legătură între alias și nume de la o întrebare la alta (§22.4): istoricul trece la fiecare cerere prin aliasurile ei.
- **Modelul nu află cine întreabă** (decis 2026-12-01). Instrucțiunile nu se schimbă.
- **O conversație e a celui care a început-o.** Doar el o vede, o continuă și o șterge (decis 2026-11-19). Nicio permisiune nu dă acces la conversațiile altcuiva, nici Adminului.
- **Conversația altcuiva** primește același răspuns ca una care nu există, 404, ca să nu se afle că există.
- **Totul cere `chat.use`**, din token: întrebarea, citirea conversațiilor și ștergerea lor.
- **Cererea de chat** (§20.1) primește opțional conversația, în `conversationId`; fără ea începe una nouă. Răspunsul spune în ce conversație a intrat întrebarea, tot în `conversationId` (§20.4). Titlul conversației e începutul primei întrebări, pe un rând, cel mult 80 de caractere, tăiat la ultimul cuvânt întreg, cu „…” (§5.1).
- **O conversație care nu e a celui care întreabă** se refuză înaintea oricărui apel la un model, cu 404 `Chat.ConversationNotFound`, același și pentru una care nu există.
- **Se salvează doar o întrebare care a primit răspuns**, oricum s-a încheiat (`outcome`, §20.4). Chat-ul oprit, limita lunară, argumentele greșite, o conversație negăsită, o unealtă care nu poate rula sau modelul care nu răspunde nu lasă nimic în conversație, iar o conversație nouă nu se creează. Apelurile plătite rămân oricum în `chat_calls` și `embedding_calls`, scrise înaintea întrebării.
- **Ce se salvează** e ce a primit omul: întrebarea, „și arhivatele”, textul, `outcome`, sursele, `searches`, `figures`, tokenii și costul, cu numele adevărate. Aliasurile nu se salvează. Sursele se țin cum au fost date, ca o întrebare veche să se citească la fel și după ce task-ul s-a schimbat. Listele se scriu ca JSON cu setările web ale API-ului (chei camelCase), adică în forma în care le-a primit omul. Momentul întrebării e cel în care a fost pusă, nu cel al răspunsului.
- **Ștergerea e definitivă** (decis 2026-12-01): conversația, cu toate întrebările ei. E o excepție de la arhivare (§0), pentru că textele sunt ale omului care le-a scris. Rândurile din `chat_calls` și `embedding_calls` rămân, pentru că nu țin niciun text și dau costurile.
- **Citirea:** lista conversațiilor proprii, cele cu ultima întrebare mai nouă întâi, în pagini; o conversație, cu întrebările ei în ordinea în care au fost puse. Rutele:
  - `GET /api/chat/conversations?page=&pageSize=`: pagina obișnuită (§7.3), câte 20 implicit, cel mult 100; fiecare conversație cu `id`, `title`, `startedAt`, `lastAskedAt` și `questionCount`, fără textul întrebărilor. La același moment al ultimei întrebări, ordinea o dă id-ul, ca o conversație să nu apară pe două pagini.
  - `GET /api/chat/conversations/{id}`: conversația, cu `questions`, fiecare cu `question`, `includeArchived`, `text`, `outcome`, `sources`, `searches`, `figures`, `tokens`, `askedAt` și, din grupul 33, `model`, adică forma răspunsului din §20.4; conversația are și ea `model`, cel la care merge următoarea întrebare (§25.4).
  - `DELETE /api/chat/conversations/{id}`: 204; ștergerea se face într-o singură comandă SQL, iar baza ia întrebările odată cu conversația.
  - Conversația altcuiva și una care nu există: 404 `Chat.ConversationNotFound` la citire și la ștergere. Toate trei cer `chat.use` și merg și cu chat-ul oprit, pentru că nu cheamă niciun model.

### 23.2 Tokenii și costul pe întrebare

- **Fiecare întrebare salvată** are tokenii ei, ai căutărilor și ai modelului de chat, la intrare și la ieșire, și costul ei în dolari, în `cost_usd`, aceeași coloană ca pe rânduri (§23.3). La intrare e tot ce a citit modelul, ca în răspuns (§20.4): cache-ul de prompt schimbă prețul, nu cât s-a citit. Întrebarea salvată și răspunsul nu despart tokenii după preț: îi despart rândurile, calculatorul (§23.4) și logul întrebării (§23.7).
- **Costul întrebării e suma apelurilor ei**, ale modelului de chat și ale căutărilor, fiecare cu prețul cu care s-a scris rândul lui. Se adună din aceleași valori care se scriu pe rânduri, pe măsură ce se scriu, deci se potrivește cu ele.
- **Rândurile de apel nu se leagă de întrebare.** Se scriu imediat după fiecare răspuns al modelului (§19.5, §20.7), deci înainte să existe întrebarea salvată, și rămân model, tokeni, cost și moment, fără id-ul întrebării sau al conversației. Așa o conversație ștearsă nu lasă nimic care să arate spre ea (§23.1), iar apelurile unei întrebări care n-a fost salvată rămân numărate. Calculatorul și limita citesc rândurile (§23.4, §23.5), nu întrebările.
- **Întrebările salvate înaintea prețurilor** rămân fără cost (`cost_usd` gol), ca rândurile de atunci (§23.3).
- **Costul nu intră în răspunsuri**: nici în cel de chat (§20.4), nici în conversația citită (§23.1), care dau doar tokenii. Banii îi vede doar cine are `chat.costs`, în calculator (§4.4, §23.4).

### 23.3 Prețurile și costul

- **În dolari** (decis 2026-12-01), cum își dau prețurile furnizorii.
- **Prețul fiecărui model stă în configurație**, în dolari pe milionul de tokeni: pentru fiecare model de chat din `Chat:Models` (§25.1) unul la intrare, unul la ieșire și două ale cache-ului de prompt, scrierea pe cinci minute și citirea (§23.7); pentru modelul de vectorizare unul singur. Se validează la pornire doar când modelul lui e pornit, ca restul opțiunilor (§15): un model pornit fără preț oprește pornirea, iar mesajul numește setarea.
- **Setările** stau lângă model și își spun unitatea în nume, pentru că paginile furnizorilor nu folosesc aceeași (Azure dă prețul pe o mie de tokeni, Anthropic pe un milion): `InputUsdPerMillionTokens`, `OutputUsdPerMillionTokens`, `CacheWriteUsdPerMillionTokens` și `CacheReadUsdPerMillionTokens` pe fiecare model din `Chat:Models`, și `Embeddings:UsdPerMillionTokens`. În compose vin din `.env`: `CHAT_MODEL_1_INPUT_USD_PER_MILLION_TOKENS`, `CHAT_MODEL_1_OUTPUT_USD_PER_MILLION_TOKENS`, `CHAT_MODEL_1_CACHE_WRITE_USD_PER_MILLION_TOKENS` și `CHAT_MODEL_1_CACHE_READ_USD_PER_MILLION_TOKENS`, la fel cu `2` și `3` (§25.1), și `EMBEDDINGS_USD_PER_MILLION_TOKENS` (§13.3), cu punct zecimal. Fără valoare implicită, ca modelul: un model nou cere prețurile lui, iar cine schimbă modelul schimbă și prețul. Un preț trebuie să fie peste 0; unul gol, cum îl dă compose când lipsește din `.env`, înseamnă niciun preț.
- **Prețul e al modelului din configurație**, cel cerut, cu prețurile lui, nu ale altui model din listă (§25.3). Pe rând rămâne, ca până acum, numele modelului care a răspuns, cum l-a dat furnizorul.
- **Costul se scrie pe rândul apelului**, când se scrie rândul, cu prețul de atunci, în `cost_usd`: tokenii înmulțiți cu prețul și împărțiți la un milion; la chat, fiecare fel de tokeni la prețul lui: intrarea, ieșirea, scrierea în cache și citirea din cache. O schimbare de preț nu rescrie trecutul. Suma se ține exact, ca număr zecimal, nu ca `double`: un apel de vectorizare costă sub o miime de cent. Coloana e `numeric` fără limită de cifre, deci baza ține exact zecimalul primit, oricât de mic.
- **Rândurile de dinainte de pasul 4** rămân fără cost (`cost_usd` gol); calculatorul le arată tokenii, fără bani.
- **E o estimare din tokeni, nu factura.** Un furnizor poate factura în altă monedă sau poate avea prețuri separate pentru părți ale cererii, cum e cache-ul de prompt la Anthropic (§23.7); ce numără fiecare se citește pe pagina lui la implementare.

### 23.4 Calculatorul de costuri

- **Cere `chat.costs`** (§4.4), din token, nu `chat.use`. Merge și cu chat-ul oprit, pentru că nu cheamă niciun model.
- **Nu arată niciun text:** doar apeluri, tokeni, dolari și zile.
- **Fără costul pe om** (decis 2026-12-02): doar totaluri pe toată aplicația. Rândurile de apel nu țin cine a întrebat (§23.2), iar limita e una, a aplicației (§23.5).
- **Pe luni sau pe zile** (decis 2026-12-02), ca proba să poată pune o zi lângă consola furnizorului.
- **Ruta:** `GET /api/chat/costs?from=&to=&by=`. `from` și `to` sunt zile (`AAAA-LL-ZZ`), amândouă incluse, date împreună sau deloc; `by` e `month` (implicit) sau `day`. Fără perioadă: pe luni, luna curentă și cele 11 dinainte; pe zile, luna curentă; în ambele cazuri până azi. Cel mult 366 de zile, ca la rapoarte (§5.1.1). O perioadă greșită primește 400 `Validation`.
- **Ce arată:** `from`, `to`, `by`, `timeZone`, apoi `total` pe toată perioada și `periods`, în ordine, fiecare cu prima și ultima zi și prezentă chiar fără apeluri. În fiecare: `chat` (apeluri; tokenii despărțiți după preț, cum îi arată consola furnizorului: `inputTokens` citiți la prețul de intrare, `outputTokens`, `cacheWriteTokens` scriși în cache-ul de prompt și `cacheReadTokens` citiți din el, §23.7; dolari), `search` și `vectorization` (apeluri, tokeni, dolari), plus `costUsd` și `callsWithoutCost` pe toate trei. Dolarii adună doar apelurile cu cost; `callsWithoutCost` le numără pe cele de dinainte de prețuri, ale căror tokeni intră fără bani (§23.3). La sfârșit, `models`: apelurile chat-ului pe toată perioada, câte un rând pe model, cu tokenii și banii ca la `chat` (§25.6).
- **Zilele și lunile** sunt pe ceasul programului de lucru (`Schedule:TimeZone`), ca zilele din uneltele chat-ului (§21.2); fusul e în răspuns, în `timeZone`. O lună e cea calendaristică, tăiată la capetele perioadei. Consola furnizorului poate număra zilele în alt fus, de care proba trebuie să țină cont.
- **Citește rândurile de apel, nu întrebările** (§23.2), deci numără și apelurile conversațiilor șterse și ale întrebărilor care n-au fost salvate. Rândurile se adună în SQL, iar perioadele se taie în cod, pe ceasul programului.
- **Luna curentă față de limită** e în fiecare răspuns, oricare ar fi perioada cerută, în `currentMonth`: `from` și `to` (prima și ultima zi a lunii, pe ceasul programului), `costUsd` (suma lunii, §23.5), `limitUsd` (`Chat:MonthlyLimitUsd`, gol dacă nu e pusă, cum poate fi cu chat-ul oprit) și `reached` (chat-ul refuză întrebările până luna următoare). E aceeași citire pe care o face chat-ul înaintea unei întrebări. Pagina vine în pasul 5.

### 23.5 Limita lunară

- **O sumă în dolari pe lună, pentru toată aplicația** (decis 2026-12-01), în configurație: `Chat:MonthlyLimitUsd`, în compose `CHAT_MONTHLY_LIMIT_USD` (§13.3), cu punct zecimal. E obligatorie când chat-ul e pornit, peste 0, și n-are valoare implicită, ca modelele: cine pornește chat-ul spune și cât are voie să cheltuie. Una goală, cum o dă compose când lipsește din `.env`, înseamnă nicio limită, deci chat-ul pornit nu pornește.
- **Suma lunii** e tot ce s-a scris cu cost în luna curentă (§23.4): chat-ul și vectorizarea, a task-urilor și a întrebărilor. Luna e cea calendaristică, pe ceasul programului de lucru (`Schedule:TimeZone`), întreagă. Rândurile de dinainte de prețuri n-au cost, deci nu adună nimic (§23.3).
- **Se verifică înaintea fiecărei întrebări.** Când suma lunii ajunge la limită sau o trece, 409 `Chat.MonthlyLimitReached`, fără niciun apel la vreun model și fără nimic salvat. Mesajul nu dă nicio sumă: banii îi vede doar cine are `chat.costs` (§23.2). O întrebare începută nu se oprește la jumătate, deci luna poate trece de limită cu cel mult costul unei întrebări.
- **Peste limită se oprește doar chat-ul** (decis 2026-12-01). Vectorizarea task-urilor și căutarea de probă (§19.6) merg mai departe și intră în sumă: costă de mii de ori mai puțin decât chat-ul, iar fără ele căutarea ar rămâne în urmă până luna următoare.
- **Limita din aplicație e înaintea celei a furnizorului.** Furnizorul oprește cererile când se termină banii contului, fără să spună omului de ce; limita din aplicație oprește înainte și îi spune limpede.

### 23.6 Ce nu face

- **Nu spune cine întreabă** (§23.1). Istoricul pleacă din pasul 6 (§26.7).
- **Nu limitează pe om.** Limita e una, a aplicației.
- **Nu e factura furnizorului** (§23.3).
- **Nu ține texte** în rândurile de cost sau în loguri.
- **Nu arată nimănui conversațiile altcuiva** (§23.1).

### 23.7 Costul, datele și logurile

- **Niciun apel în plus la model.** La fiecare întrebare, o citire a sumei lunii și o scriere a întrebării salvate.
- **La furnizor nu pleacă nimic nou** față de §22.5.
- **Partea fixă a unui apel**, instrucțiunile și descrierile uneltelor, e de cam 3.400 de tokeni, măsurat, și se plătește de cel puțin două ori pe întrebare. Calculatorul o face vizibilă, iar cache-ul de prompt al furnizorului o face mai ieftină.
- **Cache-ul de prompt** (Claude API): un marcaj `cache_control` la capătul instrucțiunilor, plus, din pasul 6, al doilea la capătul istoricului, când are (§26.7), fără `ttl`, deci pe cinci minute. Furnizorul citește întâi uneltele, apoi instrucțiunile, apoi mesajele, așa că marcajul pune în cache uneltele și instrucțiunile. Primul apel le scrie în cache, puțin mai scump decât intrarea; apelurile de după, ale aceleiași întrebări sau ale altor întrebări din următoarele cinci minute, le citesc din cache, mult mai ieftin, iar fiecare citire repornește cele cinci minute. La `claude-opus-5-5`, milionul de tokeni costă 4 dolari la intrare, 5 la scrierea în cache și 0,2 la citirea din el. Mesajele nu se marchează: se schimbă cu fiecare întrebare, iar ce ar scrie ultima rundă n-ar mai citi nimeni. Așa în cache intră doar textele aplicației, nu întrebările sau ce întorc uneltele. Instrucțiunile se termină cu ziua de azi, deci prima întrebare dintr-o zi nouă le scrie din nou în cache, chiar fără o pauză de cinci minute. Sub 512 tokeni (la toate trei modelele 5.5) furnizorul nu pune nimic în cache și nu dă nicio eroare; partea fixă e mult peste. Fiecare model are cache-ul lui (§25.3).
- **Marcajul stă doar în `AnthropicChatModel`**, în spatele lui `IChatModel` (§20.6). Restul aplicației nu știe de el.
- **Tokenii cache-ului au nume generale**, „scriși în cache” și „citiți din cache”, în răspunsul modelului și în `chat_calls` (§5.1), iar fiecare implementare își traduce furnizorul în ei. Cele trei feluri de tokeni citiți nu se suprapun: la Anthropic, `input_tokens` sunt doar cei citiți la prețul de intrare. Un furnizor care pune singur în cache și nu cere un preț pentru scriere dă 0 scriși.
- **Prețurile cache-ului stau în configurație**, lângă celelalte, și se cer cu chat-ul pornit (§23.3): fără ele, costul de pe rânduri, calculatorul și limita lunară ar fi greșite.
- **Omul vede tot ce a citit modelul** (§20.4, §23.2): cache-ul schimbă prețul, nu cât s-a citit. Tokenii despărțiți după preț sunt pe rânduri și în calculator (§23.4).
- **Logul unei întrebări** spune câți dintre tokenii citiți au venit din cache și câți au fost scriși în el.
- **Proba pe modelele reale** (§20.6), `AnthropicChatModelProbe`, rulează pe fiecare model din `Chat:Models`, cu efortul și prețurile lui (§25.3), și arată scrierea în cache, citirea din el, la rundele aceleiași întrebări și la întrebarea următoare, și costul fiecărui apel cu cache și fără. Dacă în ultimele cinci minute un apel la același model, al ei sau al aplicației, a scris sau a citit aceleași instrucțiuni și unelte, ea găsește cache-ul cald: primul ei apel citește în loc să scrie, iar proba spune asta. Costă câțiva cenți pe Opus și mai puțin pe celelalte.
- **Logurile** rămân fără texte (§20.7): fără întrebare, răspuns sau titlul conversației. Țin cifre și id-uri.

### 23.8 Verificările

- **Niciun test nu cheamă un model real** (§19.3).
- `scripts/check-chat.sh` primește task-uri pentru pasul 4, pe API-ul real, cu aceiași înlocuitori: o întrebare se salvează cu tot ce a întors, într-o conversație nouă sau numită; altcineva primește 404; o conversație ștearsă dispare, iar rândurile ei de cost rămân; costul fiecărui apel e cel din prețurile din configurație; calculatorul se potrivește cu rândurile din bază; cu limita pusă jos, chat-ul răspunde 409 fără să cheme înlocuitorul, iar vectorizarea merge mai departe; logul nu ține niciun text. Înlocuitorul modelului ține și un cache de prompt, ca furnizorul: fiecare cerere are un singur marcaj, la capătul instrucțiunilor, al doilea apel citește din cache ce a scris primul, iar rândurile din `chat_calls` au tokenii despărțiți după preț (§23.7).
- **Pasul e gata când**, din Swagger: câteva întrebări într-o conversație se salvează și se văd doar de cine le-a pus; o conversație ștearsă nu mai există, iar costurile ei rămân; calculatorul dă, pentru o zi de probă, tokenii pe care îi arată consola furnizorului; cu limita pusă jos, chat-ul se oprește, iar vectorizarea merge. Testele trec fără nicio cheie.

## 24. Chat cu RAG — pasul 5: pagina

Pasul 5 pune chat-ul în aplicație: o pagină pe care cine are `chat.use` pune întrebări și își citește conversațiile, și o pagină de costuri pentru `chat.costs`. API-ul e cel din §20–§23, plus starea chat-ului (§24.2). Răspunsurile de produs le-a dat Florin pe 2026-12-04. Cum arată ecranele, textele lor și iconițele sunt în `docs/UI_UX_SPEC.md` (UI §5, §7 și §12), care are prioritate la tot ce se vede; aici stau regulile de comportament, de date și de verificare.

Regulile de aici au fost scrise înaintea codului. Secțiunile existente pe care le ating (§6.1 structura frontend-ului, §13.2 nginx, §14.7 verificările) se schimbă în același commit cu codul lor, ca la §19–§23. Ce rămâne de ales la implementare e numit în subsecțiunea lui și intră aici odată cu codul care îl alege.

### 24.1 Rutele și meniul

- **`/chat`** e o conversație nouă, iar **`/chat/:id`** una salvată. Amândouă cer `chat.use`, ca restul paginilor cu permisiune: fără ea, pagina 403 la adresa cerută. Lista conversațiilor și conversația deschisă stau pe aceeași pagină (decis 2026-12-04).
- **`/chat/costs`** e pagina de costuri și cere `chat.costs`, nu `chat.use` (§23.4): cine vede costurile nu are nevoie să pună întrebări. Ruta ei stă înaintea celei a chat-ului, ca `costs` să nu fie citit ca id de conversație.
- **Feature-ul** e `features/chat/` (§6.1), cu `chat.routes.ts`, `ChatApi`, singurul loc care cheamă API-ul chat-ului și al costurilor (§6.2), `ChatStore` și modelele, după forma răspunsurilor din §20.4, §23.1 și §23.4.
- **Meniul** (decis 2026-12-04): „Chat” în „Lucru”, după Notificări, doar cu `chat.use`; „Costuri chat” în „Administrare”, după Rapoarte, doar cu `chat.costs`. Intrarea „Chat” rămâne și cu chat-ul oprit sau cu limita atinsă (§24.2). Ca peste tot, ascunderea nu e securitate: API-ul verifică oricum (§4.4).

### 24.2 Starea chat-ului

- **`GET /api/chat/status`**, cu `chat.use`: `enabled` (`Chat:Enabled`), `monthlyLimitReached`, din grupul 33 `models` și `defaultModel` (§25.5) și, din grupul 30, `filesInSearch` (§26.6), fără nicio sumă și fără limită, pentru că banii îi vede doar cine are `chat.costs` (§23.2). Ordinea e cea a întrebării (§23.5): oprit întâi. Cu chat-ul oprit limita nu se citește, iar `monthlyLimitReached` e `false`. Pornit, e aceeași citire a lunii pe care o face chat-ul înaintea unei întrebări, deci o singură interogare și niciun apel la model.
- **Pagina o citește la intrare** și din nou după un 409 `Chat.TurnedOff` sau `Chat.MonthlyLimitReached` la o întrebare. Nu o ascultă în timp real: starea se schimbă doar la repornirea API-ului sau când luna trece de limită, iar întrebarea primește oricum 409.
- **Chat-ul oprit sau limita atinsă** (decis 2026-12-04): un banner, cu „Chat-ul e oprit.” sau „Chat-ul e oprit până luna viitoare: s-a atins limita lunară.”, și câmpul dezactivat. Conversațiile vechi se citesc și se șterg mai departe, pentru că nu cheamă niciun model (§23.1).

### 24.3 Întrebarea și răspunsul

- **Câmpul** ia 1–1000 de caractere (§20.1). `Enter` trimite, iar `Shift+Enter` face rând nou (decis 2026-12-04), deși comentariile trimit cu `Ctrl+Enter`. Un text doar cu spații nu se trimite. Sub câmp stă mereu „Chat-ul ține minte ultimele 5 întrebări din conversația aceasta.” (UI §7.10, din pasul 6), pentru că la model pleacă istoricul (§26.7); până atunci a fost „Fiecare întrebare e de sine stătătoare: chat-ul nu ține minte ce ai întrebat înainte.” (decis 2026-12-04).
- **Răspunsul curge pe ecran** din grupul 35 (§28, UI §7.10): cât se caută, „Caută în task-uri…”, apoi textul crește sub întrebare pe măsură ce modelul îl scrie, iar sursele și „Cum a căutat” vin la capăt. De la trimitere până la capăt, „Oprește” stă în locul lui „Trimite” (§28.3). Până atunci răspunsul venea întreg (decis 2026-12-04). Cât se așteaptă, nu se poate trimite altă întrebare.
- **Conversația:** pe `/chat` întrebarea pleacă fără `conversationId`, cu modelul din selector pentru cine are `chat.choose_model` (§25.5), iar după răspuns adresa devine `/chat/:id`, cu id-ul din răspuns, fără o intrare nouă în istoricul browserului. Pe `/chat/:id` pleacă cu id-ul ei. Lista conversațiilor se recitește după fiecare răspuns, pentru că ordinea ei e a ultimei întrebări (§23.1).
- **Rezultatele** (`outcome`, §20.4): `Answered`, cu textul; `CutShort`, cu începutul lui și o notă că a fost tăiat; `RoundLimit` și `Refused`, fără text, fiecare cu nota lui; din grupul 35, `Stopped`, cu textul venit până la oprire și nota opririi, sau doar cu nota, când a fost oprit înainte de primul text (§28.3). O întrebare salvată se arată la fel, din conversația citită.
- **Textul răspunsului e Markdown de bază**, randat prin `kb-markdown`, ca descrierile (§16): modelul scrie din texte puse de oameni, deci nimic din răspuns nu ajunge în pagină ca HTML.
- **Erorile:** 409 `Chat.TurnedOff` și `Chat.MonthlyLimitReached` aduc banner-ul (§24.2); 404 `Chat.ConversationNotFound` arată conversația negăsită (§24.6); 400 arată mesajul validării la câmp, iar unul pe `model` spune că modelul ales nu mai e disponibil și citește din nou starea (§25.5); 503 (`Chat.ModelFailed`, `Search.ModelFailed`), 504 de la nginx (§24.8) și o rețea căzută dau un mesaj cu „Încearcă din nou”; din grupul 35, la fel o eroare a modelului după ce textul a început să curgă, iar textul început dispare (§28.5). **La orice eroare întrebarea rămâne în câmp**, ca omul să n-o scrie din nou, iar conversația nu primește nimic, pentru că API-ul n-a salvat nimic (§23.1). Nu e o eroare legătura pierdută după primul text: serverul termină răspunsul și îl salvează (§28.4), deci întrebarea rămâne în balonul ei, cu nota din UI §7.10, iar câmpul rămâne gol; pierdută înainte de primul text, e ca o rețea căzută.

### 24.4 Sub răspuns

- **Sursele, mereu** (decis 2026-12-04): fiecare cu cheia și titlul, cum au fost date (§23.1). Click pe una deschide panoul task-ului (`openTaskPanel`), ca în rapoarte. Panoul citește task-ul prin API-ul task-urilor, cu accesul lui (§4.4): `chat.use` citește prin chat peste toate proiectele (§21.3), dar nu deschide un task pe care omul nu-l vede altfel; panoul spune atunci ce spune oriunde.
- **„Cum a căutat”**, închis la început (decis 2026-12-04): căutările (`searches`), cu textul și filtrele fiecăreia, cifrele cerute (`figures`), cu filtrele lor, iar din grupul 34 durata unui task din cele asemănătoare, cu cheia sau textul descris și câte au fost (§27.5, UI §7.10), modelul care a răspuns (`model`, din grupul 33, §25.5) și tokenii (`tokens`). **Fără bani**: costul nu e în răspuns și nici în conversația citită (§23.2).

### 24.5 „Și arhivatele”

- Un chip lângă câmp, oprit la început (decis 2026-12-04), care trimite `includeArchived` (§20.3).
- Rămâne cum l-a pus omul cât stă pe pagina de chat, și de la o conversație la alta. Nu intră în adresă și nu se ține în browser: la o nouă intrare pe pagină e iar oprit.
- O întrebare salvată cu `includeArchived` arată „cu arhivate”.

### 24.6 Lista conversațiilor

- **Citirea:** `GET /api/chat/conversations`, câte 20, în ordinea API-ului, cea cu ultima întrebare mai nouă întâi (§23.1). Click pe una deschide `/chat/:id`, care citește `GET /api/chat/conversations/{id}`, cu întrebările în ordinea în care au fost puse.
- **„Conversație nouă”** duce la `/chat`, cu câmpul gol și chip-ul „Și arhivatele” cum era.
- **Ștergerea** cere confirmare (`kb-confirm-dialog`), pentru că e definitivă (§23.1). După ea lista se recitește, iar dacă era cea deschisă, pagina trece pe `/chat`.
- **Conversația negăsită:** un id care nu e al omului sau nu există primește 404, la citire, la o întrebare sau la ștergere, iar pagina arată că nu există, cu drumul spre o conversație nouă. Un id care nu e uuid arată la fel, fără să întrebe API-ul. Nu se deosebește una ștearsă de una a altcuiva (§23.1).
- **Nimic în timp real:** chat-ul nu ascultă hub-ul. O conversație ștearsă în alt tab se vede ca negăsită la următoarea citire sau întrebare.
- **Starea goală** (decis 2026-12-04): fără întrebări de exemplu deocamdată. Vin după ce chat-ul e gata și sunt notate în `_Overview.md`.

### 24.7 Pagina de costuri

- **Citește `GET /api/chat/costs`** (§23.4), cu `chat.costs`. Merge și cu chat-ul oprit.
- **Ce arată** (decis 2026-12-04): sus, trei cifre ale lunii curente, din `currentMonth`: cât a costat, limita și cât a rămas până la ea, niciodată sub zero; fără limită pusă, limita și restul nu au valoare. Apoi un grafic cu bare pe perioade (`kb-chart`, în `@defer`, ca la rapoarte), tabelul perioadelor, cu chat-ul, căutarea și vectorizarea, apelurile, tokenii și dolarii lor, și nota „estimare din tokeni, nu factura” (§23.3). Din grupul 33, între note și grafic, chat-ul pe modele, pe toată perioada (`models`, §25.6). Apelurile fără cost (`callsWithoutCost`) se spun, ca dolarii să nu pară întregi.
- **Comutatorul luni/zile** trimite `by` și stă în adresă (`?by=day`); pe luni, implicit, adresa rămâne fără el. Perioada e cea implicită a API-ului: ultimele 12 luni, sau luna curentă pe zile.
- **Fără export CSV** (decis 2026-12-04) și fără costul pe om (§23.4).

### 24.8 Așteptarea în nginx

- **Răspunsul poate tăcea mult**, cât modelul cere unelte, rundă după rundă, înainte de primul text (din grupul 35 textul curge, §28), deci poate trece de 60 de secunde, cât așteaptă nginx implicit răspunsul API-ului. `location = /api/chat/answers` (§13.2) așteaptă 5 minute (`proxy_read_timeout 300s`); restul lui `/api/` rămâne la 60 de secunde.
- **5 minute** acoperă câteva runde la `Chat:Timeout` implicit, de un minut pe apel (§20.6), și e cât poate aștepta un om în fața paginii. Peste, nginx răspunde 504, iar API-ul primește anularea cererii: nu se salvează nimic, iar apelurile plătite rămân în `chat_calls` și `embedding_calls` (§23.2). Pagina arată 504 ca orice eroare, cu întrebarea păstrată (§24.3).
- Când răspunsul va curge (grupul 30), așteptarea se măsoară între două bucăți, nu pe tot răspunsul, iar regula se revede atunci.

### 24.9 Ce nu face

- **Nu trimite istoricul** și nu spune cine întreabă (§23.1): pagina trimite doar întrebarea, „și arhivatele”, conversația și, la una nouă, modelul ales (§25.5).
- **Nu arată bani pe pagina de chat** (§23.2) și nu arată costul pe om (§23.4).
- **Nu curge răspunsul** și nu are întrebări de exemplu (§24.3, §24.6).
- **Nu ascultă hub-ul** (§24.6).

### 24.10 Verificările

- **Niciun test nu cheamă un model real** (§19.3). Paginile se testează în specs, cu `ChatApi` fals, iar API-ul stării în testele API-ului, cu chat-ul oprit și pornit, cu limita atinsă și fără `chat.use`.
- `scripts/check-chat-page.sh` (§14.7), pus într-un shard din `scripts/ci-plan.sh`: starea pe API-ul real, cu înlocuitorii din `check-chat.sh`; așteptarea din nginx pe `/api/chat/answers` și doar acolo; rutele și permisiunile lor, meniul, câmpul cu `Enter` și `Shift+Enter`, cele patru rezultate, erorile cu întrebarea păstrată, sursele care deschid panoul, „Cum a căutat” fără bani, chip-ul, lista cu ștergerea și conversația negăsită, pagina de costuri fără export; capturile de ecran pe ambele teme și `docs/ui-review.md` (§14.7).
- **Pasul e gata când**, din pagină, cu înlocuitorii: o întrebare primește răspunsul cu surse care deschid panoul și se salvează într-o conversație care apare în listă; o eroare păstrează întrebarea; cu chat-ul oprit sau limita atinsă, banner-ul apare, câmpul e dezactivat, iar conversațiile vechi se citesc; pagina de costuri dă cifrele calculatorului. Apoi proba lui Florin pe modelul real. Testele trec fără nicio cheie.

## 25. Chat cu RAG — mai multe modele de chat

Grupul 33 dă chat-ului trei modele, Haiku 5.5, Sonnet 5.5 și Opus 5.5, cu unul prestabilit, ales de Admin, și alegerea modelului la o conversație nouă, pentru cine are o permisiune nouă. Cerut de Florin pe 2026-12-05, după proba din pagină: Opus e prea mult pentru chat. Răspunsurile de produs le-a dat Florin tot atunci. Cum arată cardul din setări, selectorul din chat, permisiunea pe ecranul rolurilor și costurile pe modele e în `docs/UI_UX_SPEC.md` (UI §7.7, §7.9, §7.10 și §7.11), care are prioritate la tot ce se vede; aici stau regulile de comportament, de date și de verificare.

Regulile de aici au fost scrise înaintea codului. Secțiunile existente pe care le schimbă (§4.4 permisiunile, §4.6 erorile, §5.1 entitățile, §13.3 compose, §14.7 verificările, §15 secretele, §20.4 și §20.6, §23.1, §23.3, §23.4 și §23.7, §24.2–§24.4 și §24.9) se schimbă în același commit cu codul lor, ca la §19–§24; până atunci, unde se bat, ține §25. Ce rămâne de ales la implementare e numit în subsecțiunea lui și intră aici odată cu codul care îl alege.

### 25.1 Modelele din configurație

- **Lista modelelor stă în configurația serverului**, lângă cheie (decis 2026-12-05): `Chat:Models`, în locul lui `Chat:Model` și al celor patru prețuri de acum (§20.6, §23.3). Fiecare model are `Id` (id-ul furnizorului, ca `claude-sonnet-5-5`), `Name` (numele afișat, ca „Sonnet 5.5”, fără „Claude” în față, UI §7.9), `Effort` (§25.3) și cele patru prețuri, cu numele de acum: `InputUsdPerMillionTokens`, `OutputUsdPerMillionTokens`, `CacheWriteUsdPerMillionTokens` și `CacheReadUsdPerMillionTokens`. Ordinea din listă e ordinea modelelor în selectorul din chat și în cardul din setări, iar în costuri, la același cost (§25.6).
- **Se validează la pornire doar cu chat-ul pornit**, ca restul opțiunilor (§15): cel puțin un model; id-uri și nume nevide, fără dubluri; un efort dintre valorile furnizorului; fiecare preț peste 0. Fără valori implicite, ca până acum: un model nou cere prețurile lui (§23.3). Mesajul numește setarea, cu locul ei în listă (`Chat:Models:1:Name`), niciodată valoarea.
- **Modelele de la început** (decis 2026-12-05): Haiku 5.5, Sonnet 5.5 și Opus 5.5. Prețurile de pe pagina furnizorului, citite pe 2026-12-05, în dolari pe milionul de tokeni, la intrare, la scrierea în cache pe cinci minute, la citirea din cache și la ieșire: `claude-haiku-5-5` 0,10, 0,125, 0,01 și 0,50; `claude-sonnet-5-5` 2, 2,50, 0,10 și 10; `claude-opus-5-5` 4, 5, 0,20 și 20.
- **Haiku 5.5 are alte prețuri peste 100.000 de tokeni citiți** într-un apel, cu tot cu cache-ul, de cinci ori mai mari. Configurația ține un singur preț pe fiecare fel de tokeni, cel de sub prag: un apel de chat citește mult sub el (cel mai mare din baza locală, 6.389 de tokeni), iar limitele din §20.2 și §20.3 îl țin așa. Costul rămâne o estimare (§23.3).
- **În compose** (§13.3), din `.env`, trei locuri: `CHAT_MODEL_1_ID`, `CHAT_MODEL_1_NAME`, `CHAT_MODEL_1_EFFORT`, `CHAT_MODEL_1_INPUT_USD_PER_MILLION_TOKENS`, `CHAT_MODEL_1_OUTPUT_USD_PER_MILLION_TOKENS`, `CHAT_MODEL_1_CACHE_WRITE_USD_PER_MILLION_TOKENS` și `CHAT_MODEL_1_CACHE_READ_USD_PER_MILLION_TOKENS`, la fel cu `2` și `3`. Un loc gol de tot nu e model, cum un preț gol nu e preț (§23.3); unul completat pe jumătate oprește pornirea. Un al patrulea model cere un loc nou în compose. `CHAT_MODEL` și cele patru prețuri de acum ies din compose și din `.env.example`, iar `docs/deploy.md` spune, la actualizarea care le scoate, cum se mută în primul loc: cu chat-ul pornit și fără niciun model, API-ul nu pornește.
- **Rămân aceleași pentru toate modelele:** limita lunară (§23.5), limitele din §20.2 (`Chat:MaxToolRounds`, `Chat:MaxAnswerTokens`, `Chat:Timeout`), cheia și adresa API-ului.

### 25.2 Modelul prestabilit

- **Îl alege Adminul**, din „Setări generale” (decis 2026-12-05), adică cine are `settings.manage`. Se ține în bază, într-un singur rând, ca programul de lucru (§5.1): id-ul modelului ales, gol până la prima alegere, cine l-a schimbat și când. Entitatea e `ChatSettings`, în `chat_settings`, cu rândul pus de migrarea `AddChatModels` (ales la implementare).
- **Până alege Adminul, prestabilit e primul din listă** (ales la scriere, 2026-12-05). La fel cât timp modelul ales nu mai e în configurație: rândul nu se rescrie, deci modelul revine prestabilit dacă revine în listă.
- **Se aplică la conversațiile noi**; una începută își păstrează modelul (§25.4).
- **Rutele:**
  - `GET /api/settings/chat-model`, cu `settings.manage`: `enabled`, `models` (fiecare cu `id`, `name`, `inputUsdPerMillionTokens` și `outputUsdPerMillionTokens`, prețurile de listă pe care le arată cardul, UI §7.9) și `defaultModel`, id-ul celui prestabilit acum. Cu chat-ul oprit, `enabled` e `false`, lista e goală și `defaultModel` e gol, pentru că atunci configurația nu se validează.
  - `PUT /api/settings/chat-model`, cu `settings.manage`, cu `defaultModel`: 200, cu forma de la citire. Un id care nu e în listă primește 400 `Validation`, iar chat-ul oprit 409 `Chat.TurnedOff`. A doua din două schimbări deodată primește 409 `Settings.ChangedMeanwhile`, ca programul de lucru. Handler-ul verifică din nou `settings.manage` în bază și loghează schimbarea, cu cine a făcut-o și cu id-urile modelului dinainte și de după.
- **Prețurile de listă sunt pentru `settings.manage`**, în card: nu spun cât a costat chat-ul, ci cât costă modelul. Cheltuiala rămâne doar pentru `chat.costs` (§23.2).

### 25.3 Apelul la model

- **Modelul e al cererii.** `IChatModel` (§20.6) primește în fiecare cerere modelul de folosit, cu id-ul și efortul lui, în locul unui model fix, citit la pornire. O singură implementare servește toate modelele, cu aceeași cheie și același client.
- **Toate rundele unei întrebări merg la același model.** Furnizorul leagă gândirea modelului de modelul care a scris-o, iar costul fiecărui apel e cel al modelului cerut, cu prețurile lui (§23.3). Pe rândul din `chat_calls` rămâne numele dat de furnizor (§23.3).
- **Efortul se trimite explicit, la fiecare apel**, din configurație, pentru că implicitul diferă de la model la model: `medium` la Opus 5.5 și la Haiku 5.5, `high` la Sonnet 5.5. Valorile sunt cele ale furnizorului: `low`, `medium`, `high`, `xhigh` și `max`; la Anthropic, `output_config.effort`. La început fiecare model primește implicitul lui, deci Opus răspunde ca până acum. Se reglează după proba pe cele trei modele (grupul 33).
- **Gândirea rămâne cum o face modelul**, adaptivă la toate trei. La Opus 5.5 și la Sonnet 5.5 nu se poate opri, iar efortul e singurul reglaj. Intră în `Chat:MaxAnswerTokens` și se plătește ca ieșire, ca până acum.
- **Cache-ul de prompt e al fiecărui model** (§23.7). Prima întrebare pe un model scrie instrucțiunile și uneltele în cache-ul lui, chiar dacă alt model le-a scris în ultimele cinci minute. La toate trei furnizorul pune în cache de la 512 tokeni în sus, iar partea fixă are 3.314. Marcajul rămâne unul singur, la capătul instrucțiunilor.
- **Instrucțiunile și uneltele sunt aceleași la toate modelele.** Dacă un model are nevoie de altele se vede la probă.
- **Un refuz rămâne refuz** (§20.6): cererea nu se reia pe alt model, nici pe unul din listă.
- **Proba pe modelul real**, `AnthropicChatModelProbe` (§20.6, §23.7), rulează pe fiecare model din `Chat:Models`, cu prețurile și efortul lui, și arată pentru fiecare scrierea în cache, citirea din el și costul apelurilor. Costă câțiva cenți pe Opus și mai puțin pe celelalte.

### 25.4 Conversația și modelul ei

- **Modelul se alege înainte de prima întrebare, iar o conversație începută și-l păstrează** (decis 2026-12-05). Se ține pe conversație, ca id, iar fiecare întrebare salvată ține modelul cu care a fost pusă, pentru „Cum a căutat” (UI §7.10). Sunt două coloane noi, goale pe rândurile de dinainte (§5.1).
- **Cererea de chat** (§20.1) primește opțional `model`, id-ul unui model din listă, doar la o conversație nouă:
  - fără `model`, o conversație nouă ia modelul prestabilit (§25.2);
  - `model` cere `chat.choose_model`, din token; fără ea, 403 `Auth.PermissionRequired`, ca orice permisiune lipsă;
  - un id care nu e în listă primește 400 `Validation` pe `model`; pagina spune atunci că modelul ales nu mai e disponibil (UI §7.10);
  - `model` împreună cu `conversationId` e o cerere greșită, 400 `Validation`: modelul unei conversații nu se schimbă.
- **Ordinea refuzurilor:** modelul se verifică după chat-ul oprit, pentru că lista se validează doar cu chat-ul pornit, și înaintea limitei lunare, a conversației și a oricărui apel la un model. Un refuz nu salvează nimic (§23.1).
- **O conversație începută** pune întrebarea pe modelul ei. Una care n-are model, din grupurile 28 și 29, sau al cărei model a ieșit din configurație ia modelul prestabilit la următoarea întrebare și îl ține de atunci (ales la scriere, 2026-12-05). Întrebările ei de dinainte își păstrează modelul cu care au fost puse.
- **Răspunsul** (§20.4) spune modelul întrebării în `model`, cu `id` și `name`. Conversația citită (§23.1) are `model`, al conversației, iar fiecare întrebare pe al ei; la cele de dinainte de grupul 33 e gol. `name` vine din `Chat:Models`, și cu chat-ul oprit; un model care nu mai e în listă are `name` gol, iar pagina arată id-ul.
- **Logul întrebării** are id-ul modelului (§20.7), niciun text.
- **La furnizor nu pleacă nimic nou** față de §22.5: se schimbă doar modelul cerut și efortul.

### 25.5 Starea chat-ului și pagina

- **`GET /api/chat/status`** (§24.2) are în plus `models`, fiecare cu `id` și `name`, în ordinea din configurație, și `defaultModel`. Le primește oricine are `chat.use`: un nume de model nu e bani. Cu chat-ul oprit, lista e goală și `defaultModel` e gol.
- **Selectorul** (UI §7.10) îl are doar cine are `chat.choose_model`, pe `/chat`, înainte de prima întrebare. Pornește pe modelul prestabilit și rămâne cum l-a pus omul cât stă pe pagină, și de la o conversație nouă la alta, ca „Și arhivatele” (§24.5); nu intră în adresă și nu se ține în browser. Cu permisiunea, pagina trimite modelul din selector la prima întrebare a unei conversații; fără ea, nu trimite niciodată `model`.
- **După prima întrebare**, și într-o conversație salvată, cine are permisiunea vede modelul conversației ca text. Cine n-o are nu vede nici selectorul, nici textul.
- **Un 400 pe `model`** păstrează întrebarea în câmp, ca orice eroare (§24.3), iar pagina citește din nou starea, cu lista modelelor.
- **„Cum a căutat”** (§24.4) arată modelul întrebării, oricui vede răspunsul (decis 2026-12-05). Întrebările de dinainte de grupul 33 n-au rândul. Nici aici nu apar bani.
- **Cardul „Model de chat”** din „Setări generale” (UI §7.9) citește și salvează prin rutele din §25.2, separat de programul de lucru: fiecare card își salvează partea lui.

### 25.6 Costurile pe modele

- **`GET /api/chat/costs`** (§23.4) are în plus `models`, adunate pe toată perioada cerută, fără s-o împartă pe luni sau pe zile: câte un rând pe model, cu `id`, `name`, `calls`, tokenii despărțiți după preț (`inputTokens`, `outputTokens`, `cacheWriteTokens` și `cacheReadTokens`), `costUsd` și `callsWithoutCost`.
- **Rândurile:** fiecare model din `Chat:Models`, și cele fără apeluri, cu zerouri; apoi fiecare model cu apeluri în perioadă care nu e în listă, cu `name` gol. Cel mai scump în perioadă e primul; la același cost, ordinea din configurație, iar cele din afara ei după id. Suma lor e `total.chat`, din care pagina face rândul „Total chat” (UI §7.11).
- **Fără migrare** (ales la scriere, 2026-12-05): `chat_calls` are deja modelul pe fiecare rând (§5.1), iar rândurile se adună pe el, în SQL, ca perioadele (§23.4). Un model din listă se potrivește cu rândurile după id, întocmai. Pe rând e numele dat de furnizor (§23.3), iar furnizorul a dat până acum chiar id-ul cerut: toate cele 80 de apeluri din baza locală au `claude-opus-5-5`. Dacă ar da alt nume, apelurile acelea ar apărea pe un rând al lor, fără nume.
- **Căutarea și vectorizarea nu intră** în `models`: au alt model. Graficul, tabelul perioadelor, `currentMonth` și limita rămân pe toate modelele la un loc (UI §7.11).
- **Limita lunară rămâne una**, pentru toate modelele la un loc (ales la scriere, 2026-12-05; §23.5).

### 25.7 Permisiunea

- **`chat.choose_model`** (decis 2026-12-05; numele ales la scriere și trecut în UI §7.7): alege modelul la o conversație nouă (§25.4). Cine are doar `chat.use` întreabă cu modelul prestabilit.
- **Merge doar împreună cu `chat.use`**, care deschide chat-ul: singură nu deschide nicio rută.
- **Adminul o are prin seed**, care îi dă la fiecare pornire toate permisiunile din cod (§4.4); un alt rol o primește doar dacă i-o dă cineva. Pe ecranul rolurilor stă în grupul „Chat”, între `chat.use` și `chat.costs` (UI §7.7).

### 25.8 Ce nu face

- **Nu alege singur modelul** după întrebare și nu trece pe alt model la un refuz sau la un eșec (§25.3).
- **Nu schimbă modelul unei conversații începute**, decât când modelul ei a ieșit din configurație (§25.4).
- **Nu arată bani pe pagina de chat**: selectorul are doar numele modelelor (ales la scriere, 2026-12-05; §24.9). Prețurile de listă se văd doar în cardul din setări (§25.2).
- **Nu are o limită pe model** și nici costul pe om (§23.4).
- **Nu mută costurile vechi**: rândurile de dinainte intră pe modelul lor, `claude-opus-5-5`.

### 25.9 Verificările

- **Niciun test nu cheamă un model real** (§19.3). Modelul fals din teste ține modelul și efortul fiecărei cereri, ca testele să vadă ce s-a cerut.
- `scripts/check-chat-models.sh` (§14.7), pus într-un shard din `scripts/ci-plan.sh`, pe API-ul real, cu înlocuitorul modelului de chat din `check-chat.sh`, care răspunde cu modelul cerut: pornirea refuzată de o listă greșită (un loc completat pe jumătate, un id de două ori, un preț lipsă, un efort necunoscut), cu mesajul care numește setarea; modelul și efortul care ajung la înlocuitor; o conversație nouă pe modelul prestabilit și pe unul ales, una începută care își păstrează modelul, una veche care ia modelul prestabilit; 403 fără `chat.choose_model`, 400 pe un model necunoscut și pe `model` cu `conversationId`; costul fiecărui apel, cu prețurile modelului lui; setările, cu permisiunea lor și cu 409; starea, cu lista; costurile pe modele, potrivite cu rândurile din bază; compose și `.env.example`, cu cele trei locuri; paginile, cu specurile și build-ul; capturile ecranelor schimbate (UI §7.9, §7.10 și §7.11), pe ambele teme, și `docs/ui-review.md`.
- **Grupul e gata când**, din pagină, cu înlocuitorii: Adminul alege modelul prestabilit, iar o conversație nouă îl folosește; cine are `chat.choose_model` alege altul înainte de prima întrebare, iar conversația și-l păstrează; cine are doar `chat.use` nu vede selectorul; pagina de costuri arată modelele, iar cifrele lor se potrivesc cu rândurile. Apoi proba lui Florin pe cele trei modele, cu reglajul efortului și alegerea modelului prestabilit. Testele trec fără nicio cheie.

## 26. Chat cu RAG — pasul 6: lărgire și măsurare

Pasul 6 lărgește ce găsește chat-ul și ce ține minte: căutarea găsește un task și după comentariile lui și după textul fișierelor atașate, nu doar după titlu și descriere, iar chat-ul ține minte ultimele 5 întrebări ale conversației deschise. O listă de întrebări de probă măsoară chat-ul înainte de schimbări și după ele. Răspunsurile de produs le-a dat Florin pe 2026-12-05 (RAG spec §14, în vault). Cum arată pe ecran e în `docs/UI_UX_SPEC.md` (UI §7.10, v1.29), care are prioritate la tot ce se vede; aici stau regulile de comportament, de date și de verificare.

Regulile de aici au fost scrise înaintea codului. Secțiunile existente pe care le schimbă (§2 pachetele, §5.1 entitățile, §13.3 compose, §14.7 verificările, §15 secretele, §19.2, §19.3, §19.5 și §19.6, §20.1, §20.3–§20.5, §22.4, §23.1, §23.6, §24.2–§24.4 și §24.9) se schimbă în același commit cu codul lor, ca la §19–§25; până atunci, unde se bat, ține §26. Ce rămâne de ales la implementare e numit în subsecțiunea lui și intră aici odată cu codul care îl alege.

### 26.1 Măsurarea

- **Cât (decis 2026-12-05):** 20 de întrebări, fiecare pusă de 3 ori, pe modelul prestabilit, o dată înaintea schimbărilor pasului 6 și o dată după. O singură rulare nu spune nimic despre un model: la proba pasului 2, efectul unei reguli nu s-a putut despărți de întâmplare.
- **Lista** e un fișier în repo, `scripts/chat-questions.txt`, pe datele de probă din `scripts/search-data.txt`, cu comentariile și fișierele de la §26.2. Fiecare întrebare are task-urile așteptate sau „nimic” și spune dacă se pune cu „Și arhivatele” și dacă se leagă de întrebarea dinainte. Una al cărei răspuns e un fapt găsit doar într-un comentariu sau un fișier are și un cuvânt al faptului, pe care răspunsul trebuie să-l aibă, fără să conteze literele mari sau diacriticele: o sursă găsită nu spune singură că modelul a citit și faptul. Pornește de la întrebările probelor din pașii 1–4 și le adaugă pe cele neîncercate: cu perioadă, cu un nume de om ca filtru, cu „Și arhivatele”, cu răspunsul doar într-un comentariu, cu răspunsul doar într-un fișier și una care se leagă de răspunsul dinainte.
- **Scriptul**, `scripts/measure-chat.sh`, pune lista unui Kanabol pornit, prin API-ul lui, deci cu tot ce face aplicația: cu contul Adminului, ca `scripts/demo-data.sh`, fiecare întrebare într-o conversație nouă, iar una legată de cea dinainte în conversația aceleia. Scrie un tabel Markdown: pentru fiecare încercare, cum s-a încheiat, sursele, câte dintre cele așteptate au ieșit și câte în plus, dacă răspunsul are faptul, căutările și cifrele cerute, tokenii și durata; apoi, pe fiecare întrebare, cele trei încercări la un loc. Rundele nu sunt în răspunsul chat-ului, deci tabelul numără cererile de unelte. Costul trecerii îl citește din calculator (§23.4), pe ziua de azi, înainte și după ea: răspunsul chat-ului dă doar tokeni (§23.2).
- **Căutarea singură:** cu `--search`, scriptul pune fiecare întrebare doar căutării de probă (§19.6), fără modelul de chat, și scrie distanța task-urilor așteptate față de a celorlalte. Costă doar vectorizarea întrebării, cam nimic, și dă măsurătorile din §26.6.
- **Nu citește nicio cheie** și nu tipărește nicio parolă: vorbește doar cu API-ul, ca `scripts/demo-data.sh`. Modelul real îl cheamă API-ul pornit, cu cheile lui. În CI rulează doar pe înlocuitorii modelelor (§26.11).
- **Măsurarea de pornire** se face cu comentariile și fișierele puse deja în date, ca tabelul să arate ce nu găsea chat-ul înaintea schimbărilor. O rulează Claude, la cererea lui Florin (2026-12-05), cu cheia locală, iar tabelele „înainte” și „după” intră în jurnal.

### 26.2 Datele de probă

- **Comentariile și fișierele vin pe task-uri care există deja**, pentru că ordinea din `scripts/search-data.txt` dă numerele task-urilor. `scripts/search-data.sh` le adaugă prin API, după task-uri, din `scripts/search-comments.txt` (cheia task-ului, autorul și textul) și din `scripts/search-files/` (fișierele, în folderul cu cheia task-ului). La o nouă rulare nu pune nimic de două ori: comentariile nu se șterg (§10), deci un task cu n comentarii are deja primele n rânduri ale lui din fișier, iar un fișier e găsit după nume. Autorii sunt Adminul, Ana Popescu și Dan Ionescu: Ioana Marin are de schimbat parola dată de `scripts/demo-data.sh`.
- **Fișierele de probă** sunt câte unul din fiecare fel care intră în căutare, `txt`, `md`, `pdf` și `docx`, plus un PDF fără text, ca unul scanat, care nu intră. Sunt scrise pentru listă, ca unele întrebări să aibă răspunsul doar acolo, și sunt făcute o dată de un script Node din `scripts/search-files/`, ca să se poată reface la fel.
- Comentariile sunt scrise cum scriu oamenii: unele scurte, unele fără diacritice, unele cu numele unui coleg întreg, ca aliasurile să aibă ce prinde.

### 26.3 Comentariile în căutare

- **Un vector pe comentariu** (ales la scriere, 2026-12-05), nu unul pe task cu toate comentariile lipite: un fir lung ar trece de limita modelului și n-ar mai spune care comentariu s-a potrivit. Textul vectorizat e corpul comentariului, cum l-a scris omul.
- **În `task_embeddings`**, ca sursă nouă, `Comment`, cu o coloană nouă, `comment_id`, legată de comentariu (§26.5). Un comentariu schimbat își reface vectorul după text, ca task-ul (§19.5): rândul ține textul vectorizat, iar worker-ul compară. Comentariile nu se șterg (§10); un task șters își ia și vectorii comentariilor.
- **Worker-ul** ia comentariile după task-uri, în același fel: loturi ordonate după id, un apel la model și o salvare pe lot, câte un rând în `embedding_calls` pe apel, cu scopul `Vectorization`. Un text peste limita modelului se trimite tăiat, iar logul numește comentariul după id.
- Comentariile unui task arhivat intră doar cu „Și arhivatele”, ca task-ul: filtrele rămân pe task (§19.6).
- **Ce pleacă la modelul de chat (decis 2026-12-05):** doar comentariul potrivit, cel mai apropiat de textul căutării, tăiat la 500 de caractere, cu autorul și data lui. Autorul e un nume de utilizator, deci pleacă ca alias, iar numele întregi din text la fel (§22.2). Până acum la furnizor plecau doar titlurile și descrierile.
- **Unealta `get_task` rămâne fără comentarii** (§21.5).

### 26.4 Fișierele în căutare

- **O setare a lor, oprită implicit (decis 2026-12-05):** `Embeddings:FilesEnabled`, în compose `EMBEDDINGS_FILES_ENABLED`. Pe server o pornește Florin, când hotărăște. Pornită, cere vectorizarea pornită, altfel API-ul nu pornește, iar mesajul numește setarea. **Oprită, niciun text de fișier nu pleacă nicăieri:** worker-ul nu citește niciun fișier, nu face din nou niciun vector de fișier, iar căutarea nu întoarce niciun rând de fișier, nici dintre cei făcuți cât era pornită.
- **Din ce fișiere se scoate text (decis 2026-12-05):** `txt`, `md`, `pdf` și `docx`, după extensia numelui, fără să conteze literele mari. Rămân pe dinafară imaginile, PDF-urile fără text, ca cele scanate, pentru că ar cere OCR, tabelele (`csv`, `xlsx`) și `zip`.
- **Cine citește:** worker-ul de vectorizare, o singură dată pe fișier, nu cererea care îl încarcă. Pornind setarea, worker-ul ia și fișierele de dinainte. Un fișier citit are un rând în `attachment_texts` (§26.5), cu ce a ieșit: `Read`, cu câte bucăți și dacă a fost tăiat; `NoText`, fără niciun text; `Unreadable`, stricat sau peste limitele de mai jos. Un fișier cu rând nu mai e citit; unul la care modelul de vectorizare n-a răspuns nu primește rând, deci se citește din nou la rularea următoare.
- **Interfața**, `IFileText`, stă în Application, iar implementările în Infrastructure: `txt` și `md` ca UTF-8, `docx` din `word/document.xml`, cu `System.IO.Compression` și `XmlReader`, fără pachet nou, iar `pdf` cu pachetul `PdfPig`, în namespace-ul `UglyToad.PdfPig` (§2). Application nu referă pachetul; un test de arhitectură ține regula, ca în §19.3.
- **Un fișier e text scris de oameni și un fișier care nu e de încredere** (§19.7): citirea are limite. Se citesc cel mult atâtea caractere câte încap în bucățile permise; un `docx` al cărui `word/document.xml` are peste 50 MB dezarhivat e `Unreadable`, la fel un fișier care nu se deschide sau a cărui citire trece de 30 de secunde. Textul lui ajunge la modelul de chat ca rezultat de unealtă, ca orice text din task (§20.5).
- **Bucățile:** textul se împarte în bucăți de cel mult 500 de caractere, fiecare cu vectorul ei, pentru că un document întreg nu încape într-un vector care să mai spună ceva. Bucata se taie la capăt de paragraf, altfel de propoziție, altfel de cuvânt, iar două bucăți vecine au în comun cam 100 de caractere, ca o frază de la margine să fie întreagă măcar într-una. Mărimea și suprapunerea sunt alese la scriere și se judecă pe lista de probă.
- **Un fișier foarte lung:** intră doar începutul, până la `Embeddings:MaxFileChunks` bucăți (1–1000, 100 implicit, cam 15 pagini), iar logul spune că a fost tăiat, după id.
- **În `task_embeddings`**, ca sursă nouă, `File`, cu două coloane noi: `attachment_id`, legată de fișier, și `chunk`, numărul bucății, de la 0. Rândul ține textul bucății, ca un model nou să refacă vectorii fără să citească din nou fișierul.
- **Un fișier șters își ia vectorii cu el**, prin cheia străină, iar rândul lui din `attachment_texts` la fel.
- **Un fișier din care nu iese text** nu intră în căutare. Logul îl numește după id, fără nume și fără conținut, ca orice log (§26.9).
- **Ce pleacă la modelul de chat (decis 2026-12-05):** doar bucata potrivită, tăiată ca un comentariu, la 500 de caractere, cu numele fișierului. Chat-ul nu dă fișierul și nu-l deschide. Sursa rămâne task-ul.
- **Limită știută:** aliasurile ascund doar numele întregi ale utilizatorilor (§22.2). Numele unui client dintr-un contract pleacă la model cum e scris.

### 26.5 Tabelele

- **`task_embeddings`** primește `comment_id` (cheie străină spre `comments`, cu ștergere în cascadă), `attachment_id` (spre `attachments`, la fel) și `chunk` (`integer`), goale pe rândurile task-urilor. Sursa (`source`, `text`) e `Task`, `Comment` sau `File`, iar o constrângere (`ck_task_embeddings_source`) ține forma fiecărui rând: `Task` fără niciuna dintre ele, `Comment` doar cu `comment_id`, `File` cu `attachment_id` și `chunk`.
- **Indecșii unici:** `ux_task_embeddings_task_id_source` se schimbă în `ux_task_embeddings_task_id`, parțial, doar pe rândurile `Task`; se adaugă `ux_task_embeddings_comment_id` și `ux_task_embeddings_attachment_id_chunk`. Cheia străină spre task are `ix_task_embeddings_task_id`.
- **`attachment_texts`**: un rând pe fișier citit, cu `attachment_id` (unic, cheie străină cu ștergere în cascadă), `state` (`text`: `Read`, `NoText`, `Unreadable`), `chunks`, `is_cut` și `read_at`. Nu ține niciun text: textul e în bucăți. Entitatea e `AttachmentText`, în `Domain/Search`, lângă `TaskEmbedding`, pentru că ține de căutare, nu de task.
- O singură migrare, `AddCommentAndFileEmbeddings`.

### 26.6 Căutarea și ce s-a potrivit

- **Întoarce task-ul, o singură dată, cu textul lui cel mai apropiat** de întrebare: titlul cu descrierea, un comentariu sau o bucată de fișier. Distanța task-ului e a acelui text. Tot o singură interogare (§19.6): filtrele pe task, rândurile modelului din configurație, cel mai apropiat rând pe fiecare task, apoi cele mai apropiate task-uri, la egalitate după id. Cu fișierele oprite, rândurile `File` nu intră.
- **Ce s-a potrivit** vine cu task-ul: nimic în plus pentru titlu și descriere; pentru un comentariu, autorul, data lui și corpul de acum, nu cel ținut lângă vector, ca un comentariu schimbat să nu plece cu textul vechi până la rularea următoare a worker-ului; pentru un fișier, numele lui și textul bucății.
- **`POST /api/search/tasks`** (§19.6) dă fiecărui task `foundIn`: gol pentru titlu și descriere; `{ kind: "Comment", author, at }` sau `{ kind: "File", fileName }`. Fără text, ca până acum.
- **Unealta `search_tasks`** (§20.3) dă modelului, la un task găsit așa, `found_in` (`comment` sau `file`) și `comment` (`author`, `date`, `text`) sau `file` (`name`, `text`), textul tăiat la 500 de caractere. Descrierea uneltei spune că un task poate fi găsit și după un comentariu sau un fișier.
- **Sursele** (§20.4) primesc `foundIn`, ca la căutare: gol pentru un task găsit după titlu sau descriere, sau adus de `get_task` și de rapoarte; altfel textul cel mai apropiat dintre toate căutările întrebării. Se salvează cu întrebarea (§23.1), deci o întrebare veche se citește la fel; cele de dinainte n-au `foundIn`.
- **Căutările** (`searches`, §20.4) primesc `inComments` și `inFiles`: câte dintre task-urile găsite au venit dintr-un comentariu și câte dintr-un fișier. „Cum a căutat” le arată (UI §7.10).
- **Starea chat-ului** (§24.2) primește `filesInSearch`, `Embeddings:FilesEnabled`, ca pagina să spună într-o conversație nouă dacă se caută și în fișiere (UI §7.10). Nu e bani și nu e o cheie.

### 26.7 Memoria conversației

- **Chat-ul ține minte conversația deschisă (decis 2026-12-05):** la o întrebare într-o conversație începută, la model pleacă întâi ultimele 5 întrebări ale ei, cu răspunsurile lor, ca text, apoi întrebarea nouă. Schimbă §20.1 și §23.1: istoricul nu mai pleacă singur.
- **Ce pleacă (decis):** întrebarea, cum a scris-o omul, și textul răspunsului, cum l-a primit omul. Fără rezultatele căutărilor, fără cifrele brute, fără surse, fără „Cum a căutat”. Dintre ultimele 5 întrebări, cele fără text (`RoundLimit`, `Refused`, un `Stopped` oprit înainte de text) nu pleacă; un răspuns `CutShort` sau `Stopped` pleacă cu începutul lui. O conversație nouă, de la „Conversație nouă”, pornește de la zero.
- **Cifrele (decis):** istoricul e doar context. Orice număr din răspunsul nou vine dintr-un apel de unealtă al întrebării curente. Instrucțiunile o spun.
- **Sursele (decis):** rămân cele găsite la întrebarea curentă (§20.4). Ca să numească un task din istoric, modelul îl caută din nou; o cheie scrisă doar din istoric nu e sursă. Instrucțiunile o spun.
- **Aliasurile (decis):** conversațiile sunt salvate cu numele adevărate (§23.1), iar istoricul trece prin aceleași aliasuri ca restul cererii, la fiecare cerere, cu numerotarea de la capăt (§22.3). Numele nu pleacă la model nici așa.
- **`IChatModel`** primește istoricul separat de mesajele întrebării (`ChatRequest.History`, câte o pereche întrebare și răspuns), ca implementarea să-l pună înaintea lor. **Un al doilea marcaj al cache-ului de prompt**, la capătul istoricului, pe lângă cel de pe instrucțiuni (§23.7): o conversație își păstrează modelul (§25.4), deci istoricul ei se citește din cache la a doua rundă a aceleiași întrebări și la întrebarea următoare din cinci minute. Fără istoric nu e al doilea marcaj.
- **Instrucțiunile** nu mai spun că fiecare întrebare e singură, ci că întrebările de dinainte sunt context, pentru a înțelege la ce se referă cea de acum. Regula „nu ceri lămuriri și nu te oferi să cauți mai departe” rămâne deocamdată și se reia după măsurarea de la sfârșit.
- **Modelul tot nu află cine întreabă** (§23.1).
- **„Și arhivatele”** se alege la fiecare întrebare (§24.5). Un răspuns vechi din istoric poate numi un task arhivat și când întrebarea curentă e fără arhivate: e text pe care omul l-a primit deja.
- **Pagina:** textul de sub câmp devine „Chat-ul ține minte ultimele 5 întrebări din conversația aceasta.” (UI §7.10). Pagina trimite tot doar întrebarea, „Și arhivatele”, conversația și, la una nouă, modelul: istoricul îl citește API-ul din bază, nu-l primește de la pagină.

### 26.8 Task-urile slab legate, indexul și modelul local

- **Pragul de distanță:** întâi se măsoară. Cu `scripts/measure-chat.sh --search` (§26.1), lista dă distanțele task-urilor așteptate și ale celorlalte, la întrebările cu ceva potrivit și la cele fără. Dacă un prag le desparte, intră în căutare, ca regulă nouă aici. Dacă nu, „distanța nu e prag” (§20.3) rămâne, iar jurnalul spune de ce.
- **Rămasele din probe** (grupul 31). La un nume negăsit, lista oferită spune în `alike` dacă numele de pe ea au un cuvânt comun cu cel cerut, iar mesajul pentru model spune la fel: poate fi unul dintre ele, scris altfel, dar nu e sigur, sau sunt doar primele din listă. Modelul vede oamenii ca aliasuri, deci asemănarea n-o mai poate judeca singur. „lui Ioana Marin” în loc de „Ioanei Marin” rămâne: genul nu se ghicește sigur dintr-un nume, iar aliasul îl ascunde; jurnalul spune de ce.
- **Indexul pe vectori** se încearcă pe o bază separată, cu vectorii datelor de probă înmulțiți, pentru că pe câteva sute de rânduri planul n-arată nimic: `EXPLAIN ANALYZE` pe căutare, cu filtre și fără, înainte și după un index HNSW. Intră în cod doar dacă măsurătoarea o cere; altfel §19.1 („fără index pe vectori”) rămâne, iar măsurătoarea e o linie în jurnal. De știut: un index HNSW cere o lungime fixă, iar coloana e `vector` fără lungime; cu index, filtrul vine după vecini, deci o căutare cu filtre poate întoarce mai puține rezultate.
- **Modelul local de vectorizare nu se face acum** (decis de Florin pe 2026-12-05, la începutul implementării): rămâne o posibilitate de extindere pe viitor, ca a doua implementare a lui `IEmbeddingModel` (§19.3). Pe server rămâne Azure.

### 26.9 Costul, datele și logurile

- **Vectorizarea** comentariilor și a fișierelor se plătește ca a task-urilor (§19.5), la prețul ei. La 0,025 dolari pe milionul de tokeni, un document de 50.000 de tokeni costă cam o zecime de cent.
- **Chat-ul:** cel mult 500 de caractere în plus pentru fiecare rezultat găsit printr-un comentariu sau un fișier, plătite din nou la fiecare rundă următoare (§20.7); istoricul, o tură veche cam 500 de tokeni, citit din cache după prima rundă. Socotit pe cele 8 întrebări reale din baza locală: o conversație de 5–10 întrebări costă cu 10–15% mai mult cu cache-ul și cu 33–75% fără. Se măsoară pe listă.
- **Ce pleacă la furnizorul modelului de chat:** ce pleca și până acum (§22.5), plus comentariul potrivit și bucata de fișier potrivită, tăiate la 500 de caractere, cu autorul ca alias și numele fișierului, și istoricul conversației, cu aliasuri. La Azure pleacă, pentru vectori, corpul comentariilor și, cu fișierele pornite, textul lor întreg, în bucăți (decis 2026-12-05).
- **Logurile** rămân fără texte (§19.5, §20.7): fără comentarii, fără numele sau textul unui fișier, fără istoric. Țin cifre și id-uri: câte comentarii și câte bucăți de fișier s-au vectorizat, ce fișier n-a dat text sau a fost tăiat, după id, și câte ture de istoric au plecat la o întrebare.

### 26.10 Ce nu face

- **Răspunsul nu curge pe ecran (decis 2026-12-05):** vine după v1.3.0, în grupul 35.
- Nu citește imagini, PDF-uri scanate, tabele sau arhive (§26.4).
- Nu dă și nu deschide fișiere; panoul task-ului se deschide pe tab-ul lui de început (UI §7.10).
- Nu ține minte de la o conversație la alta și nu retrimite rezultatele căutărilor vechi (§26.7).
- Nu arată întrebări de exemplu într-o conversație nouă: vin după v1.3.0, alese din lista de probă.
- Dificultatea și durata unui task sunt grupul 34.

### 26.11 Verificările

- **Niciun test nu cheamă un model real** (§19.3). Modelul fals din teste ține istoricul fiecărei cereri și al doilea marcaj; fișierele de probă ale testelor sunt făcute în test, inclusiv unul stricat, unul gol și unul prea mare.
- `scripts/check-chat-measure.sh` (§14.7), pus într-un shard din `scripts/ci-plan.sh`, pe API-ul real, cu înlocuitori ca în `scripts/check-chat.sh`: un comentariu găsit de căutare, cu `foundIn`, și refăcut după o schimbare; un fișier din fiecare fel, citit și găsit, cel fără text și cel stricat cu rândul lor, cel șters negăsit; cu fișierele oprite, nicio bucată de fișier la înlocuitorul lui Azure sau la cel al modelului de chat; istoricul care ajunge la înlocuitor, cu aliasuri și cu al doilea marcaj, și deloc într-o conversație nouă; `scripts/measure-chat.sh` pe înlocuitori, cu tabelul lui; paginile, cu specurile și build-ul; capturile ecranului schimbat (UI §7.10), pe ambele teme, și `docs/ui-review.md`.
- **Pasul e gata când:** o întrebare al cărei răspuns e doar într-un comentariu găsește task-ul, la fel una al cărei răspuns e doar într-un fișier; un fișier șters nu mai e găsit; cu fișierele oprite, niciun text de fișier nu ajunge la un model; o întrebare legată de răspunsul dinainte e înțeleasă, iar după „Conversație nouă” nu; lista a fost rulată înainte și după, cu tabelele în jurnal; pragul și indexul au fiecare o linie în jurnal, cu ce s-a măsurat și ce s-a hotărât. Testele trec fără nicio cheie.

## 27. Chat cu RAG — dificultatea și durata unui task

Grupul 34 face ca chat-ul să răspundă la „cât de greu e PORT-12?” și „cât ar dura?”: dificultatea și durata le apreciază modelul din titlul și descrierea task-ului, iar când descrierea nu ajunge, o unealtă îi dă durata socotită de aplicație din timpul lucrat la task-urile terminate care seamănă cu el. Cerut de Florin pe 2026-12-05, cu hotărârea că apare întâi doar în chat, fără buton în panoul task-ului, fără câmp pe task și fără scor pus automat. Pe 2026-12-07 Florin a hotărât alegerile scrise la grupul 34 din `Tasks.md`, în afară de una: durata o apreciază întâi modelul, iar cifra din task-urile asemănătoare vine doar când descrierea nu ajunge (§27.3). Cele două praguri, 10 task-uri asemănătoare și cel puțin 3, se judecă la proba pe modelele reale. Ce arată „Cum a căutat” pentru unealtă e în `docs/UI_UX_SPEC.md` (UI §7.10), care are prioritate la tot ce se vede; aici stau regulile de comportament, de date și de verificare.

Regulile de aici au fost scrise înaintea codului. Secțiunile existente pe care le schimbă (§14.7 verificările, §20.4 răspunsul, §21.1 uneltele, §21.6 răspunsul, §21.7 regulile din instrucțiuni, §21.8 costul și §24.4 „Cum a căutat”) se schimbă în același commit cu codul lor, ca la §19–§26; până atunci, unde se bat, ține §27. Ce rămâne de ales la implementare e numit în subsecțiunea lui și intră aici odată cu codul care îl alege.

### 27.1 Unealta

- **Una singură** (decis 2026-12-07): `estimate_task`, a cincea, după `get_task`. Primește fie `key`, cheia unui task, ca `PORT-12`, fie `text`, un task încă necreat, descris de model din întrebare, ca titlul și descrierea unui task. Exact unul dintre ele: amândouă sau niciunul sunt o cerere greșită, întoarsă modelului cu ce e greșit, fără să se caute nimic (§20.3). `text` are cel mult 1.000 de caractere, ca textul unei căutări.
- **Task-ul după cheie** se caută și se citește ca la `get_task` (§21.5): o cheie negăsită se întoarce ca negăsită, iar un task arhivat, sau unul dintr-un proiect arhivat, vine doar cu „Și arhivatele”; fără ea, modelul află doar că e arhivat, și nu se caută nimic. Din el modelul primește ce-i trebuie pentru dificultate și durată: cheia, titlul, descrierea, tăiată la 4.000 de caractere ca la `get_task`, proiectul, coloana, estimarea, timpul lucrat până acum și ziua în care s-a terminat, cât le are. Fără asignați, termen sau prioritate.
- **O are oricine are `chat.use`** (decis 2026-12-07), ca restul uneltelor (§21.3), fără să fie membru al proiectului.
- **Modelul o cere doar când descrierea nu ajunge** (decis 2026-12-07): întâi apreciază el durata, din titlul și descrierea task-ului (§27.3).
- **Cifrele uneltei le socotește aplicația** (§20.2): mediana, intervalul și raportul, în codul ei, trimise în cuvinte, ca uneltele de cifre (§21.8). Modelul nu le recalculează.

### 27.2 Task-urile asemănătoare

- **Aceeași căutare după înțeles** (§19.6, §20.3), nu o a doua: textul task-ului după cheie, cel din care s-a făcut vectorul lui (`TaskText`: titlul, un rând gol și descrierea), sau textul scris de model, vectorizat cu modelul task-urilor, cu apelul scris în `embedding_calls`, cu scopul `Search`, ca la orice căutare. Tokenii lui intră în tokenii de căutare ai întrebării și în costul ei (§23.2).
- **Intră doar task-urile terminate, cu timp lucrat:** cu `completed_at`, și cu timp lucrat peste zero. Unul terminat fără timp lucrat, de exemplu unul care n-a trecut prin „În lucru”, nu spune nimic despre durată. Task-ul întrebat nu intră printre ale lui.
- **Cele mai apropiate 10**, cât dă cel mult căutarea modelului (§20.3), fără prag de distanță (§20.3, §26.8). Numărul se judecă la proba pe modelele reale (decis 2026-12-07). Modelul le primește cu cheia, titlul și proiectul, ca să spună pe ce se sprijină, iar ele pot ajunge surse (§21.6).
- **Arhivatele intră doar cu „Și arhivatele”** (decis 2026-12-07), ca la orice căutare (§19.6). Fără ea istoricul e mai mic, pentru că multe task-uri terminate ajung arhivate; rezultatul spune dacă au intrat.
- **Fără ajustare pe om** (decis 2026-12-07): task-urile asemănătoare sunt ale oricui le-a lucrat, iar unealta n-are filtru de om sau de proiect.

### 27.3 Durata

- **Întâi din descriere** (decis 2026-12-07): modelul citește titlul și descrierea task-ului, cu `get_task` pentru o cheie (§21.5) sau din întrebare pentru un task încă necreat. Dacă ajung ca să-și dea seama ce e de făcut, apreciază el durata, în ore de lucru, și nu cere `estimate_task`, deci nu se caută nimic. Dacă descrierea ajunge o judecă modelul.
- **Două cifre** (decis 2026-12-07): cât ar dura fără ajutor și cât ar dura lucrat cu un AI, de exemplu „cam 8 h, sau cam 5–6 h lucrat cu un AI”. Răspunsul spune că e aprecierea modelului, din descriere.
- **E singura cifră a modelului:** excepția de la „o cifră pe care nicio unealtă n-o dă” (§21.7) și de la „răspunde doar din ce întorc uneltele” (§20.5). Nu se sprijină pe nicio dată a aplicației. Un task descris în întrebare poate primi deci un răspuns fără nicio unealtă, fără surse și fără rând în `figures`.
- **Când descrierea nu ajunge** (decis 2026-12-07): modelul cere `estimate_task`, iar durata e cea socotită de aplicație, mai jos. Nu se scade pentru lucrul cu un AI: timpul lucrat arată deja cum s-a lucrat.
- **Timpul lucrat** e cel al rapoartelor (§5.1.1): în orele programului de lucru, ținut pe task când a ieșit din „În lucru”.
- **Mediana și intervalul dintre a 25-a și a 75-a percentilă** ale timpului lucrat la task-urile asemănătoare, în ore de lucru, scrise ca timpul lucrat din rapoarte, „2 h 30 min” (§21.8). Percentilele se socotesc cu interpolare între rangurile vecine, deci mediana unui număr par e media celor două din mijloc, ca la rapoarte.
- **Raportul față de estimare:** la task-urile asemănătoare care au și estimare, de câte ori a fost timpul lucrat față de ea, ca mediană a rapoartelor lor, nu ca raport al sumelor, ca un task mare să nu le acopere pe celelalte. Se scrie cu o zecimală, „de 1,4 ori estimarea”, cu câte task-uri a fost socotit.
- **Durata din estimare:** dacă task-ul întrebat are estimare, estimarea înmulțită cu raportul, în ore de lucru. Un task descris prin text n-are estimare.
- **Istoricul prea mic:** sub 3 task-uri asemănătoare, unealta nu dă nicio durată, nici timpul lucrat al fiecăruia, și spune că istoricul e prea mic. Atunci chat-ul nu dă nicio durată, nici una a modelului (decis 2026-12-07). Raportul cere la fel cel puțin 3 task-uri cu estimare; altfel lipsește, iar rezultatul spune de ce. Pragul se judecă la proba pe modelele reale.
- **Un task terminat** are timpul lui lucrat, pe care unealta îl dă alături de cifrele celor asemănătoare.

### 27.4 Dificultatea

- **O dă modelul, în răspuns**, pe o scară de la 1 la 5, scrisă „3 din 5”, cu motivul într-o frază (decis 2026-12-07). O scoate din titlul și descrierea task-ului și, când le-a cerut, din task-urile asemănătoare, cu timpul lor lucrat, fără un al doilea apel la model.
- **Nu se ține nicăieri:** nu e câmp pe task și nu se pune automat (decis 2026-12-05). E doar în textul răspunsului.

### 27.5 Răspunsul

- **Sursele** (§21.6): task-ul după cheie și cele asemănătoare, dacă răspunsul le numește. Unealta nu spune unde le-a găsit căutarea, ca rapoartele, deci nu dă `foundIn` (§26.6).
- **Cifrele** (`figures`, §21.6): un rând cu `kind` `duration`, fără proiect, om, perioadă și pas, cu trei câmpuri noi, goale la celelalte cifre: `task`, cheia întrebată, sau `text`, cel scris de model, și `similar`, câte task-uri asemănătoare au intrat. Rândul apare și când istoricul e prea mic, pentru că s-a căutat; nu apare la o cerere care n-a rulat nimic (§21.6). Se salvează cu întrebarea, deci o întrebare veche se citește la fel. Durata apreciată de model din descriere n-are rând: `figures` ține doar ce a dat o unealtă.
- **„Cum a căutat”** (§24.4) arată rândul cum hotărăște UI §7.10.

### 27.6 Instrucțiunile

- Lista uneltelor (§21.7) primește `estimate_task`, pentru durata unui task din task-urile terminate care seamănă cu el, când descrierea lui nu ajunge.
- Regula cifrelor (§21.7) numește durata unui task, apreciată din descrierea lui, ca singura cifră pe care modelul o dă de la el.
- La „cât ar dura?”, modelul citește întâi titlul și descrierea, cu `get_task` sau din întrebare. Dacă ajung, apreciază durata, cu două cifre, fără ajutor și lucrat cu un AI, spune că e aprecierea lui și nu cere `estimate_task` (§27.3).
- Dacă nu ajung, cere `estimate_task` și spune durata cum a primit-o, cu câte task-uri asemănătoare a fost socotită, fără s-o scadă pentru lucrul cu un AI. Cu istoricul prea mic, spune asta și nu dă nicio durată, nici una a lui.
- Dificultatea, de la 1 la 5, cu motivul într-o frază (§27.4).
- Un test ține fiecare regulă în ele. Dacă modelul o și urmează se vede doar în proba de mână (§21.7).

### 27.7 Costul, datele și logurile

- **Descrierea uneltei** se adaugă la fiecare apel (§21.8) și se citește din cache-ul de prompt după prima rundă (§23.7).
- **O durată apreciată din descriere** costă cât citirea task-ului cu `get_task`, iar la un task descris în întrebare, nimic în plus.
- **O durată din task-urile asemănătoare** costă un apel de vectorizare, cam nimic (§26.9), și tokenii rezultatului: task-ul întrebat, cu descrierea de până la 4.000 de caractere, și cel mult 10 task-uri asemănătoare, cu cheia, titlul, proiectul și timpul lor, plătiți din nou la fiecare rundă următoare (§20.7). Se văd pe pagina de costuri.
- **Ce pleacă la furnizorul modelului de chat:** nimic nou față de §26.9: titluri, descrieri, nume de proiecte și cifre de timp, cu aliasuri în locul numelor.
- **Logurile** rămân fără texte (§20.7): fără textul scris de model și fără cheia întrebată. Țin cifre: câte cereri a primit unealta (§21.8), câte task-uri asemănătoare a găsit și dacă istoricul a fost prea mic.

### 27.8 Ce nu face

- Nu pune dificultatea sau durata pe task, nu are buton în panoul task-ului și nu rulează singură (decis 2026-12-05).
- Nu ajustează pe om și nu filtrează pe proiect (decis 2026-12-07).
- Nu ia task-urile neterminate, nici pe cele terminate fără timp lucrat.
- Nu dă nicio durată când descrierea nu ajunge și sunt sub 3 task-uri asemănătoare.
- Nu scade durata din task-urile asemănătoare pentru lucrul cu un AI.
- Nu ține și nu verifică durata apreciată de model: e doar în textul răspunsului.

### 27.9 Verificările

- **Niciun test nu cheamă un model real** (§19.3). Testele pe PostgreSQL țin cifrele uneltei pe task-uri cu timp lucrat știut: mediana, percentilele, raportul, durata din estimare, istoricul prea mic, task-ul întrebat lăsat pe dinafară și arhivatele.
- **Un `check-*.sh`**: `scripts/check-chat-estimate.sh`, pus într-un shard din `scripts/ci-plan.sh`, pe API-ul real, cu înlocuitori ca în `scripts/check-chat.sh`: înlocuitorul modelului de chat cere unealta, iar cifrele primite se compară cu `percentile_cont` din PostgreSQL pe aceleași task-uri; capturile și `docs/ui-review.md`, dacă se schimbă ecranul.
- **Datele de probă:** în baza de dezvoltare, timpul lucrat vine din `scripts/report-data.sql` (§21.9), care îl scrie direct. Istoric adevărat e doar pe server, deci proba lui Florin pe modelele reale spune cât de bune sunt intervalele.
- **Grupul e gata când:** „cât de greu e X-12?” primește o dificultate de la 1 la 5, cu motivul; „cât ar dura?”, la un task cu o descriere bună, primește aprecierea modelului, cu două cifre, fără nicio căutare; la unul cu o descriere slabă, durata din task-urile asemănătoare, cu mediana, intervalul și câte au fost, iar un task cu estimare și durata din ea; unul cu o descriere slabă și fără istoric primește „istoricul e prea mic”, fără nicio durată; un task încă necreat, descris în întrebare, primește la fel. Ce alege modelul se vede doar la proba de mână (§21.7): testele și scriptul țin regulile în instrucțiuni și cifrele uneltei. Testele trec fără nicio cheie.

## 28. Chat cu RAG — răspunsul care curge pe ecran

Grupul 35 face ca textul răspunsului să apară pe pagină pe măsură ce modelul îl scrie, nu întreg, la capăt. Vine din §26.10 (decis 2026-12-05), iar ce se întâmplă la oprire, la plecarea de pe pagină, la o eroare la jumătate și la derulare a hotărât Florin pe 2026-12-07. Ce se vede e în `docs/UI_UX_SPEC.md` (UI §7.10, v1.32), care are prioritate la tot ce se vede; aici stau regulile de comportament, de date și de verificare.

Regulile de aici au fost scrise înaintea codului, în afară de §28.2, scrisă odată cu el. Secțiunile existente pe care le schimbă (§13 nginx, §14.7 verificările, §20.4 răspunsul, §23 costul unui apel oprit și §24 pagina, unde răspunsul vine întreg) se schimbă în același commit cu codul lor; până atunci, unde se bat, ține §28. Ce rămâne de ales la implementare e numit în subsecțiunea lui.

### 28.1 Ce curge

- **Doar textul rundei cu răspunsul.** Cât modelul cere unelte, pagina arată tot „Caută în task-uri…”. Modelele 5.5 scriu textul dintre unelte ca gândire, deci textul vine de obicei doar în ultima rundă; dacă totuși vine text într-o rundă care cere unelte, el nu e răspunsul, iar pagina îl scoate (§28.6).
- **Sursele, „Cum a căutat” și tokenii vin la capăt**, cu răspunsul întreg, pentru că se știu doar din textul întreg (§20.4).
- Uneltele, instrucțiunile, aliasurile, conversațiile, costurile și limita lunară rămân cum sunt, în afară de apelul oprit (§28.3).

### 28.2 Modelul

- **`IChatModel.StreamAsync`** face același apel ca `AskAsync`, citit pe măsură ce vine: dă fiecare bucată de text, în ordine, ascultătorului (`ChatListener`), apoi același `ChatReply`. Gândirea și cererile de unelte nu sunt bucăți. Cu chat-ul oprit refuză ca `AskAsync`.
- **Un apel ține cel mult `Chat:Timeout`, întreg**, ca unul necitit în bucăți: și un stream care nu mai trimite nimic cade după el, cu `ChatFailedException`.
- **O cădere înainte de primul eveniment se reîncearcă o dată**, ca la `AskAsync` (§20.6). Una după el nu se reîncearcă: bucățile au plecat deja la pagină. E un `ChatFailedException` care spune că modelul a căzut la jumătatea răspunsului, fără întrebare și fără cheie.
- **Oprit** (semnalul din `ChatListener`), apelul se închide, ca modelul să nu mai scrie, iar răspunsul e `ChatEnd.Stopped`: textul venit până atunci, fără cereri de unelte și fără forma furnizorului, pentru că nu se mai trimite înapoi. Renunțarea cererii (`ct`) rămâne o anulare, nu o oprire.
- **Tokenii unui apel oprit (hotărât la implementare, 2026-12-07):** documentația Anthropic nu spune ce se facturează când clientul închide un stream, iar tokenii scriși vin abia în ultimul lui eveniment. Cei citiți, cu ai cache-ului de prompt, vin din primul eveniment (`message_start`), întocmai. Cei scriși se socotesc din text: unul la trei caractere, rotunjit în sus, nu mai puțini decât a numărat primul eveniment. Gândirea de dinaintea textului nu se știe, deci nu intră, iar rândul poate fi sub ce facturează furnizorul. Oprit înainte de primul eveniment, nu se știe nimic: zero tokeni. Proba pe modelele reale pune rândul lângă Console (§28.10).

### 28.3 Oprirea

- **„Oprește” (decis 2026-12-07)** taie răspunsul unde a ajuns. Ce a apărut rămâne și se salvează în conversație, cu rezultatul `Stopped`, nou în `ChatOutcome`.
- **Se poate opri de la trimitere**, și cât se caută: bucla verifică oprirea înaintea fiecărui apel la model, iar o unealtă pornită se termină, cu apelul ei de căutare scris ca orice căutare. Oprită înainte de text, întrebarea se salvează fără text, ca una refuzată.
- **Tokenii scriși până la oprire se plătesc (decis 2026-12-07):** apelul oprit își are rândul în `chat_calls`, cu tokenii din §28.2 și costul lor, și intră în costul întrebării (§23.2), în calculator și în limita lunară.
- **Sursele, căutările și cifrele** unui răspuns oprit sunt ca la unul tăiat la lungime (`CutShort`): task-urile pe care le numește textul de până atunci, din cele date de uneltele întrebării, și uneltele care au rulat.
- **În istoricul conversației** (§26.7) un răspuns oprit intră cu textul lui, ca unul tăiat la lungime; unul fără text nu intră.
- **Cererea de oprire (hotărâtă la implementare):** `POST /api/chat/answers/{id}/stop`, cu id-ul din primul eveniment (§28.6), pentru `chat.use`: 204. Un răspuns deja terminat, necunoscut sau al altcuiva nu se oprește și dă 404 `Chat.AnswerNotFound`, pe care pagina nu-l arată.
- **Un apel oprit înainte de primul eveniment** nu știe niciun token (§28.2), deci n-are rând în `chat_calls`.

### 28.4 Plecarea de pe pagină

- **Răspunsul se termină și se salvează (decis 2026-12-07).** Dacă omul pleacă de pe pagină, închide tab-ul sau pierde legătura cât curge răspunsul, serverul îl termină și îl salvează în conversație, cu costul lui. Doar „Oprește” îl oprește.
- **Răspunsul nu ține de cerere:** rulează cu semnalul de oprire și cu cel al opririi API-ului, nu cu renunțarea cererii. O scriere în cererea închisă nu-l oprește și nu-l face să cadă; după ea, nu se mai scrie nimic acolo.
- **Răspunsurile care curg stau în memoria API-ului**, care e unul singur, cu id-ul lor și cu cine le-a pus. O oprire a API-ului le pierde, ca azi, fără să salveze nimic.
- **Pagina nu se reconectează** la un răspuns care curge. Întors pe conversație înainte de capăt, omul o vede fără ultima întrebare, până o recitește.

### 28.5 O eroare la jumătate

- **Ca înainte de curgere (decis 2026-12-07).** Dacă modelul cade după ce textul a început să curgă, nu se salvează nimic, iar pagina face ce făcea la o eroare (UI §7.10). Apelurile făcute până atunci rămân în costuri, ca azi.
- **Legătura pierdută (confirmat 2026-12-07):** serverul termină răspunsul și îl salvează (§28.4), deci pagina nu spune că nu s-a salvat nimic, ci arată nota din UI §7.10.

### 28.6 Cum ajunge textul la pagină

- **Aceeași rută**, `POST /api/chat/answers`. Cu `Accept: text/event-stream`, răspunde cu un stream de evenimente (server-sent events); fără el, cu răspunsul întreg, în JSON, ca azi, pentru scripturi (`scripts/measure-chat.sh`, verificările).
- **Ce cade înainte de răspuns rămâne un status**, cu ProblemDetails, ca azi: validarea, chat-ul oprit, limita lunară, modelul ales fără permisiune și conversația negăsită. Stream-ul începe doar după ele.
- **Evenimentele** (numele hotărâte la implementare), fiecare cu datele lui ca JSON: `started`, cu `answerId`, pentru oprire; `text`, cu `text`, o bucată, cu numele puse înapoi; `reset`, când după textul de până atunci modelul cere unelte (§28.1), deci textul nu e răspunsul; la capăt, fie `answer`, răspunsul întreg, același JSON ca fără curgere, fie `error`, ProblemDetails-ul pe care l-ar fi avut statusul, cu codul de azi (`Chat.ModelFailed`, `Search.ModelFailed`). După capăt, stream-ul se închide.
- **Aliasurile întregi:** un alias ca `Om-12` se poate rupe între două bucăți. Serverul ține sfârșitul unei bucăți cât poate fi începutul unui alias și îl trimite cu următoarea, sau la capăt, cu numele pus înapoi. Pe pagină nu ajunge niciodată un alias.
- **Pagina citește stream-ul prin `HttpClient`**, cu interceptorii lui (tokenul, reînnoirea, `X-Correlation-Id`), nu prin `EventSource`, care face doar GET și nu trimite antetul de autentificare.
- **nginx nu adună răspunsul:** trimite bucățile pe loc, fără buffer și fără gzip pe ele, la fel proxy-ul de dezvoltare. API-ul trimite și `X-Accel-Buffering: no` pe stream.

### 28.7 Derularea

- **Pagina ține începutul răspunsului (decis 2026-12-07)** și nu urmărește textul (UI §7.10).

### 28.8 Logurile

- Rămân fără texte (§20.7). La un răspuns care curge mai țin cifre: în câte milisecunde a venit primul text, câte bucăți, dacă a fost oprit și dacă legătura s-a pierdut înainte de capăt.

### 28.9 Ce nu face

- Nu curge textul rundelor care cer unelte și nu dă sursele sau cifrele înainte de capăt.
- Nu reia un răspuns întrerupt și nu se reconectează la unul care curge.
- Nu oprește răspunsul la plecarea de pe pagină.
- Nu rulează uneltele în paralel, deci așteptarea de dinaintea primului text rămâne: curgerea scurtează doar așteptarea textului.
- Nu schimbă uneltele, instrucțiunile, aliasurile sau prețurile.

### 28.10 Verificările

- **Niciun test nu cheamă un model real** (§19.3). Modelul fals din teste dă răspunsul în bucățile cerute, se poate ține după prima bucată până la oprire sau până e lăsat, și poate cădea după bucățile lui. Testele modelului Anthropic citesc un stream făcut în test: bucățile, oprirea cu tokenii ei, căderea la jumătate, reîncercarea înainte de primul eveniment și timpul maxim.
- **Un `check-*.sh`**: `scripts/check-chat-stream.sh`, pus într-un shard din `scripts/ci-plan.sh`, pe API-ul real, cu înlocuitori ca în `scripts/check-chat.sh`, și prin nginx: bucățile ajung înainte de capăt, un alias rupt ajunge ca nume, oprirea salvează ce a venit, cu rândul de cost, plecarea nu oprește răspunsul, o cădere la jumătate nu salvează nimic, iar cererea fără `Accept: text/event-stream` primește JSON-ul de azi; paginile, cu specurile și build-ul; capturile ecranului schimbat (UI §7.10), pe ambele teme, și `docs/ui-review.md`.
- **Grupul e gata când:** pe pagină, și prin nginx, textul apare în bucăți înainte ca răspunsul să fie întreg; un alias rupt între două bucăți ajunge ca numele întreg; „Oprește” taie răspunsul, iar ce a apărut e salvat, cu nota, și costul lui e în rânduri; plecarea de pe pagină nu oprește răspunsul, care e în conversație după; o eroare a modelului la jumătate lasă pagina ca înainte de curgere și nu salvează nimic; scripturile care cer răspunsul întreg merg neschimbate. Testele trec fără nicio cheie. Proba lui Florin pe modelele reale spune cum curge textul și pune rândul unui apel oprit lângă Console.
