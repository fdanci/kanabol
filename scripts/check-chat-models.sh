#!/bin/sh
# Acceptance checks for the chat's several models (group 33 in the project's Tasks.md; docs/SPEC.md §25, §14.7;
# docs/UI_UX_SPEC.md §7.7, §7.9, §7.10, §7.11). The tests and the specs hold the rules, so these checks run them,
# and add what they can't see: the list checked at start, the real API with its model and effort reaching a
# stand-in, the conversations' models over restarts, the costs against the rows, the pages' build, the
# screenshots and the review.
#
# Usage: scripts/check-chat-models.sh [task-number...]    (no arguments: every task)
# Exits non-zero if any check fails. What each task does, and needs:
#   1  the list at start: the tests of group 33, then the real API in Production stopped by a slot filled by half,
#      an id twice, a price missing and an unknown effort, each message naming the setting with its place and
#      holding neither its value nor a key; compose.yaml and .env.example with the three slots and without the
#      one model of before. Docker, PostgreSQL with pgvector.
#   2  the chat on the real API, with three models, its clients sent to stand-ins for Azure and for the chat
#      model in Node, the second keeping each request's model and effort: the costs of each model at zero first;
#      the status with the list and the default; a new conversation on the first model, then, once the Admin
#      chose another in the settings, on that one, and on the one chosen with the question; a started
#      conversation keeping its model; one from before group 33 taking the default; 403 for someone without
#      chat.choose_model, who still asks on the default and can't read or change the settings; 400 on an
#      unknown model and on a model with a conversation, nothing saved; each call's cost at its own model's
#      prices; the costs by model against the rows, a model outside the list by its id. Then started again
#      without the third model: its conversation takes the default, and its calls go on a row without a name.
#      Then with the chat off: the settings and the status empty, 409 on a change, a saved conversation still
#      naming its model. The logs name the models and hold no question and no key. Docker, PostgreSQL with
#      pgvector, Node.
#   3  the pages: the specs, named after the rules (the card in the settings, the model on the chat page, the
#      costs by model, the permission on the roles screen) and passing; the texts of docs/UI_UX_SPEC.md §7.7,
#      §7.9, §7.10 and §7.11; no money on the chat page; no feature importing another; lint, formatting and the
#      production build warning of no style of this group. Only the packages that scripts/setup.sh installs.
#   4  the screenshots and the review: 7.9-setari-generale, 7.10-chat and 7.11-costuri-chat in docs/screens/,
#      light and dark, 1440x900, the two unlike each other; docs/ui-review.md telling of axe-core on them in
#      both themes, for group 33. Only the files, and Node.
#   5  the documents: docs/SPEC.md §25.9 and §14.7 name this script, which is in a shard of scripts/ci-plan.sh;
#      docs/deploy.md moves the model of before into the first slot; the checks' notes name this script. Only
#      the files.
#
# PostgreSQL means one with the pgvector extension installed, whose user may create databases, with its
# connection string in KANABOL_CHECK_DB or else in the API's user secrets (ConnectionStrings:Default); each
# run works in its own database, kanabol_chat_models_check_<pid>, and drops it. Docker runs the tests' own
# PostgreSQL. The real API listens on port 5306, the stand-in for Azure on 5307 and the stand-in for the chat
# model on 5308. Nothing here calls a real model.

set -u
cd "$(git rev-parse --show-toplevel)" || exit 2
# In the full gate, the build, tests and lint scripts/gate-prepare.sh did once (docs/SPEC.md §14.7).
[ -n "${KANABOL_GATE_CACHE:-}" ] && . scripts/gate-reuse.sh

# Shells opened before Docker Desktop was installed don't have it on the PATH.
command -v docker >/dev/null 2>&1 || PATH="$PATH:/c/Program Files/Docker/Docker/resources/bin"
docker() {
  MSYS_NO_PATHCONV=1 command docker "$@"
}

failures=0
scratch=$(mktemp -d)
check_db="kanabol_chat_models_check_$$"
api_dir=backend/src/Kanabol.Api
api_port=5306
API_URL="http://127.0.0.1:$api_port"
api_log="$scratch/api.log"
api_pid=
api_environment=
admin_connection=
stand_in_port=5307
stand_in_pid=
stand_in_dir="$scratch/stand-in"
chat_port=5308
chat_pid=
# Every request the stand-in for the chat model got, one JSON a line: its question, model and effort.
chat_requests="$stand_in_dir/chat-requests"

web=frontend
app=$web/src/app
chat_web=$app/features/chat
settings_web=$app/features/settings

admin_email=admin@kanabol.local
admin_password=only-for-these-checks
new_admin_password='alta parola pentru verificari'
initial_password='o parola de inceput'
chat_password='alta parola pentru chat'
probe_key=probe-key-that-no-log-may-hold
chat_key=chat-key-that-no-log-may-hold
monthly_limit=50

# The three models, as .env.example gives them, each with an effort of its own, so the stand-in tells them
# apart: id|name|effort|input|output|cache write|cache read, in dollars a million tokens.
haiku='claude-haiku-5-5|Haiku 5.5|low|0.10|0.50|0.125|0.01'
sonnet='claude-sonnet-5-5|Sonnet 5.5|xhigh|2|10|2.50|0.10'
opus='claude-opus-5-5|Opus 5.5|medium|4|20|5|0.20'
# A model a call of before was on, which the list doesn't have.
gone_model=claude-opus-4-8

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

tracked() {
  git ls-files --error-unmatch "$1" >/dev/null 2>&1
}

in_file() { # in_file <text> <file>
  grep -qF -- "$1" "$2"
}

lacks() { # lacks <extended regex> <file...>: none of them holds it
  pattern=$1
  shift
  ! grep -nE -- "$pattern" "$@"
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

tracked_and_executable() { # tracked_and_executable <file>
  is 100755 "$(git ls-files -s -- "$1" | cut -c1-6)"
}

docker_is_running() {
  docker info --format '{{.ServerVersion}}'
}

plain() { # plain <file>: without the terminal's colors
  sed 's/\x1b\[[0-9;]*m//g' "$1"
}

field() { # field <model> <place>: one field of a model's line above, from 1
  printf '%s' "$1" | cut -d'|' -f"$2"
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
  # Kept only once the database is made, so a refusal is said again by the next check instead of hiding.
  postgres_connection=$(printf '%s' "$base_connection" | sed 's/Database=[^;]*/Database=postgres/')
  sql "$postgres_connection" "CREATE DATABASE $check_db" || return 1
  admin_connection=$postgres_connection
}

connection_to() { # connection_to <database>
  printf '%s' "$base_connection" | sed "s/Database=[^;]*/Database=$1/"
}

in_db() { # in_db <statement>: its rows, as sql prints them
  sql "$(connection_to "$check_db")" "$1" | tr -d '\r'
}

launch_api() { # launch_api <log> [NAME=value...]: the API on this run's database, in Production
  log=$1
  shift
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
  ) >"$log" 2>&1 &
  started_pid=$!
}

api_is_built() {
  [ -f "$scratch/api-built" ] && return 0
  dotnet build "$api_dir/Kanabol.Api.csproj" --nologo -v q || return 1
  touch "$scratch/api-built"
}

# The API with the settings given as NAME=value. Other settings than the running one's start it again.
start_api() { # start_api [NAME=value...]
  wanted="$*"
  [ -n "$api_pid" ] && [ "$api_environment" = "$wanted" ] && return 0
  stop_api
  need_database && api_is_built || return 1
  launch_api "$api_log" "$@"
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

code_is() { # code_is <expected status> <expected code> <actual status>
  status_is "$1" "$3" || return 1
  in_file "\"code\":\"$2\"" "$scratch/body" || {
    echo "no code $2 in the answer:"
    cat "$scratch/body"
    return 1
  }
}

# The first admin past the forced password change. The token, signed with the same secret, holds across
# restarts of the API. The Admin role has every permission, chat.choose_model and settings.manage among them.
admin_is_ready() {
  [ -n "${admin_token:-}" ] && return 0
  [ -n "${api_pid:-}" ] || models_api_is_up || return 1
  status_is 200 "$(login "$admin_email" "$admin_password")" || return 1
  first_token=$(body_field accessToken)
  status_is 200 "$(as "$first_token" POST /api/auth/change-password \
    "{\"currentPassword\":\"$admin_password\",\"newPassword\":\"$new_admin_password\"}")" || return 1
  admin_token=$(body_field accessToken)
  [ -n "$admin_token" ]
}

# ---- The stand-ins, as scripts/check-chat-page.sh has them, the chat model's keeping what it was asked on.

# Azure's embeddings endpoint, as the SDK calls it: one small vector for any text, in base64 when asked, and
# its usage.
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
    const vector = [1, 0, 0, 0, 0.1];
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
  node "$(native "$stand_in_dir/azure.js")" "$stand_in_port" >"$stand_in_dir/azure.log" 2>&1 &
  stand_in_pid=$!
  up "http://127.0.0.1:$stand_in_port/" "$stand_in_pid" "$stand_in_dir/azure.log"
}

# The Messages API, as the SDK calls it: a question gets a request for search_tasks with the question as its
# text, and the conversation that ends in its results a short text, on the model asked, with the four kinds of
# tokens in every call, so each of the model's prices counts. Each request's question, model and effort
# (output_config.effort) go to chat-requests.
chat_stand_in_is_up() {
  [ -n "$chat_pid" ] && kill -0 "$chat_pid" 2>/dev/null && return 0
  mkdir -p "$stand_in_dir"
  cat >"$stand_in_dir/chat.js" <<'JS'
const http = require('http');
const fs = require('fs');
const [port, kept] = process.argv.slice(2);
const text = (content) => (typeof content === 'string' ? content : content.map((block) => block.text || '').join(''));
// The question asked now: the last of the person's messages that isn't tool results. The conversation's earlier
// questions and answers may come before it (SPEC section 26.7).
const questionOf = (messages) => text(messages.filter((message) => message.role === 'user'
  && !(Array.isArray(message.content) && message.content.some((block) => block.type === 'tool_result'))).at(-1).content);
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
    const question = questionOf(request.messages);
    const effort = request.output_config ? request.output_config.effort : null;
    fs.appendFileSync(kept, JSON.stringify({ question, model: request.model, effort }) + '\n');
    const last = request.messages[request.messages.length - 1];
    const results = Array.isArray(last.content) && last.content.some((block) => block.type === 'tool_result');
    const content = results
      ? [{ type: 'text', text: `Raspuns de la ${request.model}: n-am gasit nimic in task-uri.`, citations: null }]
      : [{ type: 'tool_use', id: `toolu_${made + 1}`, name: 'search_tasks', input: { query: question }, caller: { type: 'direct' } }];
    res.writeHead(200, { 'content-type': 'application/json' });
    res.end(JSON.stringify({
      id: `msg_${++made}`,
      type: 'message',
      role: 'assistant',
      model: request.model,
      content,
      stop_reason: results ? 'end_turn' : 'tool_use',
      stop_sequence: null,
      usage: { input_tokens: Math.ceil(body.length / 4), output_tokens: results ? 30 : 20, cache_creation_input_tokens: 300, cache_read_input_tokens: 200 },
    }));
  });
}).listen(Number(port), '127.0.0.1');
JS
  node "$(native "$stand_in_dir/chat.js")" "$chat_port" "$(native "$chat_requests")" >"$stand_in_dir/chat.log" 2>&1 &
  chat_pid=$!
  up "http://127.0.0.1:$chat_port/" "$chat_pid" "$stand_in_dir/chat.log"
}

up() { # up <address> <process id> <log>: waits for a stand-in to answer
  attempts=0
  until curl -s -o /dev/null "$1"; do
    attempts=$((attempts + 1))
    [ "$attempts" -le 40 ] && kill -0 "$2" 2>/dev/null || {
      cat "$3"
      return 1
    }
    sleep 0.25
  done
}

# The API with the vectorization and the chat on, each sent to its stand-in, with the models given, in that
# order, then any other setting: the chat stays on unless one says Chat__Enabled=false.
models_api_is_up() { # models_api_is_up [model...] [-- NAME=value...]
  stand_in_is_up && chat_stand_in_is_up || return 1
  [ "$#" -eq 0 ] && set -- "$haiku" "$sonnet" "$opus"
  place=0
  listed=
  while [ "$#" -gt 0 ] && [ "$1" != -- ]; do
    listed="$listed|$1"
    shift
  done
  [ "$#" -gt 0 ] && shift
  more="$*"
  # The models become settings one by one, their names holding a space.
  set -- Embeddings__Enabled=true Embeddings__Model=probe-model Embeddings__UsdPerMillionTokens=0.02 \
    Embeddings__Azure__Endpoint="http://127.0.0.1:$stand_in_port" Embeddings__Azure__Deployment=probe-deployment \
    Embeddings__Azure__ApiKey=$probe_key Embeddings__Interval=01:00:00 \
    Chat__MonthlyLimitUsd="$monthly_limit" Chat__MaxToolRounds=2 \
    Chat__Anthropic__Endpoint="http://127.0.0.1:$chat_port" Chat__Anthropic__ApiKey=$chat_key
  rest=${listed#|}
  while [ -n "$rest" ]; do
    model=$(printf '%s' "$rest" | cut -d'|' -f1-7)
    set -- "$@" "Chat__Models__${place}__Id=$(field "$model" 1)" "Chat__Models__${place}__Name=$(field "$model" 2)" \
      "Chat__Models__${place}__Effort=$(field "$model" 3)" \
      "Chat__Models__${place}__InputUsdPerMillionTokens=$(field "$model" 4)" \
      "Chat__Models__${place}__OutputUsdPerMillionTokens=$(field "$model" 5)" \
      "Chat__Models__${place}__CacheWriteUsdPerMillionTokens=$(field "$model" 6)" \
      "Chat__Models__${place}__CacheReadUsdPerMillionTokens=$(field "$model" 7)"
    place=$((place + 1))
    rest=$(printf '%s' "$rest" | cut -s -d'|' -f8-)
  done
  case " $more " in
    *' Chat__Enabled=false '*) set -- "$@" $more ;;
    *) set -- "$@" Chat__Enabled=true $more ;;
  esac
  start_api "$@"
}

ask() { # ask <token> <question> [more JSON fields]: the answer in the scratch folder, prints the status
  as "$1" POST /api/chat/answers "{\"question\":\"$2\",\"includeArchived\":false${3:+,$3}}"
}

# Every request the stand-in got for a question was on that model, with that effort, and there was one.
asked_on() { # asked_on <words of the question> <model id> <effort>
  node -e "
    const [file, words, model, effort] = process.argv.slice(1);
    const fs = require('fs');
    const all = fs.existsSync(file) ? fs.readFileSync(file, 'utf8').split('\n').filter(Boolean).map(JSON.parse) : [];
    const asked = all.filter((one) => one.question.includes(words));
    const wrong = asked.filter((one) => one.model !== model || one.effort !== effort);
    if (asked.length === 0 || wrong.length > 0) {
      console.log('for \"' + words + '\" the stand-in got: ' + JSON.stringify(asked));
      process.exit(1);
    }" "$(native "$chat_requests")" "$1" "$2" "$3"
}

never_asked() { # never_asked <words of the question>: no request with them reached the stand-in
  ! grep -qF -- "$1" "$chat_requests" 2>/dev/null || {
    echo "the stand-in got \"$1\""
    return 1
  }
}

# What a refusal could have saved: the conversations, the questions and the calls, counted.
saved_so_far() {
  in_db "SELECT concat_ws('/', (SELECT count(*) FROM chat_conversations), (SELECT count(*) FROM chat_questions),
    (SELECT count(*) FROM chat_calls))"
}

read_conversation() { # read_conversation <id>: the conversation in the scratch folder, prints the status
  as "$admin_token" GET "/api/chat/conversations/$1"
}

# A conversation's model in the table, and the models of its questions in the order they were asked; NULL as -.
models_in_db() { # models_in_db <conversation id>
  in_db "SELECT coalesce(c.model, '-') || '|' || string_agg(coalesce(q.model, '-'), ',' ORDER BY q.asked_at)
    FROM chat_conversations c JOIN chat_questions q ON q.conversation_id = c.id WHERE c.id = '$1' GROUP BY c.model"
}

# The same, as the API reads the conversation: its model and its questions' models, each id=name.
models_read() {
  json "[b.model ? b.model.id + '=' + b.model.name : '-', b.questions.map(q => q.model ? q.model.id + '=' + q.model.name : '-').join(',')].join('|')"
}

# ---- Task 1: the list at start.

models_tests_pass() {
  tests_pass Kanabol.Domain.Tests "$(classes ChatSettingsTests ChatConversationTests ChatQuestionTests PermissionsTests)" 39 || return 1
  tests_pass Kanabol.Application.Tests \
    "$(classes ChatOptionsTests FakeChatModelTests AnthropicChatModelTests AskChatModelTests ChatStatusTests ChatCostsByModelTests ChatModelSettingsHandlerTests ChatConversationPersistenceTests)" 158 || return 1
  tests_pass Kanabol.Api.Tests \
    "$(classes ChatModelSettingsEndpointTests ChatEndpointTests ChatStatusEndpointTests ChatCostsEndpointTests EndpointPermissionsTests)" 53
}

# Turned on, the list is checked at start: a wrong one stops the API, and the message names the setting with
# its place, never its value, and no key.
stops_at_start() { # stops_at_start <log name> <what the log has to say> <a value it must not hold> [NAME=value...]
  stop_api
  need_database && api_is_built || return 1
  stopped_log="$scratch/$1"
  expected=$2
  value=$3
  shift 3
  launch_api "$stopped_log" Embeddings__Enabled=true Embeddings__Model=probe-model \
    Embeddings__UsdPerMillionTokens=0.02 Embeddings__Azure__Endpoint="http://127.0.0.1:$stand_in_port" \
    Embeddings__Azure__Deployment=probe-deployment Embeddings__Azure__ApiKey=$probe_key \
    Chat__Enabled=true Chat__MonthlyLimitUsd=50 Chat__Anthropic__ApiKey=$chat_key "$@"
  waited=0
  while kill -0 "$started_pid" 2>/dev/null && [ "$waited" -lt 60 ]; do
    sleep 1
    waited=$((waited + 1))
  done
  if kill -0 "$started_pid" 2>/dev/null; then
    kill "$started_pid"
    echo "the API is still running after 60 s"
    return 1
  fi
  in_file "$expected" "$stopped_log" || {
    tail -n 20 "$stopped_log"
    return 1
  }
  lacks "$value" "$stopped_log" && lacks "$chat_key" "$stopped_log" && lacks "$probe_key" "$stopped_log"
}

# The first model whole, as the slots of compose give it.
first_model() {
  printf '%s\n' Chat__Models__0__Id=claude-haiku-5-5 Chat__Models__0__Name=Haiku-de-proba Chat__Models__0__Effort=low \
    Chat__Models__0__InputUsdPerMillionTokens=0.10 Chat__Models__0__OutputUsdPerMillionTokens=0.50 \
    Chat__Models__0__CacheWriteUsdPerMillionTokens=0.125 Chat__Models__0__CacheReadUsdPerMillionTokens=0.01
}

# The second slot with only its id, as a .env that forgot the rest: its name is the first thing it misses.
a_slot_filled_by_half_stops() {
  stops_at_start half.log 'Chat:Models:1:Name is needed' claude-proba-pe-jumatate $(first_model) \
    Chat__Models__1__Id=claude-proba-pe-jumatate
}

an_id_twice_stops() {
  stops_at_start twice.log 'Chat:Models:1:Id is the id of a model before it in Chat:Models' claude-de-doua-ori \
    $(first_model | sed 's/Id=claude-haiku-5-5/Id=claude-de-doua-ori/') Chat__Models__1__Id=claude-de-doua-ori \
    Chat__Models__1__Name=Sonnet-de-proba \
    Chat__Models__1__Effort=high Chat__Models__1__InputUsdPerMillionTokens=2 \
    Chat__Models__1__OutputUsdPerMillionTokens=10 Chat__Models__1__CacheWriteUsdPerMillionTokens=2.50 \
    Chat__Models__1__CacheReadUsdPerMillionTokens=0.10
}

a_price_missing_stops() {
  stops_at_start no-price.log 'Chat:Models:0:CacheReadUsdPerMillionTokens is needed' Haiku-de-proba \
    $(first_model | grep -v CacheRead)
}

an_unknown_effort_stops() {
  stops_at_start effort.log 'Chat:Models:0:Effort must be one of low, medium, high, xhigh, max' turbo-de-proba \
    $(first_model | sed 's/Effort=low/Effort=turbo-de-proba/')
}

# compose.yaml gives the API the three slots, each with its seven values from .env, and .env.example lists them;
# neither has the one model of before (docs/SPEC.md §25.1, §13.3).
compose_has_three_slots() {
  for slot in 1 2 3; do
    place=$((slot - 1))
    for pair in Id:ID Name:NAME Effort:EFFORT InputUsdPerMillionTokens:INPUT_USD_PER_MILLION_TOKENS \
      OutputUsdPerMillionTokens:OUTPUT_USD_PER_MILLION_TOKENS \
      CacheWriteUsdPerMillionTokens:CACHE_WRITE_USD_PER_MILLION_TOKENS \
      CacheReadUsdPerMillionTokens:CACHE_READ_USD_PER_MILLION_TOKENS; do
      setting=${pair%%:*}
      variable=CHAT_MODEL_${slot}_${pair#*:}
      file_has compose.yaml "Chat__Models__${place}__$setting: \${$variable:-}" &&
        file_has .env.example "# $variable=" || return 1
    done
  done
  lacks 'Chat__Model:|Chat__(Input|Output|CacheWrite|CacheRead)UsdPerMillionTokens|CHAT_MODEL[}:=]|CHAT_MODEL:-|^#? ?CHAT_(INPUT|OUTPUT|CACHE_WRITE|CACHE_READ)_USD' \
    compose.yaml .env.example &&
    lacks 'CHAT_MODEL_4' compose.yaml .env.example
}

task_1() {
  echo "33.1 The list of models at start"
  check "Docker is running" docker_is_running
  check "group 33's tests pass, in Domain, Application and on the API" models_tests_pass
  check "a slot filled by half stops the start, naming Chat:Models:1:Name" a_slot_filled_by_half_stops
  check "an id twice stops the start, naming Chat:Models:1:Id, not the id" an_id_twice_stops
  check "a price missing stops the start, naming Chat:Models:0:CacheReadUsdPerMillionTokens" a_price_missing_stops
  check "an unknown effort stops the start, naming the efforts and not the one given" an_unknown_effort_stops
  check "compose.yaml and .env.example have the three slots of seven values, and not the model of before" \
    compose_has_three_slots
}

# ---- Task 2: the chat on the real API.

# The models in the API's answer and in SQL, compared one field at a time: ids as text, the rest as numbers.
same_rows() { # same_rows <expected> <actual>: rows apart by ',', fields by ':'
  node -e "
    const [expected, actual] = process.argv.slice(1);
    const rows = (s) => s.split(',').map((row) => row.split(':'));
    const a = rows(expected), b = rows(actual);
    const same = a.length === b.length && a.every((row, i) => row.length === b[i].length &&
      row.every((value, j) => j === 0 ? value === b[i][j] : Number(value) === Number(b[i][j])));
    if (!same) {
      console.log('expected ' + expected);
      console.log('got      ' + actual);
      process.exit(1);
    }" "$1" "$2"
}

# Each model of the chat's calls, as the API has to give them: the model, its calls, its four kinds of tokens,
# its dollars and its calls without a cost, the most expensive first, then the place in the list given, then the id.
models_in_rows() { # models_in_rows <model id...>: the list, in its order
  place="CASE model"
  at=0
  for id in "$@"; do
    place="$place WHEN '$id' THEN $at"
    at=$((at + 1))
  done
  place="$place ELSE 2147483647 END"
  listed=$(printf "('%s')," "$@" | sed 's/,$//')
  in_db "SELECT string_agg(concat_ws(':', model, calls, tin, tout, tw, tr, cost, unpriced), ',' ORDER BY cost DESC, place, model)
    FROM (SELECT m.model, count(c.id) calls, coalesce(sum(c.input_tokens), 0) tin, coalesce(sum(c.output_tokens), 0) tout,
        coalesce(sum(c.cache_write_tokens), 0) tw, coalesce(sum(c.cache_read_tokens), 0) tr,
        coalesce(sum(c.cost_usd), 0) cost, count(c.id) FILTER (WHERE c.id IS NOT NULL AND c.cost_usd IS NULL) unpriced,
        $(printf '%s' "$place" | sed 's/CASE model/CASE m.model/') place
      FROM (SELECT column1 AS model FROM (VALUES $listed) v UNION SELECT DISTINCT model FROM chat_calls) m
      LEFT JOIN chat_calls c ON c.model = m.model GROUP BY m.model) x"
}

models_said() {
  json "b.models.map(m => [m.id, m.calls, m.inputTokens, m.outputTokens, m.cacheWriteTokens, m.cacheReadTokens, m.costUsd, m.callsWithoutCost].join(':')).join(',')"
}

# GET /api/chat/costs: its models are the rows added up by model, in the order docs/SPEC.md §25.6 gives, each
# named as the list has it, empty outside it; they add up to the chat's total.
costs_by_model_are_the_rows() { # costs_by_model_are_the_rows <names, id=name,...> <model id...>
  names=$1
  shift
  admin_is_ready || return 1
  status_is 200 "$(as "$admin_token" GET /api/chat/costs)" || return 1
  same_rows "$(models_in_rows "$@")" "$(models_said)" || return 1
  is "$names" "$(json "b.models.map(m => m.id + '=' + m.name).join(',')")" &&
    is "true|true" "$(json "[b.models.reduce((n, m) => n + m.calls, 0) === b.total.chat.calls,
      Math.abs(b.models.reduce((n, m) => n + m.costUsd, 0) - b.total.chat.costUsd) < 1e-9].join('|')")"
}

# Before any question, each model of the list with its zeros, in the list's order.
costs_start_at_zero() {
  models_api_is_up && admin_is_ready || return 1
  status_is 200 "$(as "$admin_token" GET /api/chat/costs)" || return 1
  is "claude-haiku-5-5:0:0:0:0:0:0:0,claude-sonnet-5-5:0:0:0:0:0:0:0,claude-opus-5-5:0:0:0:0:0:0:0" "$(models_said)" &&
    is "Haiku 5.5,Sonnet 5.5,Opus 5.5" "$(json "b.models.map(m => m.name).join(',')")"
}

# The status of anyone with chat.use: the models by id and name, in the list's order, and the default one.
status_lists_the_models() { # status_lists_the_models <models, id=name,...> <default>
  status_is 200 "$(as "$admin_token" GET /api/chat/status)" || return 1
  is "defaultModelenabledfilesInSearchmodelsmonthlyLimitReached" "$(json "Object.keys(b).sort().join('')")" &&
    is "$1|$2" "$(json "b.models.map(m => Object.keys(m).sort().join('') === 'idname' ? m.id + '=' + m.name : 'more').join(',') + '|' + b.defaultModel")"
}

status_has_the_first_as_default() {
  models_api_is_up && admin_is_ready || return 1
  status_lists_the_models "claude-haiku-5-5=Haiku 5.5,claude-sonnet-5-5=Sonnet 5.5,claude-opus-5-5=Opus 5.5" claude-haiku-5-5
}

# Without a model, a new conversation goes to the default, here the first, before the Admin chose one.
new_on_the_first() {
  models_api_is_up && admin_is_ready || return 1
  status_is 200 "$(ask "$admin_token" 'intrebare-unu pe prestabilit')" || return 1
  old_talk=$(json "b.conversationId")
  is "claude-haiku-5-5=Haiku 5.5" "$(json "b.model.id + '=' + b.model.name")" &&
    is "claude-haiku-5-5|claude-haiku-5-5" "$(models_in_db "$old_talk")" &&
    asked_on 'intrebare-unu' claude-haiku-5-5 low
}

# The settings, for settings.manage: the list with the prices of the card, and the default; the Admin chooses
# Sonnet, which is kept with who and when, logged with the model before and after, and the status says so.
the_admin_chooses_the_default() {
  models_api_is_up && admin_is_ready || return 1
  status_is 200 "$(as "$admin_token" GET /api/settings/chat-model)" || return 1
  is "true|claude-haiku-5-5:Haiku 5.5:0.1:0.5,claude-sonnet-5-5:Sonnet 5.5:2:10,claude-opus-5-5:Opus 5.5:4:20|claude-haiku-5-5" \
    "$(json "[b.enabled, b.models.map(m => [m.id, m.name, m.inputUsdPerMillionTokens, m.outputUsdPerMillionTokens].join(':')).join(','), b.defaultModel].join('|')")" || return 1
  status_is 200 "$(as "$admin_token" PUT /api/settings/chat-model '{"defaultModel":"claude-sonnet-5-5"}')" || return 1
  is "true|claude-sonnet-5-5|3" "$(json "[b.enabled, b.defaultModel, b.models.length].join('|')")" &&
    is "claude-sonnet-5-5|True|True" "$(in_db "SELECT default_model, updated_by_id IS NOT NULL, updated_at > now() - interval '5 minutes' FROM chat_settings")" &&
    grep -F '"@mt":"Default chat model changed by {UserId} from {OldModel} to {NewModel}"' "$api_log" |
    grep -F '"NewModel":"claude-sonnet-5-5"' | grep -qE '"UserId":"[0-9a-f-]{36}"' &&
    status_lists_the_models "claude-haiku-5-5=Haiku 5.5,claude-sonnet-5-5=Sonnet 5.5,claude-opus-5-5=Opus 5.5" claude-sonnet-5-5
}

new_on_the_default_chosen() {
  models_api_is_up && admin_is_ready || return 1
  status_is 200 "$(ask "$admin_token" 'intrebare-doi pe prestabilitul ales')" || return 1
  is "claude-sonnet-5-5=Sonnet 5.5" "$(json "b.model.id + '=' + b.model.name")" &&
    is "claude-sonnet-5-5|claude-sonnet-5-5" "$(models_in_db "$(json "b.conversationId")")" &&
    asked_on 'intrebare-doi' claude-sonnet-5-5 xhigh
}

# With chat.choose_model, the Admin asks on Opus: every call of the question goes there, with Opus's effort.
new_on_one_chosen() {
  models_api_is_up && admin_is_ready || return 1
  status_is 200 "$(ask "$admin_token" 'intrebare-trei pe modelul ales' '"model":"claude-opus-5-5"')" || return 1
  chosen_talk=$(json "b.conversationId")
  is "claude-opus-5-5=Opus 5.5" "$(json "b.model.id + '=' + b.model.name")" &&
    is "claude-opus-5-5|claude-opus-5-5" "$(models_in_db "$chosen_talk")" &&
    asked_on 'intrebare-trei' claude-opus-5-5 medium
}

# The next question of that conversation stays on Opus, while the default is Sonnet.
a_started_one_keeps_its_model() {
  [ -n "${chosen_talk:-}" ] || new_on_one_chosen || return 1
  status_is 200 "$(ask "$admin_token" 'intrebare-patru tot pe opus' "\"conversationId\":\"$chosen_talk\"")" || return 1
  is "claude-opus-5-5" "$(json "b.model.id")" &&
    is "claude-opus-5-5|claude-opus-5-5,claude-opus-5-5" "$(models_in_db "$chosen_talk")" &&
    asked_on 'intrebare-patru' claude-opus-5-5 medium &&
    status_is 200 "$(read_conversation "$chosen_talk")" &&
    is "claude-opus-5-5=Opus 5.5|claude-opus-5-5=Opus 5.5,claude-opus-5-5=Opus 5.5" "$(models_read)"
}

# A conversation from groups 28 and 29, without a model, as the migration left the rows of before: its next
# question takes the default and keeps it; the question of before stays without one.
an_old_one_takes_the_default() {
  [ -n "${old_talk:-}" ] || new_on_the_first || return 1
  in_db "UPDATE chat_conversations SET model = NULL WHERE id = '$old_talk';
    UPDATE chat_questions SET model = NULL WHERE conversation_id = '$old_talk'" >/dev/null || return 1
  status_is 200 "$(read_conversation "$old_talk")" || return 1
  is "-|-" "$(models_read)" || return 1
  status_is 200 "$(ask "$admin_token" 'intrebare-cinci intr-una veche' "\"conversationId\":\"$old_talk\"")" || return 1
  is "claude-sonnet-5-5" "$(json "b.model.id")" &&
    is "claude-sonnet-5-5|-,claude-sonnet-5-5" "$(models_in_db "$old_talk")" &&
    asked_on 'intrebare-cinci' claude-sonnet-5-5 xhigh &&
    status_is 200 "$(read_conversation "$old_talk")" &&
    is "claude-sonnet-5-5=Sonnet 5.5|-,claude-sonnet-5-5=Sonnet 5.5" "$(models_read)"
}

# Someone with chat.use and without chat.choose_model: 403 with a model, nothing saved and nothing asked; without
# one, the default. The settings are settings.manage's: 403 on both routes.
needs_choose_model() {
  models_api_is_up && admin_is_ready || return 1
  status_is 201 "$(as "$admin_token" POST /api/roles '{"name":"Doar chat","permissions":["chat.use"]}')" || return 1
  chat_role=$(body_field id)
  status_is 201 "$(as "$admin_token" POST /api/users "{\"email\":\"chat@example.com\",\"displayName\":\"Radu Chat\",\"roleId\":\"$chat_role\",\"initialPassword\":\"$initial_password\"}")" || return 1
  status_is 200 "$(login chat@example.com "$initial_password")" || return 1
  forced=$(body_field accessToken)
  status_is 200 "$(as "$forced" POST /api/auth/change-password "{\"currentPassword\":\"$initial_password\",\"newPassword\":\"$chat_password\"}")" || return 1
  chat_token=$(body_field accessToken)
  before=$(saved_so_far)
  code_is 403 Auth.PermissionRequired "$(ask "$chat_token" 'intrebare-sase fara permisiune' '"model":"claude-opus-5-5"')" &&
    is "$before" "$(saved_so_far)" && never_asked 'intrebare-sase' || return 1
  status_is 200 "$(ask "$chat_token" 'intrebare-sapte fara model')" || return 1
  is "claude-sonnet-5-5" "$(json "b.model.id")" && asked_on 'intrebare-sapte' claude-sonnet-5-5 xhigh &&
    status_is 403 "$(as "$chat_token" GET /api/settings/chat-model)" &&
    status_is 403 "$(as "$chat_token" PUT /api/settings/chat-model '{"defaultModel":"claude-haiku-5-5"}')" &&
    is claude-sonnet-5-5 "$(in_db "SELECT default_model FROM chat_settings")"
}

# 400 on model alone, for a model not in the list and for a model with a conversation: nothing saved, nothing
# asked. The settings refuse a model not in the list the same way, and keep theirs.
refuses_a_wrong_model() {
  models_api_is_up && admin_is_ready || return 1
  [ -n "${chosen_talk:-}" ] || new_on_one_chosen || return 1
  before=$(saved_so_far)
  status_is 400 "$(ask "$admin_token" 'intrebare-opt pe unul necunoscut' "\"model\":\"$gone_model\"")" &&
    is model "$(json "Object.keys(b.errors).join(',')")" || return 1
  status_is 400 "$(ask "$admin_token" 'intrebare-noua cu model si conversatie' "\"model\":\"claude-haiku-5-5\",\"conversationId\":\"$chosen_talk\"")" &&
    is model "$(json "Object.keys(b.errors).join(',')")" &&
    is "$before" "$(saved_so_far)" && never_asked 'intrebare-opt' && never_asked 'intrebare-noua' || return 1
  status_is 400 "$(as "$admin_token" PUT /api/settings/chat-model "{\"defaultModel\":\"$gone_model\"}")" &&
    is defaultModel "$(json "Object.keys(b.errors).join(',')")" &&
    is claude-sonnet-5-5 "$(in_db "SELECT default_model FROM chat_settings")"
}

# Each call's row has the cost its tokens make at its own model's prices, the four kinds apart; every model has
# calls, every call of them has the four kinds, and none is on a model outside the list.
each_call_at_its_prices() {
  prices=
  for model in "$haiku" "$sonnet" "$opus"; do
    prices="$prices${prices:+, }('$(field "$model" 1)', $(field "$model" 4), $(field "$model" 5), $(field "$model" 6), $(field "$model" 7))"
  done
  is "claude-haiku-5-5:true:0|claude-opus-5-5:true:0|claude-sonnet-5-5:true:0" "$(in_db "SELECT string_agg(model || ':' || has || ':' || wrong, '|' ORDER BY model)
    FROM (SELECT p.model, count(c.id) > 0 has, count(c.id) FILTER (WHERE c.cost_usd IS NULL OR c.input_tokens = 0
        OR c.output_tokens = 0 OR c.cache_write_tokens = 0 OR c.cache_read_tokens = 0
        OR c.cost_usd * 1000000 <> c.input_tokens * p.i + c.output_tokens * p.o + c.cache_write_tokens * p.w
        + c.cache_read_tokens * p.r) wrong
      FROM (VALUES $prices) p(model, i, o, w, r) LEFT JOIN chat_calls c ON c.model = p.model GROUP BY p.model) x")" &&
    is 0 "$(in_db "SELECT count(*) FROM chat_calls WHERE model NOT IN ('claude-haiku-5-5', 'claude-sonnet-5-5', 'claude-opus-5-5')")"
}

# A call from before the prices, on a model the list doesn't have, then the costs by model: the three models by
# cost, then that one, by its id, without a name and with its call without a cost.
costs_by_model_with_three() {
  models_api_is_up && admin_is_ready || return 1
  in_db "INSERT INTO chat_calls (id, model, input_tokens, output_tokens, cache_write_tokens, cache_read_tokens, cost_usd, called_at)
    SELECT gen_random_uuid(), '$gone_model', 1000, 100, 0, 0, NULL, now() WHERE NOT EXISTS (SELECT 1 FROM chat_calls WHERE model = '$gone_model')" >/dev/null || return 1
  order=$(in_db "SELECT string_agg(model || '=' || CASE model WHEN 'claude-haiku-5-5' THEN 'Haiku 5.5' WHEN 'claude-sonnet-5-5' THEN 'Sonnet 5.5'
      WHEN 'claude-opus-5-5' THEN 'Opus 5.5' ELSE 'null' END, ',' ORDER BY cost DESC, place)
    FROM (SELECT model, coalesce(sum(cost_usd), 0) cost, CASE model WHEN 'claude-haiku-5-5' THEN 0 WHEN 'claude-sonnet-5-5' THEN 1
      WHEN 'claude-opus-5-5' THEN 2 ELSE 3 END place FROM chat_calls GROUP BY model) x")
  case "$order" in
    *",$gone_model=null") ;;
    *)
      echo "the model outside the list isn't last: $order"
      return 1
      ;;
  esac
  costs_by_model_are_the_rows "$order" claude-haiku-5-5 claude-sonnet-5-5 claude-opus-5-5
}

# Started again without Opus: the list has two, Opus's conversation names its model by id alone and takes the
# default at its next question; the costs give Opus's calls a row without a name, after the listed ones of the
# same cost.
without_the_third_model() {
  models_api_is_up "$haiku" "$sonnet" && admin_is_ready || return 1
  [ -n "${chosen_talk:-}" ] || {
    echo "no conversation on Opus from the checks before"
    return 1
  }
  status_lists_the_models "claude-haiku-5-5=Haiku 5.5,claude-sonnet-5-5=Sonnet 5.5" claude-sonnet-5-5 || return 1
  status_is 200 "$(read_conversation "$chosen_talk")" &&
    is "claude-opus-5-5=null|claude-opus-5-5=null,claude-opus-5-5=null" "$(models_read)" || return 1
  status_is 200 "$(ask "$admin_token" 'intrebare-zece dupa ce opus a plecat' "\"conversationId\":\"$chosen_talk\"")" || return 1
  is "claude-sonnet-5-5=Sonnet 5.5" "$(json "b.model.id + '=' + b.model.name")" &&
    is "claude-sonnet-5-5|claude-opus-5-5,claude-opus-5-5,claude-sonnet-5-5" "$(models_in_db "$chosen_talk")" &&
    asked_on 'intrebare-zece' claude-sonnet-5-5 xhigh || return 1
  status_is 400 "$(ask "$admin_token" 'intrebare-unsprezece pe opus' '"model":"claude-opus-5-5"')" &&
    never_asked 'intrebare-unsprezece' || return 1
  order=$(in_db "SELECT string_agg(model || '=' || CASE model WHEN 'claude-haiku-5-5' THEN 'Haiku 5.5' WHEN 'claude-sonnet-5-5' THEN 'Sonnet 5.5'
      ELSE 'null' END, ',' ORDER BY cost DESC, place, model)
    FROM (SELECT model, coalesce(sum(cost_usd), 0) cost, CASE model WHEN 'claude-haiku-5-5' THEN 0 WHEN 'claude-sonnet-5-5' THEN 1
      ELSE 2 END place FROM chat_calls GROUP BY model) x")
  costs_by_model_are_the_rows "$order" claude-haiku-5-5 claude-sonnet-5-5
}

# With the chat off, the models still configured: the settings and the status list none, a change is 409
# Chat.TurnedOff, a question with a model not in the list 409 too, the chat being checked first; a saved
# conversation still names its model from the list.
with_the_chat_off() {
  models_api_is_up "$haiku" "$sonnet" -- Chat__Enabled=false && admin_is_ready || return 1
  status_is 200 "$(as "$admin_token" GET /api/settings/chat-model)" &&
    is "false|0|null" "$(json "[b.enabled, b.models.length, String(b.defaultModel)].join('|')")" || return 1
  code_is 409 Chat.TurnedOff "$(as "$admin_token" PUT /api/settings/chat-model '{"defaultModel":"claude-haiku-5-5"}')" &&
    is claude-sonnet-5-5 "$(in_db "SELECT default_model FROM chat_settings")" || return 1
  status_is 200 "$(as "$admin_token" GET /api/chat/status)" &&
    is "false|0|null" "$(json "[b.enabled, b.models.length, String(b.defaultModel)].join('|')")" || return 1
  code_is 409 Chat.TurnedOff "$(ask "$admin_token" 'intrebare-doisprezece cu chat-ul oprit' "\"model\":\"$gone_model\"")" &&
    never_asked 'intrebare-doisprezece' || return 1
  status_is 200 "$(read_conversation "$chosen_talk")" &&
    is "claude-sonnet-5-5=Sonnet 5.5|claude-opus-5-5=null,claude-opus-5-5=null,claude-sonnet-5-5=Sonnet 5.5" "$(models_read)"
}

# The question's log line has the model, the refusal's who it was; no line has a question or a key.
the_logs_name_the_models() {
  stop_api
  logs="$scratch/api-earlier.log"
  for model in claude-haiku-5-5 claude-sonnet-5-5 claude-opus-5-5; do
    grep -F '"@mt":"The chat ended as {Outcome} on {Model} after ' "$logs" | grep -qF "\"Model\":\"$model\"" || {
      echo "no question's log line names $model"
      return 1
    }
  done
  grep -F '"@mt":"User {RefusedUserId} chose a chat model without {Permission}"' "$logs" |
    grep -qF '"Permission":"chat.choose_model"' &&
    lacks 'intrebare-|Raspuns de la' "$logs" && lacks "$chat_key|$probe_key" "$logs"
}

task_2() {
  echo "33.2 The chat's models on the real API"
  check "Docker is running" docker_is_running
  check "before any question, the costs list each model with zeros, in the list's order" costs_start_at_zero
  check "the status lists the models by id and name, the first the default" status_has_the_first_as_default
  check "a new conversation goes to the first model, with its effort, before the Admin chose" new_on_the_first
  check "the settings give the list prices; the Admin chooses Sonnet, kept, logged and in the status" \
    the_admin_chooses_the_default
  check "a new conversation then goes to Sonnet, with its effort" new_on_the_default_chosen
  check "with chat.choose_model, a new conversation goes to the model chosen, with its effort" new_on_one_chosen
  check "a started conversation keeps its model, the default being another" a_started_one_keeps_its_model
  check "a conversation from before group 33 takes the default, its question of before without a model" \
    an_old_one_takes_the_default
  check "without chat.choose_model, 403 with a model, nothing saved; the default without; 403 on the settings" \
    needs_choose_model
  check "400 on a model not in the list and on a model with a conversation, nothing saved; the settings too" \
    refuses_a_wrong_model
  check "each call's cost is its tokens at its own model's prices, the four kinds apart" each_call_at_its_prices
  check "the costs by model are the rows, by cost then the list, a model outside it by its id, adding up to the chat" \
    costs_by_model_with_three
  check "without Opus, its conversation takes the default, the model 400, its calls on a row without a name" \
    without_the_third_model
  check "with the chat off, the settings and the status list none, 409 on a change, a conversation names its model" \
    with_the_chat_off
  check "the logs name each model, and hold no question and no key" the_logs_name_the_models
}

# ---- Task 3: the pages.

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
  spec_names "$settings_web/chat-model-card.spec.ts" \
    'shows the models in the server order, the default chosen, its list prices and Salvează off' \
    'shows the prices of the model chosen, and saves it' \
    'turns Salvează off again when the default is chosen back' \
    'says a change made meanwhile in its own words, and reads the card again' \
    'says when the model chosen is no longer in the list, and reads the list again' \
    'reads the card again when the chat was turned off meanwhile' \
    'says only that the chat is off, without a field or a button, when it is' &&
    spec_names "$settings_web/settings-page.spec.ts" 'shows the card "Model de chat" under the schedule' &&
    spec_names "$chat_web/chat-page.spec.ts" \
      'is not offered without chat.choose_model, and the question goes to the default' \
      "starts on the default, named in its label, with the models in the server's order" \
      'sends the one chosen with the first question, then shows it as text' \
      "sends no model with a later question, which goes to the conversation's" \
      'stays chosen from one new conversation to another, outside the address and the storage' \
      "shows a saved conversation's model as text, and nothing for one from before" \
      'names a model that left the list by its id' \
      'is disabled with the rest of the row when the month reached its limit' \
      'is not there with the chat off, which lists no model' \
      'says when the one chosen is no longer there, keeps the question and reads the list again' &&
    spec_names "$chat_web/chat-answer.spec.ts" 'names a model that left the list by its id, and none before group 33' &&
    spec_names "$chat_web/chat-details.spec.ts" 'names a model by its name, or by its id once it left the list' &&
    spec_names "$chat_web/chat-costs-page.spec.ts" \
      'lists the chat by model, as the API orders them, with the total of the chat' \
      'names a model that left the list by its id, in the mono font' &&
    spec_names "$app/features/roles/permission-groups.spec.ts" \
      'says what chat.use, chat.choose_model and chat.costs let someone do, in a group of their own'
}

# docs/UI_UX_SPEC.md §7.7, §7.9, §7.10 and §7.11, word for word where they give the words. The pages' own files
# are read as one text, their whitespace one space, since a template wraps a sentence; the specs and the
# fixtures, which say the same words, aren't in it.
the_texts_follow_the_ui_spec() {
  pages_text="$scratch/pages-text"
  find "$chat_web" "$settings_web" "$app/features/roles" \( -name '*.ts' -o -name '*.html' \) ! -name '*.spec.ts' \
    ! -name '*-testing.ts' -exec cat {} + | tr '\r\n\t' '   ' | tr -s ' ' >"$pages_text"
  for words in 'Model de chat' \
    'Modelul cu care răspunde chat-ul când omul nu alege altul. Se aplică la conversațiile noi; cele începute își păstrează modelul.' \
    'Model prestabilit' 'la ieșire, pe milionul de tokeni.' 'Modelele se schimbă din configurația serverului.' \
    'Modelul prestabilit a fost salvat.' 'Modelul a fost schimbat între timp de altcineva.' \
    'Chat-ul e oprit din configurația serverului.' 'Modelul ales nu mai e disponibil. Alege altul.' \
    'Modelul de chat: ' 'prestabilit' 'Model: ' 'Modelul se alege înainte de prima întrebare.' \
    'Pe modele, în ultimele 12 luni' 'Pe modele, luna aceasta' 'Total chat' \
    'Căutarea și vectorizarea folosesc alt model și nu intră aici.' \
    'Alege modelul de chat la o conversație nouă; fără ea, se folosește modelul prestabilit'; do
    grep -qF -- "$words" "$pages_text" || {
      echo "the pages don't say: $words"
      return 1
    }
  done
  in_file "chatChooseModel: 'chat.choose_model'" "$app/core/auth/permissions.ts" &&
    in_file 'role="menuitemradio"' "$chat_web/chat-page.html" &&
    in_file 'panelClass="kb-menu"' "$settings_web/chat-model-card.html" &&
    lacks '#[0-9a-fA-F]{3,8}\b|::ng-deep|\.mat-mdc-|\.mdc-|innerHTML|bypassSecurityTrust' \
      "$settings_web"/chat-model-card.ts "$settings_web"/chat-model-card.html "$settings_web"/chat-model-card.scss \
      "$chat_web"/*.ts "$chat_web"/*.html "$chat_web"/*.scss
}

# docs/SPEC.md §25.8: no money on the chat page, the selector included; the prices are the card's.
no_money_on_the_chat_page() {
  lacks 'USD|costUsd|UsdPerMillion|money\(' "$chat_web"/chat-page.ts "$chat_web"/chat-page.html "$chat_web"/chat-answer.ts \
    "$chat_web"/chat-details.ts "$chat_web"/chat-store.ts &&
    in_file 'UsdPerMillionTokens' "$settings_web/chat-model-card.ts"
}

# docs/SPEC.md §6.1: a feature imports no other feature; the card reads its own API, not the chat's.
no_feature_imports_another() {
  lacks "from '\.\./(auth|users|roles|projects|board|tasks|notifications|dashboard|reports|settings|search)/" \
    "$chat_web"/*.ts &&
    lacks "from '\.\./(auth|users|roles|projects|board|tasks|notifications|dashboard|reports|chat|search)/" \
      "$settings_web"/*.ts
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

# No warning but the budgets of other screens, and none of a style this group changed.
the_build_warns_of_no_style_of_this_group() {
  built || return 1
  warnings=$(plain "$scratch/build.log" | grep -F 'WARNING' | grep -vF 'exceeded maximum budget')
  ours=$(plain "$scratch/build.log" | grep -E 'chat-page\.scss|chat-model-card\.scss|chat-costs-page\.scss|settings-page\.scss|chat-answer\.scss')
  [ -z "$warnings" ] && [ -z "$ours" ] || {
    echo "$warnings$ours"
    return 1
  }
}

task_3() {
  echo "33.3 The settings card, the chat page and the costs page"
  for file in "$settings_web/chat-model-card.ts" "$settings_web/chat-model-card.html" "$settings_web/chat-model-card.scss" \
    "$settings_web/chat-model-card.spec.ts"; do
    check "${file#"$app"/} is tracked" tracked "$file"
  done
  check "the specs name the rules: the card, the model on the chat page, the costs by model, the roles screen" \
    the_specs_name_the_rules
  check "the chat's specs pass" specs_pass 'src/app/features/chat/*.spec.ts' 109
  check "the settings' specs pass" specs_pass 'src/app/features/settings/*.spec.ts' 16
  check "the roles screen's specs pass" specs_pass 'src/app/features/roles/*.spec.ts' 26
  check "the texts follow docs/UI_UX_SPEC.md §7.7, §7.9, §7.10 and §7.11, nothing unsafe" the_texts_follow_the_ui_spec
  check "no money on the chat page; the list prices only in the settings card" no_money_on_the_chat_page
  check "no feature imports another" no_feature_imports_another
  check "the lint is clean" frontend_lint_is_clean
  check "the formatting is clean" frontend_formatting_is_clean
  check "the production build passes" built
  check "the build warns of no style of this group" the_build_warns_of_no_style_of_this_group
  [ -f "$scratch/build.log" ] && printf '        %s\n' "$(plain "$scratch/build.log" | grep -F 'Initial total' | tr -s ' ')"
}

# ---- Task 4: the screenshots and the review.

models_screens='7.9-setari-generale 7.10-chat 7.11-costuri-chat'

png_size() { # png_size <file>: its width x height, from the IHDR chunk
  node -e "const b = require('fs').readFileSync(process.argv[1]);
    if (b.toString('latin1', 1, 4) !== 'PNG' || b.toString('latin1', 12, 16) !== 'IHDR') process.exit(1);
    console.log(b.readUInt32BE(16) + 'x' + b.readUInt32BE(20));" "$(native "$1")"
}

the_screenshots_are_there() {
  for screen in $models_screens; do
    for scheme in light dark; do
      file="docs/screens/$screen-$scheme.png"
      tracked "$file" || {
        echo "$file is missing or not tracked"
        return 1
      }
      is 1440x900 "$(png_size "$file")" || {
        echo "in $file"
        return 1
      }
    done
    if cmp -s "docs/screens/$screen-light.png" "docs/screens/$screen-dark.png"; then
      echo "$screen is the same picture in both themes"
      return 1
    fi
  done
}

the_review_tells_of_the_models() {
  section=$(sed -n '/^## Grupul 33: modelele de chat/,/^## /p' docs/ui-review.md)
  [ -n "$section" ] || {
    echo "docs/ui-review.md has no section '## Grupul 33: modelele de chat'"
    return 1
  }
  for words in '7.9-setari-generale' '7.10-chat' '7.11-costuri-chat' 'axe-core' '| 7.9 Setări generale' \
    '| 7.10 Chat' '| 7.11 Costuri chat' 'chat.choose_model'; do
    printf '%s' "$section" | grep -qF -- "$words" || {
      echo "group 33's section of docs/ui-review.md doesn't say: $words"
      return 1
    }
  done
}

task_4() {
  echo "33.4 The screenshots and docs/ui-review.md"
  check "7.9-setari-generale, 7.10-chat and 7.11-costuri-chat are there, light and dark, 1440x900, unlike each other" \
    the_screenshots_are_there
  check "docs/ui-review.md tells of axe-core on the three screens, for group 33" the_review_tells_of_the_models
}

# ---- Task 5: the documents.

the_spec_names_this_script() {
  file_has docs/SPEC.md '`scripts/check-chat-models.sh` (§14.7), pus într-un shard din `scripts/ci-plan.sh`' &&
    [ "$(grep -c 'check-chat-models.sh' docs/SPEC.md)" -ge 3 ] || {
    echo "docs/SPEC.md §14.7 doesn't name check-chat-models.sh with what it needs"
    return 1
  }
}

this_script_has_a_shard() {
  sed -n "/^full_shards='/,/^'\$/p" scripts/ci-plan.sh | grep -qE '(=| )check-chat-models( |$)'
}

deploy_moves_the_model_of_before() {
  file_has docs/deploy.md 'CHAT_MODEL                               →  CHAT_MODEL_1_ID' \
    '`Chat:Models:0:Name` e `CHAT_MODEL_1_NAME`'
}

the_notes_name_this_script() {
  in_file 'scripts/check-chat-models.sh' .claude/rules/backend-checks.md &&
    in_file 'scripts/check-chat-models.sh' .claude/rules/frontend-checks.md &&
    in_file 'chat.choose_model' .claude/rules/frontend-chat.md &&
    in_file 'ChatModelCard' .claude/rules/frontend-settings.md
}

task_5() {
  echo "33.5 The documents"
  check "scripts/check-chat-models.sh is tracked and executable" tracked_and_executable scripts/check-chat-models.sh
  check "docs/SPEC.md §25.9 and §14.7 name this script" the_spec_names_this_script
  check "this script is in a shard of scripts/ci-plan.sh" this_script_has_a_shard
  check "docs/deploy.md moves the model of before into the first slot" deploy_moves_the_model_of_before
  check "the checks' notes name this script, the frontend's the model and the card" the_notes_name_this_script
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
