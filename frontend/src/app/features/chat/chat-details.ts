import {
  ChatFiguresDto,
  ChatFiguresKind,
  ChatFoundInDto,
  ChatModelDto,
  ChatSearchDto,
  ChatTokensDto,
} from './models';

/**
 * "Cum a căutat" (docs/UI_UX_SPEC.md §7.10): each search and each report in one line, and the tokens. No money.
 * And the second line of a source found in a comment or a file.
 */

const NUMBER = new Intl.NumberFormat('ro-RO', { maximumFractionDigits: 0 });

/** dd.MM.yyyy, where the person is (docs/UI_UX_SPEC.md §11). */
const DATE = new Intl.DateTimeFormat('ro-RO', {
  day: '2-digit',
  month: '2-digit',
  year: 'numeric',
});

/** The reports by the names of the Reports page, and the count of the tasks as they are. */
const REPORTS: Record<ChatFiguresKind, () => string> = {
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

/** Task-uri finalizate · Kanabol · Ana Pop · între 01.11.2026 și 30.11.2026 · pe săptămâni */
export function figuresLine(figures: ChatFiguresDto): string {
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
