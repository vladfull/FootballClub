import { isFanOnly, toRoles, visibleSections } from '../auth/roles';

describe('навігація за ролями (ТЗ 16.1)', () => {
  it('Medical бачить Медицину, але не Адміністрування', () => {
    const keys = visibleSections(['Medical']).map((s) => s.key);
    expect(keys).toContain('medical');
    expect(keys).not.toContain('admin');
  });
  it('Scout бачить Скаутинг, але не Контракти', () => {
    const keys = visibleSections(['Scout']).map((s) => s.key);
    expect(keys).toContain('scouting');
    expect(keys).not.toContain('contracts');
  });
  it('claim role: рядок і масив', () => {
    expect(toRoles('Admin')).toEqual(['Admin']);
    expect(toRoles(['Admin', 'Coach'])).toEqual(['Admin', 'Coach']);
    expect(toRoles(undefined)).toEqual([]);
  });
});

describe('навігація M1', () => {
  it('Команду бачить Legal, але не Scout; Матчі бачать усі', () => {
    expect(visibleSections(['Legal']).map((s) => s.key)).toContain('team');
    expect(visibleSections(['Scout']).map((s) => s.key)).not.toContain('team');
    expect(visibleSections(['Scout']).map((s) => s.key)).toContain('matches');
  });
  it('Адміністрування бачить лише Admin', () => {
    expect(visibleSections(['Coach', 'Legal']).map((s) => s.key)).not.toContain('admin');
    expect(visibleSections(['Admin']).map((s) => s.key)).toContain('admin');
  });
});

describe('вболівальник у кабінеті персоналу', () => {
  it('не бачить Матчів і вважається стороннім', () => {
    expect(visibleSections(['Fan']).map((s) => s.key)).not.toContain('matches');
    expect(isFanOnly(['Fan'])).toBe(true);
  });
  it('працівник, який також є вболівальником, лишається персоналом', () => {
    expect(isFanOnly(['Fan', 'Coach'])).toBe(false);
    expect(visibleSections(['Fan', 'Coach']).map((s) => s.key)).toContain('matches');
  });
});
