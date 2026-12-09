#!/bin/sh
# Acceptance checks for a task's difficulty and duration in the chat (group 34 in the project's Tasks.md;
# docs/SPEC.md §27, §14.7). The tests hold the rules, so these checks run them, and add what they can't see: the real
# API process on a real PostgreSQL with pgvector, its Azure client sent to a stand-in for Azure and its Claude API
# client to a stand-in for the chat model, both in Node, and the figures the tool gives against SQL's own
# percentile_cont on the same tasks.
#
# Usage: scripts/check-chat-estimate.sh [task-number...]    (no arguments: every task)
# Exits non-zero if any check fails. What each task does, and needs:
#   1  the tests: the estimate tool's, on PostgreSQL, the percentiles, the durations in words, the instructions'
#      rules, the tool loop with the duration as a figure, and the endpoint saving it with the question. Docker.
#   2  the duration, end to end: the real API in Production with the vectorization and the chat on, its clients sent
#      to the stand-ins, on tasks of ALFA whose finishing goes through the API and whose time worked and estimate are
#      written in the table (the API counts work only as time goes by). The stand-in for the chat model gets
#      estimate_task among the tools, with its rules in the instructions, the duration judged from the description
#      first among them (§27.3), and asks for it by a task's key or by a text, as the model does when a description
#      isn't enough. With 2 finished tasks the history is too small: no time at all, the 2 named without theirs.
#      With the history whole, the similar tasks are the 10 nearest that are finished with time worked, never the task
#      asked, one still open or one finished without time worked; their median, 25th and 75th percentiles, the
#      median of their ratios to the estimate and that ratio on the task's own estimate are what percentile_cont
#      gives on the same tasks, in the tool's words. A task described by a text gets the same, with no duration
#      from an estimate. An archived task is among the similar ones, and asked by its key, only with the request's
#      choice; a key not found or an archived one searches nothing. The answer has the figure, kind duration with
#      the key or the text and how many similar tasks, the tasks it names as sources and the search's tokens, as
#      embedding_calls has them, and its conversation gives all back. The log counts the tool and what it found,
#      and holds no question, no key asked, no text and no API key. Docker, PostgreSQL, Node.
#   3  the documents: docs/SPEC.md §27.9 and §14.7 name this script, which is in a shard of scripts/ci-plan.sh, and
#      §24.4 the duration under "Cum a căutat"; the backend's and the frontend's notes name it and the tool;
#      scripts/check-chat.sh expects the five tools, and the probe of the real chat model offers this one. Only the
#      files.
#   4  the page (docs/UI_UX_SPEC.md §7.10): the specs, named after the rules (the duration's line by the key or the
#      text, cut at 80 characters, with how many similar tasks and "prea puține" under 3, under "Cifre", and the
#      sentence of a new conversation) and passing; the texts of §7.10 of group 34; no text of the page's own for
#      the difficulty or the duration, which are only in the answer's text; lint, formatting and the production
#      build warning of no style of the chat. Only the packages that scripts/setup.sh installs.
#   5  the review: docs/ui-review.md telling of axe-core on the answer with "Cum a căutat" open and on a new
#      conversation, in both themes, and why no screenshot was taken again: "Cum a căutat" is closed at first, so
#      7.10-chat, a conversation, shows nothing new. Only the files.
#
# PostgreSQL means one with the pgvector extension installed, whose user may create databases, with its connection
# string in KANABOL_CHECK_DB or else in the API's user secrets (ConnectionStrings:Default); each run works in its own
# database, kanabol_chat_estimate_check_<pid>, and drops it. Docker runs the tests' own PostgreSQL. The real API
# listens on port 5316, the stand-in for Azure on 5317 and the stand-in for the chat model on 5318. Nothing here
# calls a real model.

set -u
cd "$(git rev-parse --show-toplevel)" || exit 2
# In the full gate, the build, tests and lint scripts/gate-prepare.sh did once (docs/SPEC.md §14.7).
[ -n "${KANABOL_GATE_CACHE:-}" ] && . scripts/gate-reuse.sh

failures=0
scratch=$(mktemp -d)
# The backend's notes: backend/CLAUDE.md and the files its features have in .claude/rules/, read as one.
backend_notes=$scratch/backend-notes.md
cat backend/CLAUDE.md .claude/rules/backend-*.md >"$backend_notes"
web=frontend
chat_web=$web/src/app/features/chat
check_db="kanabol_chat_estimate_check_$$"
api_dir=backend/src/Kanabol.Api
api_port=5316
API_URL="http://127.0.0.1:$api_port"
api_log="$scratch/api.log"
api_pid=
api_environment=
admin_connection=
stand_in_port=5317
stand_in_pid=
stand_in_dir="$scratch/stand-in"
chat_port=5318
chat_pid=

admin_email=admin@kanabol.local
admin_password=only-for-these-checks
new_admin_password='alta parola pentru verificari'
# The keys the API sends the stand-ins, which no log may hold.
probe_key=probe-key-that-no-log-may-hold
chat_key=chat-key-that-no-log-may-hold

# The vectorization and the chat on, each sent to its stand-in, with the prices of scripts/check-chat.sh. The
# worker's interval is an hour, so it runs at start and not again while the checks look.
models_on="Embeddings__Enabled=true Embeddings__Model=probe-model Embeddings__UsdPerMillionTokens=0.02
  Embeddings__Azure__Endpoint=http://127.0.0.1:$stand_in_port Embeddings__Azure__Deployment=probe-deployment
  Embeddings__Azure__ApiKey=$probe_key Embeddings__Interval=01:00:00
  Chat__Enabled=true Chat__Models__0__Id=probe-chat-model Chat__Models__0__Name=Probe Chat__Models__0__Effort=medium
  Chat__Models__0__InputUsdPerMillionTokens=3 Chat__Models__0__OutputUsdPerMillionTokens=15
  Chat__Models__0__CacheWriteUsdPerMillionTokens=3.75 Chat__Models__0__CacheReadUsdPerMillionTokens=0.3
  Chat__MonthlyLimitUsd=50 Chat__MaxToolRounds=2
  Chat__Anthropic__Endpoint=http://127.0.0.1:$chat_port Chat__Anthropic__ApiKey=$chat_key"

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

native() { # native <path>: as Windows programs (node, dotnet) read it
  cygpath -m "$1" 2>/dev/null || echo "$1"
}

plain() { # plain <file>: without the terminal's colors
  sed 's/\x1b\[[0-9;]*m//g' "$1"
}

tracked_and_executable() { # tracked_and_executable <file>
  is 100755 "$(git ls-files -s -- "$1" | cut -c1-6)"
}

in_file() { # in_file <text> <file>
  grep -qF -- "$1" "$2"
}

lacks() { # lacks <fixed text> <file...>: none of them holds it; otherwise shows where
  text=$1
  shift
  ! grep -hF -- "$text" "$@" >"$scratch/held" || {
    echo "holds $text, as in:"
    head -n 2 "$scratch/held" | cut -c1-600
    return 1
  }
}

is() { # is <expected> <actual>
  [ "$1" = "$2" ] || {
    echo "expected '$1', got '$2'"
    return 1
  }
}

file_has() { # file_has <file> <fixed text...>: each text is in the file
  file=$1
  shift
  for text in "$@"; do
    grep -qF -- "$text" "$file" || {
      echo "$file doesn't say: $text"
      return 1
    }
  done
}

docker_is_running() {
  docker_cli=$(command -v docker || echo '/c/Program Files/Docker/Docker/resources/bin/docker.exe')
  "$docker_cli" info --format '{{.ServerVersion}}'
}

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

classes() { # classes <class...>: a filter of those test classes
  filter=
  for class in "$@"; do
    filter="${filter:+$filter|}FullyQualifiedName~.$class."
  done
  printf '%s' "$filter"
}

# ---- A database of this run, and the real API on it.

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
  [ -n "$admin_connection" ] && return 0
  base_connection=${KANABOL_CHECK_DB:-$(dotnet user-secrets list --id kanabol-api 2>/dev/null |
    tr -d '\r' | sed -n 's/^ConnectionStrings:Default = //p')}
  if [ -z "$base_connection" ]; then
    echo "No database: set KANABOL_CHECK_DB or the API's ConnectionStrings:Default user secret."
    return 1
  fi
  admin_connection=$(printf '%s' "$base_connection" | sed 's/Database=[^;]*/Database=postgres/')
  sql "$admin_connection" "CREATE DATABASE $check_db"
}

connection_to() { # connection_to <database>
  printf '%s' "$base_connection" | sed "s/Database=[^;]*/Database=$1/"
}

in_db() { # in_db <statement>: its rows, as sql prints them
  sql "$(connection_to "$check_db")" "$1" | tr -d '\r'
}

# Starts the API on this run's database, with any other settings given as NAME=value, its output in the log given,
# and leaves its process id in started_pid. It doesn't wait.
launch_api() { # launch_api <log> <environment> [NAME=value...]
  log=$1
  environment=$2
  shift 2
  (
    cd "$api_dir" || exit 1
    # Seq's address leads nowhere, so a developer's own Seq gets nothing of these checks.
    exec env ASPNETCORE_ENVIRONMENT="$environment" \
      ConnectionStrings__Default="$(connection_to "$check_db")" \
      Jwt__Secret=only-for-these-checks-and-long-enough-to-pass \
      Storage__Root="$scratch/attachments" \
      Admin__InitialPassword=$admin_password \
      Alerts__OverdueCheckEnabled=false \
      Serilog__WriteTo__1__Args__serverUrl=http://127.0.0.1:9 \
      "$@" dotnet bin/Debug/net10.0/Kanabol.Api.dll --urls "$API_URL"
  ) >"$log" 2>&1 &
  started_pid=$!
}

# The API with the settings given as NAME=value. Other settings than the running one's start it again.
start_api() { # start_api [NAME=value...]
  wanted="$*"
  [ -n "$api_pid" ] && [ "$api_environment" = "$wanted" ] && return 0
  stop_api
  need_database || return 1
  dotnet build "$api_dir/Kanabol.Api.csproj" --nologo -v q || return 1
  launch_api "$api_log" Production "$@"
  api_pid=$started_pid
  api_environment=$wanted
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
  [ -n "${api_pid:-}" ] || return 0
  kill "$api_pid" 2>/dev/null
  wait "$api_pid" 2>/dev/null
  api_pid=
  # The next start writes its log over this one, which the checks of the log still read.
  cat "$api_log" >>"$scratch/api-earlier.log" 2>/dev/null
}

cleanup() {
  stop_api
  [ -z "$stand_in_pid" ] || kill "$stand_in_pid" 2>/dev/null
  [ -z "$chat_pid" ] || kill "$chat_pid" 2>/dev/null
  if [ -n "$admin_connection" ]; then
    sql "$admin_connection" "DROP DATABASE IF EXISTS $check_db WITH (FORCE)" >/dev/null
  fi
  rm -rf "$scratch"
}
trap cleanup EXIT
trap 'exit 130' INT TERM

# ---- Requests to the real API.

# An address no other request of this run has used, so the limit per address stays out of the way.
# The count is in a file, because every caller runs in a subshell, where a new value would be lost.
unused_address() {
  printf x >>"$scratch/used-addresses"
  used=$(wc -c <"$scratch/used-addresses")
  printf '10.88.%s.%s' "$((used / 256))" "$((used % 256))"
}

send() { # send <method> <path> [curl arguments...]: leaves the answer in the scratch folder, prints the status
  method=$1
  path=$2
  shift 2
  rm -f "$scratch/body"
  curl -sS --max-time 60 -o "$scratch/body" -w '%{http_code}' -X "$method" "$@" "$API_URL$path"
}

as() { # as <token> <method> <path> [JSON body]
  token=$1
  method=$2
  path=$3
  if [ "$#" -ge 4 ]; then
    # From a file: Windows hands curl its arguments in the ANSI code page, where ă turns into a.
    printf '%s' "$4" >"$scratch/request.json"
    send "$method" "$path" -H "Authorization: Bearer $token" -H 'Content-Type: application/json' \
      --data-binary "@$(native "$scratch/request.json")"
  else
    send "$method" "$path" -H "Authorization: Bearer $token"
  fi
}

login() { # login <email> <password>
  printf '{"email":"%s","password":"%s"}' "$1" "$2" >"$scratch/login.json"
  send POST /api/auth/login -H 'Content-Type: application/json' -H "X-Forwarded-For: $(unused_address)" \
    --data-binary "@$(native "$scratch/login.json")"
}

body_field() { # body_field <name>: the value of the first text field with that name in the last answer
  sed -n "s/^[^\"]*\"$1\":\"\([^\"]*\)\".*/\1/p; t; s/.*\"$1\":\"\([^\"]*\)\".*/\1/p" "$scratch/body" | head -n 1
}

json() { # json <JavaScript expression on b, the last answer>: prints its value
  node -e "const b = JSON.parse(require('fs').readFileSync(process.argv[1], 'utf8')); console.log(eval(process.argv[2]))" \
    "$(native "$scratch/body")" "$1" | tr -d '\r'
}

status_is() { # status_is <expected status> <actual status>: shows the answer when it differs
  is "$1" "$2" || {
    cat "$scratch/body" 2>/dev/null
    return 1
  }
}

# The first admin past the forced password change. The token, signed with the same secret, holds across restarts of
# the API. The Admin role has chat.use, as every permission.
admin_is_ready() {
  [ -n "${api_pid:-}" ] || chat_api_is_up || return 1
  [ -n "${admin_token:-}" ] && return 0
  status_is 200 "$(login "$admin_email" "$admin_password")" || return 1
  first_token=$(body_field accessToken)
  status_is 200 "$(as "$first_token" POST /api/auth/change-password \
    "{\"currentPassword\":\"$admin_password\",\"newPassword\":\"$new_admin_password\"}")" || return 1
  admin_token=$(body_field accessToken)
  [ -n "$admin_token" ]
}

make_task() { # make_task <title> [estimated minutes]: a task of ALFA, with no description
  status_is 201 "$(as "$admin_token" POST "/api/projects/$alfa_id/tasks" \
    "{\"title\":\"$1\",\"description\":null,\"priority\":\"Medium\",\"assigneeIds\":[]${2:+,\"estimatedMinutes\":$2}}")"
}

# ALFA's task with that number, by id.
task_numbered() { # task_numbered <number>
  in_db "SELECT id FROM task_items WHERE project_id = '$alfa_id' AND number = $1"
}

# Moved to the column of that kind through the API, which finishes it in Gata, then its time worked and its
# estimate written in the table, as scripts/report-data.sql writes them: the API counts work only as time goes by.
worked() { # worked <number> <column kind> <hours worked> <estimated hours, or null>
  column=$(in_db "SELECT id FROM board_columns WHERE project_id = '$alfa_id' AND kind = '$2'")
  status_is 200 "$(as "$admin_token" PATCH "/api/tasks/$(task_numbered "$1")/position" \
    "{\"columnId\":\"$column\",\"estimatedMinutes\":120}")" || return 1
  estimate=$([ "$4" = null ] && echo null || echo "round($4 * 60)")
  in_db "UPDATE task_items SET worked_seconds = round($3 * 3600), estimated_minutes = $estimate
    WHERE project_id = '$alfa_id' AND number = $1"
}

ask() { # ask <question> [includeArchived]: the answer in the scratch folder, prints the status
  as "$admin_token" POST /api/chat/answers "{\"question\":\"$1\",\"includeArchived\":${2:-false}}"
}

# ---- The stand-ins.

# Azure's embeddings endpoint, as the SDK calls it: the vectors in base64, the usage, and one line per call in the
# requests file, with the path, the key and the counts, but no text. A vector counts the words below, one for each
# kind of task these checks add, plus a small constant: a text is at distance 0 from one with the same word once,
# and about 0.99 from one with another word.
stand_in_is_up() {
  [ -n "$stand_in_pid" ] && kill -0 "$stand_in_pid" 2>/dev/null && return 0
  mkdir -p "$stand_in_dir"
  cat >"$stand_in_dir/azure.js" <<'JS'
const http = require('http');
const fs = require('fs');
const path = require('path');
const [port, dir] = process.argv.slice(2);
const words = ['migrar', 'concediu', 'tipar'];
const plain = (text) => text.normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();
const vector = (text) => [...words.map((word) => plain(text).split(word).length - 1), 0.1];
const note = (line) => fs.appendFileSync(path.join(dir, 'requests'), JSON.stringify(line) + '\n');
http.createServer((req, res) => {
  let body = '';
  req.on('data', (chunk) => (body += chunk));
  req.on('end', () => {
    if (req.method !== 'POST') {
      res.writeHead(200);
      return res.end('ok');
    }
    const request = JSON.parse(body);
    const texts = Array.isArray(request.input) ? request.input : [request.input];
    const tokens = texts.reduce((n, text) => n + text.split(/\s+/).filter(Boolean).length, 0);
    note({ path: req.url.split('?')[0], key: req.headers['api-key'] || '', texts: texts.length, tokens });
    const data = texts.map((text, index) => ({
      object: 'embedding',
      index,
      embedding: request.encoding_format === 'base64' ? Buffer.from(new Float32Array(vector(text)).buffer).toString('base64') : vector(text),
    }));
    res.writeHead(200, { 'content-type': 'application/json' });
    res.end(JSON.stringify({ object: 'list', data, model: 'probe-model', usage: { prompt_tokens: tokens, total_tokens: tokens } }));
  });
}).listen(Number(port), '127.0.0.1');
JS
  : >"$stand_in_dir/requests"
  node "$(native "$stand_in_dir/azure.js")" "$stand_in_port" "$(native "$stand_in_dir")" >"$stand_in_dir/node.log" 2>&1 &
  stand_in_pid=$!
  attempts=0
  until curl -s -o /dev/null "http://127.0.0.1:$stand_in_port/"; do
    attempts=$((attempts + 1))
    [ "$attempts" -le 40 ] && kill -0 "$stand_in_pid" 2>/dev/null || {
      cat "$stand_in_dir/node.log"
      return 1
    }
    sleep 0.25
  done
  : >"$stand_in_dir/requests"
}

# The Messages API, as the SDK calls it. "cat ar dura un task nou: <text>" gets a request for estimate_task with that
# text; "cat ar dura" or "cat de greu e" with a key gets it with the key; any other question gets search_tasks. The
# tool's results get a text with a difficulty, the duration given, or that the history is too small, and every key
# in them. One line per call goes in the chat-requests file: the path, the key, the tools offered, whether the
# instructions hold the duration's rules, and the results, but no text. What the tools gave back goes in
# chat-results, the stand-in's own, for the checks to read.
chat_stand_in_is_up() {
  [ -n "$chat_pid" ] && kill -0 "$chat_pid" 2>/dev/null && return 0
  mkdir -p "$stand_in_dir"
  cat >"$stand_in_dir/chat.js" <<'JS'
const http = require('http');
const fs = require('fs');
const path = require('path');
const [port, dir] = process.argv.slice(2);
const note = (line) => fs.appendFileSync(path.join(dir, 'chat-requests'), JSON.stringify(line) + '\n');
const blocks = (message) => (typeof message.content === 'string' ? [{ type: 'text', text: message.content }] : message.content);
const text = (content) => (typeof content === 'string' ? content : content.map((block) => block.text || '').join(''));
const isResults = (message) => blocks(message).some((block) => block.type === 'tool_result');
const asked = (question) => {
  const described = question.match(/cat ar dura un task nou: (.+)$/);
  if (described) return { name: 'estimate_task', input: { text: described[1] } };
  const key = question.match(/\b([A-Z]{2,5}-\d+)\b/);
  if (key && /cat ar dura|cat de greu e/.test(question)) return { name: 'estimate_task', input: { key: key[1] } };
  return { name: 'search_tasks', input: { query: question } };
};
let made = 0;
http.createServer((req, res) => {
  let body = '';
  req.on('data', (chunk) => (body += chunk));
  req.on('end', () => {
    if (req.method !== 'POST') {
      res.writeHead(200);
      return res.end('ok');
    }
    const request = JSON.parse(body);
    const question = text(request.messages.filter((message) => message.role === 'user' && !isResults(message)).at(-1).content);
    const last = request.messages[request.messages.length - 1];
    const results = isResults(last) ? blocks(last).filter((block) => block.type === 'tool_result') : [];
    const instructions = text(request.system || '');
    note({
      path: req.url.split('?')[0],
      key: (req.headers.authorization || '').replace(/^Bearer /, ''),
      tools: (request.tools || []).map((tool) => tool.name).join(),
      rules: instructions.includes('estimate_task') && instructions.includes('de la 1 la 5') && instructions.includes('lucrat cu un AI'),
      results: results.length,
    });
    const reply = (content, stop) => {
      res.writeHead(200, { 'content-type': 'application/json' });
      res.end(JSON.stringify({
        id: `msg_${++made}`,
        type: 'message',
        role: 'assistant',
        model: request.model,
        content,
        stop_reason: stop,
        stop_sequence: null,
        usage: { input_tokens: Math.ceil(body.length / 4), output_tokens: 20, cache_creation_input_tokens: 0, cache_read_input_tokens: 0 },
      }));
    };
    if (results.length === 0) {
      return reply([{ type: 'tool_use', id: `toolu_${made + 1}`, ...asked(question), caller: { type: 'direct' } }], 'tool_use');
    }
    const given = results.map((result) => JSON.parse(text(result.content)));
    fs.appendFileSync(path.join(dir, 'chat-results'), JSON.stringify({ question, given }) + '\n');
    const one = given[0];
    const keys = [...new Set([...(one.task ? [one.task.key] : []), ...(one.similar || []).map((task) => task.key)])];
    const duration = one.worked_time
      ? `Durata: ${one.worked_time.median}, intre ${one.worked_time.p25} si ${one.worked_time.p75}, din ${one.similar_found} task-uri asemanatoare.`
      : one.history_too_small ? 'Istoricul e prea mic pentru o durata.' : 'N-am primit nicio durata.';
    const answer = `Dificultate 3 din 5, pentru ca seamana cu task-uri terminate. ${duration}` + (keys.length > 0 ? ` Task-uri: ${keys.join(', ')}.` : '');
    reply([{ type: 'text', text: answer, citations: null }], 'end_turn');
  });
}).listen(Number(port), '127.0.0.1');
JS
  : >"$stand_in_dir/chat-requests"
  : >"$stand_in_dir/chat-results"
  node "$(native "$stand_in_dir/chat.js")" "$chat_port" "$(native "$stand_in_dir")" >"$stand_in_dir/chat-node.log" 2>&1 &
  chat_pid=$!
  attempts=0
  until curl -s -o /dev/null "http://127.0.0.1:$chat_port/"; do
    attempts=$((attempts + 1))
    [ "$attempts" -le 40 ] && kill -0 "$chat_pid" 2>/dev/null || {
      cat "$stand_in_dir/chat-node.log"
      return 1
    }
    sleep 0.25
  done
  : >"$stand_in_dir/chat-requests"
}

seen() { # seen <file of the stand-ins> <JavaScript expression on r, its lines>
  node -e "const r = require('fs').readFileSync(process.argv[1], 'utf8').trim().split('\n').filter(Boolean).map(JSON.parse);
    console.log(eval(process.argv[2]))" "$(native "$stand_in_dir/$1")" "$2" | tr -d '\r'
}

given() { # given <words of the question> <JavaScript expression on g, what the tool gave the last such question>
  node -e "const lines = require('fs').readFileSync(process.argv[1], 'utf8').trim().split('\n').filter(Boolean).map(JSON.parse);
    const g = lines.filter(line => line.question.includes(process.argv[2])).pop().given[0];
    console.log(eval(process.argv[3]))" "$(native "$stand_in_dir/chat-results")" "$1" "$2" | tr -d '\r'
}

chat_api_is_up() {
  stand_in_is_up && chat_stand_in_is_up || return 1
  # shellcheck disable=SC2086 # the settings are words without spaces
  start_api $models_on
}

# The worker's run at start, done: its last line in the log.
worker_ran() {
  attempts=0
  until grep -qE 'The vectorization (made|stopped|failed)' "$api_log"; do
    attempts=$((attempts + 1))
    [ "$attempts" -le 60 ] || {
      echo "the worker didn't finish a run in 30 s"
      tail -n 20 "$api_log"
      return 1
    }
    sleep 0.5
  done
}

# ---- Task 1: the tests.

estimate_tests_pass() {
  tests_pass Kanabol.Application.Tests "$(classes EstimateTaskToolTests PercentilesTests ToolDurationsTests AskChatTests)" 111 ||
    return 1
  tests_pass Kanabol.Api.Tests 'FullyQualifiedName~Ask_WithOnlyChatUse_GetsATasksDuration' 1
}

task_1() {
  echo "34.1 The tests"
  check "Docker is running" docker_is_running
  check "the tests of the tool, the percentiles, the durations, the instructions and the figure pass" estimate_tests_pass
}

# ---- Task 2: the duration, end to end.

# Sixteen tasks of ALFA, made before the API starts again, so the worker finds them all at its start. Each text is its
# title alone, with one word of the stand-in for Azure: ALFA-1, the task asked, open with an estimate of 4 h, and
# ALFA-2 to ALFA-13 are of the migration; ALFA-14 of the leave; ALFA-15 and ALFA-16 of the printing.
estimate_work_is_there() {
  [ -n "${alfa_id:-}" ] && return 0
  chat_api_is_up && admin_is_ready || return 1
  status_is 201 "$(as "$admin_token" POST /api/projects '{"name":"Proba Alfa","key":"ALFA","description":null}')" || return 1
  alfa_id=$(body_field id)
  make_task 'Migrarea facturilor vechi' 240 || return 1
  for title in 'Migrarea clientilor din Excel' 'Migrarea produselor' 'Migrarea comenzilor deschise' \
    'Migrarea preturilor' 'Migrarea conturilor de utilizator' 'Migrarea rapoartelor salvate' 'Migrarea adreselor' \
    'Migrarea contractelor semnate' 'Migrarea istoricului de plati' 'Migrarea documentelor scanate' \
    'Migrarea stocurilor' 'Migrarea furnizorilor' 'Cererea de concediu pe decembrie' 'Tiparirea rapoartelor lunare' \
    'Tiparirea etichetelor'; do
    make_task "$title" || return 1
  done
}

# The sixteen tasks have their vectors. Then ALFA-2 and ALFA-3 alone are finished, with time worked: too few.
estimate_is_ready() {
  [ -n "${estimate_ready:-}" ] && return 0
  estimate_work_is_there || return 1
  stop_api
  chat_api_is_up && worker_ran || return 1
  is 16 "$(in_db "SELECT count(*) FROM task_embeddings e JOIN task_items t ON t.id = e.task_id
    WHERE e.model = 'probe-model' AND t.project_id = '$alfa_id'")" || return 1
  worked 2 Done 2 2 && worked 3 Done 3 2 || return 1
  estimate_ready=yes
}

# The rest of the history: ALFA-4 to ALFA-11 finished, with their time worked and some with an estimate; ALFA-12 still
# in În lucru with 3 h worked; ALFA-13 finished without any; ALFA-14 finished, 9 h on an estimate of 6, then archived;
# ALFA-15 and ALFA-16 finished, an hour each, far from the migration.
history_is_whole() {
  [ -n "${history_whole:-}" ] && return 0
  estimate_is_ready || return 1
  worked 4 Done 4 null && worked 5 Done 5 4 && worked 6 Done 6 3 && worked 7 Done 7 null && worked 8 Done 8 4 &&
    worked 9 Done 10 8 && worked 10 Done 12 null && worked 11 Done 1.5 1 || return 1
  worked 12 InProgress 3 2 && worked 13 Done 0 1 && worked 14 Done 9 6 || return 1
  status_is 204 "$(as "$admin_token" DELETE "/api/tasks/$(task_numbered 14)")" || return 1
  worked 15 Done 1 null && worked 16 Done 1 null || return 1
  history_whole=yes
}

# What percentile_cont gives on those tasks, in the tool's words: the median, the 25th and the 75th percentile of
# the time worked, the ratio to the estimate as a median of each task's, with how many have one, and that ratio on an
# estimate of so many minutes. Rounded as the tool rounds: whole seconds, then whole minutes, the ratio to a tenth.
from_the_tables() { # from_the_tables <keys, as key,key,...> [estimated minutes]
  keys=$(printf '%s' "$1" | sed "s/[^,]*/'&'/g")
  row=$(in_db "SELECT percentile_cont(0.5) WITHIN GROUP (ORDER BY t.worked_seconds)::text,
      percentile_cont(0.25) WITHIN GROUP (ORDER BY t.worked_seconds)::text,
      percentile_cont(0.75) WITHIN GROUP (ORDER BY t.worked_seconds)::text,
      coalesce((percentile_cont(0.5) WITHIN GROUP (ORDER BY t.worked_seconds::float8 / (t.estimated_minutes * 60))
        FILTER (WHERE t.estimated_minutes > 0))::text, ''),
      count(*) FILTER (WHERE t.estimated_minutes > 0)
    FROM task_items t JOIN projects p ON p.id = t.project_id WHERE p.key || '-' || t.number IN ($keys)")
  node -e "const [median, low, high, ratio, estimated] = process.argv[1].split('|');
    const words = (seconds) => { const minutes = Math.round(Math.round(Number(seconds)) / 60), hours = Math.floor(minutes / 60), rest = minutes % 60;
      return hours === 0 ? rest + ' min' : rest === 0 ? hours + ' h' : hours + ' h ' + rest + ' min'; };
    const enough = ratio !== '' && Number(estimated) >= 3;
    const times = enough ? 'de ' + (Math.floor(Number(ratio) * 10 + 0.5) / 10).toFixed(1).replace('.', ',') + ' ori estimarea' : '';
    const own = enough && process.argv[2] ? words(Number(process.argv[2]) * 60 * Number(ratio)) : '';
    console.log([words(median), words(low), words(high), times, estimated, own].join('|'))" "$row" "${2:-}" | tr -d '\r'
}

# What the tool gave, in the same order.
as_given() { # as_given <words of the question>
  given "$1" "[g.worked_time.median, g.worked_time.p25, g.worked_time.p75, g.over_estimate ? g.over_estimate.times : '',
    g.over_estimate ? g.over_estimate.tasks : g.similar.filter(t => t.estimated).length, g.from_estimate || ''].join('|')"
}

searches_made() {
  in_db "SELECT count(*) FROM embedding_calls WHERE purpose = 'Search'"
}

# The stand-in gets the fifth tool and its rules in the instructions.
the_model_gets_the_tool_and_its_rules() {
  estimate_is_ready || return 1
  status_is 200 "$(ask 'cat de greu e ALFA-1')" || return 1
  is 'search_tasks,get_report,count_tasks,get_task,estimate_task|true' "$(seen chat-requests "[r.at(-1).tools, r.every(x => x.rules)].join('|')")"
}

# Two finished tasks with time worked: no time at all, theirs neither, and the answer still has the figure.
too_small_gives_no_time() {
  estimate_is_ready || return 1
  searches=$(searches_made)
  status_is 200 "$(ask 'cat ar dura ALFA-1')" || return 1
  is "2|true|false|ALFA-2,ALFA-3|false|true" "$(given 'cat ar dura ALFA-1' "[g.similar_found, g.history_too_small, 'worked_time' in g,
    g.similar.map(t => t.key).sort().join(), g.similar.some(t => 'worked' in t || 'estimated' in t), g.message.includes('prea mic')].join('|')")" ||
    return 1
  is 'duration|ALFA-1|null|2|0|true' "$(json "[b.figures.map(f => f.kind).join(), b.figures[0].task, String(b.figures[0].text), b.figures[0].similar,
    b.searches.length, b.text.includes('Istoricul e prea mic')].join('|')")" || return 1
  is $((searches + 1)) "$(searches_made)"
}

# The similar tasks are the migration's finished with time worked, but the task asked: ALFA-12 is still open, ALFA-13
# has no time worked, ALFA-14 is archived, and ALFA-15 and ALFA-16 are farther than ten nearer ones.
similar_are_the_nearest_finished() {
  history_is_whole || return 1
  status_is 200 "$(ask 'cat ar dura ALFA-1')" || return 1
  tables=$(in_db "SELECT string_agg('ALFA-' || number, ',' ORDER BY 'ALFA-' || number) FROM task_items
    WHERE project_id = '$alfa_id' AND title LIKE 'Migrarea%' AND completed_at IS NOT NULL AND worked_seconds > 0
      AND archived_at IS NULL AND number <> 1")
  is 'ALFA-10,ALFA-11,ALFA-2,ALFA-3,ALFA-4,ALFA-5,ALFA-6,ALFA-7,ALFA-8,ALFA-9' "$tables" || return 1
  is "10|$tables" "$(given 'cat ar dura ALFA-1' "[g.similar_found, g.similar.map(t => t.key).sort().join()].join('|')")"
}

# 1.5 to 12 h worked: the median between 5 h and 6 h, and the ratio of seven tasks with an estimate on ALFA-1's 4 h.
duration_is_the_tables() {
  history_is_whole || return 1
  keys=$(given 'cat ar dura ALFA-1' "g.similar.map(t => t.key).join()")
  tables=$(from_the_tables "$keys" 240)
  is '5 h 30 min|3 h 15 min|7 h 45 min|de 1,5 ori estimarea|7|6 h' "$tables" || return 1
  is "$tables" "$(as_given 'cat ar dura ALFA-1')"
}

# The task asked, as the tool reads it: its estimate, its column and its project, and no time worked yet.
asked_task_is_read() {
  history_is_whole || return 1
  is 'ALFA-1|Migrarea facturilor vechi|4 h|Backlog|Proba Alfa (ALFA)|false|false' "$(given 'cat ar dura ALFA-1' "[g.task.key, g.task.title,
    g.task.estimated, g.task.column, g.task.project, 'worked' in g.task, g.archived_included].join('|')")"
}

# The figure names the key and the ten tasks, the sources are the task and the similar ones the answer names, and the
# search's tokens are its embedding call's.
answer_has_the_figure_and_the_sources() {
  history_is_whole || return 1
  is 'duration|ALFA-1|null|10|0' "$(json "[b.figures.map(f => f.kind).join(), b.figures[0].task, String(b.figures[0].text), b.figures[0].similar,
    b.searches.length].join('|')")" || return 1
  is "$(given 'cat ar dura ALFA-1' "[g.task.key, ...g.similar.map(t => t.key)].sort().join()")" "$(json "b.sources.map(s => s.key).sort().join()")" || return 1
  is "$(in_db "SELECT tokens FROM embedding_calls WHERE purpose = 'Search' ORDER BY called_at DESC LIMIT 1")" "$(json "b.tokens.search")"
}

# The conversation gives the question back with the figure, the sources and the tokens.
saved_with_the_question() {
  history_is_whole || return 1
  cp "$scratch/body" "$scratch/answer.json"
  status_is 200 "$(as "$admin_token" GET "/api/chat/conversations/$(json "b.conversationId")")" || return 1
  node -e "const read = (file) => JSON.parse(require('fs').readFileSync(file, 'utf8'));
    const plain = (value) => Array.isArray(value) ? value.map(plain) : value && typeof value === 'object'
      ? Object.fromEntries(Object.keys(value).sort().map((key) => [key, plain(value[key])])) : value;
    const answer = read(process.argv[1]), saved = read(process.argv[2]).questions[0];
    const differ = ['text', 'sources', 'figures', 'tokens'].filter((name) => JSON.stringify(plain(answer[name])) !== JSON.stringify(plain(saved[name])));
    console.log(differ.join() || 'same')" "$(native "$scratch/answer.json")" "$(native "$scratch/body")" | tr -d '\r' >"$scratch/differ"
  is same "$(cat "$scratch/differ")"
}

# A task described by a text finds the same ten, with the same figures, and no duration from an estimate.
described_task_gets_the_same() {
  history_is_whole || return 1
  status_is 200 "$(ask 'cat ar dura un task nou: Migrarea contractelor in noul sistem')" || return 1
  is 'false|10|' "$(given 'Migrarea contractelor' "['task' in g, g.similar_found, g.from_estimate || ''].join('|')")" || return 1
  is "$(given 'cat ar dura ALFA-1' "g.similar.map(t => t.key).sort().join()")" "$(given 'Migrarea contractelor' "g.similar.map(t => t.key).sort().join()")" ||
    return 1
  is "$(from_the_tables "$(given 'Migrarea contractelor' "g.similar.map(t => t.key).join()")")" "$(as_given 'Migrarea contractelor')" || return 1
  is 'duration|null|Migrarea contractelor in noul sistem|10' "$(json "[b.figures[0].kind, String(b.figures[0].task), b.figures[0].text,
    b.figures[0].similar].join('|')")"
}

# ALFA-14, the only one of the leave, is the nearest to a leave's task only with the request's choice.
archived_only_when_asked() {
  history_is_whole || return 1
  status_is 200 "$(ask 'cat ar dura un task nou: Cererea de concediu pe ianuarie')" || return 1
  is 'false|10|false' "$(given 'pe ianuarie' "[g.similar.some(t => t.key === 'ALFA-14'), g.similar_found, g.archived_included].join('|')")" ||
    return 1
  is "$(from_the_tables "$(given 'pe ianuarie' "g.similar.map(t => t.key).join()")")" "$(as_given 'pe ianuarie')" || return 1
  status_is 200 "$(ask 'cat ar dura un task nou: Cererea de concediu pe ianuarie' true)" || return 1
  is 'ALFA-14|10|true' "$(given 'pe ianuarie' "[g.similar[0].key, g.similar_found, g.archived_included].join('|')")" || return 1
  is "$(from_the_tables "$(given 'pe ianuarie' "g.similar.map(t => t.key).join()")")" "$(as_given 'pe ianuarie')" || return 1
  is 'ALFA-14' "$(json "b.sources.filter(s => s.archived).map(s => s.key).join()")"
}

# Asked by its key, the archived task is read only with the choice; without it, and for a key not found, nothing is
# searched and the answer has no figure.
archived_or_unknown_key_searches_nothing() {
  history_is_whole || return 1
  searches=$(searches_made)
  status_is 200 "$(ask 'cat ar dura ALFA-14')" || return 1
  is 'task_archived|false|0|0|0' "$(given 'cat ar dura ALFA-14' "[g.error, 'similar' in g].join('|')")|$(json "[b.figures.length, b.sources.length,
    b.tokens.search].join('|')")" || return 1
  status_is 200 "$(ask 'cat ar dura ALFA-99')" || return 1
  is 'task_not_found|0|0' "$(given 'cat ar dura ALFA-99' "g.error")|$(json "[b.figures.length, b.tokens.search].join('|')")" || return 1
  is "$searches" "$(searches_made)" || return 1
  status_is 200 "$(ask 'cat ar dura ALFA-14' true)" || return 1
  is 'ALFA-14|9 h|6 h|10' "$(given 'cat ar dura ALFA-14' "[g.task.key, g.task.worked, g.task.estimated, g.similar_found].join('|')")"
}

# The closing line counts the tool by its name, the tool's own line what it found; no question, title or API key.
# A task's creation logs its key, so the keys asked are looked for in the lines of the chat's requests alone.
estimate_log_holds_no_text() {
  history_is_whole || return 1
  touch "$scratch/api-earlier.log"
  cat "$api_log" "$scratch/api-earlier.log" >"$scratch/api-all.log"
  grep -F '"RequestPath":"/api/chat/' "$scratch/api-all.log" >"$scratch/api-chat.log"
  for text in 'cat ar dura' 'cat de greu' 'Migrarea' 'concediu' 'Tiparirea' "$chat_key" "$probe_key"; do
    lacks "$text" "$scratch/api-all.log" || return 1
  done
  for key in 'ALFA-1"' 'ALFA-14' 'ALFA-99'; do
    lacks "$key" "$scratch/api-chat.log" || return 1
  done
  file_has "$scratch/api-chat.log" '"ToolCalls":"estimate_task:1"' 'The estimate found' '"SimilarCount":2' '"SimilarCount":10' \
    '"TooSmall":true' '"TooSmall":false'
}

task_2() {
  echo "34.2 The duration, on the real API against stand-ins for Azure and the chat model"
  check "Docker is running" docker_is_running
  check "the model gets estimate_task among the five tools, and its rules in the instructions" \
    the_model_gets_the_tool_and_its_rules
  check "with 2 finished tasks the history is too small: no time, and the figure still there" too_small_gives_no_time
  check "the similar tasks are the 10 nearest finished with time worked, never the one asked" \
    similar_are_the_nearest_finished
  check "the median, the percentiles, the ratio and the duration from the estimate are percentile_cont's" \
    duration_is_the_tables
  check "the task asked comes with its estimate, its column and its project" asked_task_is_read
  check "the answer has the figure, the tasks as sources and the search's tokens" answer_has_the_figure_and_the_sources
  check "the conversation gives the question back with its figure" saved_with_the_question
  check "a task described by a text gets the same figures, with no duration from an estimate" \
    described_task_gets_the_same
  check "an archived task is among the similar ones only when the request asks" archived_only_when_asked
  check "an archived key without the choice, or a key not found, searches nothing" \
    archived_or_unknown_key_searches_nothing
  check "the API's log counts the tool and what it found, and holds no question, key or text" \
    estimate_log_holds_no_text
}

# ---- Task 3: the documents.

the_spec_names_this_script() {
  file_has docs/SPEC.md '`scripts/check-chat-estimate.sh`, pus într-un shard din `scripts/ci-plan.sh`' &&
    [ "$(grep -c 'check-chat-estimate.sh' docs/SPEC.md)" -ge 3 ] || {
    echo "docs/SPEC.md §27.9 and §14.7 don't name check-chat-estimate.sh with what it needs"
    return 1
  }
}

this_script_has_a_shard() {
  sed -n "/^full_shards='/,/^'\$/p" scripts/ci-plan.sh | grep -qE '(=| )check-chat-estimate( |$)'
}

the_notes_name_this_script() {
  in_file 'scripts/check-chat-estimate.sh' .claude/rules/backend-checks.md &&
    in_file 'scripts/check-chat-estimate.sh' .claude/rules/backend-chat.md &&
    file_has "$backend_notes" 'EstimateTaskTool' 'estimate_task' 'FinishedAndWorked' 'ExceptTaskId' &&
    in_file 'scripts/check-chat-estimate.sh' .claude/rules/frontend-checks.md &&
    file_has .claude/rules/frontend-chat.md 'scripts/check-chat-estimate.sh' 'Durata unui task'
}

# §24.4, the page's "Cum a căutat", names the duration among the figures.
the_spec_shows_the_duration() {
  sed -n '/^### 24.4/,/^### 24.5/p' docs/SPEC.md | grep -qF 'durata unui task din cele asemănătoare' || {
    echo "docs/SPEC.md §24.4 doesn't name the duration under \"Cum a căutat\""
    return 1
  }
}

the_other_chat_checks_have_the_tool() {
  file_has scripts/check-chat.sh 'search_tasks,get_report,count_tasks,get_task,estimate_task' &&
    file_has backend/tests/Kanabol.Api.Tests/Chat/AnthropicChatModelProbe.cs 'EstimateTaskTool.Definition'
}

task_3() {
  echo "34.3 The documents"
  check "scripts/check-chat-estimate.sh is tracked and executable" tracked_and_executable scripts/check-chat-estimate.sh
  check "docs/SPEC.md §27.9 and §14.7 name this script" the_spec_names_this_script
  check "this script is in a shard of scripts/ci-plan.sh" this_script_has_a_shard
  check "docs/SPEC.md §24.4 names the duration under \"Cum a căutat\"" the_spec_shows_the_duration
  check "the notes name this script, the tool and its search's filters, and the page's line" \
    the_notes_name_this_script
  check "scripts/check-chat.sh expects the five tools, and the probe of the real model offers this one" \
    the_other_chat_checks_have_the_tool
}

# ---- Task 4: the page.

specs_pass() { # specs_pass <spec file or glob, from frontend/> <minimum passed>
  log="$scratch/specs-$(printf '%s' "$1" | tr '/*{},' '______').log"
  (cd "$web" && npx ng test --no-watch --include "$1") >"$log" 2>&1 || {
    plain "$log" | tail -n 25
    return 1
  }
  passed=$(plain "$log" | sed -n 's/^ *Tests *\([0-9]*\) passed.*/\1/p' | tail -n 1)
  [ "${passed:-0}" -ge "$2" ] || {
    echo "only ${passed:-0} specs passed, expected at least $2"
    return 1
  }
}

spec_names() { # spec_names <spec file> <name...>: each is there, so a filter can't run nothing
  file=$1
  shift
  for name in "$@"; do
    in_file "$name" "$file" || {
      echo "no spec '$name' in $file"
      return 1
    }
  done
}

the_specs_name_the_rules() {
  spec_names "$chat_web/chat-details.spec.ts" 'names the key asked and how many similar tasks were found' \
    'quotes the text described' 'puts a long text on one line, cut at 80 characters' \
    'says when under 3 are too few for a duration, and when none was found' &&
    spec_names "$chat_web/chat-answer.spec.ts" 'lists a duration from similar tasks under the figures' &&
    spec_names "$chat_web/chat-page.spec.ts" 'Poți întreba și cât de greu e un task sau cât ar dura.'
}

# The page's own files, read as one text, their whitespace one space, since a template wraps a sentence; the specs,
# which say the same words, aren't in it.
page_text() {
  find "$chat_web" \( -name '*.ts' -o -name '*.html' \) ! -name '*.spec.ts' ! -name '*-testing.ts' -exec cat {} + |
    tr '\r\n\t' '   ' | tr -s ' ' >"$scratch/page-text"
}

# docs/UI_UX_SPEC.md §7.10 of group 34, word for word where it gives the words.
the_texts_follow_the_ui_spec() {
  page_text
  for words in 'Durata unui task' '1 asemănător' ' asemănătoare' 'niciun task asemănător' \
    ', prea puține pentru o durată' 'Poți întreba și cât de greu e un task sau cât ar dura.'; do
    grep -qF -- "$words" "$scratch/page-text" || {
      echo "the page doesn't say: $words"
      return 1
    }
  done
  file_has "$chat_web/models.ts" "'duration'" 'task?: string | null;' 'text?: string | null;' 'similar?: number | null;'
}

# Decided 2026-12-07: the difficulty and the duration are only in the answer's text, with no line of their own under
# it; the page writes neither.
no_line_of_its_own() {
  page_text
  for words in 'din 5' 'Dificultate' 'lucrat cu un AI'; do
    ! grep -qF -- "$words" "$scratch/page-text" || {
      echo "the page writes a text of the difficulty or the duration of its own: $words"
      return 1
    }
  done
}

frontend_lint_is_clean() {
  (cd "$web" && npx ng lint) >"$scratch/lint.log" 2>&1 || {
    plain "$scratch/lint.log" | tail -n 20
    return 1
  }
}

frontend_formatting_is_clean() {
  (cd "$web" && npx prettier --check src/app/features/chat)
}

built() {
  [ -f "$scratch/built" ] && return 0
  (cd "$web" && npx ng build --output-path "$(native "$scratch/dist")") >"$scratch/build.log" 2>&1 || {
    plain "$scratch/build.log" | tail -n 25
    return 1
  }
  touch "$scratch/built"
}

# No warning but the budgets of other screens, and none of a style of the chat.
the_build_warns_of_no_chat_style() {
  built || return 1
  warnings=$(plain "$scratch/build.log" | grep -F 'WARNING' | grep -vF 'exceeded maximum budget')
  ours=$(plain "$scratch/build.log" | grep -E 'chat-page\.scss|chat-answer\.scss')
  [ -z "$warnings" ] && [ -z "$ours" ] || {
    echo "$warnings$ours"
    return 1
  }
}

task_4() {
  echo "34.4 The page"
  check "the specs name the rules: the duration's line, its text cut, too few, and the new conversation's sentence" \
    the_specs_name_the_rules
  check "the chat's specs pass" specs_pass 'src/app/features/chat/*.spec.ts' 118
  check "the texts follow docs/UI_UX_SPEC.md §7.10 of group 34" the_texts_follow_the_ui_spec
  check "the difficulty and the duration are only in the answer's text" no_line_of_its_own
  check "the lint is clean" frontend_lint_is_clean
  check "the chat's formatting is clean" frontend_formatting_is_clean
  check "the production build passes" built
  check "the build warns of no style of the chat" the_build_warns_of_no_chat_style
  [ -f "$scratch/build.log" ] && printf '        %s\n' "$(plain "$scratch/build.log" | grep -F 'Initial total' | tr -s ' ')"
}

# ---- Task 5: the review.

the_review_tells_of_the_duration() {
  section=$(sed -n '/^## Grupul 34: dificultatea și durata în chat/,/^## /p' docs/ui-review.md)
  [ -n "$section" ] || {
    echo "docs/ui-review.md has no section '## Grupul 34: dificultatea și durata în chat'"
    return 1
  }
  for words in 'axe-core' 'Durata unui task' 'Poți întreba și cât de greu e un task sau cât ar dura.' '7.10-chat' \
    'Light' 'Dark' 'scripts/report-data.sql'; do
    printf '%s' "$section" | grep -qF -- "$words" || {
      echo "group 34's section of docs/ui-review.md doesn't say: $words"
      return 1
    }
  done
}

# No screenshot changes: 7.10-chat is a conversation whose "Cum a căutat" is closed, as every answer's at first, and a
# new conversation isn't among the screenshots.
the_screenshot_shows_nothing_new() {
  in_file 'protected readonly detailsOpen = signal(false);' "$chat_web/chat-answer.ts" || {
    echo "chat-answer.ts doesn't open \"Cum a căutat\" closed, so 7.10-chat may show a duration's line"
    return 1
  }
}

task_5() {
  echo "34.5 The review"
  check "docs/ui-review.md tells of axe-core on the duration's line and the new conversation, for group 34" \
    the_review_tells_of_the_duration
  check "\"Cum a căutat\" opens closed, so 7.10-chat shows nothing new" the_screenshot_shows_nothing_new
}

tasks=${*:-1 2 3 4 5}
for task in $tasks; do
  case "$task" in
    1) task_1 ;;
    2) task_2 ;;
    3) task_3 ;;
    4) task_4 ;;
    5) task_5 ;;
    *)
      echo "No task $task: there are 1 to 5."
      failures=$((failures + 1))
      ;;
  esac
done

if [ "$failures" -gt 0 ]; then
  echo "$failures check(s) failed."
  exit 1
fi
echo "All checks passed."
