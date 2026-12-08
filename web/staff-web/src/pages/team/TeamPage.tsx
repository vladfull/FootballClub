import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api, qs } from '../../api/client';
import { teamName, useTeams } from '../../api/hooks';
import type { Paged, Player, PlayerStatus } from '../../api/types';
import { useAuth } from '../../auth/AuthProvider';
import { Badge, ErrorBox, Field, Pager, Status } from '../../components/common';

/** Ролі, що можуть створювати гравців (збігається з `TeamAccess.PlayerWrite` на сервері). */
export const PLAYER_WRITERS = ['Admin', 'Legal'];

const STATUSES: PlayerStatus[] = ['PendingRegistration', 'Active', 'OnLoan', 'Archived'];

/** Бейдж статусу гравця. */
export function StatusBadge({ status }: { status: PlayerStatus }) {
  const { t } = useTranslation();
  const tone = status === 'Active' ? 'ok' : status === 'PendingRegistration' ? 'warn' : status === 'OnLoan' ? 'neutral' : 'bad';
  return <Badge tone={tone}>{t(`player.status.${status}`)}</Badge>;
}

/** Команда → список гравців із фільтрами. На вузьких екранах рядки стають картками. */
export function TeamPage() {
  const { t } = useTranslation();
  const { roles } = useAuth();
  const teams = useTeams();
  const [teamId, setTeamId] = useState('');
  const [status, setStatus] = useState('');
  const [q, setQ] = useState('');
  const [page, setPage] = useState(1);
  const list = useQuery({
    queryKey: ['players', teamId, status, q, page],
    queryFn: () => api<Paged<Player>>(`/api/v1/players${qs({ teamId, status, q, page, pageSize: 25 })}`),
  });
  const reset = (fn: () => void) => { fn(); setPage(1); };

  return (
    <section>
      <div className="page-head">
        <h1>{t('nav.team')}</h1>
        {roles.some((r) => PLAYER_WRITERS.includes(r)) && <Link className="btn btn-primary" to="/team/new">{t('player.add')}</Link>}
      </div>
      <form className="filters" onSubmit={(e) => e.preventDefault()}>
        <Field label={t('player.team')}>
          <select value={teamId} onChange={(e) => reset(() => setTeamId(e.target.value))}>
            <option value="">{t('common.all')}</option>
            {teams.data?.map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}
          </select>
        </Field>
        <Field label={t('player.statusLabel')}>
          <select value={status} onChange={(e) => reset(() => setStatus(e.target.value))}>
            <option value="">{t('common.all')}</option>
            {STATUSES.map((s) => <option key={s} value={s}>{t(`player.status.${s}`)}</option>)}
          </select>
        </Field>
        <Field label={t('common.search')}>
          <input type="search" value={q} onChange={(e) => reset(() => setQ(e.target.value))} placeholder={t('player.searchHint')} />
        </Field>
      </form>
      <ErrorBox error={list.error} />
      <Status loading={list.isLoading} empty={list.data?.items.length === 0} hint={t('player.emptyHint')} />
      {list.data && list.data.items.length > 0 && (
        <table className="table">
          <thead>
            <tr>
              <th>№</th><th>{t('player.name')}</th><th>{t('player.positions')}</th><th>{t('player.team')}</th>
              <th>{t('player.birthDate')}</th><th>{t('player.statusLabel')}</th>
            </tr>
          </thead>
          <tbody>
            {list.data.items.map((p) => (
              <tr key={p.id}>
                <td data-label="№">{p.shirtNumber ?? '—'}</td>
                <td data-label={t('player.name')}><Link to={`/team/${p.id}`}>{p.lastName} {p.firstName}</Link></td>
                <td data-label={t('player.positions')}>{p.positions.join(', ') || '—'}</td>
                <td data-label={t('player.team')}>{teamName(teams.data, p.teamId)}</td>
                <td data-label={t('player.birthDate')}>{p.birthDate}{p.isMinor ? ` (${t('player.minor')})` : ''}</td>
                <td data-label={t('player.statusLabel')}><StatusBadge status={p.status} /></td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {list.data && <Pager page={list.data.page} pageSize={list.data.pageSize} total={list.data.total} onPage={setPage} />}
    </section>
  );
}
