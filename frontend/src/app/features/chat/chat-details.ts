import {
  ChatFiguresDto,
  ChatFiguresKind,
  ChatFoundInDto,
  ChatModelDto,
  ChatSearchDto,
  ChatTokensDto,
} from './models';

/**
 * "Cum a căutat" (docs/UI_UX_SPEC.md §7.10): each search, each report and each duration from similar tasks in one
 * line, and the tokens. No money.
 * And the second line of a source found in a comment or a file.
 */

const NUMBER = new Intl.NumberFormat('ro-RO', { maximumFractionDigits: 0 });

/** dd.MM.yyyy, where the person is (docs/UI_UX_SPEC.md §11). */
const DATE = new Intl.DateTimeFormat('ro-RO', {
  day: '2-digit',
  month: '2-digit',
  year: 'numeric',
});

/** The reports by the names of the Reports page, and the count of the tasks as they are; a duration has its own line. */
const REPORTS: Record<Exclude<ChatFiguresKind, 'duration'>, () => string> = {
  completed: () => $localize`Task-uri finalizate`,
  cycle_time: () => $localize`Lead time și cycle time`,
  deadlines: () => $localize`Deadline-uri`,
  work_time: () => $localize`Estimare și timp lucrat`,
  tasks_now: () => $localize`Task-urile de acum`,
};

/** A whole day, "2026-11-01", as 01.11.2026. */
export function day(date: string): string {
  const [year, month, dayOfMonth] = date.split('-');
  return `${dayOfMonth}.${month}.${year}`;
}

function period(from: string | null, to: string | null): string | null {
  if (from !== null && to !== null) {
    return $localize`între ${day(from)}:from: și ${day(to)}:to:`;
  }
  if (from !== null) {
    return $localize`de la ${day(from)}:from:`;
  }
  if (to !== null) {
    return $localize`până la ${day(to)}:to:`;
  }
  return null;
}

/** „raport lunar” · Kanabol · Ana Pop · create între 01.11.2026 și 30.11.2026 · cu arhivate · 5 găsite */
export function searchLine(search: ChatSearchDto): string {
  const parts = [`„${search.query}”`];
  if (search.project !== null) {
    parts.push(search.project);
  }
  if (search.person !== null) {
    parts.push(search.person);
  }
  const when = period(search.from, search.to);
  if (when !== null) {
    parts.push(
      search.date === 'Completed'
        ? $localize`terminate ${when}:period:`
        : $localize`create ${when}:period:`,
    );
  }
  if (search.includeArchived) {
    parts.push($localize`cu arhivate`);
  }
  parts.push(
    search.found === 1
      ? $localize`1 găsit`
      : $localize`${NUMBER.format(search.found)}:count: găsite`,
  );
  // Group 30: how many came from elsewhere than the title and the description; a zero isn't said.
  const inComments = search.inComments ?? 0;
  if (inComments > 0) {
    parts.push(
      inComments === 1
        ? $localize`1 într-un comentariu`
        : $localize`${NUMBER.format(inComments)}:count: în comentarii`,
    );
  }
  const inFiles = search.inFiles ?? 0;
  if (inFiles > 0) {
    parts.push(
      inFiles === 1
        ? $localize`1 într-un fișier`
        : $localize`${NUMBER.format(inFiles)}:count: în fișiere`,
    );
  }
  return parts.join(' · ');
}

/** Într-un comentariu · Dan Ionescu · 12.11.2026, or În fișierul contract-client.pdf (group 30). */
export function foundInLine(foundIn: ChatFoundInDto): string {
  if (foundIn.kind === 'File') {
    return $localize`În fișierul ${foundIn.fileName ?? ''}:fileName:`;
  }
  const parts = [$localize`Într-un comentariu`];
  if (foundIn.author !== null) {
    parts.push(foundIn.author);
  }
  if (foundIn.at !== null) {
    parts.push(DATE.format(new Date(foundIn.at)));
  }
  return parts.join(' · ');
}

/** The most of a described task's text a duration's line shows, before its "…". */
const DESCRIBED_MAX = 80;

/** Under so many similar tasks the tool gives no duration (docs/SPEC.md §27.3). */
const SIMILAR_ENOUGH = 3;

/** The text the model described a task by, on one line, cut at 80 characters with "…". */
function described(text: string): string {
  const line = Array.from(text.replace(/\s+/g, ' ').trim());
  return line.length > DESCRIBED_MAX
    ? `${line.slice(0, DESCRIBED_MAX).join('').trimEnd()}…`
    : line.join('');
}

/**
 * Durata unui task · PORT-12 · 8 asemănătoare, or · „export lunar în PDF” · 2 asemănătoare, prea puține pentru o
 * durată (group 34): the key asked or the text described, and how many similar tasks were found.
 */
function durationLine(figures: ChatFiguresDto): string {
  const parts = [$localize`Durata unui task`];
  if (figures.task) {
    parts.push(figures.task);
  } else if (figures.text) {
    parts.push(`„${described(figures.text)}”`);
  }
  const similar = figures.similar ?? 0;
  if (similar === 0) {
    parts.push($localize`niciun task asemănător`);
  } else {
    const found =
      similar === 1
        ? $localize`1 asemănător`
        : $localize`${NUMBER.format(similar)}:count: asemănătoare`;
    parts.push(
      similar < SIMILAR_ENOUGH ? $localize`${found}:found:, prea puține pentru o durată` : found,
    );
  }
  return parts.join(' · ');
}

/** Task-uri finalizate · Kanabol · Ana Pop · între 01.11.2026 și 30.11.2026 · pe săptămâni */
export function figuresLine(figures: ChatFiguresDto): string {
  if (figures.kind === 'duration') {
    return durationLine(figures);
  }
  const parts = [REPORTS[figures.kind]()];
  if (figures.project !== null) {
    parts.push(figures.project);
  }
  if (figures.person !== null) {
    parts.push(figures.person);
  }
  const when = period(figures.from, figures.to);
  if (when !== null) {
    parts.push(when);
  }
  if (figures.by === 'Week') {
    parts.push($localize`pe săptămâni`);
  } else if (figures.by === 'Month') {
    parts.push($localize`pe luni`);
  }
  return parts.join(' · ');
}

/** A model's name, or its id once it left the server's list (docs/SPEC.md §25.4). */
export function modelName(model: Pick<ChatModelDto, 'id' | 'name'>): string {
  return model.name ?? model.id;
}

/** Model: Sonnet 5.5., the model that answered the question (group 33). */
export function modelLine(model: ChatModelDto): string {
  return $localize`Model: ${modelName(model)}:model:.`;
}

/** Tokeni: 12 la căutare, 8.240 citiți, 312 scriși. */
export function tokensLine(tokens: ChatTokensDto): string {
  return $localize`Tokeni: ${NUMBER.format(tokens.search)}:search: la căutare, ${NUMBER.format(tokens.input)}:input: citiți, ${NUMBER.format(tokens.output)}:output: scriși.`;
}
