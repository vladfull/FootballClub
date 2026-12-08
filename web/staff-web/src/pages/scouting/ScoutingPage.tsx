import { useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api, qs } from '../../api/client';
import type { Candidate, Paged } from '../../api/types';
import { useAuth } from '../../auth/AuthProvider';
import { Badge, ErrorBox, Field, Pager, Status } from '../../components/common';
import { useQueue } from '../../offline/OfflineSync';
import { ShortlistsTab } from './ShortlistsTab';

/** Ролі, що створюють кандидатів і звіти. */
export const SCOUT_WRITERS = ['Scout', 'SportingDirector'];
/** Ролі, що читають шорт-листи. */
export const SHORTLIST_READERS = ['Coach', 'Scout', 'SportingDirector', 'Legal'];
/** Позиції для фільтра й форм. */
export const POSITIONS = ['GK', 'CB', 'LB', 'RB', 'DM', 'CM', 'AM', 'LW', 'RW', 'ST'];

type Tab = 'candidates' | 'shortlists' | 'queue';

/** Розділ «Скаутинг»: кандидати, шорт-листи, офлайн-черга звітів. */
export function ScoutingPage() {
  const { t } = useTranslation();
  const { roles } = useAuth();
  const canWrite = roles.some((r) => SCOUT_WRITERS.includes(r));
  const queue = useQueue();
  const [tab, setTab] = useState<Tab>('candidates');
  const tabs: Tab[] = ['candidates', ...(roles.some((r) => SHORTLIST_READERS.includes(r)) ? ['shortlists' as const] : []), ...(canWrite ? ['queue' as const] : [])];
  const waiting = queue.filter((i) => i.status === 'pending').length;
  return (
    <section>
      <div className="page-head">
        <h1>{t('nav.scouting')}</h1>
        {canWrite && <Link className="btn btn-primary" to="/scouting/report/new">{t('scouting.newReport')}</Link>}
      </div>
      <div role="tablist" className="tabs">
        {tabs.map((k) => (
          <button key={k} role="tab" aria-selected={tab === k} className={tab === k ? 'tab active' : 'tab'} onClick={() => setTab(k)}>
            {t(`scouting.tabs.${k}`)}{k === 'queue' && waiting > 0 ? ` (${waiting})` : ''}
          </button>
        ))}
      </div>
      {tab === 'candidates' && <CandidatesTab canWrite={canWrite} />}
      {tab === 'shortlists' && <ShortlistsTab />}
      {tab === 'queue' && <QueueTab />}
    </section>
  );
}

function CandidatesTab({ canWrite }: { canWrite: boolean }) {
  const { t } = useTranslation();
  const [search, setSearch] = useState('');
  const [position, setPosition] = useState('');
  const [page, setPage] = useState(1);
  const [adding, setAdding] = useState(false);
  const list = useQuery({
    queryKey: ['candidates', search, position, page],
    queryFn: () => api<Paged<Candidate>>(`/api/v1/candidates${qs({ search, position, page, pageSize: 20 })}`),
  });
  return (
    <div>
      <div className="filters">
        <Field label={t('common.search')}><input value={search} onChange={(e) => { setSearch(e.target.value); setPage(1); }} /></Field>
        <Field label={t('scouting.position')}>
          <select value={position} onChange={(e) => { setPosition(e.target.value); setPage(1); }}>
            <option value="">{t('common.all')}</option>
            {POSITIONS.map((p) => <option key={p}>{p}</option>)}
          </select>
        </Field>
        {canWrite && <button className="btn" onClick={() => setAdding((v) => !v)}>{t('scouting.addCandidate')}</button>}
      </div>
      {adding && <CandidateForm onDone={() => setAdding(false)} />}
      <ErrorBox error={list.error} />
      <Status loading={list.isLoading} empty={list.data?.items.length === 0} hint={t('scouting.noCandidates')} />
      {list.data && list.data.items.length > 0 && (
        <table className="table">
          <thead><tr><th>{t('scouting.name')}</th><th>{t('scouting.position')}</th><th>{t('scouting.club')}</th><th>{t('scouting.reports')}</th><th>{t('scouting.avg')}</th><th /></tr></thead>
          <tbody>
            {list.data.items.map((c) => (
              <tr key={c.id}>
                <td><Link to={`/scouting/candidates/${c.id}`}>{c.lastName} {c.firstName}</Link></td>
                <td>{c.positions.join(', ')}</td><td>{c.currentClub ?? '—'}</td><td>{c.reportCount}</td><td>{c.avgOverall?.toFixed(1) ?? '—'}</td>
                <td>{c.convertedPlayerId && <Badge tone="ok">{t('scouting.converted')}</Badge>}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {list.data && <Pager page={page} pageSize={20} total={list.data.total} onPage={setPage} />}
    </div>
  );
}

function CandidateForm({ onDone }: { onDone: () => void }) {
  const { t } = useTranslation();
  const qc = useQueryClient();
  const nav = useNavigate();
  const [f, setF] = useState({ firstName: '', lastName: '', birthDate: '', nationalities: '', currentClub: '', position: '', agentContact: '' });
  const set = (k: keyof typeof f) => (e: React.ChangeEvent<HTMLInputElement | HTMLSelectElement>) => setF({ ...f, [k]: e.target.value });
  const create = useMutation({
    mutationFn: () => api<Candidate>('/api/v1/candidates', {
      method: 'POST',
      body: { firstName: f.firstName, lastName: f.lastName, birthDate: f.birthDate, nationalities: f.nationalities.split(',').map((x) => x.trim()).filter(Boolean),
        currentClub: f.currentClub || null, positions: f.position ? [f.position] : [], agentContact: f.agentContact || null },
    }),
    onSuccess: (c) => { void qc.invalidateQueries({ queryKey: ['candidates'] }); onDone(); nav(`/scouting/candidates/${c.id}`); },
  });
  return (
    <form className="form card" onSubmit={(e) => { e.preventDefault(); create.mutate(); }}>
      <Field label={t('player.firstName')}><input required value={f.firstName} onChange={set('firstName')} /></Field>
      <Field label={t('player.lastName')}><input required value={f.lastName} onChange={set('lastName')} /></Field>
      <Field label={t('player.birthDate')}><input required type="date" value={f.birthDate} onChange={set('birthDate')} /></Field>
      <Field label={t('player.nationalities')} hint={t('player.nationalitiesHint')}><input required value={f.nationalities} onChange={set('nationalities')} /></Field>
      <Field label={t('scouting.club')}><input value={f.currentClub} onChange={set('currentClub')} /></Field>
      <Field label={t('scouting.position')}>
        <select value={f.position} onChange={set('position')}><option value="">—</option>{POSITIONS.map((p) => <option key={p}>{p}</option>)}</select>
      </Field>
      <Field label={t('scouting.agent')}><input value={f.agentContact} onChange={set('agentContact')} /></Field>
      <div className="actions"><button className="btn btn-primary" type="submit" disabled={create.isPending}>{t('common.save')}</button></div>
      <ErrorBox error={create.error} />
    </form>
  );
}

/** Черга офлайн-звітів зі станом «очікує / синхронізовано / помилка». */
function QueueTab() {
  const { t } = useTranslation();
  const items = useQueue();
  if (items.length === 0) return <p className="empty">{t('offline.empty')}</p>;
  const tone = { pending: 'warn', synced: 'ok', failed: 'bad' } as const;
  return (
    <table className="table" data-testid="queue-table">
      <thead><tr><th>{t('scouting.candidate')}</th><th>{t('scouting.match')}</th><th>{t('offline.state')}</th></tr></thead>
      <tbody>
        {items.map((i) => (
          <tr key={i.id}>
            <td>{i.candidateName ?? i.body.candidateId.slice(0, 8)}</td><td>{i.body.matchObserved}</td>
            <td><Badge tone={tone[i.status]}>{t(`offline.status.${i.status}`)}</Badge>{i.error && <small className="muted"> {i.error}</small>}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
