import { describe, expect, it } from 'vitest';
import { addDays, mondayOf, parseYmd, ymd } from './weekUtils';

describe('weekUtils', () => {
  it('понеділок тижня для середи й неділі', () => {
    expect(ymd(mondayOf(parseYmd('2026-12-09')))).toBe('2026-12-07');
    expect(ymd(mondayOf(parseYmd('2026-12-13')))).toBe('2026-12-07');
    expect(ymd(mondayOf(parseYmd('2026-12-07')))).toBe('2026-12-07');
  });
  it('додавання днів переходить через межу місяця й року', () => {
    expect(ymd(addDays(parseYmd('2026-12-30'), 3))).toBe('2027-01-02');
    expect(ymd(addDays(parseYmd('2026-03-01'), -1))).toBe('2026-02-28');
  });
});
