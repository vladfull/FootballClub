import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { useMutation, useQuery } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api } from '../../api/client';
import { useTeams } from '../../api/hooks';
import type { Candidate, Player, ScoutReport } from '../../api/types';
import { useAuth } from '../../auth/AuthProvider';
import { Badge, ErrorBox, Field, Status, useFormat } from '../../components/common';
import { SCOUT_WRITERS } from './ScoutingPage';

/** Ролі, що перетворюють кандидата на гравця. */
const CONVERTERS = ['Legal', 'SportingDirector'];

/** Картка кандидата: дані, скаутські звіти, створення гравця. */
export function CandidatePage() {
  const { id } = useParams();
  const { t } = useTranslation();
  const { roles } = useAuth();
  const fmt = useFormat();
  const cand = useQuery({ queryKey: ['candidate', id], queryFn: () => api<Candidate>(`/api/v1/candidates/${id}`) });
  const reports = useQuery({ queryKey: ['reports', id], queryFn: () => api<ScoutReport[]>(`/api/v1/scout-reports?candidateId=${id}`) });
  const c = cand.data;
  return (
    <section>
      <p><Link to="/scouting">← {t('nav.scouting')}</Link></p>
      <ErrorBox error={cand.error} />
      <Status loading={cand.isLoading} />
      {c && (
        <>
          <div className="page-head">
            <h1>{c.lastName} {c.firstName}</h1>
            {c.convertedPlayerId && <Badge tone="ok">{t('scouting.converted')}</Badge>}
          </div>
          <dl className="props">
            <div><dt>{t('player.birthDate')}</dt><dd>{fmt.date(c.birthDate)}</dd></div>
            <div><dt>{t('player.nationalities')}</dt><dd>{c.nationalities.join(', ')}</dd></div>
            <div><dt>{t('scouting.position')}</dt><dd>{c.positions.join(', ') || '—'}</dd></div>
            <div><dt>{t('scouting.club')}</dt><dd>{c.currentClub ?? '—'}</dd></div>
            <div><dt>{t('scouting.avg')}</dt><dd>{c.avgOverall?.toFixed(1) ?? '—'} ({c.reportCount})</dd></div>
            <div><dt>{t('scouting.agent')}</dt><dd>{c.agentContact ?? '—'}</dd></div>
          </dl>
          <div className="actions">
            {roles.some((r) => SCOUT_WRITERS.includes(r)) && <Link className="btn btn-primary" to={`/scouting/report/new?candidateId=${c.id}`}>{t('scouting.newReport')}</Link>}
            {c.convertedPlayerId && <Link className="btn" to={`/team/${c.convertedPlayerId}`}>{t('scouting.openPlayer')}</Link>}
          </div>
          {!c.convertedPlayerId && roles.some((r) => CONVERTERS.includes(r)) && <CreatePlayer candidate={c} />}
          <h2>{t('scouting.reports')}</h2>
          <Status loading={reports.isLoading} empty={reports.data?.length === 0} hint={t('scouting.noReports')} />
          <ul className="notes">
            {reports.data?.map((r) => (
              <li key={r.id}>
                <span>
                  <strong>{r.matchObserved}</strong> · {fmt.date(r.observedAt)} · {t('scouting.overall')} {r.overallRating} / {t('scouting.potential')} {r.potentialRating} · {t(`scouting.rec.${r.recommendation}`)}
                  {r.createdOffline && <> <Badge tone="neutral">{t('scouting.offlineMark')}</Badge></>}
                  {r.comment && <><br /><small className="muted">{r.comment}</small></>}
                </span>
              </li>
            ))}
          </ul>
        </>
      )}
    </section>
  );
}

/** Створення гравця з кандидата (потрібні англійські ім'я/прізвище й команда). */
function CreatePlayer({ candidate }: { candidate: Candidate }) {
  const { t } = useTranslation();
  const nav = useNavigate();
  const teams = useTeams();
  const [f, setF] = useState({ teamId: '', firstNameEn: '', lastNameEn: '', guardianContact: '' });
  const set = (k: keyof typeof f) => (e: React.ChangeEvent<HTMLInputElement | HTMLSelectElement>) => setF({ ...f, [k]: e.target.value });
  const minor = new Date(candidate.birthDate) > new Date(new Date().setFullYear(new Date().getFullYear() - 18));
  const create = useMutation({
    mutationFn: () => api<Player>(`/api/v1/players/from-candidate/${candidate.id}`, { method: 'POST', body: { ...f, guardianContact: f.guardianContact || null } }),
    onSuccess: (p) => nav(`/team/${p.id}`),
  });
  return (
    <form className="form card" onSubmit={(e) => { e.preventDefault(); create.mutate(); }}>
      <h2 style={{ gridColumn: '1 / -1' }}>{t('scouting.createPlayer')}</h2>
      <Field label={t('player.team')}>
        <select required value={f.teamId} onChange={set('teamId')}><option value="">—</option>{teams.data?.map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}</select>
      </Field>
      <Field label={t('player.firstNameEn')}><input required value={f.firstNameEn} onChange={set('firstNameEn')} /></Field>
      <Field label={t('player.lastNameEn')}><input required value={f.lastNameEn} onChange={set('lastNameEn')} /></Field>
      {minor && <Field label={t('player.guardian')} hint={t('player.guardianHint')}><input required value={f.guardianContact} onChange={set('guardianContact')} /></Field>}
      <div className="actions"><button className="btn btn-primary" type="submit" disabled={create.isPending}>{t('scouting.createPlayer')}</button></div>
      <ErrorBox error={create.error} />
    </form>
  );
}
