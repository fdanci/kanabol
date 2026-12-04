import { ChatCostPeriodDto, ChatCostStep } from './models';

/** The money and the periods of "Costuri chat" (docs/UI_UX_SPEC.md §7.11). */

const MONEY = new Intl.NumberFormat('ro-RO', {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});
const NUMBER = new Intl.NumberFormat('ro-RO', { maximumFractionDigits: 0 });
const MONTH_LABEL = new Intl.DateTimeFormat('ro-RO', { month: 'short', year: 'numeric' });
const MONTH_ROW = new Intl.DateTimeFormat('ro-RO', { month: 'long', year: 'numeric' });
const DAY_LABEL = new Intl.DateTimeFormat('ro-RO', { day: 'numeric', month: 'short' });
const DAY_ROW = new Intl.DateTimeFormat('ro-RO', {
  day: 'numeric',
  month: 'short',
  year: 'numeric',
});

/** "1,23 USD"; a sum over 0 and under a cent is "< 0,01 USD", so the vectors don't look free. */
export function money(usd: number): string {
  if (usd > 0 && usd < 0.01) {
    return $localize`< 0,01 USD`;
  }
  return $localize`${MONEY.format(usd)}:amount: USD`;
}

/** Tokens and calls, with the thousands apart: 8.240. */
export function count(value: number): string {
  return NUMBER.format(value);
}

/** A whole day of the API, "2026-12-05", as that day where the person is. */
function dateOf(day: string): Date {
  const [year, month, dayOfMonth] = day.split('-').map(Number);
  return new Date(year, month - 1, dayOfMonth);
}

/** "decembrie 2026", the month a day is in. */
export function monthName(day: string): string {
  return MONTH_ROW.format(dateOf(day));
}

/** A period under its bar: "dec. 2026" or "5 dec.". */
export function periodLabel(period: ChatCostPeriodDto, by: ChatCostStep): string {
  return (by === 'Month' ? MONTH_LABEL : DAY_LABEL).format(dateOf(period.from));
}

/** A period in its row: "decembrie 2026" or "5 dec. 2026". */
export function periodRow(period: ChatCostPeriodDto, by: ChatCostStep): string {
  return (by === 'Month' ? MONTH_ROW : DAY_ROW).format(dateOf(period.from));
}

/** Every call of a period, to the chat model and to the embedding model. */
export function callsOf(period: ChatCostPeriodDto): number {
  return period.chat.calls + period.search.calls + period.vectorization.calls;
}

/** "Vectori" on the chart: the searches and the tasks' vectors, both the embedding model's. */
export function vectorsCost(period: ChatCostPeriodDto): number {
  return period.search.costUsd + period.vectorization.costUsd;
}

/** "3 apeluri de dinainte de prețuri au tokeni, dar n-au cost.", with "de" from 20 on. */
export function withoutCost(calls: number): string {
  if (calls === 1) {
    return $localize`1 apel de dinainte de prețuri are tokeni, dar n-are cost.`;
  }
  const rest = calls % 100;
  return calls >= 20 && (rest === 0 || rest >= 20)
    ? $localize`${count(calls)}:count: de apeluri de dinainte de prețuri au tokeni, dar n-au cost.`
    : $localize`${count(calls)}:count: apeluri de dinainte de prețuri au tokeni, dar n-au cost.`;
}
