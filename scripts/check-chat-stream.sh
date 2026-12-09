#!/bin/sh
# Acceptance checks for the chat's answer flowing on the page (group 35 in the project's Tasks.md; docs/SPEC.md §28,
# §14.7). The tests hold the rules, so these checks run them, and add what they can't see: the real API process on a
# real PostgreSQL with pgvector, its Claude API client reading a stand-in for the chat model that streams its reply
# in timed pieces, as the Messages API does, its Azure client sent to a stand-in for Azure, both in Node, a client
# that reads the events as they come and leaves or stops when told, and nginx as the image runs it.
#
# Usage: scripts/check-chat-stream.sh [task-number...]    (no arguments: every task)
# Exits non-zero if any check fails. What each task does, and needs:
#   1  the tests: the model read as it streams (its pieces, the stop and its tokens, a failure midway, the retry
#      before the first event and the timeout), the fake model's pieces, the aliases held whole between pieces, the
#      answers that flow and their stop, the handler's flow and the endpoint's events; and the probe of the answer
#      in pieces on the real models, there and skipped without KANABOL_CLAUDE_PROBE. Docker.
#   2  the answer flowing, end to end: the real API in Production with the vectorization and the chat on, its
#      clients sent to the stand-ins, asked with Accept: text/event-stream. The answer's id comes first, then its
#      text in the pieces the stand-in writes, as it writes them, well before the whole answer, which ends the
#      stream with its sources; the stream's headers say it isn't to be gathered. The round that asks for tools
#      sends no text, and text written before a tool is taken back with a reset. A user's alias that the stand-in
#      writes over three pieces reaches the client as the user's name, never as an alias. "Oprește" closes the
#      model's call, and what came is saved as Stopped, with its source, the stopped call's row having the tokens
#      read from its start, those written counted from its text, one for three characters, and their cost. A client
#      that leaves after the first text doesn't stop the answer, which is saved whole, and the log says the asker
#      left. A model that fails midway ends the stream with the error and its code, and nothing is saved. Without
#      the Accept header the answer comes whole, as JSON, and the stand-in is asked without streaming; a question
#      refused before the answer flows is its status, with its ProblemDetails. A stop for an answer that ended, or
#      none, is 404. The log counts the pieces and holds no question, no text and no key. Docker, PostgreSQL, Node.
#   3  nginx: proxy_buffering off on /api/chat/answers alone; then nginx 1.27, the image's own, with nginx.conf and
#      nginx-app.conf, before a stand-in for the API that streams four pieces 0.6 s apart without asking nginx not to
#      gather them: on the answers the first piece comes at once and isn't gzipped, while another route of the API
#      gets everything at the end. Docker, Node.
#   4  the documents: docs/SPEC.md §28.10 and §14.7 name this script, which is in a shard of scripts/ci-plan.sh,
#      §24.3 says the answer flows, the backend's and the frontend's notes name it, the stop and the events, and
#      scripts/check-release.sh lists the new screenshot. Only the files.
#   5  the page (docs/UI_UX_SPEC.md §7.10): the specs, named after the rules (the text growing, its question at the
#      top with room under it, the reset, the stop
#      before and after the answer's id, the double click, leaving, the failure midway, the lost connection before and
#      after the first text, the stopped answer's notes, the events read as they come) and passing; the texts of
#      §7.10 of group 35; the stream read through HttpClient, never EventSource; no spinner; lint, formatting and the
#      production build warning of no style of the chat. Only the packages that scripts/setup.sh installs.
#   6  the review: docs/ui-review.md telling of axe-core on the answer as it flows, stopped and lost, in both themes,
#      and the screenshots 7.10-chat-curge, light and dark, of 1440x900. Only the files.
#
# PostgreSQL means one with the pgvector extension installed, whose user may create databases, with its connection
# string in KANABOL_CHECK_DB or else in the API's user secrets (ConnectionStrings:Default); each run works in its own
# database, kanabol_chat_stream_check_<pid>, and drops it. Docker runs the tests' own PostgreSQL, nginx and the
# stand-in behind it. The real API listens on port 5319, the stand-in for Azure on 5320 and the stand-in for the chat
# model on 5321. Nothing here calls a real model.

set -u
cd "$(git rev-parse --show-toplevel)" || exit 2
# In the full gate, the build, tests and lint scripts/gate-prepare.sh did once (docs/SPEC.md §14.7).
[ -n "${KANABOL_GATE_CACHE:-}" ] && . scripts/gate-reuse.sh

# Shells opened before Docker Desktop was installed don't have it on the PATH.
command -v docker >/dev/null 2>&1 || PATH="$PATH:/c/Program Files/Docker/Docker/resources/bin"
# Git Bash would otherwise rewrite container paths like /etc/nginx into Windows paths.
docker() {
  MSYS_NO_PATHCONV=1 command docker "$@"
}

failures=0
scratch=$(mktemp -d)
# The backend's notes: backend/CLAUDE.md and the files its features have in .claude/rules/, read as one.
backend_notes=$scratch/backend-notes.md
cat backend/CLAUDE.md .claude/rules/backend-*.md >"$backend_notes"
web=frontend
chat_web=$web/src/app/features/chat
check_db="kanabol_chat_stream_check_$$"
api_dir=backend/src/Kanabol.Api
api_port=5319
API_URL="http://127.0.0.1:$api_port"
api_log="$scratch/api.log"
api_pid=
api_environment=
admin_connection=
stand_in_port=5320
stand_in_pid=
stand_in_dir="$scratch/stand-in"
chat_port=5321
chat_pid=
run_id="kanabol-chat-stream-$$"
network="$run_id-net"

admin_email=admin@kanabol.local
admin_password=only-for-these-checks
new_admin_password='alta parola pentru verificari'
# The keys the API sends the stand-ins, which no log may hold.
probe_key=probe-key-that-no-log-may-hold
chat_key=chat-key-that-no-log-may-hold
# The one user with a name to hide, whose alias the stand-in writes over three pieces.
stefan_name='Ștefan Pădure'

# The vectorization and the chat on, each sent to its stand-in, with the prices of scripts/check-chat.sh: 3 dollars
# a million tokens read and 15 written. The worker's interval is an hour, so it runs at start and not again.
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
  docker info --format '{{.ServerVersion}}'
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

# The API with the settings given as NAME=value. Other settings than the running one's start it again.
start_api() { # start_api [NAME=value...]
  wanted="$*"
  [ -n "$api_pid" ] && [ "$api_environment" = "$wanted" ] && return 0
  stop_api
  need_database || return 1
  dotnet build "$api_dir/Kanabol.Api.csproj" --nologo -v q || return 1
  (
    cd "$api_dir" || exit 1
    # Seq's address leads nowhere, so a developer's own Seq gets nothing of these checks.
    exec env ASPNETCORE_ENVIRONMENT=Production \
      ConnectionStrings__Default="$(connection_to "$check_db")" \
      Jwt__Secret=only-for-these-checks-and-long-enough-to-pass \
      Storage__Root="$scratch/attachments" \
      Admin__InitialPassword=$admin_password \
      Alerts__OverdueCheckEnabled=false \
      Serilog__WriteTo__1__Args__serverUrl=http://127.0.0.1:9 \
      "$@" dotnet bin/Debug/net10.0/Kanabol.Api.dll --urls "$API_URL"
  ) >"$api_log" 2>&1 &
  api_pid=$!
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
  if command -v docker >/dev/null 2>&1; then
    containers=$(docker ps -aq --filter "label=$run_id" 2>/dev/null)
    [ -z "$containers" ] || docker rm -f $containers >/dev/null 2>&1
    docker network rm "$network" >/dev/null 2>&1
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
  printf '10.89.%s.%s' "$((used / 256))" "$((used % 256))"
}

send() { # send <method> <path> [curl arguments...]: leaves the answer in the scratch folder, prints the status
  method=$1
  path=$2
  shift 2
  rm -f "$scratch/body"
  curl -sS --max-time 60 -o "$scratch/body" -D "$scratch/headers" -w '%{http_code}' -X "$method" "$@" "$API_URL$path"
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

# The first admin past the forced password change. The Admin role has chat.use, as every permission.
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

# What the page sends: a question in a new conversation, or in the one given.
question_body() { # question_body <question> [conversation id]
  printf '{"question":"%s","includeArchived":false%s}' "$1" "${2:+,\"conversationId\":\"$2\"}"
}

# The question asked as the page asks it, read event by event by the client of the stand-ins' folder: "read" reads
# to the end, "stop" asks for the stop once the text so far holds the words given (at once with none), "leave"
# closes the connection at the first text. Each line it writes is {at, ...}: the milliseconds since the request,
# then the status and the headers, each event with its data, the stop's status, and how the stream closed.
flow() { # flow <read|stop|leave> <JSON body> [words]: the lines in the scratch folder
  printf '%s' "$2" >"$scratch/request.json"
  node "$(native "$stand_in_dir/events.js")" "$API_URL" "$admin_token" "$(native "$scratch/request.json")" \
    "$1" "${3:-}" >"$scratch/events" 2>&1
}

events() { # events <JavaScript expression on e, the last flow's lines, and texts, its text events' texts>
  node -e "const e = require('fs').readFileSync(process.argv[1], 'utf8').trim().split('\n').filter(Boolean).map(JSON.parse);
    const texts = e.filter(x => x.event === 'text').map(x => x.data.text);
    const answer = (e.find(x => x.event === 'answer') || { data: null }).data;
    console.log(eval(process.argv[2]))" "$(native "$scratch/events")" "$1" | tr -d '\r'
}

events_are() { # events_are <expected> <expression on the last flow>: shows its lines when they differ
  is "$1" "$(events "$2")" || {
    cut -c1-300 "$scratch/events"
    return 1
  }
}

# The kinds of events in order, each once where it repeats: started,text,answer for an answer that flows whole.
kinds="e.filter(x => x.event).map(x => x.event).filter((k, i, all) => k !== all[i - 1]).join()"

# ---- The stand-ins.

# Azure's embeddings endpoint, as the SDK calls it: a vector of two numbers for any text, and the usage.
stand_in_is_up() {
  [ -n "$stand_in_pid" ] && kill -0 "$stand_in_pid" 2>/dev/null && return 0
  mkdir -p "$stand_in_dir"
  cat >"$stand_in_dir/azure.js" <<'JS'
const http = require('http');
const [port] = process.argv.slice(2);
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
    const vector = [1, 0.1];
    const data = texts.map((text, index) => ({
      object: 'embedding',
      index,
      embedding: request.encoding_format === 'base64' ? Buffer.from(new Float32Array(vector).buffer).toString('base64') : vector,
    }));
    res.writeHead(200, { 'content-type': 'application/json' });
    res.end(JSON.stringify({ object: 'list', data, model: 'probe-model', usage: { prompt_tokens: tokens, total_tokens: tokens } }));
  });
}).listen(Number(port), '127.0.0.1');
JS
  node "$(native "$stand_in_dir/azure.js")" "$stand_in_port" >"$stand_in_dir/node.log" 2>&1 &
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
}

# The Messages API, as the SDK calls it: streamed, in its events, when the request asks for a stream, and whole
# otherwise. Every question first gets a call for get_task with ALFA-1, then its answer, in pieces that depend on its
# words, each written as the API's own deltas with a wait between them:
#   "scrie inainte"     writes "Ma uit in task-uri." before its call for the tool, then "Am gasit ALFA-1.";
#   "opreste"           writes "Da: ALFA-1 e " after reading 1000 tokens, then holds until the API closes the call;
#   "pleaca"            writes "Da: ", then, 3 s later, "ALFA-1 e despre migrare.";
#   "cade la jumatate"  writes "Da: ", then the error the API sends in the middle of a stream;
#   an alias, as Om-1   writes "Lucreaza O", "m-" and "1 pe ALFA-1.", the alias over three pieces;
#   anything else       writes "ALFA-1 este ", "despre migrarea ", "facturilor vechi" and ".", 0.4 s apart.
# One line per call goes in the chat-requests file: the path, the key, whether streamed, whether the tools' round,
# and the kind of question; a call the API closed before its end adds a line with closed.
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
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const kind = (question) =>
  ['scrie inainte', 'opreste', 'pleaca', 'cade la jumatate'].find((words) => question.includes(words)) ||
  (/Om[-‑]\d+/.test(question) ? 'alias' : 'other');
const answer = (question) => {
  switch (kind(question)) {
    case 'scrie inainte': return { pieces: ['Am gasit ALFA-1.'] };
    case 'opreste': return { pieces: ['Da: ALFA-1 e '], holds: true, input: 1000 };
    case 'pleaca': return { pieces: ['Da: ', 'ALFA-1 e despre migrare.'], gap: 3000 };
    case 'cade la jumatate': return { pieces: ['Da: '], fails: true };
    case 'alias': {
      const alias = question.match(/Om[-‑]\d+/)[0];
      return { pieces: ['Lucreaza O', alias.slice(1, -1), alias.slice(-1) + ' pe ALFA-1.'] };
    }
    default: return { pieces: ['ALFA-1 este ', 'despre migrarea ', 'facturilor vechi', '.'], gap: 400 };
  }
};
let made = 0;
http.createServer((req, res) => {
  let body = '';
  req.on('data', (chunk) => (body += chunk));
  req.on('end', async () => {
    if (req.method !== 'POST') {
      res.writeHead(200);
      return res.end('ok');
    }
    const request = JSON.parse(body);
    const question = text(request.messages.filter((message) => message.role === 'user' && !isResults(message)).at(-1).content);
    const toolRound = !isResults(request.messages[request.messages.length - 1]);
    const id = ++made;
    const reply = answer(question);
    note({
      path: req.url.split('?')[0],
      key: (req.headers.authorization || '').replace(/^Bearer /, ''),
      stream: request.stream === true,
      toolRound,
      kind: kind(question),
    });
    const tool = { type: 'tool_use', id: `toolu_${id}`, name: 'get_task', input: { key: 'ALFA-1' } };
    if (request.stream !== true) {
      res.writeHead(200, { 'content-type': 'application/json' });
      return res.end(JSON.stringify({
        id: `msg_${id}`,
        type: 'message',
        role: 'assistant',
        model: request.model,
        content: toolRound ? [{ ...tool, caller: { type: 'direct' } }] : [{ type: 'text', text: reply.pieces.join(''), citations: null }],
        stop_reason: toolRound ? 'tool_use' : 'end_turn',
        stop_sequence: null,
        usage: { input_tokens: 500, output_tokens: 20, cache_creation_input_tokens: 0, cache_read_input_tokens: 0 },
      }));
    }
    res.writeHead(200, { 'content-type': 'text/event-stream' });
    let ended = false;
    res.on('close', () => ended || note({ closed: kind(question), toolRound }));
    const event = (name, data) => res.write(`event: ${name}\ndata: ${JSON.stringify({ type: name, ...data })}\n\n`);
    const end = (reason, output) => {
      ended = true;
      event('message_delta', { delta: { stop_reason: reason, stop_sequence: null }, usage: { output_tokens: output } });
      event('message_stop', {});
      res.end();
    };
    event('message_start', {
      message: {
        id: `msg_${id}`, type: 'message', role: 'assistant', model: request.model, content: [], stop_reason: null, stop_sequence: null,
        usage: { input_tokens: toolRound ? 500 : reply.input || 500, output_tokens: 1, cache_creation_input_tokens: 0, cache_read_input_tokens: 0 },
      },
    });
    if (toolRound) {
      let index = 0;
      if (kind(question) === 'scrie inainte') {
        event('content_block_start', { index, content_block: { type: 'text', text: '' } });
        event('content_block_delta', { index, delta: { type: 'text_delta', text: 'Ma uit in task-uri. ' } });
        event('content_block_stop', { index });
        index++;
        await sleep(300);
      }
      event('content_block_start', { index, content_block: { ...tool, input: {} } });
      event('content_block_delta', { index, delta: { type: 'input_json_delta', partial_json: JSON.stringify(tool.input) } });
      event('content_block_stop', { index });
      return end('tool_use', 30);
    }
    event('content_block_start', { index: 0, content_block: { type: 'text', text: '' } });
    for (const [at, piece] of reply.pieces.entries()) {
      if (at > 0) await sleep(reply.gap || 300);
      if (res.destroyed) return;
      event('content_block_delta', { index: 0, delta: { type: 'text_delta', text: piece } });
    }
    if (reply.holds) {
      // Until the API closes the call; a minute at most, so a stop that never comes doesn't hold the checks.
      return setTimeout(() => res.destroyed || (event('content_block_stop', { index: 0 }), end('end_turn', 40)), 60000);
    }
    if (reply.fails) {
      await sleep(300);
      ended = true;
      event('error', { error: { type: 'overloaded_error', message: 'Overloaded' } });
      return res.end();
    }
    event('content_block_stop', { index: 0 });
    end('end_turn', 40);
  });
}).listen(Number(port), '127.0.0.1');
JS
  : >"$stand_in_dir/chat-requests"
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

# The page's side, in Node: POST /api/chat/answers with Accept: text/event-stream, read as it comes.
client_is_there() {
  mkdir -p "$stand_in_dir"
  [ -f "$stand_in_dir/events.js" ] && return 0
  cat >"$stand_in_dir/events.js" <<'JS'
const fs = require('fs');
const [api, token, bodyFile, mode, words] = process.argv.slice(2);
const started = Date.now();
const out = (line) => process.stdout.write(JSON.stringify({ at: Date.now() - started, ...line }) + '\n');
(async () => {
  const response = await fetch(`${api}/api/chat/answers`, {
    method: 'POST',
    headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json', Accept: 'text/event-stream' },
    body: fs.readFileSync(bodyFile),
  });
  const header = (name) => response.headers.get(name) || '';
  out({ status: response.status, type: header('content-type'), cache: header('cache-control'), accel: header('x-accel-buffering') });
  if (!header('content-type').startsWith('text/event-stream')) {
    out({ body: await response.text() });
    return;
  }
  const reader = response.body.getReader();
  const decoder = new TextDecoder();
  let buffer = '';
  let text = '';
  let answerId = null;
  let stopped = false;
  for (;;) {
    const { done, value } = await reader.read();
    if (done) break;
    buffer += decoder.decode(value, { stream: true });
    for (let end = buffer.indexOf('\n\n'); end >= 0; end = buffer.indexOf('\n\n')) {
      const block = buffer.slice(0, end);
      buffer = buffer.slice(end + 2);
      const event = (/^event: (.*)$/m.exec(block) || [])[1];
      const data = JSON.parse((/^data: (.*)$/m.exec(block) || [])[1] || 'null');
      out({ event, data });
      if (event === 'started') answerId = data.answerId;
      if (event === 'text') text += data.text;
      if (event === 'reset') text = '';
      if (event === 'text' && mode === 'leave') process.exit(0);
      if (mode === 'stop' && !stopped && answerId !== null && text.includes(words)) {
        stopped = true;
        const stop = await fetch(`${api}/api/chat/answers/${answerId}/stop`, { method: 'POST', headers: { Authorization: `Bearer ${token}` } });
        out({ stop: stop.status });
      }
    }
  }
  out({ closed: true, rest: buffer });
})().catch((error) => {
  out({ failed: String(error) });
  process.exit(1);
});
JS
}

seen() { # seen <JavaScript expression on r, the stand-in's lines>
  node -e "const r = require('fs').readFileSync(process.argv[1], 'utf8').trim().split('\n').filter(Boolean).map(JSON.parse);
    console.log(eval(process.argv[2]))" "$(native "$stand_in_dir/chat-requests")" "$1" | tr -d '\r'
}

chat_api_is_up() {
  stand_in_is_up && chat_stand_in_is_up && client_is_there || return 1
  # shellcheck disable=SC2086 # the settings are words without spaces
  start_api $models_on
}

# The project ALFA with ALFA-1, which the stand-in asks for by its key, and Ștefan, a user whose name has an alias.
flow_is_ready() {
  [ -n "${alfa_id:-}" ] && return 0
  chat_api_is_up && admin_is_ready || return 1
  status_is 201 "$(as "$admin_token" POST /api/projects '{"name":"Proba Alfa","key":"ALFA","description":null}')" || return 1
  alfa_id=$(body_field id)
  status_is 201 "$(as "$admin_token" POST "/api/projects/$alfa_id/tasks" \
    '{"title":"Migrarea facturilor vechi","description":null,"priority":"Medium","assigneeIds":[]}')" || return 1
  admin_role=$(in_db "SELECT id FROM roles WHERE name = 'Admin'")
  status_is 201 "$(as "$admin_token" POST /api/users "{\"email\":\"stefan@kanabol.local\",\"displayName\":\"$stefan_name\",\"roleId\":\"$admin_role\",\"initialPassword\":\"o parola doar pentru verificari\"}")"
}

# ---- Task 1: the tests.

stream_tests_pass() {
  tests_pass Kanabol.Application.Tests \
    "$(classes AnthropicChatModelTests FakeChatModelTests AnswerPiecesTests ChatAnswersTests AskChatFlowTests)" 70 &&
    tests_pass Kanabol.Api.Tests "$(classes ChatStreamEndpointTests EndpointPermissionsTests)" 10
}

# The probe of the answer in pieces on the real models is there, and skipped, so CI calls no model (§19.3).
stream_probe_is_skipped() {
  stop_api
  log="$scratch/tests-probe.log"
  env -u KANABOL_CLAUDE_PROBE dotnet test backend/tests/Kanabol.Api.Tests/Kanabol.Api.Tests.csproj --nologo \
    --filter 'FullyQualifiedName~AnthropicChatModelProbe.RealModel_WritesTheAnswerInPieces' >"$log" 2>&1 || {
    tail -n 20 "$log"
    return 1
  }
  grep -qE 'Skipped: *1,' "$log" && grep -qE 'Passed: *0,' "$log" || {
    tail -n 5 "$log"
    return 1
  }
}

task_1() {
  echo "35.1 The tests"
  check "Docker is running" docker_is_running
  check "the tests of the stream, its pieces, the stop, the aliases between pieces and the events pass" \
    stream_tests_pass
  check "the probe of the answer in pieces on the real models is skipped without KANABOL_CLAUDE_PROBE" \
    stream_probe_is_skipped
}

# ---- Task 2: the answer flowing, end to end.

# The answer's id first, then its pieces as the stand-in writes them, then the whole answer, which closes the stream.
flows_in_pieces() {
  flow_is_ready || return 1
  flow read "$(question_body 'ce stii despre ALFA-1')"
  cp "$scratch/events" "$scratch/events-whole"
  events_are 'started,text,answer|true' "[$kinds, e.at(-1).closed].join('|')" || return 1
  events_are 'true|true|Answered|ALFA-1' "[texts.length >= 3, texts.join('') === answer.text, answer.outcome,
    answer.sources.map(s => s.key).join()].join('|')" || return 1
  # The stand-in writes the last of four pieces 1.2 s after the first: the first comes long before the end.
  events_are true "e.find(x => x.event === 'answer').at - e.find(x => x.event === 'text').at >= 900"
}

# Nothing on the way may gather the events: the headers say so, and the stand-in was asked to stream both rounds.
says_not_to_gather() {
  [ -f "$scratch/events-whole" ] || flows_in_pieces >/dev/null 2>&1
  cp "$scratch/events-whole" "$scratch/events" || return 1
  events_are '200|text/event-stream; charset=utf-8|no-cache|no' "[e[0].status, e[0].type, e[0].cache, e[0].accel].join('|')" &&
    is 'other:true,other:true' "$(seen "r.filter(x => x.kind === 'other').slice(-2).map(x => x.kind + ':' + x.stream).join()")"
}

# Text written before a call for tools isn't the answer (docs/SPEC.md §28.1): it comes, then goes with a reset.
takes_back_text_before_tools() {
  flow_is_ready || return 1
  flow read "$(question_body 'scrie inainte de unelte')"
  events_are 'started,text,reset,text,answer' "$kinds" &&
    events_are 'Ma uit in task-uri. |Am gasit ALFA-1.' "[texts[0], answer.text].join('|')"
}

# The stand-in writes Ștefan's alias as "O", "m-" and "1": the client gets his name, and no piece of an alias.
alias_reaches_as_the_name() {
  flow_is_ready || return 1
  flow read "$(question_body "ce face $stefan_name")"
  events_are "Lucreaza $stefan_name pe ALFA-1.|Lucreaza $stefan_name pe ALFA-1.|false" \
    "[texts.join(''), answer.text, texts.some(t => /O$|Om|m-/.test(t))].join('|')" &&
    is 'alias' "$(seen "r.filter(x => x.toolRound === false).at(-1).kind")"
}

# Stopped once "Da: ALFA-1 e " came: the model's call is closed, and the answer ends with that, saved.
stops_and_saves_what_came() {
  flow_is_ready || return 1
  flow stop "$(question_body 'opreste-te dupa primele cuvinte')" 'Da: ALFA-1 e'
  cp "$scratch/events" "$scratch/events-stopped"
  events_are '204|Stopped|Da: ALFA-1 e|ALFA-1' "[e.find(x => x.stop).stop, answer.outcome, answer.text.trim(),
    answer.sources.map(s => s.key).join()].join('|')" || return 1
  is 'opreste' "$(seen "r.filter(x => x.closed).map(x => x.closed).join()")" || return 1
  is 'Stopped|Da: ALFA-1 e' "$(in_db "SELECT outcome, rtrim(answer) FROM chat_questions
    WHERE question = 'opreste-te dupa primele cuvinte'")"
}

# Its row: 1000 tokens read, as the call's start said, and ceil(13 / 3) = 5 written, for "Da: ALFA-1 e ", at 3 and
# 15 dollars a million: 0.003075. The question's cost has it.
stopped_call_has_its_row() {
  flow_is_ready || return 1
  [ -n "$(in_db "SELECT 1 FROM chat_questions WHERE question = 'opreste-te dupa primele cuvinte'")" ] ||
    stops_and_saves_what_came >/dev/null 2>&1 || true
  is '1000|5|0|0|True' "$(in_db "SELECT input_tokens, output_tokens, cache_write_tokens, cache_read_tokens,
    cost_usd = 0.003075 FROM chat_calls WHERE input_tokens = 1000 ORDER BY called_at DESC LIMIT 1")" &&
    is 'True' "$(in_db "SELECT cost_usd >= 0.003075 FROM chat_questions
      WHERE question = 'opreste-te dupa primele cuvinte' ORDER BY asked_at DESC LIMIT 1")"
}

# Stopped as soon as it has its id, before any text: saved without one.
stops_before_the_first_text() {
  flow_is_ready || return 1
  flow stop "$(question_body 'opreste-te inainte de text')" ''
  events_are 'false|Stopped|' "[e.some(x => x.event === 'text') && e.findIndex(x => x.event === 'text') < e.findIndex(x => x.stop),
    answer.outcome, answer.text].join('|')"
}

# The client leaves at "Da: "; the stand-in writes the rest 3 s later, and the answer is saved whole.
leaving_does_not_stop() {
  flow_is_ready || return 1
  flow leave "$(question_body 'pleaca inainte de capat')"
  events_are 'started,text' "$kinds" || return 1
  attempts=0
  until [ -n "$(in_db "SELECT outcome FROM chat_questions WHERE question = 'pleaca inainte de capat'")" ]; do
    attempts=$((attempts + 1))
    [ "$attempts" -le 40 ] || {
      echo "nothing saved 20 s after the asker left"
      return 1
    }
    sleep 0.5
  done
  is 'Answered|Da: ALFA-1 e despre migrare.' "$(in_db "SELECT outcome, answer FROM chat_questions
    WHERE question = 'pleaca inainte de capat'")" &&
    is '' "$(seen "r.filter(x => x.closed === 'pleaca').map(x => x.closed).join()")" &&
    file_has "$api_log" 'The asker left while the chat' 'goes on to its end and is saved'
}

# docs/SPEC.md §28.5: the error with the status's ProblemDetails, and nothing saved.
failure_midway_saves_nothing() {
  flow_is_ready || return 1
  flow read "$(question_body 'cade la jumatate de raspuns')"
  events_are 'started,text,error|503|Chat.ModelFailed|true|false' "[$kinds, e.at(-2).data.status,
    e.at(-2).data.code, Boolean(e.at(-2).data.correlationId), JSON.stringify(e.at(-2).data).includes('jumatate')].join('|')" &&
    is 0 "$(in_db "SELECT count(*) FROM chat_questions WHERE question = 'cade la jumatate de raspuns'")"
}

# docs/SPEC.md §28.6: without the header, the whole answer as JSON, the stand-in asked without a stream.
whole_without_the_header() {
  flow_is_ready || return 1
  status_is 200 "$(as "$admin_token" POST /api/chat/answers "$(question_body 'ce stii despre ALFA-1, intreg')")" ||
    return 1
  grep -qi '^Content-Type: application/json' "$scratch/headers" || {
    cat "$scratch/headers"
    return 1
  }
  is 'Answered|ALFA-1 este despre migrarea facturilor vechi.|ALFA-1' \
    "$(json "[b.outcome, b.text, b.sources.map(s => s.key).join()].join('|')")" &&
    is 'false,false' "$(seen "r.filter(x => 'stream' in x).slice(-2).map(x => x.stream).join()")"
}

# Refused before it flows: its status and ProblemDetails, as without the header, and no event.
refused_is_its_status() {
  flow_is_ready || return 1
  long=$(printf '%1001s' '' | tr ' ' 'a')
  flow read "$(question_body "$long")"
  events_are '400|application/problem+json|false' \
    "[e[0].status, e[0].type.split(';')[0], e.some(x => x.event)].join('|')" || return 1
  flow read "$(question_body 'ce stii' 0193a3c0-0000-7000-8000-00000000dead)"
  events_are '404|Chat.ConversationNotFound' "[e[0].status, JSON.parse(e[1].body).code].join('|')"
}

# An answer that ended, or no answer, isn't stopped: 404 Chat.AnswerNotFound.
stop_after_the_end_is_404() {
  flow_is_ready || return 1
  [ -f "$scratch/events-whole" ] || flows_in_pieces >/dev/null 2>&1
  cp "$scratch/events-whole" "$scratch/events" || return 1
  ended=$(events "e[1].data.answerId")
  status_is 404 "$(as "$admin_token" POST "/api/chat/answers/$ended/stop")" &&
    is Chat.AnswerNotFound "$(body_field code)" &&
    status_is 404 "$(as "$admin_token" POST /api/chat/answers/0193a3c0-0000-7000-8000-00000000dead/stop)"
}

# docs/SPEC.md §28.8: how it flowed, in figures; no question, no text and no key.
log_counts_the_pieces() {
  flow_is_ready || return 1
  file_has "$api_log" 'The chat' 'answer flowed in' 'pieces, the first after' &&
    for text in 'opreste-te' 'pleaca inainte' 'jumatate' 'Lucreaza' 'Pădure' 'ALFA-1 e despre' 'Ma uit' \
      "$chat_key" "$probe_key"; do
      lacks "$text" "$api_log" || return 1
    done
}

task_2() {
  echo "35.2 The answer flowing, on the real API against a stand-in that streams"
  check "Docker is running" docker_is_running
  check "the answer's id comes first, then its pieces, well before the whole answer with its sources" flows_in_pieces
  check "the stream's headers say not to gather it, and the stand-in is asked to stream every round" says_not_to_gather
  check "text written before a call for tools comes, then goes with a reset" takes_back_text_before_tools
  check "an alias written over three pieces reaches the client as the user's name" alias_reaches_as_the_name
  check "Oprește closes the model's call, and what came is saved as Stopped with its source" stops_and_saves_what_came
  check "the stopped call's row has the tokens read from its start and those written from its text, and their cost" \
    stopped_call_has_its_row
  check "stopped before the first text, the answer is saved without one" stops_before_the_first_text
  check "the asker leaving doesn't stop the answer, which is saved whole, and the log says so" leaving_does_not_stop
  check "the model failing midway ends with the error and its code, and saves nothing" failure_midway_saves_nothing
  check "without Accept: text/event-stream the answer comes whole, as JSON" whole_without_the_header
  check "a question refused before it flows is its status, with its ProblemDetails" refused_is_its_status
  check "a stop after the end, or for no answer, is 404 Chat.AnswerNotFound" stop_after_the_end_is_404
  check "the log counts the pieces, and holds no question, no text and no key" log_counts_the_pieces
}

# ---- Task 3: nginx.

# Once, in the exact location of the answers, nowhere else.
nginx_passes_the_answers_on() {
  conf=$web/nginx-app.conf
  node -e "
    const s = require('fs').readFileSync(process.argv[1], 'utf8');
    const answers = s.indexOf('location = /api/chat/answers {');
    const fail = (why) => { console.log(why); process.exit(1); };
    if (answers < 0) fail('no location for the answers');
    const block = s.slice(answers, s.indexOf('}', answers));
    if (!block.includes('proxy_buffering off;')) fail('the answers are gathered');
    if ((s.match(/proxy_buffering/g) || []).length !== 1) fail('proxy_buffering elsewhere too');
  " "$(native "$conf")" &&
    lacks 'proxy_buffering' $web/nginx.conf $web/nginx.prod.conf
}

on_network() {
  docker network inspect "$network" >/dev/null 2>&1 || docker network create --label "$run_id" "$network" >/dev/null
}

# A stand-in for the API, under the name nginx looks for, that streams four events 0.6 s apart on any route, without
# X-Accel-Buffering: only nginx's own configuration may pass them on.
start_streaming_api() {
  on_network || return 1
  docker run -d --label "$run_id" --name "$run_id-api" --network "$network" --network-alias api node:22-alpine node -e '
    require("http").createServer((request, response) => {
      request.resume();
      request.on("end", async () => {
        response.writeHead(200, { "Content-Type": "text/event-stream; charset=utf-8", "Cache-Control": "no-cache" });
        for (let piece = 0; piece < 4; piece++) {
          if (piece > 0) await new Promise((resolve) => setTimeout(resolve, 600));
          response.write("event: text\ndata: {\"text\":\"bucata " + piece + "\"}\n\n");
        }
        response.end();
      });
    }).listen(8080);
  ' >/dev/null
}

# nginx as the image has it: its base image, the server of nginx.conf and the shared part it includes.
start_web() {
  [ -n "${web_url:-}" ] && return 0
  start_streaming_api || return 1
  image=$(sed -n 's/^FROM \(nginx:[^ ]*\) AS runtime$/\1/p' $web/Dockerfile)
  [ -n "$image" ] || {
    echo "no nginx image in frontend/Dockerfile"
    return 1
  }
  docker run -d --label "$run_id" --name "$run_id-web" --network "$network" -p 127.0.0.1::80 \
    -v "$(native "$PWD/$web/nginx.conf"):/etc/nginx/conf.d/default.conf:ro" \
    -v "$(native "$PWD/$web/nginx-app.conf"):/etc/nginx/kanabol-app.conf:ro" "$image" >/dev/null || return 1
  web_url="http://$(docker port "$run_id-web" 80/tcp | head -n 1)"
  # Docker's proxy takes the connection before nginx listens and resets it: a reset is retried too.
  curl -sS -o /dev/null --retry 15 --retry-all-errors --retry-delay 1 "$web_url/" || {
    docker logs "$run_id-web" 2>&1 | tail -n 10
    web_url=
    return 1
  }
  mkdir -p "$stand_in_dir"
  cat >"$stand_in_dir/pieces.js" <<'JS'
const [url] = process.argv.slice(2);
const started = Date.now();
(async () => {
  const response = await fetch(url, { method: 'POST', headers: { Accept: 'text/event-stream', 'Accept-Encoding': 'gzip' }, body: '{}' });
  const reader = response.body.getReader();
  let first = null;
  let bytes = 0;
  for (;;) {
    const { done, value } = await reader.read();
    if (done) break;
    if (first === null) first = Date.now() - started;
    bytes += value.length;
  }
  console.log([first, Date.now() - started, response.headers.get('content-encoding') || 'none', bytes].join(' '));
})();
JS
}

# When the first bytes came and the last, through nginx: "first end encoding bytes".
timed_through_nginx() { # timed_through_nginx <path>
  node "$(native "$stand_in_dir/pieces.js")" "$web_url$1" | tr -d '\r'
}

# The answers' first piece at once, the rest as they come; another route gathered until the end.
nginx_streams_the_answers() {
  start_web || return 1
  read -r first end encoding bytes <<EOF
$(timed_through_nginx /api/chat/answers)
EOF
  echo "/api/chat/answers: first bytes after $first ms, the end after $end ms, $encoding, $bytes bytes" >&2
  [ "${end:-0}" -ge 1700 ] && [ "${first:-99999}" -le 600 ] && is none "$encoding" || {
    echo "the answers: first after $first ms, the end after $end ms, $encoding"
    return 1
  }
}

nginx_gathers_other_routes() {
  start_web || return 1
  read -r first end encoding bytes <<EOF
$(timed_through_nginx /api/projects)
EOF
  echo "/api/projects: first bytes after $first ms, the end after $end ms" >&2
  [ "${end:-0}" -ge 1700 ] && [ "${first:-0}" -ge $((end - 300)) ] || {
    echo "another route: first after $first ms, the end after $end ms, so nginx didn't gather it and the check above proves nothing"
    return 1
  }
}

task_3() {
  echo "35.3 nginx passes the answer's pieces on"
  check "nginx-app.conf turns proxy_buffering off on /api/chat/answers alone" nginx_passes_the_answers_on
  check "Docker is running" docker_is_running
  check "through nginx, the answer's first piece comes at once, not gzipped, the rest as written" \
    nginx_streams_the_answers
  check "through nginx, another route of the API gets the same pieces only at the end" nginx_gathers_other_routes
}

# ---- Task 4: the documents.

the_spec_names_this_script() {
  file_has docs/SPEC.md '`scripts/check-chat-stream.sh`, pus într-un shard din `scripts/ci-plan.sh`' &&
    [ "$(grep -c 'check-chat-stream.sh' docs/SPEC.md)" -ge 3 ] || {
    echo "docs/SPEC.md §28.10 and §14.7 don't name check-chat-stream.sh with what it needs"
    return 1
  }
}

this_script_has_a_shard() {
  sed -n "/^full_shards='/,/^'\$/p" scripts/ci-plan.sh | grep -qE '(=| )check-chat-stream( |$)'
}

# §24.3, the page's question and answer, has the answer flowing, which group 29 had whole.
the_spec_has_the_page_flowing() {
  sed -n '/^### 24.3/,/^### 24.4/p' docs/SPEC.md >"$scratch/spec-24-3"
  file_has "$scratch/spec-24-3" 'Răspunsul curge pe ecran' '„Oprește”' '`Stopped`' 'legătura pierdută după primul text' &&
    lacks 'Răspunsul nu curge pe ecran' "$scratch/spec-24-3"
}

the_notes_name_this_script() {
  in_file 'scripts/check-chat-stream.sh' .claude/rules/backend-checks.md &&
    file_has .claude/rules/backend-chat.md 'scripts/check-chat-stream.sh' 'POST /api/chat/answers/{id}/stop' &&
    file_has "$backend_notes" 'ChatAnswers' 'AnswerPieces' 'X-Accel-Buffering' 'Chat.AnswerNotFound' &&
    in_file 'scripts/check-chat-stream.sh' .claude/rules/frontend-checks.md &&
    file_has .claude/rules/frontend-chat.md 'scripts/check-chat-stream.sh' 'serverSentEvents' 'Oprește' 'answerEvents' &&
    file_has frontend/CLAUDE.md 'without buffering them (§28.6)'
}

the_release_lists_the_new_screenshot() {
  file_has scripts/check-release.sh '7.10-chat-curge'
}

task_4() {
  echo "35.4 The documents"
  check "scripts/check-chat-stream.sh is tracked and executable" tracked_and_executable scripts/check-chat-stream.sh
  check "docs/SPEC.md §28.10 and §14.7 name this script" the_spec_names_this_script
  check "this script is in a shard of scripts/ci-plan.sh" this_script_has_a_shard
  check "docs/SPEC.md §24.3 has the answer flowing on the page, its stop and the lost connection" \
    the_spec_has_the_page_flowing
  check "the notes name this script, the stop, the answers that flow and the events" the_notes_name_this_script
  check "scripts/check-release.sh lists the screenshot 7.10-chat-curge" the_release_lists_the_new_screenshot
}

# ---- Task 5: the page.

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
  spec_names "$chat_web/chat-page.spec.ts" 'grows under the question, busy and unannounced, then is whole at its end' \
    'takes the question to the top at the first text, with room under it, until the next question' \
    'takes the text away on a reset, and waits again' \
    'stops the answer by its id, once, and the answer ends with what came and its note' \
    'waits for the answer to have its id when pressed at once' \
    'takes no stop from the second click of a double click on Trimite' \
    'does not stop the answer when the page goes' \
    'puts the question back when the model fails midway, and the text goes' \
    'keeps the question with its note when the connection breaks after the first text' \
    'puts the question back when the connection breaks before the first text' &&
    spec_names "$chat_web/chat-answer.spec.ts" 'shows its text, its sources and its note' \
      'says when it stopped before its first text, without sources' &&
    spec_names "$chat_web/chat-api.spec.ts" 'asks for the events, and gives each as soon as it is whole' \
      'fails with the ProblemDetails of a question refused before it flows' 'stops an answer quietly' \
      'keeps what follows the last whole event, and skips an event it does not know'
}

# The page's own files, read as one text, their whitespace one space, since a template wraps a sentence; the specs,
# which say the same words, aren't in it.
page_text() {
  find "$chat_web" \( -name '*.ts' -o -name '*.html' \) ! -name '*.spec.ts' ! -name '*-testing.ts' -exec cat {} + |
    tr '\r\n\t' '   ' | tr -s ' ' >"$scratch/page-text"
}

# docs/UI_UX_SPEC.md §7.10 of group 35, word for word where it gives the words.
the_texts_follow_the_ui_spec() {
  page_text
  for words in 'Oprește' '<mat-icon>stop</mat-icon>' 'Ai oprit răspunsul aici.' \
    'Ai oprit răspunsul înainte să înceapă.' 'stop_circle' 'cloud_off' 'Răspuns oprit.' 'Răspuns primit.' \
    'S-a pierdut legătura cu serverul. Răspunsul se termină acolo și apare în conversație: reîncarcă pagina peste puțin.' \
    'aria-busy="true"' 'Caută în task-uri…'; do
    grep -qF -- "$words" "$scratch/page-text" || {
      echo "the page doesn't say: $words"
      return 1
    }
  done
  file_has "$chat_web/models.ts" "'Stopped'" "kind: 'started'" "kind: 'reset'"
}

# docs/SPEC.md §28.6: through HttpClient and its interceptors, as events with their progress; never EventSource.
read_through_http_client() {
  file_has $web/src/app/core/api/api-client.ts "Accept: 'text/event-stream'" "observe: 'events'" \
    'reportDownloadProgress: true' "responseType: 'text'" &&
    file_has "$chat_web/chat-api.ts" 'this.api.stream(' 'partialText' &&
    ! grep -rlF 'new EventSource' $web/src --include='*.ts' || {
    echo "something opens an EventSource"
    return 1
  }
}

# docs/UI_UX_SPEC.md §7.10: "Oprește" has no spinner, which "Trimite" had until group 35.
no_spinner() {
  lacks 'spinner' "$chat_web/chat-page.html" "$chat_web/chat-page.scss" "$chat_web/chat-page.ts"
}

frontend_lint_is_clean() {
  (cd "$web" && npx ng lint) >"$scratch/lint.log" 2>&1 || {
    plain "$scratch/lint.log" | tail -n 20
    return 1
  }
}

frontend_formatting_is_clean() {
  (cd "$web" && npx prettier --check src/app/features/chat src/app/core/api)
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

task_5() {
  echo "35.5 The page"
  check "the specs name the rules: the text growing, the reset, the stop, leaving, the failures and the notes" \
    the_specs_name_the_rules
  check "the chat's specs pass" specs_pass 'src/app/features/chat/*.spec.ts' 137
  check "the texts follow docs/UI_UX_SPEC.md §7.10 of group 35" the_texts_follow_the_ui_spec
  check "the answer is read through HttpClient, as events with their progress, never EventSource" \
    read_through_http_client
  check "\"Oprește\" has no spinner" no_spinner
  check "the lint is clean" frontend_lint_is_clean
  check "the chat's formatting is clean" frontend_formatting_is_clean
  check "the production build passes" built
  check "the build warns of no style of the chat" the_build_warns_of_no_chat_style
  [ -f "$scratch/build.log" ] && printf '        %s\n' "$(plain "$scratch/build.log" | grep -F 'Initial total' | tr -s ' ')"
}

# ---- Task 6: the review.

the_review_tells_of_the_flow() {
  section=$(sed -n '/^## Grupul 35: răspunsul care curge pe ecran/,/^## /p' docs/ui-review.md)
  [ -n "$section" ] || {
    echo "docs/ui-review.md has no section '## Grupul 35: răspunsul care curge pe ecran'"
    return 1
  }
  for words in 'axe-core' 'Oprește' 'Ai oprit răspunsul aici.' 'S-a pierdut legătura cu serverul' \
    '7.10-chat-curge' 'aria-busy' 'Light' 'Dark' 'ng serve'; do
    printf '%s' "$section" | grep -qF -- "$words" || {
      echo "group 35's section of docs/ui-review.md doesn't say: $words"
      return 1
    }
  done
}

png_size() { # png_size <file>: its width x height, from the IHDR chunk
  node -e "const b = require('fs').readFileSync(process.argv[1]);
    if (b.toString('latin1', 1, 4) !== 'PNG' || b.toString('latin1', 12, 16) !== 'IHDR') process.exit(1);
    console.log(b.readUInt32BE(16) + 'x' + b.readUInt32BE(20));" "$(native "$1")"
}

the_screenshots_are_there() {
  for scheme in light dark; do
    file="docs/screens/7.10-chat-curge-$scheme.png"
    git ls-files --error-unmatch "$file" >/dev/null 2>&1 || {
      echo "$file is missing or not tracked"
      return 1
    }
    is 1440x900 "$(png_size "$file")" || return 1
  done
  ! cmp -s docs/screens/7.10-chat-curge-light.png docs/screens/7.10-chat-curge-dark.png || {
    echo "7.10-chat-curge is the same picture in both themes"
    return 1
  }
}

task_6() {
  echo "35.6 The review"
  check "docs/ui-review.md tells of axe-core on the answer as it flows, stopped and lost, for group 35" \
    the_review_tells_of_the_flow
  check "the screenshots 7.10-chat-curge, light and dark, are 1440x900 and unlike each other" the_screenshots_are_there
}

tasks=${*:-1 2 3 4 5 6}
for task in $tasks; do
  case "$task" in
    1) task_1 ;;
    2) task_2 ;;
    3) task_3 ;;
    4) task_4 ;;
    5) task_5 ;;
    6) task_6 ;;
    *)
      echo "No task $task: there are 1 to 6."
      failures=$((failures + 1))
      ;;
  esac
done

if [ "$failures" -gt 0 ]; then
  echo "$failures check(s) failed."
  exit 1
fi
echo "All checks passed."
