// The measurement of the chat (docs/SPEC.md section 26.1), run by scripts/measure-chat.sh, whose header says how.
// It asks a running Kanabol, through its API, the questions of scripts/chat-questions.txt, as many times as asked,
// and writes a Markdown table: for each try how it ended, the sources against the tasks expected, the searches and
// the figures asked for, the tokens and the time; then each question's tries together, and the cost of the run,
// read from the cost calculator before and after it. With --search it asks only the trial search, with no chat
// model, and writes the distances of the tasks expected against the others'. It reads no key and prints no password.

import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));

function usage(problem) {
  if (problem) {
    console.error(`measure-chat.sh: ${problem}`);
  }
  console.error(
    "Usage: KANABOL_ADMIN_PASSWORD=... scripts/measure-chat.sh [--times n] [--only 1,2,5] [--model id] [--search] [--questions file] [url]",
  );
  process.exit(2);
}

const options = {
  times: 3,
  only: null,
  model: null,
  search: false,
  questions: join(here, "chat-questions.txt"),
  url: "http://localhost:4200",
};
const args = process.argv.slice(2);
while (args.length > 0) {
  const arg = args.shift();
  const value = () => args.shift() ?? usage(`${arg} needs a value`);
  if (arg === "--times") {
    options.times = Number(value());
    if (
      !Number.isInteger(options.times) ||
      options.times < 1 ||
      options.times > 10
    )
      usage("--times is 1 to 10");
  } else if (arg === "--only") {
    options.only = new Set(
      value()
        .split(",")
        .map((number) => Number(number)),
    );
  } else if (arg === "--model") {
    options.model = value();
  } else if (arg === "--search") {
    options.search = true;
  } else if (arg === "--questions") {
    options.questions = value();
  } else if (arg.startsWith("-")) {
    usage(`no option ${arg}`);
  } else {
    options.url = arg.replace(/\/$/, "");
  }
}

const password = process.env.KANABOL_ADMIN_PASSWORD;
if (!password) usage("KANABOL_ADMIN_PASSWORD is missing");
const email = process.env.KANABOL_ADMIN_EMAIL || "admin@kanabol.local";

// ---- The list.

function readQuestions(file) {
  const questions = [];
  for (const line of readFileSync(file, "utf8").split(/\r?\n/)) {
    if (line.trim() === "" || line.startsWith("#")) continue;
    const fields = line.split("|");
    if (fields.length < 5)
      usage(`${file}: a line has fewer than 5 fields: ${line}`);
    const [number, asked, expected, fact, ...rest] = fields;
    const flags = asked === "-" ? [] : asked.split(",");
    for (const flag of flags) {
      if (flag !== "archived" && flag !== "follows")
        usage(`${file}: question ${number} is asked "${flag}"`);
    }
    questions.push({
      number: Number(number),
      archived: flags.includes("archived"),
      follows: flags.includes("follows"),
      expected:
        expected === "nimic"
          ? []
          : expected === "?"
            ? null
            : expected.split(","),
      fact: fact === "-" ? null : fact,
      text: rest.join("|"),
    });
  }
  return questions;
}

const all = readQuestions(options.questions);
const questions = options.only
  ? all.filter((question) => options.only.has(question.number))
  : all;
if (questions.length === 0) usage("no question to ask");
for (const question of questions) {
  if (
    question.follows &&
    !questions.some((other) => other.number === question.number - 1)
  ) {
    usage(
      `question ${question.number} goes on from ${question.number - 1}, which isn't asked`,
    );
  }
}

// ---- The API.

let token = null;

async function call(method, path, body) {
  const started = performance.now();
  let response;
  try {
    response = await fetch(options.url + path, {
      method,
      headers: {
        "Content-Type": "application/json",
        ...(token ? { Authorization: `Bearer ${token}` } : {}),
      },
      body: body === undefined ? undefined : JSON.stringify(body),
      signal: AbortSignal.timeout(330_000),
    });
  } catch (failure) {
    return {
      status: 0,
      body: null,
      ms: performance.now() - started,
      problem: failure.cause?.code ?? failure.name,
    };
  }
  const text = await response.text();
  let parsed = null;
  try {
    parsed = text ? JSON.parse(text) : null;
  } catch {
    parsed = null;
  }
  return {
    status: response.status,
    body: parsed,
    ms: performance.now() - started,
  };
}

async function login() {
  for (let attempt = 0; attempt < 4; attempt++) {
    const answer = await call("POST", "/api/auth/login", { email, password });
    if (answer.status === 200) {
      token = answer.body.accessToken;
      return;
    }
    if (answer.status !== 429) {
      console.error(
        `measure-chat.sh: the admin's login answered ${answer.status}${answer.problem ? ` (${answer.problem})` : ""}`,
      );
      process.exit(1);
    }
    await new Promise((resolve) => setTimeout(resolve, 60_000));
  }
  console.error("measure-chat.sh: the admin's login kept answering 429");
  process.exit(1);
}

// Today's cost, from the calculator by day: the last period is today, on the work schedule's clock.
async function today() {
  const answer = await call("GET", "/api/chat/costs?by=day");
  if (answer.status !== 200) return null;
  const day = answer.body.periods.at(-1);
  return {
    day: day.to,
    usd: day.costUsd,
    chatCalls: day.chat.calls,
    searchCalls: day.search.calls,
    inputTokens: day.chat.inputTokens,
    cacheWriteTokens: day.chat.cacheWriteTokens,
    cacheReadTokens: day.chat.cacheReadTokens,
    outputTokens: day.chat.outputTokens,
  };
}

// ---- Writing.

const number = (value) => new Intl.NumberFormat("ro-RO").format(value);
const seconds = (ms) =>
  `${new Intl.NumberFormat("ro-RO", { maximumFractionDigits: 1 }).format(ms / 1000)} s`;
const cell = (text) =>
  String(text).replace(/\|/g, "\\|").replace(/\r?\n/g, " ");
const keys = (list) =>
  list.length === 0 ? "—" : list.map((key) => `\`${key}\``).join(", ");

function judge(question, sources) {
  if (question.expected === null)
    return { hits: null, missing: [], extra: [], whole: null };
  const hits = question.expected.filter((key) => sources.includes(key));
  const missing = question.expected.filter((key) => !sources.includes(key));
  const extra = sources.filter((key) => !question.expected.includes(key));
  const whole =
    question.expected.length === 0
      ? sources.length === 0
      : missing.length === 0;
  return { hits, missing, extra, whole };
}

// Without case and diacritics: "Carpati" in an answer tells the fact as well as "Carpați".
const plain = (text) =>
  text.normalize("NFD").replace(/\p{M}/gu, "").toLowerCase();

function tells(question, text) {
  return question.fact === null
    ? null
    : plain(text).includes(plain(question.fact));
}

function expectedText(question) {
  if (question.expected === null) return "?";
  return question.expected.length === 0 ? "nimic" : keys(question.expected);
}

// ---- The chat.

async function measureChat() {
  const before = await today();
  const tries = [];
  const started = performance.now();
  for (let attempt = 1; attempt <= options.times; attempt++) {
    let conversation = null;
    for (const question of questions) {
      const request = {
        question: question.text,
        includeArchived: question.archived,
      };
      if (question.follows && conversation) {
        request.conversationId = conversation;
      } else if (options.model) {
        request.model = options.model;
      }
      process.stderr.write(
        `  ${attempt}/${options.times} · ${question.number}…`,
      );
      const answer = await call("POST", "/api/chat/answers", request);
      process.stderr.write(` ${answer.status}, ${seconds(answer.ms)}\n`);
      if (answer.status === 401) {
        await login();
      }
      if (answer.status !== 200) {
        conversation = null;
        tries.push({
          attempt,
          question,
          failed:
            answer.body?.code ?? (answer.problem || String(answer.status)),
          status: answer.status,
          ms: answer.ms,
        });
        continue;
      }
      conversation = answer.body.conversationId;
      const sources = answer.body.sources.map((source) => source.key);
      tries.push({
        attempt,
        question,
        outcome: answer.body.outcome,
        sources,
        foundIn: answer.body.sources
          .filter((source) => source.foundIn)
          .map(
            (source) =>
              `${source.key} (${source.foundIn.kind === "File" ? "fișier" : "comentariu"})`,
          ),
        searches: answer.body.searches.length,
        figures: answer.body.figures.length,
        tokens: answer.body.tokens,
        model: answer.body.model?.name || answer.body.model?.id || "",
        ms: answer.ms,
        told: tells(question, answer.body.text),
        ...judge(question, sources),
      });
    }
  }
  const elapsed = performance.now() - started;
  const after = await today();

  const out = [];
  out.push(
    `# Măsurarea chat-ului, ${new Date().toISOString().slice(0, 16).replace("T", " ")} UTC`,
  );
  out.push("");
  const models = [
    ...new Set(tries.map((entry) => entry.model).filter(Boolean)),
  ];
  out.push(
    `${questions.length} întrebări, de ${options.times} ori, pe ${options.url}, cu modelul ${models.join(", ") || "necunoscut"}.`,
  );
  out.push("");
  out.push("## Fiecare încercare");
  out.push("");
  out.push(
    "| # | Încercarea | Cum s-a încheiat | Surse | Așteptate | Lipsă | În plus | Faptul | Căutări | Cifre | Tokeni citiți / scriși / căutare | Durata |",
  );
  out.push("|---|---|---|---|---|---|---|---|---|---|---|---|");
  for (const entry of tries) {
    if (entry.failed) {
      out.push(
        `| ${entry.question.number} | ${entry.attempt} | eroare ${cell(entry.failed)} | | ${expectedText(entry.question)} | | | | | | | ${seconds(entry.ms)} |`,
      );
      continue;
    }
    const found =
      entry.foundIn.length > 0
        ? `${keys(entry.sources)}; ${entry.foundIn.join(", ")}`
        : keys(entry.sources);
    out.push(
      `| ${entry.question.number} | ${entry.attempt} | ${entry.outcome} | ${found} | ${expectedText(entry.question)} | ${entry.hits === null ? "" : keys(entry.missing)} | ${entry.hits === null ? "" : keys(entry.extra)} | ${entry.told === null ? "" : entry.told ? "da" : "nu"} | ${entry.searches} | ${entry.figures} | ${number(entry.tokens.input)} / ${number(entry.tokens.output)} / ${number(entry.tokens.search)} | ${seconds(entry.ms)} |`,
    );
  }
  out.push("");
  out.push("## Pe întrebări");
  out.push("");
  out.push(
    "| # | Întrebarea | Așteptate | Întregi | Așteptate găsite | În plus, în medie | Faptul | Erori | Tokeni citiți, în medie | Durata, în medie |",
  );
  out.push("|---|---|---|---|---|---|---|---|---|---|");
  let whole = 0;
  let judged = 0;
  let told = 0;
  let asked = 0;
  for (const question of questions) {
    const mine = tries.filter((entry) => entry.question === question);
    const answered = mine.filter((entry) => !entry.failed);
    const failures = mine.length - answered.length;
    const average = (pick) =>
      answered.length === 0
        ? 0
        : answered.reduce((sum, entry) => sum + pick(entry), 0) /
          answered.length;
    let wholeText = "";
    let hitsText = "";
    let extraText = "";
    if (question.expected !== null) {
      const wholeCount = answered.filter((entry) => entry.whole).length;
      whole += wholeCount;
      judged += mine.length;
      wholeText = `${wholeCount}/${mine.length}`;
      hitsText =
        question.expected.length === 0
          ? "—"
          : `${answered.reduce((sum, entry) => sum + entry.hits.length, 0)}/${question.expected.length * mine.length}`;
      extraText = new Intl.NumberFormat("ro-RO", {
        maximumFractionDigits: 1,
      }).format(average((entry) => entry.extra.length));
    }
    let factText = "";
    if (question.fact !== null) {
      const tellCount = answered.filter((entry) => entry.told).length;
      told += tellCount;
      asked += mine.length;
      factText = `${cell(question.fact)} ${tellCount}/${mine.length}`;
    }
    out.push(
      `| ${question.number} | ${cell(question.text)}${question.archived ? " (cu arhivate)" : ""}${question.follows ? " (după cea dinainte)" : ""} | ${expectedText(question)} | ${wholeText} | ${hitsText} | ${extraText} | ${factText} | ${failures} | ${number(Math.round(average((entry) => entry.tokens.input)))} | ${seconds(average((entry) => entry.ms))} |`,
    );
  }
  out.push("");
  out.push("## Toată trecerea");
  out.push("");
  out.push(
    `- Încercări întregi: ${whole} din ${judged}, adică toate sursele așteptate și, la „nimic”, nicio sursă.`,
  );
  if (asked > 0) {
    out.push(
      `- Răspunsuri cu faptul: ${told} din ${asked}, adică cu cuvântul din listă, fără să conteze literele mari sau diacriticele.`,
    );
  }
  const answered = tries.filter((entry) => !entry.failed);
  const sum = (pick) =>
    answered.reduce((total, entry) => total + pick(entry), 0);
  out.push(`- Erori: ${tries.length - answered.length} din ${tries.length}.`);
  out.push(
    `- Tokeni: ${number(sum((entry) => entry.tokens.input))} citiți și ${number(sum((entry) => entry.tokens.output))} scriși de modelul de chat, ${number(sum((entry) => entry.tokens.search))} la căutări.`,
  );
  out.push(
    `- Durata: ${seconds(elapsed)} în total, ${seconds(sum((entry) => entry.ms) / Math.max(answered.length, 1))} pe întrebare, în medie.`,
  );
  if (before && after && before.day === after.day) {
    const usd = after.usd - before.usd;
    out.push(
      `- Costul, din calculator, pe ${after.day}: ${new Intl.NumberFormat("ro-RO", { maximumFractionDigits: 4 }).format(usd)} USD, în ${number(after.chatCalls - before.chatCalls)} apeluri de chat și ${number(after.searchCalls - before.searchCalls)} căutări; tokenii de chat: ${number(after.inputTokens - before.inputTokens)} la prețul de intrare, ${number(after.cacheWriteTokens - before.cacheWriteTokens)} scriși în cache, ${number(after.cacheReadTokens - before.cacheReadTokens)} citiți din cache și ${number(after.outputTokens - before.outputTokens)} scriși.`,
    );
  } else {
    out.push(
      "- Costul: necitit, pentru că trecerea a trecut peste miezul nopții sau calculatorul n-a răspuns.",
    );
  }
  console.log(out.join("\n"));
}

// ---- The search alone.

async function measureSearch() {
  const out = [];
  out.push(
    `# Distanțele căutării, ${new Date().toISOString().slice(0, 16).replace("T", " ")} UTC`,
  );
  out.push("");
  out.push(
    `${questions.length} întrebări, puse căutării de probă de pe ${options.url}, fără modelul de chat, câte 10 rezultate. Întrebarea merge ca text de căutat, cum ar scrie-o un om, nu cum o rescrie modelul. Cu * sunt task-urile așteptate.`,
  );
  out.push("");
  out.push(
    "| # | Așteptate | Cea mai mică distanță, așteptat | Cea mai mică, altul | Primele 5 |",
  );
  out.push("|---|---|---|---|---|");
  const best = { expected: [], other: [], nothing: [] };
  for (const question of questions) {
    const answer = await call("POST", "/api/search/tasks", {
      question: question.text,
      includeArchived: question.archived,
      limit: 10,
    });
    if (answer.status === 401) {
      await login();
    }
    if (answer.status !== 200) {
      out.push(
        `| ${question.number} | ${expectedText(question)} | eroare ${answer.body?.code ?? answer.status} | | |`,
      );
      continue;
    }
    const tasks = answer.body.tasks;
    const expected = question.expected ?? [];
    const mine = tasks.filter((task) => expected.includes(task.key));
    const others = tasks.filter((task) => !expected.includes(task.key));
    const distance = (value) =>
      new Intl.NumberFormat("ro-RO", {
        minimumFractionDigits: 3,
        maximumFractionDigits: 3,
      }).format(value);
    const where = (task) =>
      task.foundIn
        ? task.foundIn.kind === "File"
          ? " fișier"
          : " comentariu"
        : "";
    const first = tasks
      .slice(0, 5)
      .map(
        (task) =>
          `${expected.includes(task.key) ? "*" : ""}${task.key}${where(task)} ${distance(task.distance)}`,
      )
      .join(", ");
    if (question.expected?.length === 0 && tasks.length > 0) {
      best.nothing.push(tasks[0].distance);
    } else if (mine.length > 0) {
      best.expected.push(mine[0].distance);
      if (others.length > 0) best.other.push(others[0].distance);
    }
    out.push(
      `| ${question.number} | ${expectedText(question)} | ${mine.length > 0 ? `${mine[0].key} ${distance(mine[0].distance)}` : "niciunul în primele 10"} | ${others.length > 0 ? `${others[0].key} ${distance(others[0].distance)}` : "—"} | ${first} |`,
    );
  }
  const range = (list) =>
    list.length === 0
      ? "—"
      : `${Math.min(...list)
          .toFixed(3)
          .replace(".", ",")} – ${Math.max(...list)
          .toFixed(3)
          .replace(".", ",")}`;
  out.push("");
  out.push(
    `- Cel mai apropiat task așteptat, la întrebările cu ceva potrivit: ${range(best.expected)}.`,
  );
  out.push(
    `- Cel mai apropiat task neașteptat, la aceleași întrebări: ${range(best.other)}.`,
  );
  out.push(
    `- Cel mai apropiat task, la întrebările fără nimic potrivit: ${range(best.nothing)}.`,
  );
  console.log(out.join("\n"));
}

await login();
if (options.search) {
  await measureSearch();
} else {
  await measureChat();
}
