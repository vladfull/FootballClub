import { useEffect, useRef, useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useMutation, useQueries, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api } from '../../api/client';
import type { Clearance, Match, Paged, Player, Squad, SquadRole } from '../../api/types';
import { useAuth } from '../../auth/AuthProvider';
import { Badge, ClearanceBadge, ErrorBox, Status } from '../../components/common';
import { BLOCKS_SQUAD } from '../medical/transitions';
import { useTeams } from '../../api/hooks';
import { clearanceOf } from './squadClearance';

const MAX_STARTERS = 11;

/** Заявка на матч: склад і запасні, допуск кожного гравця; при зміні допуску сторінка оновлюється через SignalR і показує позначку `NeedsReview`. */
export function SquadPage() {
  const { id = '' } = useParams();
  const { t } = useTranslation();
  const { roles } = useAuth();
  const qc = useQueryClient();
  const canEdit = roles.includes('Coach');
  const match = useQuery({ queryKey: ['match', id], queryFn: () => api<Match>(`/api/v1/matches/${id}`) });
  const squad = useQuery({ queryKey: ['squad', id], queryFn: () => api<Squad>(`/api/v1/matches/${id}/squad`) });
  const teams = useTeams();
  const [teamId, setTeamId] = useState('');
  const players = useQuery({
    queryKey: ['players', 'squad', teamId],
    queryFn: () => api<Paged<Player>>(`/api/v1/players?status=Active&pageSize=100${teamId ? `&teamId=${teamId}` : ''}`),
    enabled: canEdit,
  });
  const teamIds = [...new Set((players.data?.items ?? []).map((p) => p.teamId))];
  const clearance = useQueries({
    queries: teamIds.map((tid) => ({
      queryKey: ['clearance', tid],
      queryFn: () => api<Clearance[]>(`/api/v1/clearance?teamId=${tid}`),
      enabled: canEdit,
    })),
  });
  const loaded = clearance.map((q) => q.data);
  const [draft, setDraft] = useState<{ playerId: string; role: SquadRole }[] | null>(null);
  const seen = useRef<number | undefined>(undefined);
  useEffect(() => {
    const v = squad.data?.version;
    if (v === undefined) return;
    if (seen.current !== undefined && seen.current !== v) setDraft(null);
    seen.current = v;
  }, [squad.data?.version]);
  const current = draft ?? squad.data?.players.map((p) => ({ playerId: p.playerId, role: p.role })) ?? [];
  const status = (pid: string) => squad.data?.players.find((p) => p.playerId === pid)?.clearance ?? clearanceOf(pid, loaded);
  const names = new Map<string, string>([...(players.data?.items ?? []).map((p) => [p.id, `${p.lastName} ${p.firstName}`] as [string, string]),
    ...(squad.data?.players ?? []).map((p) => [p.playerId, p.fullName] as [string, string])]);
  const refresh = () => { void qc.invalidateQueries({ queryKey: ['squad', id] }); };
  const save = useMutation({
    mutationFn: () => api<Squad>(`/api/v1/matches/${id}/squad`, { method: 'PUT', body: { players: current, version: squad.data?.version } }),
    onSuccess: refresh,
  });
  const submit = useMutation({ mutationFn: () => api<Squad>(`/api/v1/matches/${id}/squad/submit`, { method: 'POST' }), onSuccess: refresh });
  const set = (pid: string, role: SquadRole | null) =>
    setDraft((cur) => { const base = (cur ?? current).filter((p) => p.playerId !== pid); return role ? [...base, { playerId: pid, role }] : base; });
  const starters = current.filter((p) => p.role === 'Starter').length;
  const sq = squad.data;
  const tone = sq?.status === 'NeedsReview' ? 'bad' : sq?.status === 'Submitted' ? 'ok' : 'neutral';
  return (
    <section>
      <p><Link to="/matches">← {t('nav.matches')}</Link></p>
      <div className="page-head">
        <h1>{t('squad.title')}{match.data ? `: ${match.data.opponent}` : ''}</h1>
        {sq && <Badge tone={tone}>{t(`squad.status.${sq.status}`)}</Badge>}
      </div>
      {sq?.needsReview && <p role="alert" className="alert-warn" data-testid="needs-review">{t('squad.needsReview')}</p>}
      <ErrorBox error={squad.error ?? save.error ?? submit.error} />
      <Status loading={squad.isLoading} />
      <div className="squad-grid">
        <div>
          <h2>{t('squad.composition')} <small className="muted">({t('squad.starters', { n: starters, max: MAX_STARTERS })})</small></h2>
          <Status loading={false} empty={current.length === 0} hint={t('squad.empty')} />
          <ul className="pick">
            {current.map((p) => {
              const st = status(p.playerId);
              return (
                <li key={p.playerId} className={st && BLOCKS_SQUAD.includes(st) ? 'blocked' : undefined}>
                  <span>{names.get(p.playerId) ?? p.playerId.slice(0, 8)} {st && <ClearanceBadge status={st} />}</span>
                  {canEdit
                    ? <span className="actions">
                        <select aria-label={t('squad.role')} value={p.role} onChange={(e) => set(p.playerId, e.target.value as SquadRole)}>
                          <option value="Starter">{t('squad.role_Starter')}</option><option value="Substitute">{t('squad.role_Substitute')}</option>
                        </select>
                        <button className="btn btn-small" onClick={() => set(p.playerId, null)}>{t('squad.remove')}</button>
                      </span>
                    : <small>{t(`squad.role_${p.role}`)}</small>}
                </li>
              );
            })}
          </ul>
          {canEdit && (
            <div className="actions">
              <button className="btn btn-primary" disabled={save.isPending || draft === null} onClick={() => save.mutate()}>{t('squad.save')}</button>
              <button className="btn" disabled={submit.isPending || draft !== null || current.length === 0} onClick={() => submit.mutate()}>{t('squad.submit')}</button>
            </div>
          )}
        </div>
        {canEdit && (
          <div>
            <h2>{t('squad.available')}</h2>
            <select aria-label={t('player.team')} value={teamId} onChange={(e) => setTeamId(e.target.value)}>
              <option value="">{t('common.all')}</option>
              {teams.data?.map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}
            </select>
            <ul className="pick">
              {players.data?.items.filter((p) => !current.some((c) => c.playerId === p.id)).map((p) => {
                const st = clearanceOf(p.id, loaded);
                const blocked = st === undefined || BLOCKS_SQUAD.includes(st);
                return (
                  <li key={p.id} className={blocked ? 'blocked' : undefined}>
                    <span>{p.lastName} {p.firstName} {st && <ClearanceBadge status={st} />}</span>
                    <button className="btn btn-small" disabled={blocked} title={blocked ? t('squad.blocked') : undefined} onClick={() => set(p.id, starters < MAX_STARTERS ? 'Starter' : 'Substitute')}>{t('squad.add')}</button>
                  </li>
                );
              })}
            </ul>
          </div>
        )}
      </div>
    </section>
  );
}
