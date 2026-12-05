#!/bin/sh
# Acceptance checks for the chat's widening and its measurement (group 30 in the project's Tasks.md; docs/SPEC.md
# §26, §14.7; docs/UI_UX_SPEC.md §7.10). The tests and the specs hold the rules, so these checks run them, and add
# what they can't see: the real API process on a real PostgreSQL with pgvector, its worker reading real files of each
# kind, its Azure client sent to a stand-in for Azure and its Claude API client to a stand-in for the chat model, both
# in Node, the conversation's history as the stand-in gets it, scripts/measure-chat.sh on them, the page's build, the
# screenshots and the review.
#
# Usage: scripts/check-chat-measure.sh [task-number...]    (no arguments: every task)
# Exits non-zero if any check fails. What each task does, and needs:
#   1  the tests and the switch: the tests of the vectors of comments and files, the reading of each kind, the
#      chunks, the search with what matched, the chat's search tool, the history, the Claude API client's second
#      mark and the status; then the real API in Production stopped at start by Embeddings:FilesEnabled without the
#      vectorization and by Embeddings:MaxFileChunks over 1000, the message naming the setting and never a key.
#      Docker, PostgreSQL.
#   2  comments and files, end to end: the real API in Production with the files on, its clients sent to the
#      stand-ins. At its start the worker vectorizes a comment and reads the trial files of scripts/search-files/,
#      one of each kind, txt, md, pdf and docx, into chunks of 500 characters at most, each with its row in
#      attachment_texts, Read; the scanned PDF is NoText, a broken one Unreadable, both named in the log by id, and a
#      csv isn't read at all. POST /api/search/tasks finds a task by its comment, with the author and the moment and
#      no text, by each file, with its name, and by its own title, with nothing. In the chat, the model gets the
#      comment, its author as an alias, and the file's chunk; the answer's sources have foundIn and its search
#      inComments and inFiles. A changed comment goes to the model as it is now, and the next run makes its vector
#      again; a deleted file is found no more, its chunks and its row gone. The status says filesInSearch. The log
#      holds no file's name, no text and no key. Docker, PostgreSQL, Node.
#   3  the files off: on the same database, the API started again without Embeddings:FilesEnabled. A file added then
#      isn't read at the next start; the stand-in for Azure gets no text but the questions; the search finds no task
#      by a file, not even by one read before; the chat model gets no file's text; the status says filesInSearch
#      false. Docker, PostgreSQL, Node.
#   4  the conversation's memory (docs/SPEC.md §26.7): on the same API and stand-ins, a new conversation's question
#      goes alone, with the one mark of the instructions; the next one in it goes after the first, question and
#      answer as text, the person in them as an alias, with the second mark at the end of the history, at every
#      round; then only the last 5 go; a new conversation goes alone again; no user's name reaches the stand-in, and
#      the log counts the history and holds none of it. Docker, PostgreSQL, Node.
#   5  scripts/measure-chat.sh on the same API and stand-ins, with a list of these checks: twice each question, one
#      in the conversation of the one before, the table of each try, of each question and of the run, with its cost;
#      --search with its distances; neither prints the password, and a wrong option is refused. Docker, PostgreSQL,
#      Node.
#   6  the page: the specs, named after the rules (where a source was found, the counts, the files named in a new
#      conversation, the note on the memory) and passing; the texts of docs/UI_UX_SPEC.md §7.10 of group 30; the
#      conversation's card with a min-height of 0, so a long conversation scrolls in it and not the page; lint,
#      formatting and the production build warning of no style of the chat. Only the packages that scripts/setup.sh
#      installs.
#   7  the screenshots and the review: 7.10-chat in docs/screens/, light and dark, 1440x900, unlike each other;
#      docs/ui-review.md telling of axe-core on them, for group 30. Only the files, and Node.
#   8  the documents: docs/SPEC.md §26.11 and §14.7 name this script, in a shard of scripts/ci-plan.sh; compose.yaml
#      and .env.example with the files off unless set; docs/deploy.md naming EMBEDDINGS_FILES_ENABLED; the notes
#      name this script and what it covers. Only the files.
#
# Tasks 2 to 5 share one database and build on each other's work, so they are meant in this order: 3 leaves the API
# with the files off, which 4 and 5 don't need on.
#
# PostgreSQL means one with the pgvector extension installed, whose user may create databases, with its connection
# string in KANABOL_CHECK_DB or else in the API's user secrets (ConnectionStrings:Default); each run works in its own
# database, kanabol_chat_measure_check_<pid>, and drops it. Docker runs the tests' own PostgreSQL. The real API
# listens on port 5311, the stand-in for Azure on 5312 and the stand-in for the chat model on 5313. Nothing here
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
check_db="kanabol_chat_measure_check_$$"
api_dir=backend/src/Kanabol.Api
api_port=5311
API_URL="http://127.0.0.1:$api_port"
api_log="$scratch/api.log"
api_pid=
api_environment=
admin_connection=
stand_in_port=5312
stand_in_pid=
stand_in_dir="$scratch/stand-in"
chat_port=5313
chat_pid=

web=frontend
app=$web/src/app
chat_web=$app/features/chat
trial_files=scripts/search-files

admin_email=admin@kanabol.local
admin_name=Administrator
admin_password=only-for-these-checks
new_admin_password='alta parola pentru verificari'
stefan_name='Ștefan Pădure'
stefan_password='o parola doar pentru verificari'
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

tracked() {
  git ls-files --error-unmatch "$1" >/dev/null 2>&1
}

tracked_and_executable() { # tracked_and_executable <file>
  is 100755 "$(git ls-files -s -- "$1" | cut -c1-6)"
}

in_file() { # in_file <text> <file>
  grep -qF -- "$1" "$2"
}

lacks() { # lacks <fixed text> <file...>: none of them holds it
  text=$1
  shift
  ! grep -lF -- "$text" "$@" || {
    echo "holds $text"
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

lines_of() { # lines_of <file>: how many lines it has, as a bare number
  echo $(($(wc -l <"$1")))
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

# Starts the API on this run's database, with any other settings given as NAME=value, its output in the
# log given, and leaves its process id in started_pid. It doesn't wait.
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

# Turned on, the settings are checked at start: one wrong stops the API, and its message names the setting.
stops_at_start() { # stops_at_start <log name> <what the log has to say> [NAME=value...]
  stop_api
  need_database || return 1
  stopped_log="$scratch/$1"
  expected=$2
  shift 2
  launch_api "$stopped_log" Production "$@"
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
  lacks "$chat_key" "$stopped_log" && lacks "$probe_key" "$stopped_log"
}

# ---- Requests to the real API.

# An address no other request of this run has used, so the limit per address stays out of the way.
# The count is in a file, because every caller runs in a subshell, where a new value would be lost.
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
# restarts of the API. The Admin role has chat.use and chat.costs, as every permission.
admin_is_ready() {
  [ -n "${api_pid:-}" ] || no_files_api_is_up || return 1
  [ -n "${admin_token:-}" ] && return 0
  status_is 200 "$(login "$admin_email" "$admin_password")" || return 1
  first_token=$(body_field accessToken)
  status_is 200 "$(as "$first_token" POST /api/auth/change-password \
    "{\"currentPassword\":\"$admin_password\",\"newPassword\":\"$new_admin_password\"}")" || return 1
  admin_token=$(body_field accessToken)
  [ -n "$admin_token" ]
}

make_project() { # make_project <key> <name>: its id in project_id
  status_is 201 "$(as "$admin_token" POST /api/projects "{\"name\":\"$2\",\"key\":\"$1\",\"description\":null}")" || return 1
  project_id=$(body_field id)
}

make_task() { # make_task <project id> <title> <description JSON>: its id in task_id
  status_is 201 "$(as "$admin_token" POST "/api/projects/$1/tasks" \
    "{\"title\":\"$2\",\"description\":$3,\"priority\":\"Medium\",\"assigneeIds\":[]}")" || return 1
  task_id=$(body_field id)
}

upload() { # upload <task id> <file> [name it goes as]: its id in file_id, prints nothing
  status_is 201 "$(send POST "/api/tasks/$1/attachments" -H "Authorization: Bearer $admin_token" \
    -F "file=@$(native "$2");filename=${3:-$(basename "$2")}")" || return 1
  file_id=$(body_field id)
  [ -n "$file_id" ]
}

search() { # search <question>: the trial search, as the admin, the status printed
  as "$admin_token" POST /api/search/tasks "{\"question\":\"$1\"}"
}

ask() { # ask <question> [conversation id]: the answer in the scratch folder, prints the status
  as "$admin_token" POST /api/chat/answers "{\"question\":\"$1\",\"includeArchived\":false${2:+,\"conversationId\":\"$2\"}}"
}

# ---- The stand-ins.

# Azure's embeddings endpoint, as the SDK calls it: the vectors in base64, the usage, and one line per call in the
# requests file, with the path, the key, the counts, how many texts are longer than a question and which of its words
# the texts hold, but no text. A vector counts the words below, one of each thing these checks add, plus a small
# constant: a text is at distance 0 from a question with its word and about 0.9 from one without.
stand_in_is_up() {
  [ -n "$stand_in_pid" ] && kill -0 "$stand_in_pid" 2>/dev/null && return 0
  mkdir -p "$stand_in_dir"
  cat >"$stand_in_dir/azure.js" <<'JS'
const http = require('http');
const fs = require('fs');
const path = require('path');
const [port, dir] = process.argv.slice(2);
// The txt, the md, the pdf and the docx of scripts/search-files, the comment, the comment changed, the file added
// with the files off, the csv and a task's own title.
const words = ['frankfurt', 'cadou', 'saga', 'abonament', 'voucher', 'zmeura', 'lamaie', 'gutuie', 'ciresar'];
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
    note({
      path: req.url.split('?')[0],
      key: req.headers['api-key'] || '',
      texts: texts.length,
      long: texts.filter((text) => text.length > 80).length,
      words: words.filter((word) => texts.some((text) => plain(text).includes(word))),
      tokens,
    });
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

# The Messages API, as the SDK calls it. Any question gets a request for search_tasks, with the question as its text;
# the tool's results get a text naming every key in them and every alias (Om-1) the request holds. One line per call
# goes in the chat-requests file: the path, the key, the conversation's history before the question asked now (how
# many turns, their roles, whether they are text alone and whether the last one carries a mark of the prompt cache),
# the marks in all and the results, but no text. What the tools gave back goes in chat-results, and every request
# whole in chat-bodies, both the stand-in's own, for the checks to read.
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
const marked = (block) => JSON.stringify(block && block.cache_control) === '{"type":"ephemeral"}';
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
    fs.appendFileSync(path.join(dir, 'chat-bodies'), JSON.stringify(request) + '\n');
    // The question asked now: the last of the person's messages that isn't tool results. The conversation's earlier
    // questions and answers come before it (SPEC section 26.7).
    const at = request.messages.findLastIndex((message) => message.role === 'user' && !isResults(message));
    const question = text(request.messages[at].content);
    const history = request.messages.slice(0, at);
    const last = request.messages[request.messages.length - 1];
    const results = isResults(last) ? blocks(last).filter((block) => block.type === 'tool_result') : [];
    const system = Array.isArray(request.system) ? request.system : [];
    note({
      path: req.url.split('?')[0],
      key: (req.headers.authorization || '').replace(/^Bearer /, ''),
      history: history.length / 2,
      history_roles: history.map((message) => message.role).join(),
      history_text_only: history.every((message) => blocks(message).every((block) => block.type === 'text')),
      history_marked: history.length > 0 && marked(blocks(history[history.length - 1]).at(-1)),
      instructions_marked: marked(system.at(-1)),
      marks: (body.match(/"cache_control"/g) || []).length,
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
      return reply([{ type: 'tool_use', id: `toolu_${made + 1}`, name: 'search_tasks', input: { query: question }, caller: { type: 'direct' } }], 'tool_use');
    }
    const given = results.map((result) => JSON.parse(text(result.content)));
    fs.appendFileSync(path.join(dir, 'chat-results'), JSON.stringify({ question, given }) + '\n');
    const keys = [...new Set(given.flatMap((one) => (one.tasks || []).map((task) => task.key)))];
    const people = [...new Set(JSON.stringify(request.messages).match(/\bOm-\d+\b/g) || [])];
    const answer = (keys.length > 0 ? `Am gasit: ${keys.join(', ')}.` : 'N-am gasit nimic in task-uri.') +
      (people.length > 0 ? ` Oameni: ${people.join(', ')}.` : '');
    reply([{ type: 'text', text: answer, citations: null }], 'end_turn');
  });
}).listen(Number(port), '127.0.0.1');
JS
  : >"$stand_in_dir/chat-requests"
  : >"$stand_in_dir/chat-results"
  : >"$stand_in_dir/chat-bodies"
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

files_api_is_up() {
  stand_in_is_up && chat_stand_in_is_up || return 1
  # shellcheck disable=SC2086 # the settings are words without spaces
  start_api $models_on Embeddings__FilesEnabled=true
}

no_files_api_is_up() {
  stand_in_is_up && chat_stand_in_is_up || return 1
  # shellcheck disable=SC2086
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

# In Production the log is Serilog's compact JSON: the template, then each value as a property, in its order.
worker_made() { # worker_made <fixed text>: the line of the worker's last run holds it
  grep -E '"@mt":"The vectorization made ' "$api_log" | tail -n 1 | grep -qF -- "$1" || {
    grep -E 'The vectorization' "$api_log" | tail -n 1
    return 1
  }
}

# ---- Task 1: the tests and the switch.

measure_tests_pass() {
  tests_pass Kanabol.Domain.Tests "$(classes TaskEmbeddingTests AttachmentTextTests)" 15 || return 1
  tests_pass Kanabol.Application.Tests \
    "$(classes FileChunksTests FileTextTests EmbedFilesTests EmbedTasksTests SearchFilesTests SearchTasksTests TaskEmbeddingPersistenceTests EmbeddingsOptionsTests SearchTasksToolTests ToolNamesTests AskChatHistoryTests AnthropicChatModelTests FakeChatModelTests ChatStatusTests)" 223 ||
    return 1
  tests_pass Kanabol.Api.Tests "$(classes SearchEndpointTests ChatStatusEndpointTests ArchitectureTests)" 22
}

files_without_the_vectorization_stop() {
  stops_at_start api-files-alone.log \
    'Embeddings:FilesEnabled needs Embeddings:Enabled: the files' Embeddings__FilesEnabled=true
}

too_many_chunks_stop() {
  # shellcheck disable=SC2086
  stops_at_start api-chunks.log 'Embeddings:MaxFileChunks must be between 1 and 1000.' \
    $models_on Embeddings__FilesEnabled=true Embeddings__MaxFileChunks=1001
}

task_1() {
  echo "30.1 The tests and the switch"
  check "Docker is running" docker_is_running
  check "the tests of the comments, the files, the chunks, the search, the tool, the history and the status pass" \
    measure_tests_pass
  check "the files on without the vectorization stop the API at start, naming the setting" \
    files_without_the_vectorization_stop
  check "more than 1000 chunks of a file stop the API at start, naming the setting and no key" too_many_chunks_stop
}

# ---- Task 2: comments and files, end to end.

# Seven tasks of ALFA, none with a word of the stand-in for Azure in its title or description, so each is found only
# by what is added to it: ALFA-1 to ALFA-4 a trial file of each kind, ALFA-5 the scanned PDF, a broken one and a
# table, ALFA-6 a comment. ALFA-7's own title has its word. All is made while the worker sleeps.
widening_work_is_there() {
  [ -n "${comment_id:-}" ] && return 0
  files_api_is_up && admin_is_ready || return 1
  make_project ALFA 'Proba Alfa' || return 1
  make_task "$project_id" 'Procedura de restaurare' null && restore_id=$task_id || return 1
  make_task "$project_id" 'Articole pentru clienti' null && articles_id=$task_id || return 1
  make_task "$project_id" 'Exportul pentru contabilitate' null && export_id=$task_id || return 1
  make_task "$project_id" 'Regulile biroului' null && rules_id=$task_id || return 1
  make_task "$project_id" 'Factura de la furnizor' null && invoice_id=$task_id || return 1
  make_task "$project_id" 'Reclamatia unui client' '"Coletul a ajuns deteriorat."' && complaint_id=$task_id || return 1
  make_task "$project_id" 'Ciresar in gradina' null || return 1
  upload "$restore_id" "$trial_files/INF-25/procedura-de-restaurare.txt" && txt_id=$file_id || return 1
  upload "$articles_id" "$trial_files/SUP-4/articole-planificate.md" && md_id=$file_id || return 1
  upload "$export_id" "$trial_files/FAC-13/format-export-saga.pdf" && pdf_id=$file_id || return 1
  upload "$rules_id" "$trial_files/RU-25/ghidul-angajatului.docx" && docx_id=$file_id || return 1
  upload "$invoice_id" "$trial_files/FAC-14/factura-scanata.pdf" && scanned_id=$file_id || return 1
  printf '%%PDF-1.4\nnu e un PDF, doar inceputul unuia\n' >"$scratch/stricat.pdf"
  upload "$invoice_id" "$scratch/stricat.pdf" && broken_id=$file_id || return 1
  printf 'luna;fructul\nnoiembrie;gutuie\n' >"$scratch/tabel.csv"
  upload "$invoice_id" "$scratch/tabel.csv" || return 1
  status_is 201 "$(as "$admin_token" POST "/api/tasks/$complaint_id/comments" \
    '{"body":"I-am dat clientului un voucher de 100 de lei, ca scuze."}')" || return 1
  comment_id=$(body_field id)
  [ -n "$comment_id" ]
}

# The API started again, with the files on: its worker finds the work at its start.
widening_is_ready() {
  [ -n "${widened:-}" ] && return 0
  widening_work_is_there || return 1
  stop_api
  files_api_is_up && worker_ran || return 1
  widened=yes
}

# Each kind read into chunks, the scanned PDF without text and the broken one unreadable; the csv has no row.
files_are_read_by_kind() {
  widening_is_ready || return 1
  is 'articole-planificate.md:Read,true,false factura-scanata.pdf:NoText,false,false format-export-saga.pdf:Read,true,false ghidul-angajatului.docx:Read,true,false procedura-de-restaurare.txt:Read,true,false stricat.pdf:Unreadable,false,false tabel.csv:-' \
    "$(in_db "SELECT string_agg(a.file_name || ':' || coalesce(t.state || ',' || (t.chunks > 0) || ',' || t.is_cut, '-'), ' ' ORDER BY a.file_name)
      FROM attachments a LEFT JOIN attachment_texts t ON t.attachment_id = a.id")"
}

# A row for each chunk, of at most 500 characters, holding its text.
chunks_hold_their_text() {
  widening_is_ready || return 1
  is "$(in_db "SELECT sum(chunks) FROM attachment_texts")|true" \
    "$(in_db "SELECT count(*), (max(length(content)) <= 500)::text FROM task_embeddings WHERE source = 'File'")" || return 1
  for pair in "$txt_id:Frankfurt" "$md_id:card cadou" "$pdf_id:Windows-1250" "$docx_id:abonament"; do
    [ "$(in_db "SELECT count(*) FROM task_embeddings WHERE attachment_id = '${pair%%:*}' AND content LIKE '%${pair#*:}%'")" -ge 1 ] || {
      echo "no chunk of ${pair%%:*} holds ${pair#*:}"
      return 1
    }
  done
}

# Seven tasks, the comment and the chunks, six files read; the csv's word never went to Azure.
worker_logs_the_files_by_id() {
  widening_is_ready || return 1
  worker_made '"TaskCount":7,"CommentCount":1,' && worker_made '"FileCount":6,' || return 1
  grep -F '"@mt":"The file {AttachmentId} has no text' "$api_log" | grep -qF "\"AttachmentId\":\"$scanned_id\"" || {
    echo "the log doesn't name the scanned PDF as having no text"
    return 1
  }
  grep -F '"@mt":"The file {AttachmentId} can' "$api_log" | grep -qF "\"AttachmentId\":\"$broken_id\"" || {
    echo "the log doesn't name the broken PDF as unreadable"
    return 1
  }
  is 'false|true' "$(seen requests "[r.some(x => x.words.includes('gutuie')), r.some(x => x.words.includes('frankfurt') && x.long > 0)].join('|')")"
}

# The comment: its author and when, and no text, which only the chat model gets.
search_finds_by_the_comment() {
  widening_is_ready || return 1
  status_is 200 "$(search 'voucher de scuze')" || return 1
  is "ALFA-6|Comment|$admin_name|true|false|true" "$(json "[b.tasks[0].key, b.tasks[0].foundIn.kind, b.tasks[0].foundIn.author,
    !Number.isNaN(Date.parse(b.tasks[0].foundIn.at)), JSON.stringify(b.tasks[0].foundIn).includes('voucher'),
    b.tasks[0].distance < 0.01 && b.tasks.slice(1).every(t => !t.foundIn)].join('|')")"
}

search_finds_by_each_file() {
  widening_is_ready || return 1
  for found in 'frankfurt:ALFA-1:procedura-de-restaurare.txt' 'cadou:ALFA-2:articole-planificate.md' \
    'saga:ALFA-3:format-export-saga.pdf' 'abonament:ALFA-4:ghidul-angajatului.docx'; do
    word=${found%%:*}
    rest=${found#*:}
    status_is 200 "$(search "$word")" || return 1
    is "${rest%%:*}|File|${rest#*:}|true" "$(json "[b.tasks[0].key, b.tasks[0].foundIn && b.tasks[0].foundIn.kind,
      b.tasks[0].foundIn && b.tasks[0].foundIn.fileName, b.tasks[0].distance < 0.01].join('|')")" || return 1
  done
}

search_finds_by_its_own_text() {
  status_is 200 "$(search 'ciresar')" || return 1
  is 'ALFA-7|true' "$(json "[b.tasks[0].key, !b.tasks[0].foundIn && b.tasks[0].distance < 0.01].join('|')")"
}

# The file's chunk goes to the model, cut at 500 characters, with the file's name; the answer says where it found it.
chat_gets_the_files_chunk() {
  widening_is_ready || return 1
  status_is 200 "$(ask 'unde e frankfurt')" || return 1
  is 'File|procedura-de-restaurare.txt|1|0' "$(json "(s => [s.foundIn.kind, s.foundIn.fileName])(b.sources.find(s => s.key === 'ALFA-1'))
    .concat([b.searches[0].inFiles, b.searches[0].inComments]).join('|')")" || return 1
  is 'file|procedura-de-restaurare.txt|true|true|true' "$(seen chat-results "(t => [t.found_in, t.file.name, t.file.text.includes('Frankfurt'),
    t.file.text.length <= 500, r.at(-1).given[0].tasks.filter(o => o.key !== 'ALFA-1').every(o => !('found_in' in o) && !('file' in o))])
    (r.at(-1).given[0].tasks.find(o => o.key === 'ALFA-1')).join('|')")"
}

# The comment goes to the model with its author as an alias; the answer has the author's name.
chat_gets_the_comment() {
  status_is 200 "$(ask 'cui i-am dat un voucher')" || return 1
  is "Comment|$admin_name|1|0" "$(json "(s => [s.foundIn.kind, s.foundIn.author])(b.sources.find(s => s.key === 'ALFA-6'))
    .concat([b.searches[0].inComments, b.searches[0].inFiles]).join('|')")" || return 1
  is 'comment|true|true|true' "$(seen chat-results "(t => [t.found_in, /^Om-[0-9]+$/.test(t.comment.author),
    t.comment.text.includes('voucher'), !!t.comment.date])(r.at(-1).given[0].tasks.find(o => o.key === 'ALFA-6')).join('|')")"
}

# Changed, the comment goes to the model as it is now, before the worker runs again.
changed_comment_goes_as_it_is_now() {
  status_is 200 "$(as "$admin_token" PUT "/api/comments/$comment_id" \
    '{"body":"I-am dat clientului un voucher de 100 de lei si o zmeura, ca scuze."}')" || return 1
  status_is 200 "$(ask 'cui i-am dat un voucher')" || return 1
  is true "$(seen chat-results "r.at(-1).given[0].tasks.find(o => o.key === 'ALFA-6').comment.text.includes('zmeura')")"
}

# The next run makes its vector again, alone, and the search finds it by its new word.
changed_comment_is_vectorized_again() {
  stop_api
  files_api_is_up && worker_ran || return 1
  worker_made '"VectorCount":1,"BatchCount":1,"TaskCount":0,"CommentCount":1,' || return 1
  in_db "SELECT content FROM task_embeddings WHERE comment_id = '$comment_id'" | grep -qF zmeura || {
    echo "the comment's row doesn't hold its new text"
    return 1
  }
  status_is 200 "$(search 'zmeura')" || return 1
  is 'ALFA-6|Comment' "$(json "[b.tasks[0].key, b.tasks[0].foundIn && b.tasks[0].foundIn.kind].join('|')")"
}

deleted_file_is_found_no_more() {
  widening_is_ready || return 1
  status_is 204 "$(as "$admin_token" DELETE "/api/attachments/$docx_id")" || return 1
  is '0|0' "$(in_db "SELECT (SELECT count(*) FROM task_embeddings WHERE attachment_id = '$docx_id'),
    (SELECT count(*) FROM attachment_texts WHERE attachment_id = '$docx_id')")" || return 1
  status_is 200 "$(search 'abonament')" || return 1
  is true "$(json "b.tasks.every(t => !t.foundIn && t.distance > 0.5)")"
}

files_in_search_is_told() { # files_in_search_is_told <true|false>
  status_is 200 "$(as "$admin_token" GET /api/chat/status)" || return 1
  is "$1" "$(json b.filesInSearch)"
}

# Every start's log, those before the last one kept by stop_api.
widening_log_holds_no_text() {
  touch "$scratch/api-earlier.log"
  for text in "$probe_key" "$chat_key" procedura-de-restaurare articole-planificate format-export-saga \
    ghidul-angajatului factura-scanata stricat.pdf tabel.csv Frankfurt frankfurt voucher zmeura Windows-1250 'card cadou'; do
    lacks "$text" "$api_log" "$scratch/api-earlier.log" || return 1
  done
}

task_2() {
  echo "30.2 Comments and files, on the real API against stand-ins for Azure and the chat model"
  check "Docker is running" docker_is_running
  check "the worker reads each kind into chunks, the scanned PDF without text, the broken one unreadable, no csv" \
    files_are_read_by_kind
  check "each chunk is a row of 500 characters at most, holding its text" chunks_hold_their_text
  check "the worker's line counts the comment and the files, names those without text by id, never reads the csv" \
    worker_logs_the_files_by_id
  check "the search finds a task by its comment, with the author and the moment, no text" search_finds_by_the_comment
  check "the search finds a task by each kind of file, with its name" search_finds_by_each_file
  check "a task found by its own title has no foundIn" search_finds_by_its_own_text
  check "the chat model gets the file's chunk with its name; the answer says it was found in a file" \
    chat_gets_the_files_chunk
  check "the chat model gets the comment, its author as an alias; the answer has the author's name" chat_gets_the_comment
  check "a changed comment goes to the chat model as it is now" changed_comment_goes_as_it_is_now
  check "the next run makes the changed comment's vector again, alone" changed_comment_is_vectorized_again
  check "a deleted file takes its chunks and its row, and is found no more" deleted_file_is_found_no_more
  check "the status says the files are in the search" files_in_search_is_told true
  check "the API's log holds no file's name, no text and no key" widening_log_holds_no_text
}

# ---- Task 3: the files off.

# The API started again without the files, a file added then, and started again: nothing of a file goes anywhere.
files_off_is_ready() {
  [ -n "${files_off:-}" ] && return 0
  widening_is_ready || return 1
  azure_before=$(lines_of "$stand_in_dir/requests")
  chat_before=$(lines_of "$stand_in_dir/chat-results")
  stop_api
  no_files_api_is_up && worker_ran || return 1
  {
    echo 'Lista de cumparaturi pentru biroul de la etajul doi'
    echo
    echo 'O lamaie pentru ceai, cafea boabe, zahar brun si servetele de hartie. Se comanda vinerea, de la furnizorul obisnuit.'
  } >"$scratch/cumparaturi.txt"
  upload "$restore_id" "$scratch/cumparaturi.txt" && off_file_id=$file_id || return 1
  stop_api
  no_files_api_is_up && worker_ran || return 1
  files_off=yes
}

off_file_is_not_read() {
  files_off_is_ready || return 1
  is '0|0' "$(in_db "SELECT (SELECT count(*) FROM attachment_texts WHERE attachment_id = '$off_file_id'),
    (SELECT count(*) FROM task_embeddings WHERE attachment_id = '$off_file_id')")" || return 1
  worker_made '"VectorCount":0,' && worker_made '"FileCount":0,'
}

search_finds_no_task_by_a_file() {
  files_off_is_ready || return 1
  for word in frankfurt cadou saga lamaie; do
    status_is 200 "$(search "$word")" || return 1
    is true "$(json "b.tasks.every(t => (!t.foundIn || t.foundIn.kind !== 'File') && t.distance > 0.5)")" || {
      echo "searching for $word"
      return 1
    }
  done
}

no_file_text_reaches_the_chat_model() {
  files_off_is_ready || return 1
  status_is 200 "$(ask 'unde e frankfurt')" || return 1
  is 'true|0' "$(json "[b.sources.every(s => !s.foundIn || s.foundIn.kind !== 'File'), b.searches[0].inFiles].join('|')")" || return 1
  is 'true|true' "$(seen chat-results "(after => [after.length > 0, after.every(x => x.given.every(g => (g.tasks || [])
    .every(t => t.found_in !== 'file' && !('file' in t))))].join('|'))(r.slice($chat_before))")" || return 1
  tail -n 1 "$stand_in_dir/chat-bodies" >"$scratch/last-body"
  for text in 'centrul de date' 'Windows-1250' 'card cadou' 'lamaie pentru ceai' procedura-de-restaurare; do
    lacks "$text" "$scratch/last-body" || return 1
  done
}

# Since the files went off, two starts of the worker and the searches: only the questions, never a file's text.
no_file_text_reaches_azure() {
  files_off_is_ready || return 1
  is 'true|true|false' "$(seen requests "(after => [after.length > 0, after.every(x => x.texts === 1 && x.long === 0),
    r.some(x => x.words.includes('lamaie') && x.long > 0)].join('|'))(r.slice($azure_before))")"
}

task_3() {
  echo "30.3 The files off, on the same database"
  check "Docker is running" docker_is_running
  check "a file added with the files off isn't read at the next start" off_file_is_not_read
  check "the search finds no task by a file, not even by one read before" search_finds_no_task_by_a_file
  check "no file's text reaches the chat model" no_file_text_reaches_the_chat_model
  check "the stand-in for Azure gets only the questions, never a file's text" no_file_text_reaches_azure
  check "the status says the files aren't in the search" files_in_search_is_told false
}

# ---- Task 4: the conversation's memory.

# The second user, with diacritics in his name, so the history has a name to hide.
stefan_is_there() {
  [ -n "${stefan_id:-}" ] && return 0
  admin_is_ready || return 1
  admin_role=$(in_db "SELECT id FROM roles WHERE name = 'Admin'")
  status_is 201 "$(as "$admin_token" POST /api/users "{\"email\":\"stefan@kanabol.local\",\"displayName\":\"$stefan_name\",\"roleId\":\"$admin_role\",\"initialPassword\":\"$stefan_password\"}")" || return 1
  stefan_id=$(body_field id)
}

memory_is_ready() {
  widening_is_ready && stefan_is_there || return 1
  [ -n "${api_pid:-}" ] || no_files_api_is_up
}

# What the stand-in got for the question just asked: from the line given on.
asked_since() { # asked_since <line> <JavaScript expression on each of those lines, x>
  seen chat-requests "r.slice($1).map(x => $2).join()"
}

new_conversation_goes_alone() {
  memory_is_ready || return 1
  before=$(lines_of "$stand_in_dir/chat-requests")
  status_is 200 "$(ask "ce stie $stefan_name despre frankfurt")" || return 1
  first_conversation=$(json b.conversationId)
  is "Oameni: $stefan_name." "$(json "b.text.slice(b.text.indexOf('Oameni:'))")" || return 1
  is '0:1:true,0:1:true' "$(asked_since "$before" "[x.history, x.marks, x.instructions_marked].join(':')")"
}

# The first question and its answer, as text, before the second, the person in both as an alias, with the second mark
# at the end of them; the same at the second round.
history_goes_before_the_question() {
  [ -n "${first_conversation:-}" ] || new_conversation_goes_alone || return 1
  before=$(lines_of "$stand_in_dir/chat-requests")
  status_is 200 "$(ask 'si ce mai stie' "$first_conversation")" || return 1
  is "$first_conversation" "$(json b.conversationId)" || return 1
  is '1:2:user,assistant:true:true:true,1:2:user,assistant:true:true:true' \
    "$(asked_since "$before" "[x.history, x.marks, x.history_roles, x.history_text_only, x.history_marked, x.instructions_marked].join(':')")" || return 1
  tail -n 1 "$stand_in_dir/chat-bodies" >"$scratch/history-body"
  is 'ce stie Om-1 despre frankfurt|true|si ce mai stie' "$(node -e "
    const m = JSON.parse(require('fs').readFileSync(process.argv[1], 'utf8')).messages;
    const text = (c) => (typeof c === 'string' ? c : c.map((b) => b.text || '').join(''));
    console.log([text(m[0].content), text(m[1].content).startsWith('Am gasit: ALFA-1') && text(m[1].content).endsWith('Oameni: Om-1.'),
      text(m[2].content)].join('|'))" "$(native "$scratch/history-body")" | tr -d '\r')"
}

# Four more questions make six; the seventh gets the last five, from the second on.
only_the_last_five_go() {
  [ -n "${first_conversation:-}" ] || history_goes_before_the_question || return 1
  for word in cadou saga voucher ciresar; do
    status_is 200 "$(ask "si despre $word" "$first_conversation")" || return 1
  done
  before=$(lines_of "$stand_in_dir/chat-requests")
  status_is 200 "$(ask 'si ultima intrebare' "$first_conversation")" || return 1
  is '5:2,5:2' "$(asked_since "$before" "[x.history, x.marks].join(':')")" || return 1
  tail -n 1 "$stand_in_dir/chat-bodies" >"$scratch/history-body"
  is 'si ce mai stie|si despre ciresar' "$(node -e "
    const m = JSON.parse(require('fs').readFileSync(process.argv[1], 'utf8')).messages;
    const text = (c) => (typeof c === 'string' ? c : c.map((b) => b.text || '').join(''));
    console.log([text(m[0].content), text(m[8].content)].join('|'))" "$(native "$scratch/history-body")" | tr -d '\r')"
}

new_conversation_starts_from_nothing() {
  memory_is_ready || return 1
  before=$(lines_of "$stand_in_dir/chat-requests")
  status_is 200 "$(ask 'si ce mai stie')" || return 1
  [ "$(json b.conversationId)" != "${first_conversation:-}" ] || {
    echo "the question went into the first conversation"
    return 1
  }
  is '0:1,0:1' "$(asked_since "$before" "[x.history, x.marks].join(':')")"
}

# Every request the stand-in got, whole: no display name of any user, as a whole name, in any case and with or
# without diacritics, as the aliases find them; and the aliases are there.
no_name_reaches_the_model() {
  memory_is_ready || return 1
  in_db "SELECT display_name FROM users" >"$scratch/names"
  node -e "const fs = require('fs');
    const plain = (text) => text.normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();
    const bodies = plain(fs.readFileSync(process.argv[1], 'utf8'));
    const names = fs.readFileSync(process.argv[2], 'utf8').split('\n').map(n => n.trim()).filter(Boolean);
    const leaked = names.filter(name => new RegExp('(?<![\\\\p{L}\\\\p{N}])' + plain(name).split(/\s+/).join('\\\\s+') + '(?![\\\\p{L}\\\\p{N}])', 'u').test(bodies));
    console.log([names.length, leaked.join() || 'none', bodies.includes('om-1')].join('|'))" \
    "$(native "$stand_in_dir/chat-bodies")" "$(native "$scratch/names")" | tr -d '\r' >"$scratch/leaks"
  is '2|none|true' "$(cat "$scratch/leaks")"
}

memory_log_holds_no_history() {
  touch "$scratch/api-earlier.log"
  cat "$api_log" "$scratch/api-earlier.log" >"$scratch/api-all.log"
  file_has "$scratch/api-all.log" 'after {HistoryCount} earlier questions' '"HistoryCount":0' '"HistoryCount":1' \
    '"HistoryCount":5' || return 1
  for text in 'ce stie' 'si ce mai stie' 'si despre' 'ultima intrebare' 'Am gasit' 'Oameni:' 'tefan P' 'Om-1'; do
    lacks "$text" "$scratch/api-all.log" || return 1
  done
}

task_4() {
  echo "30.4 The conversation's memory, on the same API and stand-ins"
  check "Docker is running" docker_is_running
  check "a new conversation's question goes alone, with the one mark of the instructions" new_conversation_goes_alone
  check "the next question goes after the first and its answer, as text, aliased, with the second mark, at every round" \
    history_goes_before_the_question
  check "after six questions, only the last five go" only_the_last_five_go
  check "a new conversation starts from nothing" new_conversation_starts_from_nothing
  check "no user's name reaches the chat model, and the aliases do" no_name_reaches_the_model
  check "the log counts the history and holds none of it" memory_log_holds_no_history
}

# ---- Task 5: scripts/measure-chat.sh on the stand-ins.

# A list of these checks, on their own tasks. The stand-in for Azure puts a text without one of its words at distance
# 0 from a question without one, so the search finds ALFA-7 at 0 and the comment, with two of its words, at about 0.3.
measure_is_ready() {
  memory_is_ready || return 1
  cat >"$scratch/questions.txt" <<'LIST'
# The list of scripts/check-chat-measure.sh, on the tasks it makes.
1|-|ALFA-6|voucher|cui i-am dat un voucher
2|follows|ALFA-6|-|si ce s-a mai intamplat
3|-|ALFA-7|-|ce e cu ciresar
4|-|nimic|-|reteta de sarmale
LIST
}

measure() { # measure <file of its table> [option...]: the run's errors next to its table
  out=$1
  shift
  KANABOL_ADMIN_PASSWORD=$new_admin_password sh scripts/measure-chat.sh --questions "$(native "$scratch/questions.txt")" \
    "$@" "$API_URL" >"$out" 2>"$out.err" || {
    tail -n 15 "$out.err"
    return 1
  }
}

measure_writes_the_table() {
  measure_is_ready || return 1
  before=$(lines_of "$stand_in_dir/chat-requests")
  measure "$scratch/measure.md" --times 2 || return 1
  file_has "$scratch/measure.md" '# Măsurarea chat-ului, ' "4 întrebări, de 2 ori, pe $API_URL, cu modelul " \
    '## Fiecare încercare' '## Pe întrebări' '## Toată trecerea' '- Erori: 0 din 8.' '- Costul, din calculator, pe ' \
    '| 2 | si ce s-a mai intamplat (după cea dinainte) |' '| 4 | reteta de sarmale |' || return 1
  is 8 "$(grep -cE '^\| [1-4] \| [12] \| Answered \|' "$scratch/measure.md")" || return 1
  # The question that follows goes in its conversation, after the one before: one turn of history, at each round.
  is 4 "$(seen chat-requests "r.slice($before).filter(x => x.history === 1).length")"
}

measure_search_writes_the_distances() {
  measure_is_ready || return 1
  measure "$scratch/search.md" --search || return 1
  file_has "$scratch/search.md" '# Distanțele căutării, ' '| # | Așteptate |' \
    '- Cel mai apropiat task, la întrebările fără nimic potrivit: ' || return 1
  grep -qE '^- Cel mai apropiat task așteptat, la întrebările cu ceva potrivit: 0,000 – 0,[0-9]{3}\.$' "$scratch/search.md" &&
    grep -E '^\| 3 \|' "$scratch/search.md" | grep -qF 'ALFA-7 0,000' || {
    grep -E 'Cel mai apropiat|^\| [0-9]' "$scratch/search.md"
    return 1
  }
}

measure_prints_no_password() {
  for file in measure.md measure.md.err search.md search.md.err; do
    [ -f "$scratch/$file" ] || {
      echo "no $file: the runs above didn't happen"
      return 1
    }
    lacks "$new_admin_password" "$scratch/$file" || return 1
  done
}

measure_refuses_a_wrong_option() {
  sh scripts/measure-chat.sh --never "$API_URL" >"$scratch/wrong.out" 2>&1
  is 2 "$?" && in_file 'no option --never' "$scratch/wrong.out"
}

task_5() {
  echo "30.5 scripts/measure-chat.sh on the same API and stand-ins"
  check "Docker is running" docker_is_running
  check "the chat's table: each try, each question, the run and its cost; one question in the conversation before" \
    measure_writes_the_table
  check "--search gives the distances of the tasks expected and of the others" measure_search_writes_the_distances
  check "neither run prints the password" measure_prints_no_password
  check "a wrong option is refused" measure_refuses_a_wrong_option
}

# ---- Task 6: the page.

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
  spec_names "$chat_web/chat-answer.spec.ts" \
    'say where a task was found when a comment or a file matched, and nothing for its own text' &&
    spec_names "$chat_web/chat-details.spec.ts" 'says how many it found in comments and in files, never a zero' \
      'names a comment by its author and its day, and a file by its name' &&
    spec_names "$chat_web/chat-page.spec.ts" 'names the files in the empty state when the search reads them' \
      'Chat-ul ține minte ultimele 5 întrebări din conversația aceasta.'
}

# docs/UI_UX_SPEC.md §7.10, word for word where it gives the words. The page's own files are read as one text, their
# whitespace one space, since a template wraps a sentence; the specs, which say the same words, aren't in it.
the_texts_follow_the_ui_spec() {
  page_text="$scratch/page-text"
  find "$chat_web" \( -name '*.ts' -o -name '*.html' \) ! -name '*.spec.ts' ! -name '*-testing.ts' -exec cat {} + |
    tr '\r\n\t' '   ' | tr -s ' ' >"$page_text"
  for words in 'Chat-ul ține minte ultimele 5 întrebări din conversația aceasta.' 'Într-un comentariu' 'În fișierul ' \
    '1 într-un comentariu' ' în comentarii' '1 într-un fișier' ' în fișiere' 'cu comentariile și fișierele lor,' \
    'chat_bubble' 'attach_file'; do
    grep -qF -- "$words" "$page_text" || {
      echo "the page doesn't say: $words"
      return 1
    }
  done
  in_file 'foundIn' "$chat_web/models.ts" && in_file 'filesInSearch' "$chat_web/chat-store.ts"
}

# Without it the grid's row grows as the conversation, the page scrolls and the field leaves the window, found from
# the screenshots of group 30, the first with two questions in one conversation. Layout isn't in the specs' jsdom.
the_conversation_scrolls_in_its_card() {
  sed -n '/^\.conversation {/,/^}/p' "$chat_web/chat-page.scss" | grep -qxF '  min-height: 0;' || {
    echo "chat-page.scss: .conversation has no 'min-height: 0;', so a long conversation grows the page"
    return 1
  }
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

task_6() {
  echo "30.6 The chat page"
  check "the specs name the rules: where a source was found, the counts, the files, the memory" the_specs_name_the_rules
  check "the chat's specs pass" specs_pass 'src/app/features/chat/*.spec.ts' 112
  check "the texts follow docs/UI_UX_SPEC.md §7.10 of group 30" the_texts_follow_the_ui_spec
  check "a long conversation scrolls in its card, not the page" the_conversation_scrolls_in_its_card
  check "the lint is clean" frontend_lint_is_clean
  check "the chat's formatting is clean" frontend_formatting_is_clean
  check "the production build passes" built
  check "the build warns of no style of the chat" the_build_warns_of_no_chat_style
  [ -f "$scratch/build.log" ] && printf '        %s\n' "$(plain "$scratch/build.log" | grep -F 'Initial total' | tr -s ' ')"
}

# ---- Task 7: the screenshots and the review.

png_size() { # png_size <file>: its width x height, from the IHDR chunk
  node -e "const b = require('fs').readFileSync(process.argv[1]);
    if (b.toString('latin1', 1, 4) !== 'PNG' || b.toString('latin1', 12, 16) !== 'IHDR') process.exit(1);
    console.log(b.readUInt32BE(16) + 'x' + b.readUInt32BE(20));" "$(native "$1")"
}

the_screenshots_are_there() {
  for scheme in light dark; do
    file="docs/screens/7.10-chat-$scheme.png"
    tracked "$file" || {
      echo "$file is missing or not tracked"
      return 1
    }
    is 1440x900 "$(png_size "$file")" || {
      echo "in $file"
      return 1
    }
  done
  if cmp -s docs/screens/7.10-chat-light.png docs/screens/7.10-chat-dark.png; then
    echo "7.10-chat is the same picture in both themes"
    return 1
  fi
}

the_review_tells_of_the_widening() {
  section=$(sed -n '/^## Grupul 30: lărgirea chat-ului/,/^## /p' docs/ui-review.md)
  [ -n "$section" ] || {
    echo "docs/ui-review.md has no section '## Grupul 30: lărgirea chat-ului'"
    return 1
  }
  for words in '7.10-chat' 'axe-core' '| 7.10 Chat' 'Într-un comentariu' 'În fișierul' \
    'Chat-ul ține minte ultimele 5 întrebări din conversația aceasta.'; do
    printf '%s' "$section" | grep -qF -- "$words" || {
      echo "group 30's section of docs/ui-review.md doesn't say: $words"
      return 1
    }
  done
}

task_7() {
  echo "30.7 The screenshots and docs/ui-review.md"
  check "7.10-chat is there, light and dark, 1440x900, unlike each other" the_screenshots_are_there
  check "docs/ui-review.md tells of axe-core on the chat, for group 30" the_review_tells_of_the_widening
}

# ---- Task 8: the documents.

the_spec_names_this_script() {
  file_has docs/SPEC.md '`scripts/check-chat-measure.sh` (§14.7), pus într-un shard din `scripts/ci-plan.sh`' &&
    [ "$(grep -c 'check-chat-measure.sh' docs/SPEC.md)" -ge 3 ] || {
    echo "docs/SPEC.md §26.11 and §14.7 don't name check-chat-measure.sh with what it needs"
    return 1
  }
}

this_script_has_a_shard() {
  sed -n "/^full_shards='/,/^'\$/p" scripts/ci-plan.sh | grep -qE '(=| )check-chat-measure( |$)'
}

files_off_unless_set() {
  file_has compose.yaml 'Embeddings__FilesEnabled: ${EMBEDDINGS_FILES_ENABLED:-false}' &&
    file_has .env.example '# EMBEDDINGS_FILES_ENABLED=' &&
    file_has docs/deploy.md 'EMBEDDINGS_FILES_ENABLED'
}

the_notes_name_this_script() {
  in_file 'scripts/check-chat-measure.sh' .claude/rules/backend-checks.md &&
    in_file 'scripts/check-chat-measure.sh' .claude/rules/frontend-checks.md &&
    in_file 'scripts/check-chat-measure.sh' .claude/rules/backend-search.md &&
    in_file 'scripts/check-chat-measure.sh' .claude/rules/backend-chat.md &&
    file_has "$backend_notes" 'Embeddings:FilesEnabled' 'attachment_texts' 'HistoryQuestions' 'scripts/measure-chat.sh'
}

task_8() {
  echo "30.8 The documents"
  check "scripts/check-chat-measure.sh is tracked and executable" tracked_and_executable scripts/check-chat-measure.sh
  check "docs/SPEC.md §26.11 and §14.7 name this script" the_spec_names_this_script
  check "this script is in a shard of scripts/ci-plan.sh" this_script_has_a_shard
  check "the files are off unless set, in compose.yaml, .env.example and docs/deploy.md" files_off_unless_set
  check "the notes name this script, the files' setting, their table, the history and the measurement" \
    the_notes_name_this_script
}

tasks=${*:-1 2 3 4 5 6 7 8}
for task in $tasks; do
  case "$task" in
    1) task_1 ;;
    2) task_2 ;;
    3) task_3 ;;
    4) task_4 ;;
    5) task_5 ;;
    6) task_6 ;;
    7) task_7 ;;
    8) task_8 ;;
    *)
      echo "No task $task: there are 1 to 8."
      failures=$((failures + 1))
      ;;
  esac
done

if [ "$failures" -gt 0 ]; then
  echo "$failures check(s) failed."
  exit 1
fi
echo "All checks passed."
