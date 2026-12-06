#!/bin/sh
# Acceptance checks for a started task's return before În lucru, with its reason (group 32 in the project's
# Tasks.md; docs/SPEC.md §4.4, §5.1, §14.7; docs/UI_UX_SPEC.md §7.4, §7.5). The tests and the specs hold the
# rules, so these checks run them, and add what they can't see: the real API's answers, the board, the task,
# Arhivate and the history telling the same reason, the migration down and up on a real database, the pages'
# build, the card's contrast and the review.
#
# Usage: scripts/check-backlog-return.sh [task-number...]    (no arguments: every task)
# Exits non-zero if any check fails. What each task does, and needs:
#   1  the API: the tests of group 32 (TaskReturnTests, the move's handler, the worked time's, the estimate's and
#      the move's endpoint), named and passing; then the real API in Production on a database of its own, every
#      hour of every day worked, and RET, the admin's: Backlog, Analiză (the project's own, before În lucru), În
#      lucru, În pauză, Review (the project's own, after it) and Gata. From each of În lucru, În pauză, Review
#      and Gata, back to Backlog and to Analiză without a reason, with an empty one, a blank one, one of 501
#      characters and one on two lines: 400 on returnReason, the task where it was, no history. With
#      "  Clientul a schimbat cerința  ": 200, the reason trimmed in the answer, in GET /api/tasks/{id}, on the
#      board's card and in the database, the estimate and the worked time kept, the counter stopped, a
#      ReturnReason entry next to the ColumnId one, at the same moment, by the admin, which the history gives;
#      from În pauză the pause's reason is forgotten; from Gata the task is open again. A reorder in that
#      column keeps the reason, a reason sent with it changing nothing; archived, Arhivate has it, and the
#      restore brings it back; a move on, to Analiză or into În lucru, forgets it without an entry. A reason
#      sent on a move that isn't a return (Backlog to Analiză and to În lucru, În lucru to Review, Review to
#      Gata, Gata to Review and to În lucru) is ignored, with no entry. Someone who only sees the project gets
#      403 Project.MemberRequired before the reason. task_items.return_reason is a varchar(500), null on every
#      task not sent back; Task.CannotMoveBack is gone from the code; the migration AddTaskReturnReason goes
#      down and up again, the column gone and back, empty. Docker, PostgreSQL with pgvector.
#   2  the pages: the specs, named after the rules (every column taking a started card by the mouse and the
#      keyboard, the question before a return, the card put back when it's turned down, the reason on the card
#      and its name kept in a reorder and forgotten after, none in Arhivate, the board read again for a return
#      made elsewhere, goesBack, the sheet, the panel's select and "Motivul întoarcerii", the history's line),
#      and the board's, the tasks' and the questions' specs passing; ReturnSheet's texts (docs/UI_UX_SPEC.md
#      §7.4, as Florin confirmed them on 2026-12-06), the card's row with undo in text-500 and «KAN-12 Titlu.
#      Motivul întoarcerii: …» in its name, none in Arhivate, the panel's "Motivul întoarcerii" and its select
#      asking, the history's «a întors task-ul: «…»»; the drop predicate of the columns, the snackbar, the stop
#      of ← at În lucru and Task.CannotMoveBack gone; the tasks feature not importing the board's goesBack;
#      the row's icon at 3:1 and its text at 4.5:1 on the card, light and dark, from _tokens.scss; lint,
#      formatting and the production build, warning of no style of this group. The packages only.
#   3  the review and the documents: docs/ui-review.md's section for group 32, axe-core on the sheet, the card
#      sent back and the panel, in both themes, and why no screenshot was taken again (scripts/demo-data.sh
#      sends nothing back, which this checks); docs/SPEC.md §4.4, §5.1 and §14.7; check-columns.sh asking the
#      reason where it asked for 409; this script tracked, executable and in a shard of scripts/ci-plan.sh;
#      the checks' notes naming it, the board's and the tasks' notes the return. Only the files.
#
# PostgreSQL means one with the pgvector extension installed, whose user may create databases, with its
# connection string in KANABOL_CHECK_DB or else in the API's user secrets (ConnectionStrings:Default); each run
# works in its own database, kanabol_backlog_return_check_<pid>, and drops it. Docker runs the tests' own
# PostgreSQL. The real API listens on port 5315.
#
# Its controls, run by hand when it was written: the handler without the return's check let the move back
# through (1 failed: 200 for 400); the entity without ReturnReason = null on leaving kept it after Analiză (1);
# the card without its row and the column's name without the reason failed their specs (2).

set -u
cd "$(git rev-parse --show-toplevel)" || exit 2
# In the full gate, the build, tests and lint scripts/gate-prepare.sh did once (docs/SPEC.md §14.7).
[ -n "${KANABOL_GATE_CACHE:-}" ] && . scripts/gate-reuse.sh

# Shells opened before Docker Desktop was installed don't have it on the PATH.
command -v docker >/dev/null 2>&1 || PATH="$PATH:/c/Program Files/Docker/Docker/resources/bin"

failures=0
scratch=$(mktemp -d)
check_db="kanabol_backlog_return_check_$$"
api_dir=backend/src/Kanabol.Api
api_port=5315
API_URL="http://127.0.0.1:$api_port"
api_log="$scratch/api.log"
api_pid=
admin_connection=
base_connection=
database_made=
admin_token=
# The migration before AddTaskReturnReason, which the migration goes down to and back from.
before_return=20261205211748_AddCommentAndFileEmbeddings

web=frontend
app=$web/src/app
board=$app/features/board
tasks_web=$app/features/tasks
shared=$app/shared

admin_email=admin@kanabol.local
initial_password='o parola initiala de verificare'
admin_password='parola adminului pentru intoarceri'
jwt_secret=backlog-return-check-secret-with-at-least-32-characters

# The reason the checks send back with, its spaces around it, and as the API keeps it.
sent_reason='  Clientul a schimbat cerința  '
reason='Clientul a schimbat cerința'

cleanup() {
  stop_api
  drop_database
  rm -rf "$scratch"
}
trap cleanup EXIT

check() { # check <description> <command...>
  description=$1
  shift
  if "$@" >"$scratch/last-check.log" 2>&1; then
    printf '  ok    %s\n' "$description"
  else
    printf '  FAIL  %s\n' "$description"
    sed 's/^/        /' "$scratch/last-check.log" | tail -n 15
    failures=$((failures + 1))
  fi
}

native() { # native <path>: as Windows programs (node, curl) read it
  cygpath -m "$1" 2>/dev/null || echo "$1"
}

plain() { # plain <file>: without the colors the tools print
  sed 's/\x1b\[[0-9;]*m//g' "$1"
}

is() { # is <expected> <actual>
  [ "$1" = "$2" ] || {
    echo "expected '$1', got '$2'"
    return 1
  }
}

in_file() { # in_file <text> <file>: the text, as it is, in the file
  grep -qF -- "$1" "$2" || {
    echo "no \"$1\" in $2"
    return 1
  }
}

# grep's options may come before the regex or after the paths. Found is a failure, and so is an error of
# grep's own (status 2), so a wrong path or option can't pass for "nothing found".
lacks() { # lacks [grep options...] <extended regex> <file or folder...> [grep options...]
  grep -rnE "$@"
  [ "$?" -eq 1 ]
}

tracked() {
  git ls-files --error-unmatch "$1" >/dev/null 2>&1
}

tracked_and_executable() { # tracked_and_executable <file>
  is 100755 "$(git ls-files -s -- "$1" | cut -c1-6)"
}

docker_is_running() {
  docker info --format '{{.ServerVersion}}'
}

# ---- The tests.

tests_pass() { # tests_pass <project> <filter> <minimum passed>
  stop_api
  log="$scratch/tests-$1.log"
  dotnet test "backend/tests/$1/$1.csproj" --nologo --filter "$2" >"$log" 2>&1 || {
    tail -n 25 "$log"
    return 1
  }
  passed=$(sed -n 's/.*Passed: *\([0-9]*\),.*/\1/p' "$log" | tail -n 1)
  [ "${passed:-0}" -ge "$3" ] || {
    echo "only ${passed:-0} tests passed, expected at least $3"
    return 1
  }
}

tests_named() { # tests_named <test file, from backend/tests/> <method...>: each is a test of the file
  file=backend/tests/$1
  shift
  for method in "$@"; do
    grep -qE "public (async Task|void) $method\(" "$file" || {
      echo "no test $method in $file"
      return 1
    }
  done
}

# The rules of the return, in the domain, the handlers and the endpoint.
return_tests_are_named() {
  tests_named Kanabol.Domain.Tests/Tasks/TaskReturnTests.cs \
    MoveTo_BackWithAReason_KeepsItTrimmedWritesItNextToTheMoveAndOpensTheTask \
    MoveTo_BackWithAWrongReason_ThrowsAndChangesNothing \
    MoveTo_IntoPausedWithAReturnReason_Throws \
    MoveTo_OutOfTheColumnItWentBackTo_ForgetsTheReasonWithoutAnEntry \
    MoveTo_WithinTheColumnItWentBackTo_KeepsTheReasonAndAsksForNone \
    ArchiveAndRestore_KeepTheReason \
    IsAReturnReason_FollowsThePauseReasonsRule &&
    tests_named Kanabol.Application.Tests/Features/Tasks/MoveTaskCommandHandlerTests.cs \
      Move_FromInProgressOrAfterToAColumnBeforeItWithoutAReason_ReturnsAValidationErrorOnReturnReasonAndMovesNothing \
      Move_BackWithAReasonOver500Characters_ReturnsAValidationErrorOnReturnReason \
      Move_FromInProgressOrAfterToAColumnBeforeItWithAReason_KeepsItTrimmedAndWritesItsEntryNextToTheMove \
      Move_OutOfTheColumnItWentBackTo_ForgetsTheReasonWithoutAnEntry_AndAReorderKeepsIt \
      Move_ThatDoesNotGoBack_IgnoresAReturnReason &&
    tests_named Kanabol.Application.Tests/Features/Tasks/TaskEstimateCommandHandlerTests.cs \
      Move_WithoutAccess_SaysThatBeforeTheEstimate &&
    tests_named Kanabol.Application.Tests/Features/Tasks/WorkedTimeHandlerTests.cs \
      Move_BackToBacklogFromInProgress_StopsTheCounterAndKeepsTheEstimate_AndTheNextEntryGoesOn \
      ATaskBackInBacklog_KeepsItsReasonOnTheBoard_ArchivedAndRestored &&
    tests_named Kanabol.Api.Tests/Tasks/TaskMoveEndpointTests.cs \
      Patch_FromInProgressBackToBacklog_Returns400OnReturnReasonWithoutOne_And200WithIt
}

domain_tests_pass() {
  tests_pass Kanabol.Domain.Tests 'FullyQualifiedName~.TaskReturnTests.|FullyQualifiedName~.TaskPauseTests.' 25
}

handler_tests_pass() {
  tests_pass Kanabol.Application.Tests \
    'FullyQualifiedName~.MoveTaskCommandHandlerTests.|FullyQualifiedName~.WorkedTimeHandlerTests.|FullyQualifiedName~.TaskEstimateCommandHandlerTests.' 78
}

endpoint_tests_pass() {
  tests_pass Kanabol.Api.Tests 'FullyQualifiedName~.TaskMoveEndpointTests.' 4
}

# ---- A database of this run, on the local PostgreSQL, and the real API, in Production, on it.

# Run a statement and print its rows, with columns separated by |. Built once, on first use.
sql() { # sql <connection> <statement>
  sql_dll="$scratch/sql/bin/Debug/net10.0/sql.dll"
  if [ ! -f "$sql_dll" ]; then
    mkdir -p "$scratch/sql"
    cat >"$scratch/sql/sql.csproj" <<'XML'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Npgsql" Version="10.0.*" />
  </ItemGroup>
</Project>
XML
    cat >"$scratch/sql/Program.cs" <<'CS'
// The reasons have ă and ț, which the console would turn into a and t.
Console.OutputEncoding = System.Text.Encoding.UTF8;
await using var connection = new Npgsql.NpgsqlConnection(args[0]);
await connection.OpenAsync();
await using var command = new Npgsql.NpgsqlCommand(args[1], connection);
await using var reader = await command.ExecuteReaderAsync();
while (await reader.ReadAsync())
{
    var values = Enumerable.Range(0, reader.FieldCount).Select(i => reader.GetValue(i)?.ToString());
    Console.WriteLine(string.Join('|', values));
}
CS
    dotnet build "$scratch/sql/sql.csproj" --nologo -v q >"$scratch/sql/build.log" 2>&1 || {
      cat "$scratch/sql/build.log" >&2
      return 1
    }
  fi
  dotnet "$sql_dll" "$1" "$2"
}

need_database() {
  if [ -z "$admin_connection" ]; then
    base_connection=${KANABOL_CHECK_DB:-$(dotnet user-secrets list --id kanabol-api 2>/dev/null |
      tr -d '\r' | sed -n 's/^ConnectionStrings:Default = //p')}
    if [ -z "$base_connection" ]; then
      echo "No database: set KANABOL_CHECK_DB or the API's ConnectionStrings:Default user secret."
      return 1
    fi
    admin_connection=$(printf '%s' "$base_connection" | sed 's/Database=[^;]*/Database=postgres/')
  fi
  [ -n "$database_made" ] && return 0
  sql "$admin_connection" "CREATE DATABASE $check_db" || return 1
  database_made=yes
}

connection_to_check_db() {
  printf '%s' "$base_connection" | sed "s/Database=[^;]*/Database=$check_db/"
}

in_db() { # in_db <statement>: its rows, as sql prints them
  sql "$(connection_to_check_db)" "$1" | tr -d '\r'
}

drop_database() {
  [ -n "$database_made" ] || return 0
  sql "$admin_connection" "DROP DATABASE IF EXISTS $check_db WITH (FORCE)" >/dev/null 2>&1
}

api_builds() {
  stop_api
  dotnet build "$api_dir/Kanabol.Api.csproj" --nologo -v q >"$scratch/api-build.log" 2>&1 || {
    tail -n 20 "$scratch/api-build.log"
    return 1
  }
}

ef() { # ef <arguments...>: runs dotnet ef from backend/, against the built projects
  stop_api
  (cd backend && dotnet ef "$@" -p src/Kanabol.Infrastructure -s src/Kanabol.Api --no-build)
}

# The API in Production on this run's database, which it migrates at start, without the overdue check.
api_is_up() {
  # One that died by itself fails the check that finds it, with its log; the next check starts another.
  if [ -n "$api_pid" ]; then
    kill -0 "$api_pid" 2>/dev/null && return 0
    echo "the API stopped by itself:"
    tail -n 30 "$api_log"
    api_pid=
    return 1
  fi
  need_database || return 1
  [ -f "$api_dir/bin/Debug/net10.0/Kanabol.Api.dll" ] || api_builds || return 1
  (
    cd "$api_dir" || exit 1
    # Seq's address leads nowhere, so a developer's own Seq gets nothing of these checks.
    exec env ASPNETCORE_ENVIRONMENT=Production \
      ConnectionStrings__Default="$(connection_to_check_db)" \
      Jwt__Secret="$jwt_secret" \
      Storage__Root="$scratch/attachments" \
      Admin__InitialPassword="$initial_password" \
      Alerts__OverdueCheckEnabled=false \
      Serilog__WriteTo__1__Args__serverUrl=http://127.0.0.1:9 \
      dotnet bin/Debug/net10.0/Kanabol.Api.dll --urls "$API_URL"
  ) >"$api_log" 2>&1 &
  api_pid=$!
  attempts=0
  until curl -s -o /dev/null "$API_URL/health"; do
    attempts=$((attempts + 1))
    if [ "$attempts" -gt 120 ] || ! kill -0 "$api_pid" 2>/dev/null; then
      api_pid=
      tail -n 30 "$api_log"
      return 1
    fi
    sleep 0.5
  done
}

stop_api() {
  [ -n "$api_pid" ] || return 0
  kill "$api_pid" 2>/dev/null
  wait "$api_pid" 2>/dev/null
  api_pid=
}

send() { # send <method> <path> [curl arguments...]: leaves the answer in the scratch folder, prints the status
  method=$1
  path=$2
  shift 2
  rm -f "$scratch/body"
  curl -sS --max-time 30 -o "$scratch/body" -w '%{http_code}' -X "$method" "$@" "$API_URL$path"
}

# Bodies go from a file: curl reads its arguments in the ANSI code page, which turns ă into a.
as() { # as <token> <method> <path> [JSON body]
  if [ $# -ge 4 ]; then
    printf '%s' "$4" >"$scratch/request.json"
    send "$2" "$3" -H "Authorization: Bearer $1" -H 'Content-Type: application/json' --data-binary "@$(native "$scratch/request.json")"
  else
    send "$2" "$3" -H "Authorization: Bearer $1"
  fi
}

body_field() { # body_field <name>: the value of the first text field with that name in the last answer
  sed -n "s/^[^\"]*\"$1\":\"\([^\"]*\)\".*/\1/p; t; s/.*\"$1\":\"\([^\"]*\)\".*/\1/p" "$scratch/body" | head -n 1
}

json() { # json <JavaScript expression on b, the last answer, in ASCII> [argument]: prints its value; the argument is process.argv[3]
  node -e "const b = JSON.parse(require('fs').readFileSync(process.argv[1], 'utf8')); console.log(eval(process.argv[2]))" \
    "$(native "$scratch/body")" "$@" | tr -d '\r'
}

status_is() { # status_is <expected status> <actual status>: shows the answer when it differs
  is "$1" "$2" || {
    head -c 600 "$scratch/body" 2>/dev/null
    echo
    return 1
  }
}

code_is() { # code_is <status> <code> <actual status>: the status and the ProblemDetails code
  status_is "$1" "$3" || return 1
  is "$2" "$(body_field code)"
}

the_admin_signs_in() {
  api_is_up || return 1
  [ -n "$admin_token" ] && return 0
  status_is 200 "$(send POST /api/auth/login -H 'Content-Type: application/json' -H 'X-Forwarded-For: 10.79.0.1' \
    -d "{\"email\":\"$admin_email\",\"password\":\"$initial_password\"}")" || return 1
  status_is 200 "$(send POST /api/auth/change-password -H "Authorization: Bearer $(body_field accessToken)" \
    -H 'Content-Type: application/json' -d "{\"currentPassword\":\"$initial_password\",\"newPassword\":\"$admin_password\"}")" || return 1
  admin_token=$(body_field accessToken)
  [ -n "$admin_token" ]
}

bucharest_now() {
  node -e "const p = Object.fromEntries(new Intl.DateTimeFormat('en-GB', { timeZone: 'Europe/Bucharest', weekday: 'short', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' }).formatToParts(new Date()).map((x) => [x.type, x.value])); console.log(['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'].indexOf(p.weekday) + 1, Number(p.hour) * 60 + Number(p.minute))"
}

# Every hour of every day in the schedule, past midnight first when it's close, so the seconds of the next
# checks stay inside 00:00-23:59 and count.
every_hour_is_worked() {
  the_admin_signs_in || return 1
  set -- $(bucharest_now)
  [ "$2" -ge 1437 ] && sleep $(((1440 - $2) * 60 + 5))
  status_is 200 "$(as "$admin_token" PUT /api/settings/work-schedule '{"days":[1,2,3,4,5,6,7],"start":"00:00","end":"23:59"}')"
}

# ---- Task 1: the API.

# RET, the admin's: Backlog, Analiză (the project's own, right after it), În lucru, În pauză, Review, Gata.
a_board_to_return_on() {
  the_admin_signs_in || return 1
  [ -n "${ret:-}" ] && return 0
  status_is 201 "$(as "$admin_token" POST /api/projects '{"name":"Întoarceri","key":"RET"}')" || return 1
  ret_id=$(body_field id)
  status_is 201 "$(as "$admin_token" POST "/api/projects/$ret_id/board-columns" '{"name":"Analiză"}')" || return 1
  ret_analysis=$(body_field id)
  status_is 200 "$(as "$admin_token" PATCH "/api/projects/$ret_id/board-columns/$ret_analysis/position" '{"position":1}')" || return 1
  status_is 201 "$(as "$admin_token" POST "/api/projects/$ret_id/board-columns" '{"name":"Review"}')" || return 1
  ret_review=$(body_field id)
  for kind in Backlog InProgress Paused Done; do
    eval "ret_$kind=\$(in_db \"SELECT id FROM board_columns WHERE project_id = '\$ret_id' AND kind = '\$kind'\")"
  done
  status_is 200 "$(as "$admin_token" GET "/api/projects/$ret_id/board-columns")" || return 1
  is 'Backlog:Backlog,Analiză:Custom,În lucru:InProgress,În pauză:Paused,Review:Custom,Gata:Done' \
    "$(json "b.map(c => c.name + ':' + c.kind).join(',')")" || return 1
  admin_id=$(in_db "SELECT id FROM users WHERE email = '$admin_email'")
  ret=yes
}

new_task() { # new_task <title>: a task of RET in Backlog, 60 minutes estimated; its id in task
  status_is 201 "$(as "$admin_token" POST "/api/projects/$ret_id/tasks" "{\"title\":\"$1\",\"priority\":\"Low\",\"estimatedMinutes\":60}")" || return 1
  task=$(body_field id)
}

move() { # move <task id> <column id> [JSON fields to add]: the status of PATCH …/position, as the admin
  as "$admin_token" PATCH "/api/tasks/$1/position" "{\"columnId\":\"$2\"${3:+,$3}}"
}

started_in() { # started_in <title> <column id>: a new task, through În lucru, in that column; its id in task
  new_task "$1" || return 1
  status_is 200 "$(move "$task" "$ret_InProgress")" || return 1
  [ "$2" = "$ret_InProgress" ] && return 0
  status_is 200 "$(move "$task" "$2" '"pauseReason":"Aștept avizul"')"
}

where_and_entries() { # where_and_entries <task id>: its column, its return reason or -, and its history's fields
  in_db "SELECT t.column_id || '|' || coalesce(t.return_reason, '-') || '|' || coalesce((SELECT string_agg(h.field, ',' ORDER BY h.changed_at, h.field) FROM task_history_entries h WHERE h.task_id = t.id), '') FROM task_items t WHERE t.id = '$1'"
}

# A reason the API refuses, from each column at or after În lucru, to Backlog and to Analiză: 400 on
# returnReason, the task where it was, no history.
no_return_without_a_reason() {
  a_board_to_return_on || return 1
  long=$(node -e "console.log('a'.repeat(501))")
  for from in "$ret_InProgress" "$ret_Paused" "$ret_review" "$ret_Done"; do
    started_in 'Fără motiv' "$from" || return 1
    before=$(where_and_entries "$task")
    for back in "$ret_Backlog" "$ret_analysis"; do
      for wrong in '' '"returnReason":""' '"returnReason":"   "' "\"returnReason\":\"$long\"" '"returnReason":"pe două\nrânduri"'; do
        status_is 400 "$(move "$task" "$back" "$wrong")" || {
          echo "with {$wrong}"
          return 1
        }
        is true "$(json "'returnReason' in b.errors")" || return 1
      done
    done
    is "$before" "$(where_and_entries "$task")" || return 1
    case "$before" in *ReturnReason*)
      echo "a ReturnReason entry before any return"
      return 1
      ;;
    esac
  done
}

# From În lucru, after two seconds there, back to Backlog with the reason and spaces around it.
a_return_keeps_its_reason() {
  every_hour_is_worked || return 1
  a_board_to_return_on || return 1
  started_in 'Înapoi din lucru' "$ret_InProgress" || return 1
  returned=$task
  sleep 2
  status_is 200 "$(move "$returned" "$ret_Backlog" "\"returnReason\":\"$sent_reason\"")" || return 1
  is "$reason" "$(json b.returnReason)" || return 1
  is "$ret_Backlog Backlog false 60 null" "$(json "[b.columnId, b.columnName, b.isWorking, b.estimatedMinutes, String(b.pauseReason)].join(' ')")" || return 1
  worked=$(json b.workedSeconds)
  [ "$worked" -ge 2 ] 2>/dev/null || {
    echo "expected at least 2 seconds worked, got $worked"
    return 1
  }
  is "$reason|$worked|f" "$(in_db "SELECT return_reason, worked_seconds, work_started_at IS NOT NULL FROM task_items WHERE id = '$returned'" | sed 's/|False$/|f/; s/|True$/|t/')"
}

# The return writes ReturnReason next to ColumnId, at the same moment, by the admin; the history gives it.
the_history_writes_the_return() {
  [ -n "${returned:-}" ] || a_return_keeps_its_reason || return 1
  is "ColumnId:$ret_InProgress:$ret_Backlog;ReturnReason:-:$reason" "$(in_db "SELECT string_agg(field || ':' || coalesce(old_value, '-') || ':' || new_value, ';' ORDER BY field) FROM task_history_entries WHERE task_id = '$returned' AND changed_at = (SELECT max(changed_at) FROM task_history_entries WHERE task_id = '$returned')")" || return 1
  is "1|$admin_id" "$(in_db "SELECT count(*), min(changed_by_id::text) FROM task_history_entries WHERE task_id = '$returned' AND field = 'ReturnReason'")" || return 1
  status_is 200 "$(as "$admin_token" GET "/api/tasks/$returned/history")" || return 1
  is "1 null $admin_id" "$(json "(e => [b.items.filter((x) => x.field === 'ReturnReason').length, String(e.oldValue), e.changedBy.userId].join(' '))(b.items.find((x) => x.field === 'ReturnReason'))")" || return 1
  is "$reason" "$(json "b.items.find((x) => x.field === 'ReturnReason').newValue")" || return 1
  is true "$(json "(r => b.items.some((x) => x.field === 'ColumnId' && x.changedAt === r.changedAt))(b.items.find((x) => x.field === 'ReturnReason'))")"
}

# GET /api/tasks/{id} and the board's card say the same.
the_task_and_the_board_tell_it() {
  [ -n "${returned:-}" ] || a_return_keeps_its_reason || return 1
  status_is 200 "$(as "$admin_token" GET "/api/tasks/$returned")" || return 1
  is "$reason" "$(json b.returnReason)" || return 1
  status_is 200 "$(as "$admin_token" GET "/api/projects/$ret_id/board")" || return 1
  is "$reason" "$(json "b.tasks.find((t) => t.id === process.argv[3]).returnReason" "$returned")" || return 1
  is null "$(json "b.tasks.find((t) => t.id === process.argv[3]).pauseReason" "$returned")"
}

# From În pauză the pause's reason goes, from Gata the task is open again, from Review it goes to Analiză.
every_column_after_in_progress_returns() {
  a_board_to_return_on || return 1
  started_in 'Înapoi din pauză' "$ret_Paused" || return 1
  status_is 200 "$(move "$task" "$ret_Backlog" "\"returnReason\":\"$reason\"")" || return 1
  is "$reason|null" "$(json "b.returnReason + '|' + b.pauseReason")" || return 1
  is '-' "$(in_db "SELECT coalesce(pause_reason, '-') FROM task_items WHERE id = '$task'")" || return 1
  started_in 'Înapoi din Gata' "$ret_Done" || return 1
  is t "$(in_db "SELECT completed_at IS NOT NULL FROM task_items WHERE id = '$task'" | sed 's/^True$/t/')" || return 1
  status_is 200 "$(move "$task" "$ret_analysis" "\"returnReason\":\"$reason\"")" || return 1
  is "$reason|$ret_analysis" "$(json "b.returnReason + '|' + b.columnId")" || return 1
  is f "$(in_db "SELECT completed_at IS NOT NULL FROM task_items WHERE id = '$task'" | sed 's/^False$/f/')" || return 1
  started_in 'Înapoi din Review' "$ret_review" || return 1
  status_is 200 "$(move "$task" "$ret_analysis" "\"returnReason\":\"$reason\"")" || return 1
  is "$reason" "$(json b.returnReason)"
}

# A reorder in the column it went back to keeps the reason, a reason sent with it changing nothing.
a_reorder_keeps_it() {
  [ -n "${returned:-}" ] || a_return_keeps_its_reason || return 1
  new_task 'Vecin în Backlog' || return 1
  before=$(in_db "SELECT count(*) FROM task_history_entries WHERE task_id = '$returned'")
  status_is 200 "$(move "$returned" "$ret_Backlog" '"position":0')" || return 1
  is "$reason 0" "$(json "b.returnReason + ' ' + b.position")" || return 1
  status_is 200 "$(move "$returned" "$ret_Backlog" '"position":1,"returnReason":"Alt motiv"')" || return 1
  is "$reason 1" "$(json "b.returnReason + ' ' + b.position")" || return 1
  is "$before" "$(in_db "SELECT count(*) FROM task_history_entries WHERE task_id = '$returned'")"
}

# Archived, Arhivate has the reason; the restore brings it back, on the board too.
the_archive_and_the_restore_keep_it() {
  [ -n "${returned:-}" ] || a_return_keeps_its_reason || return 1
  status_is 204 "$(as "$admin_token" DELETE "/api/tasks/$returned")" || return 1
  status_is 200 "$(as "$admin_token" GET "/api/projects/$ret_id/board/archived")" || return 1
  is "$reason" "$(json "b.items.find((c) => c.id === process.argv[3]).returnReason" "$returned")" || return 1
  is "$reason" "$(in_db "SELECT return_reason FROM task_items WHERE id = '$returned'")" || return 1
  status_is 200 "$(as "$admin_token" POST "/api/tasks/$returned/restore")" || return 1
  is "$reason|$ret_Backlog" "$(json "b.returnReason + '|' + b.columnId")" || return 1
  status_is 200 "$(as "$admin_token" GET "/api/projects/$ret_id/board")" || return 1
  is "$reason" "$(json "b.tasks.find((t) => t.id === process.argv[3]).returnReason" "$returned")"
}

# Leaving the column forgets the reason without an entry: to Analiză, a reason sent with it ignored (Backlog
# is before În lucru, so that's no return), then into În lucru.
moving_on_forgets_it() {
  [ -n "${returned:-}" ] || a_return_keeps_its_reason || return 1
  status_is 200 "$(move "$returned" "$ret_analysis" '"returnReason":"Alt motiv"')" || return 1
  is "null $ret_analysis" "$(json "b.returnReason + ' ' + b.columnId")" || return 1
  is "-|1" "$(in_db "SELECT coalesce(return_reason, '-') || '|' || (SELECT count(*) FROM task_history_entries WHERE task_id = '$returned' AND field = 'ReturnReason') FROM task_items WHERE id = '$returned'")" || return 1
  status_is 200 "$(move "$returned" "$ret_Backlog" "\"returnReason\":\"$reason\"")" || return 1
  is null "$(json b.returnReason)" || return 1
  started_in 'Înapoi, apoi iar în lucru' "$ret_InProgress" || return 1
  status_is 200 "$(move "$task" "$ret_Backlog" "\"returnReason\":\"$reason\"")" || return 1
  status_is 200 "$(move "$task" "$ret_InProgress")" || return 1
  is null "$(json b.returnReason)" || return 1
  is '-|1' "$(in_db "SELECT coalesce(return_reason, '-') || '|' || (SELECT count(*) FROM task_history_entries WHERE task_id = '$task' AND field = 'ReturnReason') FROM task_items WHERE id = '$task'")"
}

# A reason sent on a move that isn't a return is ignored, with no entry.
a_reason_on_another_move_is_ignored() {
  a_board_to_return_on || return 1
  new_task 'Fără întoarcere' || return 1
  for column in "$ret_analysis" "$ret_InProgress" "$ret_review" "$ret_Done" "$ret_review" "$ret_Done" "$ret_InProgress"; do
    status_is 200 "$(move "$task" "$column" "\"returnReason\":\"$reason\"")" || return 1
    is "$column null" "$(json "b.columnId + ' ' + b.returnReason")" || return 1
  done
  is '-|0' "$(in_db "SELECT coalesce(return_reason, '-') || '|' || (SELECT count(*) FROM task_history_entries WHERE task_id = '$task' AND field = 'ReturnReason') FROM task_items WHERE id = '$task'")"
}

# Someone who only sees the project is told so before the reason: 403, nothing moved.
access_comes_before_the_reason() {
  a_board_to_return_on || return 1
  started_in 'Văzut de alții' "$ret_InProgress" || return 1
  status_is 201 "$(as "$admin_token" POST /api/roles '{"name":"Rol Vede Tot","permissions":["projects.view_all"]}')" || return 1
  role=$(body_field id)
  status_is 201 "$(as "$admin_token" POST /api/users "{\"email\":\"vede@example.com\",\"displayName\":\"Vede Tot\",\"roleId\":\"$role\",\"initialPassword\":\"$admin_password\"}")" || return 1
  status_is 200 "$(send POST /api/auth/login -H 'Content-Type: application/json' -H 'X-Forwarded-For: 10.79.0.2' \
    -d "{\"email\":\"vede@example.com\",\"password\":\"$admin_password\"}")" || return 1
  status_is 200 "$(send POST /api/auth/change-password -H "Authorization: Bearer $(body_field accessToken)" \
    -H 'Content-Type: application/json' -d "{\"currentPassword\":\"$admin_password\",\"newPassword\":\"parola celui care vede tot\"}")" || return 1
  viewer_token=$(body_field accessToken)
  code_is 403 Project.MemberRequired "$(as "$viewer_token" PATCH "/api/tasks/$task/position" "{\"columnId\":\"$ret_Backlog\"}")" || return 1
  is "$ret_InProgress" "$(in_db "SELECT column_id FROM task_items WHERE id = '$task'")"
}

# task_items.return_reason: a varchar(500) that may be null, null on every task not sent back now.
the_column_is_as_the_spec_says() {
  a_board_to_return_on || return 1
  is 'character varying|500|YES' "$(in_db "SELECT data_type, character_maximum_length, is_nullable FROM information_schema.columns WHERE table_name = 'task_items' AND column_name = 'return_reason'")" || return 1
  # Sent back and still where they went: from În pauză, from Gata and from Review; the others moved on since.
  is 0 "$(in_db "SELECT count(*) FROM task_items t WHERE t.return_reason IS NOT NULL AND NOT EXISTS (SELECT 1 FROM task_history_entries h WHERE h.task_id = t.id AND h.field = 'ReturnReason')")" || return 1
  is 3 "$(in_db "SELECT count(*) FROM task_items WHERE return_reason IS NOT NULL")"
}

# Neither its error nor its code: a comment may still say what was before group 32.
cannot_move_back_is_gone() {
  lacks --include=*.cs --include=*.ts --include=*.html -e 'Error CannotMoveBack|TaskErrors\.CannotMoveBack' \
    -e "[\"']Task\.CannotMoveBack[\"']" backend/src backend/tests frontend/src &&
    in_file 'public static readonly Error ReturnReasonRequired' backend/src/Kanabol.Application/Features/Tasks/TaskErrors.cs
}

# Down to the migration before, the column gone and the tasks kept; up again, the column back, empty.
the_migration_goes_down_and_up() {
  need_database || return 1
  tasks=$(in_db "SELECT count(*) FROM task_items")
  ef database update "$before_return" --connection "$(connection_to_check_db)" >"$scratch/down.log" 2>&1 || {
    tail -n 15 "$scratch/down.log"
    return 1
  }
  is 0 "$(in_db "SELECT count(*) FROM information_schema.columns WHERE table_name = 'task_items' AND column_name = 'return_reason'")" || return 1
  is "$tasks" "$(in_db "SELECT count(*) FROM task_items")" || return 1
  ef database update --connection "$(connection_to_check_db)" >"$scratch/up.log" 2>&1 || {
    tail -n 15 "$scratch/up.log"
    return 1
  }
  is "1|0" "$(in_db "SELECT count(*), (SELECT count(*) FROM task_items WHERE return_reason IS NOT NULL) FROM information_schema.columns WHERE table_name = 'task_items' AND column_name = 'return_reason'")"
}

task_1() {
  echo "32.1 The return on the API"
  check "Docker is running" docker_is_running
  check "the tests of the return are there, by name" return_tests_are_named
  check "the domain's tests pass: the return and the pause" domain_tests_pass
  check "the handlers' tests pass: the move, the worked time and the estimate" handler_tests_pass
  check "the move's endpoint tests pass" endpoint_tests_pass
  check "the API builds from this code" api_builds
  check "the real API in Production makes RET: Backlog, Analiză, În lucru, În pauză, Review, Gata" a_board_to_return_on
  check "from În lucru or after, back before it without a good reason: 400 on returnReason, nothing moved, no history" \
    no_return_without_a_reason
  check "back to Backlog with a reason: trimmed, the estimate and the worked time kept, the counter stopped" \
    a_return_keeps_its_reason
  check "the history writes ReturnReason next to ColumnId, at its moment, by the admin" the_history_writes_the_return
  check "the task and the board's card give the reason" the_task_and_the_board_tell_it
  check "from În pauză the pause's reason goes, from Gata the task opens, from Review it goes to Analiză" \
    every_column_after_in_progress_returns
  check "a reorder keeps the reason, a reason sent with it changing nothing" a_reorder_keeps_it
  check "Arhivate has the reason, and the restore brings it back" the_archive_and_the_restore_keep_it
  check "leaving the column forgets it without an entry, to Analiză too" moving_on_forgets_it
  check "a reason sent on a move that isn't a return is ignored, with no entry" a_reason_on_another_move_is_ignored
  check "someone who only sees the project gets 403 Project.MemberRequired before the reason" access_comes_before_the_reason
  check "task_items.return_reason is a varchar(500), null on every task not sent back" the_column_is_as_the_spec_says
  check "Task.CannotMoveBack is gone from the code" cannot_move_back_is_gone
  check "the migration AddTaskReturnReason goes down and up again" the_migration_goes_down_and_up
}

# ---- Task 2: the pages.

specs_pass() { # specs_pass <spec file or glob, from frontend/> <minimum passed>
  log="$scratch/specs-$(printf '%s' "$1" | tr '/*{},' '______').log"
  (cd "$web" && npx ng test --no-watch --include "$1") >"$log" 2>&1 || {
    plain "$log" | grep -E '×|FAIL|Error' | head -n 25
    return 1
  }
  passed=$(plain "$log" | sed -n 's/^ *Tests *\([0-9]*\) passed.*/\1/p' | tail -n 1)
  [ "${passed:-0}" -ge "$2" ] || {
    echo "only ${passed:-0} specs passed, expected at least $2"
    return 1
  }
}

specs_named() { # specs_named <spec file> <name...>: each is an it() of the file
  file=$1
  shift
  for name in "$@"; do
    in_file "it('$name'" "$file" || return 1
  done
}

the_specs_name_the_rules() {
  specs_named "$board/board-page.spec.ts" \
    'lets a started card into every column while it is dragged' \
    'moves a started card between the columns from În lucru on, and an unstarted one before it' \
    'takes a started card past În lucru to the left from the keyboard' \
    'asks why a started card goes back to Backlog, sends it with the move and shows it on the card' \
    'puts the card back and asks the API nothing when the return is turned down' \
    'keeps the reason of a card that went back while it is reordered, and forgets it when it moves on, asking nothing' \
    'shows neither a pause nor a return reason on its cards' &&
    specs_named "$board/board-store.spec.ts" \
      'puts a card that went back down with its return reason when the person gives up its move' \
      'shows the return reason the answer gave, and sends it with the move' \
      'reads the board again for a card someone else sent back before În lucru' &&
    specs_named "$board/board-moves.spec.ts" \
      'forgets the return reason of a card leaving its column, and keeps it in a reorder' &&
    in_file "describe('goesBack'" "$board/board-moves.spec.ts" &&
    specs_named "$shared/move-questions.spec.ts" \
      'asks why, naming the column, with the characters counted, the help, Renunță and Întoarce' \
      'refuses an empty reason, said under the field' &&
    specs_named "$tasks_web/task-panel.spec.ts" \
      'leaves every column on for a started task, and asks why it goes back before În lucru' \
      'puts the select back, asking the API nothing, when the return is turned down' &&
    specs_named "$tasks_web/task-timeline.spec.ts" \
      'writes a return before În lucru with its reason, next to the change of Stare'
}

# ReturnSheet, the card, the panel and the history, in the words Florin confirmed on 2026-12-06 for
# docs/UI_UX_SPEC.md §7.4 and §7.5.
the_texts_are_as_confirmed() {
  in_file 'De ce întorci «{{ data.key }}» în «{{ data.column }}»?' "$shared/ui/return-sheet.ts" &&
    in_file 'Timpul lucrat și estimarea rămân.' "$shared/ui/return-sheet.ts" &&
    in_file 'Scrie motivul întoarcerii.' "$shared/ui/return-sheet.ts" &&
    in_file 'i18n>Întoarce</button>' "$shared/ui/return-sheet.ts" &&
    in_file 'export const RETURN_REASON_MAX = 500;' "$shared/ui/return-sheet.ts" &&
    in_file 'async returnReason(key: string, column: string): Promise<string | null> {' "$shared/move-questions.ts" &&
    [ "$(grep -c 'width: SHEET_WIDTH.confirm,' "$shared/move-questions.ts")" -ge 3 ] &&
    in_file 'const reason = await this.questions.returnReason(task.key, column.name);' "$board/board-page.ts" &&
    in_file '@if (archivedAt() === null && task().returnReason; as reason) {' "$board/task-card.ts" &&
    in_file 'undo</span>' "$board/task-card.ts" &&
    in_file '.reason.returned .material-symbols-outlined {' "$board/task-card.ts" &&
    sed -n '/\.reason\.returned \.material-symbols-outlined {/,/}/p' "$board/task-card.ts" | grep -qF 'color: var(--kb-text-500);' &&
    in_file 'Motivul întoarcerii: ${task.returnReason}:reason:' "$board/board-column.ts" &&
    in_file 'Motivul întoarcerii</dt>' "$tasks_web/task-panel.html" &&
    in_file 'const reason = await this.questions.returnReason(task.key, column.name);' "$tasks_web/task-panel.ts" &&
    in_file 'a întors task-ul: «{{ line.change }}»' "$tasks_web/task-timeline.ts"
}

# Until group 32: the columns' drop predicate, the snackbar, ← stopping at În lucru, the panel's columns off.
the_old_refusal_is_gone() {
  lacks 'cdkDropListEnterPredicate' "$board/board-column.ts" &&
    lacks 'CannotMoveBack|nu se mai întoarce' "$app" &&
    lacks '\[disabled\]="goesBack' "$tasks_web/task-panel.html"
}

# docs/SPEC.md §6.1: a feature imports no other feature, so the panel has a goesBack of its own.
the_tasks_do_not_import_the_board() {
  lacks "from '\.\./board/" "$tasks_web" --include=*.ts &&
    lacks "from '\.\./tasks/" "$board" --include=*.ts
}

# The row's icon, undo in text-500, at 3:1 and its text, text-600, at 4.5:1 on the card, surface-0, light and dark.
the_row_reads_on_the_card() {
  node - "$web/src/styles/_tokens.scss" <<'JS'
const fs = require('fs');
const text = fs.readFileSync(process.argv[2], 'utf8');
const dark = text.indexOf('@mixin dark');
const themes = { light: text.slice(0, dark), dark: text.slice(dark) };
const token = (css, name) => {
  const found = css.match(new RegExp(`--kb-${name}:\\s*(#[0-9a-fA-F]{6})`));
  if (!found) throw new Error(`no --kb-${name}`);
  return found[1];
};
const rgb = (hex) => [1, 3, 5].map((i) => parseInt(hex.slice(i, i + 2), 16) / 255);
const lum = (c) => {
  const [r, g, b] = c.map((v) => (v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4));
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
};
const ratio = (a, b) => {
  const [x, y] = [lum(a), lum(b)].sort((p, q) => q - p);
  return (x + 0.05) / (y + 0.05);
};
let failed = false;
for (const [theme, css] of Object.entries(themes)) {
  const card = rgb(token(css, 'surface-0'));
  for (const [what, name, least] of [['the icon', 'text-500', 3], ['the text', 'text-600', 4.5]]) {
    const value = ratio(rgb(token(css, name)), card);
    console.log(`${theme}: ${what}, --kb-${name}, ${value.toFixed(2)}:1`);
    if (value < least) failed = true;
  }
}
process.exit(failed ? 1 : 0);
JS
}

frontend_lint_is_clean() {
  (cd "$web" && npx ng lint) >"$scratch/lint.log" 2>&1 || {
    plain "$scratch/lint.log" | tail -n 20
    return 1
  }
}

frontend_formatting_is_clean() {
  (cd "$web" && npx prettier --check .)
}

built() {
  [ -f "$scratch/built" ] && return 0
  (cd "$web" && npx ng build --output-path "$(native "$scratch/dist")") >"$scratch/build.log" 2>&1 || {
    plain "$scratch/build.log" | tail -n 25
    return 1
  }
  touch "$scratch/built"
}

# No warning but the budgets of other screens, and none of a file this group changed.
the_build_warns_of_nothing_of_this_group() {
  built || return 1
  warnings=$(plain "$scratch/build.log" | grep -F 'WARNING' | grep -vF 'exceeded maximum budget')
  # By the files' names: the table of the lazy chunks names board-page and task-panel-route too.
  ours=$(plain "$scratch/build.log" |
    grep -E 'return-sheet\.ts|task-card\.ts|board-column\.ts|board-page\.(ts|html)|task-panel\.(ts|html)|task-timeline\.ts|move-questions\.ts')
  [ -z "$warnings" ] && [ -z "$ours" ] || {
    echo "$warnings$ours"
    return 1
  }
}

task_2() {
  echo "32.2 The board, the sheet, the panel and the history"
  check "shared/ui/return-sheet.ts is tracked" tracked "$shared/ui/return-sheet.ts"
  check "the specs name the rules: the moves, the question, the card, the panel, the history" the_specs_name_the_rules
  check "the board's specs pass" specs_pass 'src/app/features/board/*.spec.ts' 174
  check "the tasks' specs pass" specs_pass 'src/app/features/tasks/*.spec.ts' 157
  check "the questions' and goesBack's specs pass" specs_pass 'src/app/shared/move-questions.spec.ts' 13
  check "the sheet, the card, the panel and the history say what Florin confirmed" the_texts_are_as_confirmed
  check "the drop predicate, the snackbar, the stop at În lucru and Task.CannotMoveBack are gone" the_old_refusal_is_gone
  check "neither the tasks nor the board import the other" the_tasks_do_not_import_the_board
  check "the row's icon reads at 3:1 and its text at 4.5:1 on the card, light and dark" the_row_reads_on_the_card
  check "the lint is clean" frontend_lint_is_clean
  check "the formatting is clean" frontend_formatting_is_clean
  check "the production build passes" built
  check "the build warns of nothing of this group" the_build_warns_of_nothing_of_this_group
  [ -f "$scratch/build.log" ] && printf '        %s\n' "$(plain "$scratch/build.log" | grep -F 'Initial total' | tr -s ' ')"
}

# ---- Task 3: the review and the documents.

the_review_tells_of_the_return() {
  section=$(sed -n '/^## Grupul 32: întoarcerea în Backlog/,/^## /p' docs/ui-review.md)
  [ -n "$section" ] || {
    echo "docs/ui-review.md has no section '## Grupul 32: întoarcerea în Backlog'"
    return 1
  }
  for words in 'axe-core' 'De ce întorci' 'Motivul întoarcerii' 'undo' '`text-500`' 'scripts/demo-data.sh' 'Light' 'Dark'; do
    printf '%s' "$section" | grep -qF -- "$words" || {
      echo "group 32's section of docs/ui-review.md doesn't say: $words"
      return 1
    }
  done
}

# No screen of §7 changed: the demonstration data sends no task back, so the screenshots stay as they were.
the_demo_data_sends_nothing_back() {
  lacks 'returnReason' scripts/demo-data.sh
}

the_spec_has_the_rule() {
  in_file '`ReturnReason?` (cel mult 500 de caractere, din grupul 32' docs/SPEC.md &&
    in_file 'pauza și întoarcerea înaintea lui „În lucru”' docs/SPEC.md &&
    [ "$(grep -c 'check-backlog-return.sh' docs/SPEC.md)" -ge 2 ] || {
    echo "docs/SPEC.md §5.1, §4.4 or §14.7 doesn't have the return and this script"
    return 1
  }
}

check_columns_asks_the_reason() {
  lacks 'code_is 409 Task.CannotMoveBack|cdkDropListEnterPredicate\]="accepts"|Un task început nu se mai întoarce' scripts/check-columns.sh &&
    in_file 'no_task_goes_back_without_a_reason' scripts/check-columns.sh
}

this_script_has_a_shard() {
  sed -n "/^full_shards='/,/^'\$/p" scripts/ci-plan.sh | grep -qE '(=| )check-backlog-return( |$)'
}

the_notes_tell_of_the_return() {
  in_file 'scripts/check-backlog-return.sh' .claude/rules/backend-checks.md &&
    in_file 'scripts/check-backlog-return.sh' .claude/rules/frontend-checks.md &&
    in_file '`ReturnSheet`' .claude/rules/frontend-board.md &&
    in_file 'Motivul întoarcerii' .claude/rules/frontend-tasks.md &&
    in_file 'returnReason' .claude/rules/backend-tasks.md
}

task_3() {
  echo "32.3 The review and the documents"
  check "docs/ui-review.md tells of axe-core on the sheet, the card and the panel, for group 32" the_review_tells_of_the_return
  check "scripts/demo-data.sh sends nothing back, so no screenshot changes" the_demo_data_sends_nothing_back
  check "docs/SPEC.md has ReturnReason, the return among the rules in the code, and this script" the_spec_has_the_rule
  check "check-columns.sh asks the reason where it asked for 409" check_columns_asks_the_reason
  check "scripts/check-backlog-return.sh is tracked and executable" tracked_and_executable scripts/check-backlog-return.sh
  check "this script is in a shard of scripts/ci-plan.sh" this_script_has_a_shard
  check "the notes name this script, and tell of the return" the_notes_tell_of_the_return
}

tasks=${*:-1 2 3}
for task in $tasks; do
  case "$task" in
    1) task_1 ;;
    2) task_2 ;;
    3) task_3 ;;
    *)
      echo "No task $task: there are 1 to 3."
      failures=$((failures + 1))
      ;;
  esac
done

if [ "$failures" -gt 0 ]; then
  echo "$failures check(s) failed."
  exit 1
fi
echo "All checks passed."
