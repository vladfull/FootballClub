import { Navigate, Route, Routes } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { useAuth } from './auth/AuthProvider';
import { Layout } from './Layout';
import { Callback } from './pages/Callback';
import { Matches } from './pages/Matches';
import { Match } from './pages/Match';
import { Queue } from './pages/Queue';
import { Seats } from './pages/Seats';
import { OrderPage } from './pages/OrderPage';
import { Tickets } from './pages/Tickets';
import { Seasons } from './pages/Seasons';
import { Profile } from './pages/Profile';
import { Membership } from './pages/Membership';

/** Захищає маршрут: без входу — редірект на Identity (перегляд матчів і схеми анонімний). */
function Guard({ children }: { children: React.ReactNode }) {
  const { user, loading, signingOut, login } = useAuth();
  const { t } = useTranslation();
  if (loading) return <p role="status">{t('common.loading')}</p>;
  if (!user) {
    if (signingOut) return <p role="status">{t('auth.signingOut')}</p>;
    void login();
    return <p role="status">{t('auth.signingIn')}</p>;
  }
  return <>{children}</>;
}

/** Маршрути застосунку. */
export function App() {
  return (
    <Routes>
      <Route path="/callback" element={<Callback />} />
      <Route element={<Layout />}>
        <Route index element={<Matches />} />
        <Route path="/events/:id" element={<Match />} />
        <Route path="/events/:id/queue" element={<Guard><Queue /></Guard>} />
        <Route path="/events/:id/seats" element={<Guard><Seats /></Guard>} />
        <Route path="/orders/:id" element={<Guard><OrderPage /></Guard>} />
        <Route path="/tickets" element={<Guard><Tickets /></Guard>} />
        <Route path="/seasons" element={<Seasons />} />
        <Route path="/membership" element={<Guard><Membership /></Guard>} />
        <Route path="/profile" element={<Guard><Profile /></Guard>} />
      </Route>
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  );
}
