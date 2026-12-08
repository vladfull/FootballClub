import { NavLink, Outlet } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { useAuth } from './auth/AuthProvider';
import { isFanOnly, visibleSections } from './auth/roles';
import { FanNotice } from './components/FanNotice';
import { setLanguage } from './i18n';
import { NotificationsBell } from './components/NotificationsBell';
import { OfflineSync } from './offline/OfflineSync';

/** Каркас кабінету: навігація лише за доступними ролі розділами, перемикач мови, вихід. На вузьких екранах меню — горизонтальна смуга. */
export function Layout() {
  const { t, i18n } = useTranslation();
  const { roles, logout } = useAuth();
  const fan = isFanOnly(roles);
  return (
    <div className="shell">
      <header className="topbar">
        <strong className="brand">{t('app.title')}</strong>
        <div className="topbar-tools">
          {!fan && <NotificationsBell />}
          <label className="lang">
            <span className="sr-only">{t('common.language')}</span>
            <select value={i18n.language} onChange={(e) => void setLanguage(e.target.value as 'uk' | 'en')}>
              <option value="uk">UK</option>
              <option value="en">EN</option>
            </select>
          </label>
          <button className="btn btn-small" onClick={() => void logout()}>{t('auth.logout')}</button>
        </div>
      </header>
      <nav aria-label="main" className="sidenav">
        {!fan && visibleSections(roles).map((s) => (
          <NavLink key={s.key} to={s.key === 'home' ? '/' : `/${s.key}`} end={s.key === 'home'}>
            {t(`nav.${s.key}`)}
          </NavLink>
        ))}
      </nav>
      <main className="content">{fan ? <FanNotice /> : <><OfflineSync /><Outlet /></>}</main>
    </div>
  );
}
