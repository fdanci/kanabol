import {
  callsOf,
  count,
  money,
  monthName,
  periodLabel,
  periodRow,
  vectorsCost,
  withoutCost,
} from './chat-costs';
import { aCostPeriod } from './chat-testing';

/** The money and the periods of "Costuri chat" (docs/UI_UX_SPEC.md §7.11). */
describe('chat costs', () => {
  it('writes dollars with two decimals, the Romanian way', () => {
    expect(money(3.42)).toBe('3,42 USD');
    expect(money(1234.5)).toBe('1.234,50 USD');
    expect(money(0)).toBe('0,00 USD');
  });

  it('writes a sum over nothing and under a cent as "< 0,01 USD"', () => {
    expect(money(0.0001)).toBe('< 0,01 USD');
    expect(money(0.009)).toBe('< 0,01 USD');
    expect(money(0.01)).toBe('0,01 USD');
  });

  it('writes tokens and calls with the thousands apart', () => {
    expect(count(8240)).toBe('8.240');
    expect(count(120_000)).toBe('120.000');
    expect(count(7)).toBe('7');
  });

  it('names the month a day is in', () => {
    expect(monthName('2026-12-05')).toBe('decembrie 2026');
  });

  it('names a period short under its bar and whole in its row', () => {
    const month = aCostPeriod({ from: '2026-12-01', to: '2026-12-31' });
    const day = aCostPeriod({ from: '2026-12-05', to: '2026-12-05' });

    expect(periodLabel(month, 'Month')).toBe('dec. 2026');
    expect(periodLabel(day, 'Day')).toBe('5 dec.');
    expect(periodRow(month, 'Month')).toBe('decembrie 2026');
    expect(periodRow(day, 'Day')).toBe('5 dec. 2026');
  });

  it('counts the calls to both models', () => {
    expect(callsOf(aCostPeriod())).toBe(40 + 60 + 30);
  });

  it('puts the searches and the vectors of the tasks together as "Vectori"', () => {
    expect(vectorsCost(aCostPeriod())).toBeCloseTo(0.02, 10);
  });

  it('says how many calls before the prices have no cost, with "de" from 20 on', () => {
    expect(withoutCost(1)).toBe('1 apel de dinainte de prețuri are tokeni, dar n-are cost.');
    expect(withoutCost(3)).toBe('3 apeluri de dinainte de prețuri au tokeni, dar n-au cost.');
    expect(withoutCost(19)).toBe('19 apeluri de dinainte de prețuri au tokeni, dar n-au cost.');
    expect(withoutCost(20)).toBe('20 de apeluri de dinainte de prețuri au tokeni, dar n-au cost.');
    expect(withoutCost(101)).toBe('101 apeluri de dinainte de prețuri au tokeni, dar n-au cost.');
    expect(withoutCost(120)).toBe(
      '120 de apeluri de dinainte de prețuri au tokeni, dar n-au cost.',
    );
    expect(withoutCost(1000)).toBe(
      '1.000 de apeluri de dinainte de prețuri au tokeni, dar n-au cost.',
    );
  });
});
