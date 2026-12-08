import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api, qs } from '../../api/client';
import { useTeams } from '../../api/hooks';
import type { TrainingSession } from '../../api/types';
import { useAuth } from '../../auth/AuthProvider';
import { Badge, ErrorBox, Field, Status } from '../../components/common';
import { ImportPanel } from './ImportPanel';
import { TeamLoadTab } from './LoadPanel';
import { addDays, mondayOf, ymd } from './weekUtils';
import { defaultTeamId } from './defaultTeam';

type Tab = 'week' | 'load' | 'import';
const WRITERS = ['Coach', 'SportsScience'];
const tone = (s: TrainingSession['status']) => (s === 'Done' ? 'ok' : s === 'Cancelled' ? 'bad' : 'neutral');

/** Розділ «Тренування»: тиждень, навантаження команди, імпорт. */
export function TrainingPage() {
  const { t } = useTranslation();
  const { user, roles } = useAuth();
  const canWrite = roles.some((r) => WRITERS.includes(r));
  const teams = useTeams();
  const [teamId, setTeamId] = useState('');
  const [tab, setTab] = useState<Tab>('week');
  const team = teamId || defaultTeamId(teams.data ?? [], user?.profile?.team);
  const tabs: Tab[] = canWrite ? ['week', 'load', 'import'] : ['week', 'load'];
  return (
    <section>
      <div className="page-head">
        <h1>{t('nav.training')}</h1>
        <select aria-label={t('player.team')} value={team} onChange={(e) => setTeamId(e.target.value)}>
          {teams.data?.map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}
        </select>
      </div>
      <div role="tablist" className="tabs">
        {tabs.map((k) => (
          <button key={k} role="tab" aria-selected={tab === k} className={tab === k ? 'tab active' : 'tab'} onClick={() => setTab(k)}>{t(`training.tabs.${k}`)}</button>
        ))}
      </div>
      {tab === 'week' && team && <WeekTab teamId={team} canWrite={canWrite} />}
      {tab === 'load' && team && <TeamLoadTab teamId={team} />}
      {tab === 'import' && canWrite && <ImportPanel />}
    </section>
  );
}

/** Тижневий вигляд: тренування за днями, створення, копіювання тижня. */
function WeekTab({ teamId, canWrite }: { teamId: string; canWrite: boolean }) {
  const { t, i18n } = useTranslation();
  const qc = useQueryClient();
  const [monday, setMonday] = useState(() => mondayOf(new Date()));
  const from = new Date(monday), to = addDays(monday, 7);
  const sessions = useQuery({
    queryKey: ['sessions', teamId, ymd(monday)],
    queryFn: () => api<TrainingSession[]>(`/api/v1/sessions${qs({ teamId, from: from.toISOString(), to: to.toISOString() })}`),
  });
  const refresh = () => { void qc.invalidateQueries({ queryKey: ['sessions'] }); };
  const [startsAt, setStartsAt] = useState('');
  const [duration, setDuration] = useState(90);
  const [type, setType] = useState('Tactical');
  const create = useMutation({
    mutationFn: () => api<TrainingSession>('/api/v1/sessions', { method: 'POST', body: { teamId, startsAt: new Date(startsAt).toISOString(), durationMin: duration, type } }),
    onSuccess: () => { setStartsAt(''); refresh(); },
  });
  const [target, setTarget] = useState(ymd(addDays(monday, 7)));
  const copy = useMutation({
    mutationFn: () => api('/api/v1/sessions/copy-week', { method: 'POST', body: { teamId, from: ymd(monday), to: target } }),
    onSuccess: () => { setMonday(new Date(target + 'T00:00:00')); refresh(); },
  });
  const loc = i18n.language === 'en' ? 'en-GB' : 'uk-UA';
  const days = Array.from({ length: 7 }, (_, i) => addDays(monday, i));
  const byDay = (d: Date) => (sessions.data ?? []).filter((s) => ymd(new Date(s.startsAt)) === ymd(d));
  return (
    <div>
      <div className="actions">
        <button className="btn" onClick={() => setMonday(addDays(monday, -7))}>←</button>
        <strong>{ymd(monday)} — {ymd(addDays(monday, 6))}</strong>
        <button className="btn" onClick={() => setMonday(addDays(monday, 7))}>→</button>
      </div>
      <ErrorBox error={sessions.error ?? create.error ?? copy.error} />
      <Status loading={sessions.isLoading} />
      <div className="week-grid" data-testid="week">
        {days.map((d) => (
          <div key={ymd(d)} className="week-day">
            <h3>{d.toLocaleDateString(loc, { weekday: 'short', day: 'numeric', month: 'numeric' })}</h3>
            {byDay(d).length === 0 && <p className="muted">—</p>}
            {byDay(d).map((s) => (
              <p key={s.id}>
                <Link to={`/training/sessions/${s.id}`}>{new Date(s.startsAt).toLocaleTimeString(loc, { hour: '2-digit', minute: '2-digit' })} · {s.type}</Link>{' '}
                <small>{s.durationMin} {t('training.min')}</small> <Badge tone={tone(s.status)}>{t(`training.status.${s.status}`)}</Badge>
              </p>
            ))}
          </div>
        ))}
      </div>
      {canWrite && (
        <>
          <h2>{t('training.newSession')}</h2>
          <form className="form" onSubmit={(e) => { e.preventDefault(); create.mutate(); }}>
            <Field label={t('training.startsAt')}><input type="datetime-local" required value={startsAt} onChange={(e) => setStartsAt(e.target.value)} /></Field>
            <Field label={t('training.duration')}><input type="number" min={1} max={300} value={duration} onChange={(e) => setDuration(Number(e.target.value))} /></Field>
            <Field label={t('training.type')}><input value={type} maxLength={40} required onChange={(e) => setType(e.target.value)} /></Field>
            <div className="actions"><button className="btn btn-primary" disabled={create.isPending || !startsAt}>{t('training.create')}</button></div>
          </form>
          <h2>{t('training.copyWeek')}</h2>
          <div className="actions">
            <Field label={t('training.copyTo')}><input type="date" value={target} onChange={(e) => setTarget(e.target.value)} /></Field>
            <button className="btn" disabled={copy.isPending} onClick={() => copy.mutate()}>{t('training.copy')}</button>
          </div>
        </>
      )}
    </div>
  );
}
