import {
  ChatFiguresDto,
  ChatFiguresKind,
  ChatModelDto,
  ChatSearchDto,
  ChatTokensDto,
} from './models';

/** "Cum a căutat" (docs/UI_UX_SPEC.md §7.10): each search and each report in one line, and the tokens. No money. */

const NUMBER = new Intl.NumberFormat('ro-RO', { maximumFractionDigits: 0 });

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
