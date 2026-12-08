import { Navigate, Route, Routes } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { useAuth } from './auth/AuthProvider';
import { sections } from './auth/roles';
import { Layout } from './Layout';
import { Home } from './pages/Home';
import { Stub } from './pages/Stub';
import { Callback } from './pages/Callback';
import { TeamPage } from './pages/team/TeamPage';
import { PlayerPage } from './pages/team/PlayerPage';
import { PlayerForm } from './pages/team/PlayerForm';
import { MatchesPage } from './pages/matches/MatchesPage';
import { AdminPage } from './pages/admin/AdminPage';
import { MedicalPage } from './pages/medical/MedicalPage';
import { MedicalPlayerPage } from './pages/medical/MedicalPlayerPage';
import { CasePage } from './pages/medical/CasePage';
import { SquadPage } from './pages/matches/SquadPage';
import { TrainingPage } from './pages/training/TrainingPage';
import { SessionPage } from './pages/training/SessionPage';
import { ScoutingPage, SCOUT_WRITERS } from './pages/scouting/ScoutingPage';
import { CandidatePage } from './pages/scouting/CandidatePage';
import { ReportForm } from './pages/scouting/ReportForm';
import { ShortlistPage } from './pages/scouting/ShortlistsTab';
import { ContractsPage } from './pages/contracts/ContractsPage';
import { ContractPage } from './pages/contracts/ContractPage';
import { TicketsPage } from './pages/tickets/TicketsPage';
import { AnalyticsPage } from './pages/analytics/AnalyticsPage';
import { FinancePage } from './pages/finance/FinancePage';
import { TransferPage } from './pages/contracts/TransferPage';

/** Захищає маршрут: без входу — редірект на Identity, без ролі — повідомлення. */
function Guard({ roles: allowed, children }: { roles: string[]; children: React.ReactNode }) {
  const { user, roles, loading, signingOut, login } = useAuth();
  const { t } = useTranslation();
  if (loading) return <p role="status">{t('common.loading')}</p>;
  if (!user) {
    if (signingOut) return <p role="status">{t('auth.signingOut')}</p>;
    void login();
    return <p role="status">{t('auth.signingIn')}</p>;
  }
  if (allowed.length > 0 && !allowed.some((r) => roles.includes(r))) return <p role="alert">{t('common.forbidden')}</p>;
  return <>{children}</>;
}

const rolesOf = (key: string) => sections.find((s) => s.key === key)?.roles ?? [];
const implemented = ['home', 'team', 'matches', 'training', 'medical', 'admin', 'scouting', 'contracts', 'tickets', 'analytics', 'finance'];

/** Ролі, що бачать заявку на матч (змінює лише Coach). */
const SQUAD_READERS = ['Admin', 'Coach', 'Medical', 'SportsScience', 'SportingDirector'];

/** Маршрути застосунку. */
export function App() {
  return (
    <Routes>
      <Route path="/callback" element={<Callback />} />
      <Route element={<Guard roles={[]}><Layout /></Guard>}>
        <Route index element={<Home />} />
        <Route path="team" element={<Guard roles={rolesOf('team')}><TeamPage /></Guard>} />
        <Route path="team/new" element={<Guard roles={['Admin', 'Legal']}><PlayerForm /></Guard>} />
        <Route path="team/:id" element={<Guard roles={rolesOf('team')}><PlayerPage /></Guard>} />
        <Route path="matches" element={<Guard roles={rolesOf('matches')}><MatchesPage /></Guard>} />
        <Route path="matches/:id/squad" element={<Guard roles={SQUAD_READERS}><SquadPage /></Guard>} />
        <Route path="training" element={<Guard roles={rolesOf('training')}><TrainingPage /></Guard>} />
        <Route path="training/sessions/:id" element={<Guard roles={rolesOf('training')}><SessionPage /></Guard>} />
        <Route path="medical" element={<Guard roles={rolesOf('medical')}><MedicalPage /></Guard>} />
        <Route path="medical/players/:id" element={<Guard roles={rolesOf('medical')}><MedicalPlayerPage /></Guard>} />
        <Route path="medical/cases/:id" element={<Guard roles={rolesOf('medical')}><CasePage /></Guard>} />
        <Route path="scouting" element={<Guard roles={rolesOf('scouting')}><ScoutingPage /></Guard>} />
        <Route path="scouting/report/new" element={<Guard roles={SCOUT_WRITERS}><ReportForm /></Guard>} />
        <Route path="scouting/candidates/:id" element={<Guard roles={rolesOf('scouting')}><CandidatePage /></Guard>} />
        <Route path="scouting/shortlists/:id" element={<Guard roles={['Coach', 'Scout', 'SportingDirector', 'Legal']}><ShortlistPage /></Guard>} />
        <Route path="contracts" element={<Guard roles={rolesOf('contracts')}><ContractsPage /></Guard>} />
        <Route path="contracts/:id" element={<Guard roles={['SportingDirector', 'Legal', 'HR', 'Finance', 'Executive']}><ContractPage /></Guard>} />
        <Route path="transfers/:id" element={<Guard roles={['SportingDirector', 'Legal', 'Finance', 'Executive']}><TransferPage /></Guard>} />
        <Route path="tickets" element={<Guard roles={rolesOf('tickets')}><TicketsPage /></Guard>} />
        <Route path="analytics" element={<Guard roles={rolesOf('analytics')}><AnalyticsPage /></Guard>} />
        <Route path="finance" element={<Guard roles={rolesOf('finance')}><FinancePage /></Guard>} />
        <Route path="admin/*" element={<Guard roles={rolesOf('admin')}><AdminPage /></Guard>} />
        {sections.filter((s) => !implemented.includes(s.key)).map((s) => (
          <Route key={s.key} path={s.key} element={<Guard roles={s.roles}><Stub name={s.key} /></Guard>} />
        ))}
      </Route>
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  );
}
