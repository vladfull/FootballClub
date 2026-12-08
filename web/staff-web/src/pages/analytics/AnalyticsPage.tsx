import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api } from '../../api/client';
import type { Paged, Player } from '../../api/types';
import { useAuth } from '../../auth/AuthProvider';
import { BarChart, StackedBar } from '../../components/BarChart';
import { Badge, ErrorBox, Status, useFormat } from '../../components/common';

const A = '/api/v1/analytics/dashboards';
const SQUAD = ['Admin', 'Coach', 'Medical', 'SportsScience', 'SportingDirector', 'Executive'];
const COSTS = ['Admin', 'SportingDirector', 'Legal', 'Finance', 'Executive'];
const TICKETS = ['Admin', 'TicketManager', 'Marketing', 'Finance', 'Executive'];
const ATTEND = ['Admin', 'TicketManager', 'Marketing', 'Executive'];

/** Вкладки аналітики й ролі, яким вони доступні (відповідає політикам Analytics). */
export const analyticsTabs: { key: string; roles: string[] }[] = [
  { key: 'readiness', roles: SQUAD }, { key: 'injuries', roles: SQUAD }, { key: 'costs', roles: COSTS },
  { key: 'sales', roles: TICKETS }, { key: 'attendance', roles: ATTEND }, { key: 'membership', roles: TICKETS },
];

interface Readiness {
  date: string; counts: { cleared: number; limited: number; individual: number; notCleared: number };
  players: { playerId: string; teamId: string; status: string }[] | null;
}

/** Імена гравців за id (для ролей, що бачать список; помилки доступу ігноруються). */
function usePlayerNames(enabled: boolean) {
  const players = useQuery({ queryKey: ['players', 'an'], queryFn: () => api<Paged<Player>>('/api/v1/players?pageSize=100'), retry: false, enabled });
  return new Map((players.data?.items ?? []).map((p) => [p.id, `${p.lastName} ${p.firstName}`]));
}

/** Готовність складу: смуга за статусами; для ролей зі списком гравців (Coach тощо) — таблиця з іменами; Executive бачить лише агрегат. */
function ReadinessTab() {
  const { t } = useTranslation();
  const q = useQuery({ queryKey: ['an', 'readiness'], queryFn: () => api<Readiness>(`${A}/squad-readiness`), refetchInterval: 30000 });
  const names = usePlayerNames(!!q.data?.players);
  const c = q.data?.counts;
  return (
    <div>
      <ErrorBox error={q.error} />
      <Status loading={q.isLoading} />
      {c && (
        <>
          <StackedBar label={t('an.readiness.chart')} segments={[
            { label: t('an.status.Cleared'), value: c.cleared, color: 'var(--c-ok)' }, { label: t('an.status.LimitedClearance'), value: c.limited, color: 'var(--c-warn)' },
            { label: t('an.status.IndividualTraining'), value: c.individual, color: '#7a8cff' }, { label: t('an.status.NotCleared'), value: c.notCleared, color: 'var(--c-bad)' }]} />
          {q.data?.players === null && <p className="muted">{t('an.aggregateOnly')}</p>}
          {q.data?.players && (
            <table className="table">
              <thead><tr><th>{t('an.player')}</th><th>{t('an.statusLabel')}</th></tr></thead>
              <tbody>
                {q.data.players.map((p) => (
                  <tr key={p.playerId}>
                    <td data-label={t('an.player')}>{names.get(p.playerId) ?? p.playerId.slice(0, 8)}</td>
                    <td data-label={t('an.statusLabel')}><Badge tone={p.status === 'Cleared' ? 'ok' : p.status === 'NotCleared' ? 'bad' : 'warn'}>{t(`an.status.${p.status}`)}</Badge></td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </>
      )}
    </div>
  );
}

/** Дні недоступності гравців за сезон. */
function InjuriesTab() {
  const { t } = useTranslation();
  const q = useQuery({ queryKey: ['an', 'injuries'], queryFn: () => api<{ season: string; totalDays: number; players: number; items: { playerId: string; days: number }[] | null }>(`${A}/injuries`) });
  const names = usePlayerNames(!!q.data?.items);
  return (
    <div>
      <ErrorBox error={q.error} />
      <Status loading={q.isLoading} />
      {q.data && (
        <>
          <p>{t('an.injuries.summary', { season: q.data.season, days: q.data.totalDays, players: q.data.players })}</p>
          {q.data.items === null && <p className="muted">{t('an.aggregateOnly')}</p>}
          {q.data.items && q.data.items.length === 0 && <p className="empty">{t('an.empty')}</p>}
          {q.data.items && q.data.items.length > 0 && (
            <BarChart label={t('an.injuries.chart')} bars={q.data.items.slice(0, 12).map((i) => ({ label: names.get(i.playerId) ?? i.playerId.slice(0, 8), value: i.days }))} />
          )}
        </>
      )}
    </div>
  );
}

/** Витрати на контракти по місяцях. */
function CostsTab() {
  const { t } = useTranslation();
  const q = useQuery({ queryKey: ['an', 'costs'], queryFn: () => api<{ season: string; items: { period: string; partyType: string; currency: string; amount: number; contracts: number }[]; totals: { currency: string; amount: number }[] }>(`${A}/contract-costs`) });
  return (
    <div>
      <ErrorBox error={q.error} />
      <Status loading={q.isLoading} empty={q.data?.items.length === 0} hint={t('an.empty')} />
      {q.data && q.data.items.length > 0 && (
        <>
          <p>{q.data.totals.map((x) => `${x.amount.toLocaleString()} ${x.currency}`).join(' · ')}</p>
          <BarChart label={t('an.costs.chart')} format={(n) => n.toLocaleString()}
            bars={q.data.items.map((i) => ({ label: `${i.period.slice(0, 7)} ${t(`an.party.${i.partyType}`)} ${i.currency}`, value: i.amount }))} />
        </>
      )}
    </div>
  );
}

/** Продаж квитків за секторами. */
function SalesTab() {
  const { t } = useTranslation();
  const q = useQuery({ queryKey: ['an', 'sales'], queryFn: () => api<{ tickets: number; revenue: number; items: { matchId: string; opponent?: string; sector: string; tickets: number; revenue: number }[] }>(`${A}/ticket-sales`), refetchInterval: 30000 });
  const bySector = new Map<string, number>();
  for (const i of q.data?.items ?? []) bySector.set(i.sector, (bySector.get(i.sector) ?? 0) + i.tickets);
  return (
    <div>
      <ErrorBox error={q.error} />
      <Status loading={q.isLoading} empty={q.data?.items.length === 0} hint={t('an.empty')} />
      {q.data && q.data.items.length > 0 && (
        <>
          <p>{t('an.sales.summary', { tickets: q.data.tickets, revenue: q.data.revenue.toLocaleString() })}</p>
          <BarChart label={t('an.sales.chart')} bars={[...bySector.entries()].sort().map(([label, value]) => ({ label, value }))} />
          <table className="table">
            <thead><tr><th>{t('an.match')}</th><th>{t('an.sector')}</th><th>{t('an.tickets')}</th><th>{t('an.revenue')}</th></tr></thead>
            <tbody>
              {q.data.items.map((i) => (
                <tr key={`${i.matchId}-${i.sector}`}>
                  <td data-label={t('an.match')}>{i.opponent ?? i.matchId.slice(0, 8)}</td><td data-label={t('an.sector')}>{i.sector}</td>
                  <td data-label={t('an.tickets')}>{i.tickets}</td><td data-label={t('an.revenue')}>{i.revenue.toLocaleString()} ₴</td>
                </tr>
              ))}
            </tbody>
          </table>
        </>
      )}
    </div>
  );
}

/** Відвідуваність: продано проти відсканованих на вході. */
function AttendanceTab() {
  const { t } = useTranslation();
  const fmt = useFormat();
  const q = useQuery({ queryKey: ['an', 'attendance'], queryFn: () => api<{ season: string; items: { matchId: string; opponent: string; kickoffAt: string; sold: number; scanned: number }[] }>(`${A}/attendance`), refetchInterval: 15000 });
  return (
    <div>
      <ErrorBox error={q.error} />
      <Status loading={q.isLoading} empty={q.data?.items.length === 0} hint={t('an.empty')} />
      {q.data && q.data.items.length > 0 && (
        <>
          <BarChart label={t('an.attendance.chart')} bars={q.data.items.map((i) => ({ label: `${i.opponent} ${fmt.date(i.kickoffAt)}`, value: i.scanned }))} />
          <table className="table">
            <thead><tr><th>{t('an.match')}</th><th>{t('an.sold')}</th><th>{t('an.scanned')}</th></tr></thead>
            <tbody>
              {q.data.items.map((i) => (
                <tr key={i.matchId}><td data-label={t('an.match')}>{i.opponent} · {fmt.dateTime(i.kickoffAt)}</td><td data-label={t('an.sold')}>{i.sold}</td><td data-label={t('an.scanned')}>{i.scanned}</td></tr>
              ))}
            </tbody>
          </table>
        </>
      )}
    </div>
  );
}

/** Членство за рівнями. */
function MembershipTab() {
  const { t } = useTranslation();
  const q = useQuery({ queryKey: ['an', 'membership'], queryFn: () => api<{ members: number; byTier: { tier: string; members: number }[] }>(`${A}/membership`) });
  return (
    <div>
      <ErrorBox error={q.error} />
      <Status loading={q.isLoading} />
      {q.data && (
        <>
          <p>{t('an.membership.total', { n: q.data.members })}</p>
          <BarChart label={t('an.membership.chart')} bars={q.data.byTier.map((b) => ({ label: b.tier, value: b.members }))} />
        </>
      )}
    </div>
  );
}

const panels: Record<string, () => JSX.Element> = { readiness: ReadinessTab, injuries: InjuriesTab, costs: CostsTab, sales: SalesTab, attendance: AttendanceTab, membership: MembershipTab };

/** Аналітика: вкладки залежать від ролей; Executive бачить лише агрегати без імен. */
export function AnalyticsPage() {
  const { t } = useTranslation();
  const { roles } = useAuth();
  const tabs = analyticsTabs.filter((x) => x.roles.some((r) => roles.includes(r)));
  const [tab, setTab] = useState<string | null>(null);
  const active = tab && tabs.some((x) => x.key === tab) ? tab : tabs[0]?.key;
  const Panel = active ? panels[active] : undefined;
  return (
    <section>
      <h1>{t('nav.analytics')}</h1>
      <nav className="tabs" aria-label="analytics">
        {tabs.map((x) => <button key={x.key} className={x.key === active ? 'tab active' : 'tab'} onClick={() => setTab(x.key)}>{t(`an.tabs.${x.key}`)}</button>)}
      </nav>
      {Panel ? <Panel /> : <p className="empty">{t('an.empty')}</p>}
    </section>
  );
}
