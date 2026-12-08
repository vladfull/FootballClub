import { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api } from '../../api/client';
import { teamName, useTeams } from '../../api/hooks';
import type { ChangeLogItem, Paged, Player, PlayerStatus } from '../../api/types';
import { useAuth } from '../../auth/AuthProvider';
import { ClearanceBadge, ErrorBox, Status, useFormat } from '../../components/common';
import type { Clearance } from '../../api/types';
import { PLAYER_WRITERS, StatusBadge } from './TeamPage';
import { PlayerLoadTab } from '../training/LoadPanel';

type Tab = 'general' | 'clearance' | 'load' | 'history';

/** Ролі, що бачать вкладку «Допуск» (ClearanceRead без Executive). */
export const CLEARANCE_READERS = ['Admin', 'Coach', 'Medical', 'SportsScience', 'SportingDirector'];

/** Профіль гравця з вкладками «Загальне» та «Історія» (решта вкладок — на наступних етапах). */
export function PlayerPage() {
  const { id } = useParams();
  const { t } = useTranslation();
  const { roles } = useAuth();
  const [tab, setTab] = useState<Tab>('general');
  const tabs: Tab[] = roles.some((r) => CLEARANCE_READERS.includes(r)) ? ['general', 'clearance', 'load', 'history'] : ['general', 'history'];
  const player = useQuery({ queryKey: ['player', id], queryFn: () => api<Player>(`/api/v1/players/${id}`) });
  return (
    <section>
      <p><Link to="/team">← {t('nav.team')}</Link></p>
      <ErrorBox error={player.error} />
      <Status loading={player.isLoading} />
      {player.data && (
        <>
          <div className="page-head">
            <h1>{player.data.lastName} {player.data.firstName}</h1>
            <StatusBadge status={player.data.status} />
          </div>
          <div role="tablist" className="tabs">
            {tabs.map((k) => (
              <button key={k} role="tab" aria-selected={tab === k} className={tab === k ? 'tab active' : 'tab'} onClick={() => setTab(k)}>
                {t(`player.tabs.${k}`)}
              </button>
            ))}
          </div>
          {tab === 'general' && <General player={player.data} />}
          {tab === 'clearance' && <ClearanceTab player={player.data} />}
          {tab === 'load' && <PlayerLoadTab playerId={player.data.id} />}
          {tab === 'history' && <History playerId={player.data.id} />}
        </>
      )}
    </section>
  );
}

function General({ player }: { player: Player }) {
  const { t } = useTranslation();
  const { roles } = useAuth();
  const teams = useTeams();
  const qc = useQueryClient();
  const canWrite = roles.some((r) => PLAYER_WRITERS.includes(r));
  const sensitive = roles.some((r) => ['Admin', 'Legal', 'HR'].includes(r));
  const refresh = () => { void qc.invalidateQueries({ queryKey: ['player', player.id] }); void qc.invalidateQueries({ queryKey: ['players'] }); };
  const setStatus = useMutation({
    mutationFn: (status: PlayerStatus) => api<Player>(`/api/v1/players/${player.id}`, { method: 'PATCH', body: { version: player.version, status } }),
    onSuccess: refresh,
  });
  const archive = useMutation({ mutationFn: () => api(`/api/v1/players/${player.id}/archive`, { method: 'POST' }), onSuccess: refresh });
  const rows: [string, string][] = [
    [t('player.nameEn'), `${player.firstNameEn} ${player.lastNameEn}`],
    [t('player.birthDate'), `${player.birthDate}${player.isMinor ? ` (${t('player.minor')})` : ''}`],
    [t('player.nationalities'), player.nationalities.join(', ') || '—'],
    [t('player.positions'), player.positions.join(', ') || '—'],
    [t('player.preferredFoot'), player.preferredFoot ? t(`player.foot.${player.preferredFoot}`) : '—'],
    [t('player.height'), player.heightCm ? `${player.heightCm} ${t('player.cm')}` : '—'],
    [t('player.weight'), player.weightKg ? `${player.weightKg} ${t('player.kg')}` : '—'],
    [t('player.shirtNumber'), player.shirtNumber?.toString() ?? '—'],
    [t('player.team'), teamName(teams.data, player.teamId)],
  ];
  if (sensitive) {
    rows.push([t('player.passport'), player.passportNo ?? '—']);
    if (player.isMinor) rows.push([t('player.guardian'), player.guardianContact ?? '—']);
  }
  return (
    <div>
      <dl className="props">
        {rows.map(([k, v]) => <div key={k}><dt>{k}</dt><dd>{v}</dd></div>)}
      </dl>
      {canWrite && player.status !== 'Archived' && player.status !== 'Anonymized' && (
        <div className="actions">
          {player.status === 'PendingRegistration' && <button className="btn btn-primary" onClick={() => setStatus.mutate('Active')}>{t('player.actions.activate')}</button>}
          {player.status === 'Active' && <button className="btn" onClick={() => setStatus.mutate('OnLoan')}>{t('player.actions.loan')}</button>}
          {player.status === 'OnLoan' && <button className="btn" onClick={() => setStatus.mutate('Active')}>{t('player.actions.returnFromLoan')}</button>}
          <button className="btn btn-danger" onClick={() => { if (window.confirm(t('player.actions.archiveConfirm'))) archive.mutate(); }}>{t('player.actions.archive')}</button>
        </div>
      )}
      <ErrorBox error={setStatus.error ?? archive.error} />
    </div>
  );
}

/** Вкладка «Допуск»: статус, причина без діагнозу, обмеження й очікувана дата; діагнозу тут немає. Оновлюється подією SignalR. */
function ClearanceTab({ player }: { player: Player }) {
  const { t } = useTranslation();
  const fmt = useFormat();
  const { roles } = useAuth();
  const q = useQuery({
    queryKey: ['clearance', player.teamId],
    queryFn: () => api<Clearance[]>(`/api/v1/clearance?teamId=${player.teamId}`),
    select: (rows) => rows.find((r) => r.playerId === player.id),
  });
  const c = q.data;
  return (
    <div>
      <ErrorBox error={q.error} />
      <Status loading={q.isLoading} />
      {c && (
        <dl className="props">
          <div><dt>{t('clearance.statusLabel')}</dt><dd><ClearanceBadge status={c.status} /></dd></div>
          <div><dt>{t('clearance.reason')}</dt><dd>{c.reasonPublic ?? '—'}</dd></div>
          <div><dt>{t('clearance.restrictions')}</dt><dd>{c.restrictions ?? '—'}</dd></div>
          <div><dt>{t('medical.expectedReturn')}</dt><dd>{c.expectedReturnDate ?? '—'}</dd></div>
          <div><dt>{t('clearance.changedAt')}</dt><dd>{c.changedAt ? fmt.dateTime(c.changedAt) : '—'}</dd></div>
        </dl>
      )}
      {roles.includes('Medical') && <p><Link className="btn" to={`/medical/players/${player.id}`}>{t('medical.openPlayer')}</Link></p>}
    </div>
  );
}

function History({ playerId }: { playerId: string }) {
  const { t } = useTranslation();
  const fmt = useFormat();
  const h = useQuery({ queryKey: ['player-history', playerId], queryFn: () => api<Paged<ChangeLogItem>>(`/api/v1/players/${playerId}/history?pageSize=100`), retry: false });
  return (
    <div>
      <ErrorBox error={h.error} />
      <Status loading={h.isLoading} empty={h.data?.items.length === 0} hint={t('audit.emptyHint')} />
      {h.data && h.data.items.length > 0 && <ChangeTable items={h.data.items} fmt={fmt.dateTime} />}
    </div>
  );
}

/** Таблиця записів журналу змін: час, дія, автор, перелік змінених полів (старе → нове) і причина. */
export function ChangeTable({ items, fmt, showEntity }: { items: ChangeLogItem[]; fmt: (v: string) => string; showEntity?: boolean }) {
  const { t } = useTranslation();
  return (
    <table className="table">
      <thead>
        <tr>
          <th>{t('audit.at')}</th>{showEntity && <th>{t('audit.entity')}</th>}<th>{t('audit.action')}</th>
          <th>{t('audit.author')}</th><th>{t('audit.changes')}</th><th>{t('audit.reason')}</th>
        </tr>
      </thead>
      <tbody>
        {items.map((c) => (
          <tr key={c.id}>
            <td data-label={t('audit.at')}>{fmt(c.changedAt)}</td>
            {showEntity && <td data-label={t('audit.entity')}>{c.entityType} <small className="muted">{c.entityId.slice(0, 8)}</small></td>}
            <td data-label={t('audit.action')}>{t(`audit.actions.${c.action}`, { defaultValue: c.action })}</td>
            <td data-label={t('audit.author')}>{c.changedBy ? c.changedBy.slice(0, 8) : t('audit.system')}</td>
            <td data-label={t('audit.changes')}>
              <ul className="diff">
                {c.changes.filter((x) => !(x.old == null && x.new == null)).map((x) => (
                  <li key={x.field}><b>{x.field}</b>: <del>{fmtVal(x.old)}</del> → <ins>{fmtVal(x.new)}</ins></li>
                ))}
              </ul>
            </td>
            <td data-label={t('audit.reason')}>{c.reason ?? '—'}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

function fmtVal(v: unknown): string {
  if (v === null || v === undefined) return '∅';
  return typeof v === 'object' ? JSON.stringify(v) : String(v);
}
