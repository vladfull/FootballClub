import i18n, { setLanguage } from '../i18n';

describe('перемикання мови (NFR-13)', () => {
  it('перемикає uk ↔ en', async () => {
    await setLanguage('en');
    expect(i18n.t('auth.login')).toBe('Sign in');
    await setLanguage('uk');
    expect(i18n.t('auth.login')).toBe('Увійти');
  });
});
