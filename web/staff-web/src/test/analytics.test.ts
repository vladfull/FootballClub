import { describe, expect, it } from 'vitest';
import { barWidth } from '../components/BarChart';
import { analyticsTabs } from '../pages/analytics/AnalyticsPage';
import { visibleSections } from '../auth/roles';

describe('діаграми аналітики (ADR-0009)', () => {
  it('рахує ширину смуги пропорційно максимуму', () => {
    expect(barWidth(50, 100, 200)).toBe(100);
    expect(barWidth(100, 100, 200)).toBe(200);
    expect(barWidth(0, 100, 200)).toBe(0);
    expect(barWidth(5, 0, 200)).toBe(0);
    expect(barWidth(1, 10000, 200)).toBe(1);
  });
});

describe('вкладки аналітики за ролями (розд. 9.8 ТЗ)', () => {
  const tabsFor = (role: string) => analyticsTabs.filter((x) => x.roles.includes(role)).map((x) => x.key);
  it('тренер бачить лише готовність і травми', () => expect(tabsFor('Coach')).toEqual(['readiness', 'injuries']));
  it('TicketManager бачить продаж, відвідуваність і членство', () => expect(tabsFor('TicketManager')).toEqual(['sales', 'attendance', 'membership']));
  it('Finance бачить витрати, продаж і членство', () => expect(tabsFor('Finance')).toEqual(['costs', 'sales', 'membership']));
  it('Executive бачить усе', () => expect(tabsFor('Executive')).toHaveLength(analyticsTabs.length));
  it('Fan/Player аналітики не бачать', () => { expect(tabsFor('Fan')).toEqual([]); expect(tabsFor('Player')).toEqual([]); });
});

describe('навігація', () => {
  it('розділ «Фінанси» лише для Finance', () => {
    expect(visibleSections(['Finance']).map((s) => s.key)).toContain('finance');
    expect(visibleSections(['Admin', 'Executive']).map((s) => s.key)).not.toContain('finance');
  });
});
