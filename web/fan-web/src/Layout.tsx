import { Link, Outlet } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { useAuth } from './auth/AuthProvider';
import { setLanguage } from './i18n';

/** Каркас фан-порталу: навігація, перемикач мови, вхід/вихід (адаптивний, від 360 px). */
export function Layout() {
  const { t, i18n } = useTranslation();
  const { user, login, logout } = useAuth();
  return (
    <div style={{ minWidth: 360 }}>
      <header style={{ display: 'flex', flexWrap: 'wrap', gap: 8, padding: 12, alignItems: 'center' }}>
        <strong style={{ flex: 1 }}>{t('app.title')}</strong>
        <label>
          {t('common.language')}{' '}
          <select value={i18n.language} onChange={(e) => void setLanguage(e.target.value as 'uk' | 'en')}>
            <option value="uk">UK</option>
            <option value="en">EN</option>
          </select>
        </label>
        {user ? <button onClick={() => void logout()}>{t('auth.logout')}</button>
          : <button onClick={() => void login()}>{t('auth.loginOrRegister')}</button>}
      </header>
      <nav style={{ padding: '0 12px' }}>
        <Link to="/">{t('nav.matches')}</Link>
        <Link to="/tickets">{t('nav.tickets')}</Link>
        <Link to="/seasons">{t('nav.seasons')}</Link>
        <Link to="/membership">{t('nav.membership')}</Link>
        <Link to="/profile">{t('nav.profile')}</Link>
      </nav>
      <main style={{ padding: 12 }}><Outlet /></main>
    </div>
  );
}
