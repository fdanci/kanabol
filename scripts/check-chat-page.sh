#!/bin/sh
# Acceptance checks for the chat page and the costs page (group 29 in the project's Tasks.md; docs/SPEC.md §24,
# §14.7; docs/UI_UX_SPEC.md §5, §7.10, §7.11). The specs hold the pages' rules, so these checks run them, and
# add what they can't see: GET /api/chat/status on the real API, nginx's wait as the image runs it, the
# production build, the screenshots and the review.
#
# Usage: scripts/check-chat-page.sh [task-number...]    (no arguments: every task)
# Exits non-zero if any check fails. What each task does, and needs:
#   1  the status: its tests, then the real API in Production. With no chat setting, off and not reached; with
#      the chat on, its clients sent to stand-ins for Azure and for the chat model in Node, as those of
#      scripts/check-chat.sh, on, and still under the limit after a question; started again with a limit under
#      what that question cost, reached. Never an amount, only the two fields; 401 without a token, 403 for
#      someone with chat.costs and without chat.use, who still reads the costs. Docker, PostgreSQL with
#      pgvector, Node.
#   2  nginx's wait: nginx-app.conf waits 5 minutes on /api/chat/answers alone, in a location nested in /api/'s,
#      and nowhere else longer than nginx's 60 seconds but on /hubs/; then nginx 1.27, the image's own, with
#      nginx.conf and nginx-app.conf, before a stand-in for the API that answers after 65 seconds:
#      /api/chat/answers gets the answer, with the headers of docs/SPEC.md §13.2, and another route of the API
#      a 504 at 60 seconds. Docker. About 70 seconds.
#   3  the pages: the specs, named after the rules (the routes and their permissions, the menu, the field with
#      Enter and Shift+Enter, the four outcomes, the errors with the question kept, the sources opening the
#      panel, "Cum a căutat" without money, the chip, the list with its deletion and the conversation not found,
#      the costs page) and passing; the texts of docs/UI_UX_SPEC.md §7.10 and §7.11; the costs' route before
#      the chat's; no money on the chat page, no export on the costs page; no other feature imported; lint,
#      formatting, the production build warning only of the budget, the chat in a chunk of its own, out of the
#      first bundle, and chart.js in one of its own; prints the Initial total. Only the packages that
#      scripts/setup.sh installs.
#   4  the screenshots and the review: 7.10-chat and 7.11-costuri-chat in docs/screens/, light and dark,
#      1440x900, the two unlike each other, in scripts/check-release.sh's list of screens; docs/ui-review.md
#      telling of axe-core on both pages in both themes. Only the files, and Node.
#   5  the documents: docs/SPEC.md §24 and §14.7 name this script, which is in a shard of scripts/ci-plan.sh;
#      the chat's frontend notes in .claude/rules/frontend-chat.md, listed in frontend/CLAUDE.md, and the
#      checks' notes name this script. Only the files.
#
# PostgreSQL means one with the pgvector extension installed, whose user may create databases, with its
# connection string in KANABOL_CHECK_DB or else in the API's user secrets (ConnectionStrings:Default); each
# run works in its own database, kanabol_chat_page_check_<pid>, and drops it. Docker runs the tests' own
# PostgreSQL, nginx and the stand-in behind it. The real API listens on port 5303, the stand-in for Azure on
# 5304 and the stand-in for the chat model on 5305. Nothing here calls a real model.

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
# The frontend's notes: frontend/CLAUDE.md and the files its features have in .claude/rules/, read as one.
frontend_notes=$scratch/frontend-notes.md
cat frontend/CLAUDE.md .claude/rules/frontend-*.md >"$frontend_notes"
check_db="kanabol_chat_page_check_$$"
api_dir=backend/src/Kanabol.Api
api_port=5303
API_URL="http://127.0.0.1:$api_port"
api_log="$scratch/api.log"
api_pid=
api_environment=
admin_connection=
stand_in_port=5304
stand_in_pid=
stand_in_dir="$scratch/stand-in"
chat_port=5305
chat_pid=
run_id="kanabol-chat-page-$$"
network="$run_id-net"

web=frontend
app=$web/src/app
chat_web=$app/features/chat

admin_email=admin@kanabol.local
admin_password=only-for-these-checks
new_admin_password='alta parola pentru verificari'
initial_password='o parola de inceput'
costs_password='alta parola pentru costuri'
probe_key=probe-key-that-no-log-may-hold
chat_key=chat-key-that-no-log-may-hold
# A limit no run reaches, and one under what a single question costs.
monthly_limit=50
low_limit=0.000001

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
  admin_connection=$(printf '%s' "$base_connection" | sed 's/Database=[^;]*/Database=postgres/')
  sql "$admin_connection" "CREATE DATABASE $check_db"
}

connection_to() { # connection_to <database>
  printf '%s' "$base_connection" | sed "s/Database=[^;]*/Database=$1/"
}

in_db() { # in_db <statement>: its rows, as sql prints them
  sql "$(connection_to "$check_db")" "$1" | tr -d '\r'
}

# The API on this run's database, in Production, with the settings given as NAME=value. Other settings than
# the running one's start it again.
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
unused_address() {
  printf x >>"$scratch/used-addresses"
  used=$(wc -c <"$scratch/used-addresses")
  printf '10.87.%s.%s' "$((used / 256))" "$((used % 256))"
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

# The first admin past the forced password change. The token, signed with the same secret, holds across
# restarts of the API. The Admin role has every permission, chat.use and chat.costs among them.
admin_is_ready() {
  [ -n "${admin_token:-}" ] && return 0
  [ -n "${api_pid:-}" ] || start_api || return 1
  status_is 200 "$(login "$admin_email" "$admin_password")" || return 1
  first_token=$(body_field accessToken)
  status_is 200 "$(as "$first_token" POST /api/auth/change-password \
    "{\"currentPassword\":\"$admin_password\",\"newPassword\":\"$new_admin_password\"}")" || return 1
  admin_token=$(body_field accessToken)
  [ -n "$admin_token" ]
}

# ---- The stand-ins, as scripts/check-chat.sh has them, cut to what a question needs.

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
# text, and the conversation that ends in its results a short text; a token is four characters.
chat_stand_in_is_up() {
  [ -n "$chat_pid" ] && kill -0 "$chat_pid" 2>/dev/null && return 0
  mkdir -p "$stand_in_dir"
  cat >"$stand_in_dir/chat.js" <<'JS'
const http = require('http');
const [port] = process.argv.slice(2);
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
    const last = request.messages[request.messages.length - 1];
    const results = Array.isArray(last.content) && last.content.some((block) => block.type === 'tool_result');
    const content = results
      ? [{ type: 'text', text: 'N-am gasit nimic in task-uri.', citations: null }]
      : [{ type: 'tool_use', id: `toolu_${made + 1}`, name: 'search_tasks', input: { query: questionOf(request.messages) }, caller: { type: 'direct' } }];
    res.writeHead(200, { 'content-type': 'application/json' });
    res.end(JSON.stringify({
      id: `msg_${++made}`,
      type: 'message',
      role: 'assistant',
      model: request.model,
      content,
      stop_reason: results ? 'end_turn' : 'tool_use',
      stop_sequence: null,
      usage: { input_tokens: Math.ceil(body.length / 4), output_tokens: 20, cache_creation_input_tokens: 0, cache_read_input_tokens: 0 },
    }));
  });
}).listen(Number(port), '127.0.0.1');
JS
  node "$(native "$stand_in_dir/chat.js")" "$chat_port" >"$stand_in_dir/chat.log" 2>&1 &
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

# The API with the vectorization and the chat on, each sent to its stand-in, and the monthly limit given.
chat_api_is_up() { # chat_api_is_up <monthly limit>
  stand_in_is_up && chat_stand_in_is_up || return 1
  start_api Embeddings__Enabled=true Embeddings__Model=probe-model Embeddings__UsdPerMillionTokens=0.02 \
    Embeddings__Azure__Endpoint="http://127.0.0.1:$stand_in_port" Embeddings__Azure__Deployment=probe-deployment \
    Embeddings__Azure__ApiKey=$probe_key Embeddings__Interval=01:00:00 \
    Chat__Enabled=true Chat__Models__0__Id=probe-chat-model Chat__Models__0__Name=Probe Chat__Models__0__Effort=medium \
    Chat__Models__0__InputUsdPerMillionTokens=3 Chat__Models__0__OutputUsdPerMillionTokens=15 \
    Chat__Models__0__CacheWriteUsdPerMillionTokens=3.75 Chat__Models__0__CacheReadUsdPerMillionTokens=0.3 \
    Chat__MonthlyLimitUsd="$1" Chat__MaxToolRounds=2 \
    Chat__Anthropic__Endpoint="http://127.0.0.1:$chat_port" Chat__Anthropic__ApiKey=$chat_key
}

# ---- Task 1: the status.

status_tests_pass() {
  tests_pass Kanabol.Application.Tests "$(classes ChatStatusTests)" 9 || return 1
  tests_pass Kanabol.Api.Tests "$(classes ChatStatusEndpointTests)" 7
}

# The status of the Admin, as "enabled|monthlyLimitReached", and nothing else in it but the models by id and name,
# the default one (group 33) and whether the files are searched (group 30): no amount.
status_is_said() { # status_is_said <enabled> <reached>
  admin_is_ready || return 1
  status_is 200 "$(as "$admin_token" GET /api/chat/status)" || return 1
  is "defaultModelenabledfilesInSearchmodelsmonthlyLimitReached" "$(json "Object.keys(b).sort().join('')")" &&
    is "$1|$2" "$(json "b.enabled + '|' + b.monthlyLimitReached")"
}

off_without_settings() {
  start_api && status_is_said false false
}

on_under_the_limit() {
  chat_api_is_up "$monthly_limit" && status_is_said true false
}

# One question costs something, and the month stays under the limit.
still_on_after_a_question() {
  chat_api_is_up "$monthly_limit" && admin_is_ready || return 1
  status_is 200 "$(as "$admin_token" POST /api/chat/answers '{"question":"backup de noapte","includeArchived":false}')" || return 1
  cost=$(in_db "SELECT sum(cost_usd) > 0 FROM chat_calls")
  is True "$cost" && status_is_said true false
}

reached_under_a_low_limit() {
  chat_api_is_up "$low_limit" && status_is_said true true
}

needs_a_token() {
  status_is 401 "$(send GET /api/chat/status)"
}

# Someone with chat.costs alone: 403 on the status, the costs read all the same.
needs_chat_use() {
  admin_is_ready || return 1
  status_is 201 "$(as "$admin_token" POST /api/roles '{"name":"Doar costuri","permissions":["chat.costs"]}')" || return 1
  costs_role=$(body_field id)
  status_is 201 "$(as "$admin_token" POST /api/users "{\"email\":\"costuri@example.com\",\"displayName\":\"Ioana Costuri\",\"roleId\":\"$costs_role\",\"initialPassword\":\"$initial_password\"}")" || return 1
  status_is 200 "$(login costuri@example.com "$initial_password")" || return 1
  forced=$(body_field accessToken)
  status_is 200 "$(as "$forced" POST /api/auth/change-password "{\"currentPassword\":\"$initial_password\",\"newPassword\":\"$costs_password\"}")" || return 1
  costs_token=$(body_field accessToken)
  status_is 403 "$(as "$costs_token" GET /api/chat/status)" &&
    status_is 200 "$(as "$costs_token" GET /api/chat/costs)"
}

task_1() {
  echo "29.1 The status, on the real API"
  check "Docker is running" docker_is_running
  check "the status's tests pass, in Application and on the API" status_tests_pass
  check "with no chat setting, the chat is off and the limit not reached" off_without_settings
  check "with the chat on, it is on and under the limit" on_under_the_limit
  check "after a question that cost something, still on and under the limit" still_on_after_a_question
  check "with a limit under what the question cost, the limit is reached, and no amount is said" reached_under_a_low_limit
  check "without a token, 401" needs_a_token
  check "with chat.costs and without chat.use, 403, and the costs still read" needs_chat_use
}

# ---- Task 2: nginx's wait.

# 300s once, in the exact location of the answers, which is inside /api/'s; /hubs/ keeps its 100s.
nginx_waits_on_the_answers_alone() {
  conf=$web/nginx-app.conf
  node -e "
    const s = require('fs').readFileSync(process.argv[1], 'utf8');
    const api = s.indexOf('location /api/ {');
    const answers = s.indexOf('location = /api/chat/answers {');
    const hubs = s.indexOf('location /hubs/ {');
    const fail = (why) => { console.log(why); process.exit(1); };
    if (api < 0 || answers < 0 || hubs < 0) fail('a location is missing');
    if (!(api < answers && answers < hubs)) fail('the answers are not inside /api/');
    const block = s.slice(answers, s.indexOf('}', answers));
    if (!block.includes('proxy_pass http://api:8080;')) fail('the answers have no proxy_pass of their own');
    if (!block.includes('proxy_read_timeout 300s;')) fail('the answers do not wait 300s');
    const timeouts = s.match(/proxy_read_timeout \S+;/g) || [];
    if (timeouts.join() !== 'proxy_read_timeout 300s;,proxy_read_timeout 100s;') fail('timeouts: ' + timeouts.join());
  " "$(native "$conf")" &&
    lacks 'proxy_read_timeout' $web/nginx.conf $web/nginx.prod.conf
}

on_network() {
  docker network inspect "$network" >/dev/null 2>&1 || docker network create --label "$run_id" "$network" >/dev/null
}

# A stand-in for the API, under the name nginx looks for, that answers anything after 65 seconds.
start_slow_api() {
  on_network || return 1
  docker run -d --label "$run_id" --name "$run_id-slow" --network "$network" --network-alias api node:22-alpine node -e '
    require("http").createServer((request, response) => {
      request.resume();
      request.on("end", () => setTimeout(() => {
        response.setHeader("Content-Type", "application/json");
        response.end(JSON.stringify({ url: request.url }));
      }, 65000));
    }).listen(8080);
  ' >/dev/null
}

# nginx as the image has it: its base image, the server of nginx.conf and the shared part it includes.
start_web() {
  start_slow_api || return 1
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
    return 1
  }
}

# Both at once: the answer after 65 seconds, another route of the API cut at 60.
nginx_waits_for_the_answer() {
  start_web || return 1
  curl -s -D "$scratch/answers.headers" -o /dev/null -w '%{http_code} %{time_total}' --max-time 120 \
    -X POST -H 'Content-Type: application/json' --data '{}' "$web_url/api/chat/answers" >"$scratch/answers.result" &
  answers=$!
  curl -s -o /dev/null -w '%{http_code} %{time_total}' --max-time 120 "$web_url/api/projects" >"$scratch/projects.result" &
  projects=$!
  wait "$answers" "$projects"
  read -r answers_status answers_time <"$scratch/answers.result"
  read -r projects_status projects_time <"$scratch/projects.result"
  echo "/api/chat/answers: $answers_status in $answers_time s; /api/projects: $projects_status in $projects_time s" >&2
  is 200 "$answers_status" && is 504 "$projects_status" || return 1
  node -e "const [a, p] = process.argv.slice(1).map(Number);
    if (!(a >= 64 && p >= 59 && p < 64)) { console.log('answers in ' + a + ' s, projects in ' + p + ' s'); process.exit(1); }" \
    "$answers_time" "$projects_time" || return 1
  grep -qi '^X-Content-Type-Options: nosniff' "$scratch/answers.headers" &&
    grep -qi '^Content-Security-Policy: ' "$scratch/answers.headers" || {
    echo "the answer came without the headers of docs/SPEC.md §13.2:"
    cat "$scratch/answers.headers"
    return 1
  }
}

task_2() {
  echo "29.2 nginx's wait on /api/chat/answers"
  check "nginx-app.conf waits 300s on /api/chat/answers alone, inside /api/, and 60s elsewhere but /hubs/" \
    nginx_waits_on_the_answers_alone
  check "Docker is running" docker_is_running
  check "through nginx, the answer comes after 65 s with its headers, and another route gets 504 at 60 s" \
    nginx_waits_for_the_answer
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
  spec_names "$chat_web/chat-page.spec.ts" \
    'has its header, with the way to a new conversation' \
    'starts a new conversation with its empty state, and no example questions' \
    'says when the chat is off, and the field takes no question' \
    'says when the month reached its limit' \
    'leaves a saved conversation to read when the chat is off' \
    'has its hidden label, its placeholder and, always, the two notes under it' \
    'sends on Enter, and not on Shift+Enter or while composing a character' \
    'takes 1000 characters at most, and counts them from 900' \
    'goes without a conversation on /chat, shows in its bubble while waiting, then gets its answer' \
    'gives a new conversation its address, without asking the API for it' \
    'shows the start of an answer cut short, and says so' \
    'says when the searches allowed ran out, without a text' \
    'says when the model refused, without a text' \
    'says when the chat model did not answer, with the code' \
    'says when the search did not answer' \
    'says when nginx did not get the answer in time' \
    'shows a refused question under the field, without the snackbar' \
    'brings the banner when the month reached its limit meanwhile' \
    'shows a conversation that no longer exists, keeping the question' \
    'sends the question with the archived ones once on, and says so under it' \
    'stays as set from one conversation to another, outside the address and the storage' \
    'shows an address that is no uuid as not found, without asking the API' \
    'reads its first page on entry, each row with its title, its time and its questions' \
    'loads 20 more while there are, without one it already shows' \
    'asks first, then deletes, says so and reads the list again' \
    'takes the page to /chat when it was the open one' &&
    spec_names "$chat_web/chat-answer.spec.ts" \
      'open the task panel, as in the reports' \
      'say when the answer names no task found' \
      'lists the searches, the figures and the tokens, and no money' &&
    spec_names "$chat_web/chat-api.spec.ts" \
      'reads the status quietly' \
      'reads the costs by month without a parameter, and by day with one' &&
    spec_names "$chat_web/chat-costs-page.spec.ts" \
      'reads them by day with ?by=day' \
      'goes from months to days and back through the segments, the view in the address' \
      'shows this month against the limit, with the notes under the tiles' \
      'says the limit is not set, with nothing left to count' \
      'shows the limit reached in red, with the chat stopped until next month' \
      'draws each period, the oldest first, chat and vectors stacked, in dollars' \
      'lists the periods, the newest first, with their total' \
      'says there was no call in the period instead of an empty chart' &&
    spec_names "$chat_web/chat-costs.spec.ts" \
      'writes a sum over nothing and under a cent as "< 0,01 USD"' &&
    spec_names "$app/core/layout/layout.spec.ts" \
      'adds Chat after Notificări for chat.use' \
      'adds Costuri chat after Rapoarte in Administrare for chat.costs' \
      'marks Costuri chat, not Chat, on /chat/costs, and Chat on a conversation' \
      'shows the 403 page on /chat without chat.use' \
      'shows the 403 page on /chat/costs with chat.use only' \
      'opens Costuri chat on /chat/costs with chat.costs, without chat.use'
}

# docs/UI_UX_SPEC.md §7.10 and §7.11, word for word where they give the words.
the_texts_follow_the_ui_spec() {
  for words in 'Conversație nouă' 'Chat-ul e oprit.' 'Chat-ul e oprit până luna viitoare: s-a atins limita lunară.' \
    'Nu am putut încărca conversațiile.' 'Nu am putut încărca conversația.' 'Conversația a fost ștearsă.' \
    'Întrebările și răspunsurile ei se șterg definitiv.' 'Întreabă despre task-uri și proiecte…' \
    'Chat-ul ține minte ultimele 5 întrebări din conversația aceasta.' \
    'Enter trimite. Shift+Enter face rând nou.' 'Caută în task-uri…' 'Răspuns primit.' \
    'Răspunsul a fost tăiat: a ajuns la lungimea maximă.' \
    'N-am ajuns la un răspuns în numărul de căutări permis. Încearcă o întrebare mai precisă.' \
    'Modelul a refuzat să răspundă la această întrebare.' \
    'Chat-ul n-a răspuns. Întrebarea e tot în câmp: încearcă din nou peste câteva momente.' \
    'Căutarea n-a răspuns. Întrebarea e tot în câmp: încearcă din nou peste câteva momente.' \
    'N-am primit răspunsul la timp. Întrebarea e tot în câmp: încearcă din nou.' \
    'Conversația nu există' 'Poate a fost ștearsă.' 'Nicio conversație încă.' 'Încarcă mai multe' \
    'Și arhivatele' 'Întreabă despre task-uri' 'Nicio sursă: răspunsul nu numește niciun task găsit.' \
    'Cum a căutat' 'Costuri chat' 'Pe luni' 'Pe zile' 'Luna aceasta' 'Limita lunară' 'Rămas' \
    'pe toată aplicația' 'nepusă' 'până la limită' 'chat-ul e oprit până luna viitoare' \
    'Estimare din tokeni, nu factura.' 'Nu am putut încărca costurile.' \
    'Niciun apel la modele în această perioadă.' 'Scriși în cache' 'Citiți din cache' \
    'apeluri de dinainte de prețuri au tokeni, dar n-au cost.' '< 0,01 USD'; do
    grep -qrF -- "$words" "$chat_web" --include='*.ts' --include='*.html' --exclude='*.spec.ts' || {
      echo "the chat's pages don't say: $words"
      return 1
    }
  done
  in_file '@defer (on idle)' "$chat_web/chat-costs-page.html" &&
    in_file "import type { ChartSeries } from '../../shared/ui/chart';" "$chat_web/chat-costs-page.ts" &&
    in_file '[stacked]="true"' "$chat_web/chat-costs-page.html" &&
    lacks '#[0-9a-fA-F]{3,8}\b|::ng-deep|\.mat-mdc-|\.mdc-|innerHTML|bypassSecurityTrust' \
      "$chat_web"/*.ts "$chat_web"/*.html "$chat_web"/*.scss
}

# docs/SPEC.md §23.2, §24.9: no money on the chat page; §24.7: no CSV and no cost by person on the costs page.
no_money_on_the_chat_and_no_export() {
  lacks 'USD|costUsd|money\(' "$chat_web"/chat-page.ts "$chat_web"/chat-page.html "$chat_web"/chat-answer.ts \
    "$chat_web"/chat-details.ts "$chat_web"/chat-store.ts &&
    lacks 'Export|\.csv|text/csv|download|Blob|createObjectURL' "$chat_web"/chat-costs-page.ts "$chat_web"/chat-costs-page.html \
      "$chat_web"/chat-costs.ts
}

# docs/SPEC.md §6.1: a feature imports no other feature; the task's panel is opened through shared/.
the_pages_import_no_other_feature() {
  lacks "from '\.\./(auth|users|roles|projects|board|tasks|notifications|dashboard|reports|settings|search)/" \
    "$chat_web"/*.ts
}

# /chat/costs before /chat, each with its permission and the 403 page after it (docs/SPEC.md §24.1, §24.7).
the_routes_have_their_permissions() {
  routes=$app/app.routes.ts
  costs=$(grep -nF "path: 'chat/costs'," "$routes" | head -n 1 | cut -d: -f1)
  chat=$(grep -nF "path: 'chat'," "$routes" | head -n 1 | cut -d: -f1)
  [ -n "$costs" ] && [ -n "$chat" ] && [ "$costs" -lt "$chat" ] || {
    echo "the costs' route is at line ${costs:-none}, the chat's at ${chat:-none}"
    return 1
  }
  sed -n "$((costs - 1))p" "$routes" | grep -qF 'withPermission(PERMISSIONS.chatCosts, {' &&
    sed -n "$((chat - 1))p" "$routes" | grep -qF 'withPermission(PERMISSIONS.chatUse, {' &&
    in_file "chat.CHAT_COSTS_ROUTES" "$routes" && in_file "chat.CHAT_ROUTES" "$routes" || {
    echo "a route of the chat lost its permission or its loading"
    return 1
  }
}

# docs/UI_UX_SPEC.md §5: Chat in Lucru after Notificări, Costuri chat in Administrare after Rapoarte.
the_menu_has_both() {
  node -e "
    const s = require('fs').readFileSync(process.argv[1], 'utf8');
    const at = (text) => { const i = s.indexOf(text); if (i < 0) { console.log('missing: ' + text); process.exit(1); } return i; };
    const order = [at('Notificări'), at('label: \$localize\`Chat\`'), at('Administrare'), at('Rapoarte'), at('Costuri chat'), at('Setări generale')];
    if (order.some((place, i) => i > 0 && place < order[i - 1])) { console.log('out of order: ' + order); process.exit(1); }
    for (const text of [\"icon: 'forum'\", 'permission: PERMISSIONS.chatUse', \"icon: 'payments'\", \"link: '/chat/costs'\", 'permission: PERMISSIONS.chatCosts']) at(text);
  " "$(native "$app/core/layout/navigation.ts")"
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

the_build_warns_only_of_the_budget() {
  built || return 1
  warnings=$(plain "$scratch/build.log" | grep -F 'WARNING' | grep -vF 'exceeded maximum budget')
  [ -z "$warnings" ] || {
    echo "$warnings"
    return 1
  }
}

# The initial bundle is what index.html loads: its scripts and the chunks it preloads.
initial_files() {
  grep -oE '<script src="[^"]*"|<link rel="modulepreload" href="[^"]*"' "$scratch/dist/browser/index.html" |
    sed 's/.*"\([^"]*\)"$/\1/'
}

chart_markers='datasetElementType|_getStackCount|getLabelAndValue'
chat_markers='kb-chat-page|kb-chat-costs-page'

# Both pages in one chunk, which the two routes load, out of the first bundle; chart.js in a chunk of its own.
the_chat_stays_out_of_the_first_bundle() {
  built || return 1
  initial=$(initial_files)
  [ -n "$initial" ] || {
    echo "index.html loads nothing"
    return 1
  }
  for file in $initial; do
    if grep -qE "$chart_markers|$chat_markers" "$scratch/dist/browser/$file"; then
      echo "$file, in the initial bundle, holds: $(grep -oE "$chart_markers|$chat_markers" "$scratch/dist/browser/$file" | sort -u | tr '\n' ' ')"
      return 1
    fi
  done
  chart=$(grep -lE "$chart_markers" "$scratch"/dist/browser/*.js | sed 's|.*/||')
  page=$(grep -lE 'kb-chat-page' "$scratch"/dist/browser/*.js | sed 's|.*/||')
  costs=$(grep -lE 'kb-chat-costs-page' "$scratch"/dist/browser/*.js | sed 's|.*/||')
  [ "$(printf '%s\n' $chart | wc -l)" -eq 1 ] && [ "$(printf '%s\n' $page | wc -l)" -eq 1 ] &&
    [ "$page" = "$costs" ] && [ "$chart" != "$page" ] || {
    echo "chart.js is in: ${chart:-no file}; the chat page in: ${page:-no file}; the costs page in: ${costs:-no file}"
    return 1
  }
  initial_total=$(plain "$scratch/build.log" | sed -n 's/.*Initial total *| *\([0-9.]* kB\).*/\1/p')
  echo "initial total $initial_total, chart.js in $chart, the chat's pages in $page" >&2
}

task_3() {
  echo "29.3 The chat page and the costs page"
  for file in models.ts chat-api.ts chat-store.ts chat-page.ts chat-page.html chat-page.scss chat-answer.ts \
    chat-answer.scss chat-details.ts chat-costs.ts chat-costs-page.ts chat-costs-page.html chat-costs-page.scss \
    chat.routes.ts chat-testing.ts chat-api.spec.ts chat-page.spec.ts chat-answer.spec.ts chat-details.spec.ts \
    chat-costs.spec.ts chat-costs-page.spec.ts; do
    check "features/chat/$file is tracked" tracked "$chat_web/$file"
  done
  check "the specs name the rules: the field, the outcomes, the errors, the sources, the chip, the list, the costs" \
    the_specs_name_the_rules
  check "the chat's specs pass" specs_pass 'src/app/features/chat/*.spec.ts' 95
  check "the menu's and the routes' specs pass" specs_pass 'src/app/core/layout/layout.spec.ts' 25
  check "kb-banner's and kb-stat-tile's specs pass" specs_pass 'src/app/shared/ui/{banner,stat-tile}.spec.ts' 10
  check "the texts follow docs/UI_UX_SPEC.md §7.10 and §7.11, the chart with @defer, nothing unsafe" \
    the_texts_follow_the_ui_spec
  check "no money on the chat page, no export on the costs page" no_money_on_the_chat_and_no_export
  check "the pages import no other feature" the_pages_import_no_other_feature
  check "/chat/costs comes before /chat, each with its permission" the_routes_have_their_permissions
  check "the menu has Chat after Notificări and Costuri chat after Rapoarte" the_menu_has_both
  check "the lint is clean" frontend_lint_is_clean
  check "the formatting is clean" frontend_formatting_is_clean
  check "the production build passes" built
  check "the build warns only of the budget" the_build_warns_only_of_the_budget
  check "the chat's pages share a chunk out of the first bundle, chart.js one of its own" \
    the_chat_stays_out_of_the_first_bundle
  [ -f "$scratch/build.log" ] && printf '        %s\n' "$(plain "$scratch/build.log" | grep -F 'Initial total' | tr -s ' ')"
}

# ---- Task 4: the screenshots and the review.

chat_screens='7.10-chat 7.11-costuri-chat'

png_size() { # png_size <file>: its width x height, from the IHDR chunk
  node -e "const b = require('fs').readFileSync(process.argv[1]);
    if (b.toString('latin1', 1, 4) !== 'PNG' || b.toString('latin1', 12, 16) !== 'IHDR') process.exit(1);
    console.log(b.readUInt32BE(16) + 'x' + b.readUInt32BE(20));" "$(native "$1")"
}

the_screenshots_are_there() {
  for screen in $chat_screens; do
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

# scripts/check-release.sh 3 holds every screen of docs/UI_UX_SPEC.md §7: these two are in its list.
the_release_lists_them() {
  list=$(sed -n "/^screens='/,/'\$/p" scripts/check-release.sh | tr -d "'" | sed 's/^screens=//')
  for screen in $chat_screens; do
    case " $(echo $list) " in
      *" $screen "*) ;;
      *)
        echo "scripts/check-release.sh's screens don't have $screen"
        return 1
        ;;
    esac
  done
}

the_review_tells_of_the_chat() {
  file_has docs/ui-review.md '## Grupul 29: pagina de chat și costurile' '7.10-chat-' '7.11-costuri-chat-' \
    '| 7.10 Chat (`/chat/' '| 7.11 Costuri chat (`/chat/costs`)' 'axe-core'
}

task_4() {
  echo "29.4 The screenshots and docs/ui-review.md"
  check "7.10-chat and 7.11-costuri-chat are in docs/screens/, light and dark, 1440x900, unlike each other" \
    the_screenshots_are_there
  check "scripts/check-release.sh's list of screens has them" the_release_lists_them
  check "docs/ui-review.md tells of axe-core on both pages, in both themes" the_review_tells_of_the_chat
}

# ---- Task 5: the documents.

the_spec_names_this_script() {
  file_has docs/SPEC.md '`scripts/check-chat-page.sh` (§14.7), pus într-un shard din `scripts/ci-plan.sh`' &&
    [ "$(grep -c 'check-chat-page.sh' docs/SPEC.md)" -ge 3 ] || {
    echo "docs/SPEC.md §14.7 doesn't name check-chat-page.sh with what it needs"
    return 1
  }
}

this_script_has_a_shard() {
  sed -n "/^full_shards='/,/^'\$/p" scripts/ci-plan.sh | grep -qE '(=| )check-chat-page( |$)'
}

the_notes_have_the_chat() {
  tracked .claude/rules/frontend-chat.md &&
    file_has .claude/rules/frontend-chat.md 'features/chat/**' '`ChatStore`' '`ChatCostsPage`' '`conversationMatcher`' &&
    in_file '- Chat: `.claude/rules/frontend-chat.md`' frontend/CLAUDE.md &&
    in_file 'scripts/check-chat-page.sh' .claude/rules/frontend-checks.md
}

task_5() {
  echo "29.5 The documents"
  check "scripts/check-chat-page.sh is tracked and executable" tracked_and_executable scripts/check-chat-page.sh
  check "docs/SPEC.md §24 and §14.7 name this script" the_spec_names_this_script
  check "this script is in a shard of scripts/ci-plan.sh" this_script_has_a_shard
  check "the frontend notes have the chat, and the checks' notes this script" the_notes_have_the_chat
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
