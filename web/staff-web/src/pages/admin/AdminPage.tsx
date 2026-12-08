import { NavLink, Navigate, Route, Routes } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { AccessTab, AuditTab, LoginsTab } from './Journals';
import { UsersTab } from './UsersTab';
import { PrivacyTab } from './PrivacyTab';

/** Адміністрування: користувачі, ролі й команди, журнал змін, журнал доступу, журнал входів. */
export function AdminPage() {
  const { t } = useTranslation();
  const tabs = ['users', 'audit', 'access', 'logins', 'privacy'] as const;
  return (
    <section>
      <h1>{t('nav.admin')}</h1>
      <nav className="tabs" aria-label="admin">
        {tabs.map((k) => <NavLink key={k} to={`/admin/${k}`} className={({ isActive }) => (isActive ? 'tab active' : 'tab')}>{t(`admin.tabs.${k}`)}</NavLink>)}
      </nav>
      <Routes>
        <Route index element={<Navigate to="users" replace />} />
        <Route path="users" element={<UsersTab />} />
        <Route path="audit" element={<AuditTab />} />
        <Route path="access" element={<AccessTab />} />
        <Route path="logins" element={<LoginsTab />} />
        <Route path="privacy" element={<PrivacyTab />} />
      </Routes>
    </section>
  );
}
