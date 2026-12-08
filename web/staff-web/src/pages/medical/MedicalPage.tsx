import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api } from '../../api/client';
import { useTeams } from '../../api/hooks';
import type { Checkup, Clearance, MedicalCase, Paged } from '../../api/types';
import { useAuth } from '../../auth/AuthProvider';
import { Badge, ClearanceBadge, ErrorBox, Field, Status, useFormat } from '../../components/common';
import { MedicalPrivacyPanel } from './PrivacyPanel';
import { dayKey } from '../matches/MatchesPage';

/** Бейдж тяжкості випадку. */
export function SeverityBadge({ severity }: { severity: MedicalCase['severity'] }) {
  const { t } = useTranslation();
  return <Badge tone={severity === 'Mild' ? 'ok' : severity === 'Moderate' ? 'warn' : 'bad'}>{t(`medical.severity.${severity}`)}</Badge>;
}

/** Активні медичні випадки. Читання логується в `audit.access_log`. */
export function ActiveCases() {
  const { t } = useTranslation();
  const fmt = useFormat();
  const q = useQuery({ queryKey: ['medical', 'cases', 'open'], queryFn: () => api<Paged<MedicalCase>>('/api/v1/medical/cases?status=Open&pageSize=50') });
  return (
    <div>
      <h2>{t('medical.activeCases')}</h2>
      <ErrorBox error={q.error} />
      <Status loading={q.isLoading} empty={q.data?.items.length === 0} hint={t('medical.noCases')} />
      {q.data && q.data.items.length > 0 && (
        <table className="table">
          <thead><tr><th>{t('medical.player')}</th><th>{t('medical.bodyArea')}</th><th>{t('medical.severityLabel')}</th><th>{t('medical.expectedReturn')}</th><th>{t('medical.opened')}</th></tr></thead>
          <tbody>
            {q.data.items.map((c) => (
              <tr key={c.id}>
                <td data-label={t('medical.player')}><Link to={`/medical/cases/${c.id}`}>{c.playerName ?? c.playerId.slice(0, 8)}</Link></td>
                <td data-label={t('medical.bodyArea')}>{c.bodyArea ?? '—'}</td>
                <td data-label={t('medical.severityLabel')}><SeverityBadge severity={c.severity} /></td>
                <td data-label={t('medical.expectedReturn')}>{c.expectedReturnDate ?? '—'}</td>
                <td data-label={t('medical.opened')}>{fmt.date(c.openedAt)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </div>
  );
}

/** Огляди на сьогодні з позначкою «виконано». */
export function TodayCheckups() {
  const { t } = useTranslation();
  const fmt = useFormat();
  const qc = useQueryClient();
  const today = dayKey(new Date());
  const q = useQuery({ queryKey: ['medical', 'checkups', today], queryFn: () => api<Checkup[]>(`/api/v1/medical/checkups?date=${today}`) });
  const done = useMutation({
    mutationFn: (id: string) => api(`/api/v1/medical/checkups/${id}/done`, { method: 'POST' }),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ['medical', 'checkups'] }),
  });
  return (
    <div>
      <h2>{t('medical.todayCheckups')}</h2>
      <ErrorBox error={q.error ?? done.error} />
      <Status loading={q.isLoading} empty={q.data?.length === 0} hint={t('medical.noCheckups')} />
      <ul className="notes">
        {q.data?.map((c) => (
          <li key={c.id}>
            <span><Link to={`/medical/players/${c.playerId}`}>{c.playerName ?? c.playerId.slice(0, 8)}</Link> · {c.kind} · <small className="muted">{fmt.dateTime(c.dueAt)}</small></span>
            {c.doneAt ? <Badge tone="ok">{t('medical.done')}</Badge> : <button className="btn btn-small" onClick={() => done.mutate(c.id)}>{t('medical.markDone')}</button>}
          </li>
        ))}
      </ul>
    </div>
  );
}

/** Розділ «Медицина»: активні випадки, огляди сьогодні та допуск команди з переходом до медичного профілю гравця. */
export function MedicalPage() {
  const { t } = useTranslation();
  const { teamIds } = useTeamScope();
  const teams = useTeams();
  const [teamId, setTeamId] = useState('');
  const effective = teamId || teamIds[0] || teams.data?.[0]?.id || '';
  const clearance = useQuery({
    queryKey: ['clearance', effective],
    queryFn: () => api<Clearance[]>(`/api/v1/clearance?teamId=${effective}`),
    enabled: !!effective,
  });
  return (
    <section>
      <h1>{t('nav.medical')}</h1>
      <MedicalPrivacyPanel />
      <ActiveCases />
      <TodayCheckups />
      <h2>{t('medical.teamClearance')}</h2>
      <Field label={t('player.team')}>
        <select value={effective} onChange={(e) => setTeamId(e.target.value)}>
          {teams.data?.map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}
        </select>
      </Field>
      <ErrorBox error={clearance.error} />
      <Status loading={clearance.isLoading} empty={clearance.data?.length === 0} hint={t('medical.noClearance')} />
      {clearance.data && clearance.data.length > 0 && (
        <table className="table">
          <thead><tr><th>{t('medical.player')}</th><th>{t('clearance.statusLabel')}</th><th>{t('clearance.reason')}</th><th>{t('medical.expectedReturn')}</th></tr></thead>
          <tbody>
            {clearance.data.map((c) => (
              <tr key={c.playerId}>
                <td data-label={t('medical.player')}><Link to={`/medical/players/${c.playerId}`}>{c.playerName}</Link></td>
                <td data-label={t('clearance.statusLabel')}><ClearanceBadge status={c.status} /></td>
                <td data-label={t('clearance.reason')}>{c.reasonPublic ?? '—'}</td>
                <td data-label={t('medical.expectedReturn')}>{c.expectedReturnDate ?? '—'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  );
}

/** Команди користувача з токена (claim `team`). */
function useTeamScope(): { teamIds: string[] } {
  const { user } = useAuth();
  const raw = (user?.profile as Record<string, unknown> | undefined)?.team;
  const teamIds = Array.isArray(raw) ? raw.map(String) : raw ? [String(raw)] : [];
  return { teamIds };
}
