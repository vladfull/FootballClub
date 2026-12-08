import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api, qs } from '../../api/client';
import { useAuth } from '../../auth/AuthProvider';
import { Badge, ErrorBox, Field, Status, useFormat } from '../../components/common';

const T = '/api/v1/ticketing';
/** Ролі з правом змін у розділі «Квитки» (політика TicketingAdmin). */
export const TICKET_WRITERS = ['TicketManager'];

interface SaleEvent { id: string; opponent: string; competition: string; kickoffAt: string; status: string; saleLimit: number; shelterCapacity: number; minPrice?: number }
interface SectorMap { sectorId: string; code: string; name: string; isOpen: boolean; capacity: number; available: number; price?: number }
interface Stats { saleLimit: number; sold: number; held: number; revenue: number; fillPercent: number; scanned: number; sectors: { code: string; capacity: number; sold: number; revenue: number }[] }
interface Stadium { id: string; name: string; city?: string; seatCount: number; isHome: boolean }
interface Sector { id: string; code: string; name: string; isAwayFans: boolean; seatCount: number }
interface Fan { id: string; email?: string; displayName?: string; tickets: number; spent: number }
interface Product { id: string; season: string; kind: string; name: string; price: number; validFrom: string; validTo: string; isActive: boolean }

type Tab = 'events' | 'stadium' | 'fans' | 'seasons';

/** Розділ «Квитки»: події продажу, стадіон, вболівальники, абонементи. */
export function TicketsPage() {
  const { t } = useTranslation();
  const [tab, setTab] = useState<Tab>('events');
  return (
    <section>
      <h1>{t('nav.tickets')}</h1>
      <div role="tablist" className="tabs">
        {(['events', 'stadium', 'fans', 'seasons'] as Tab[]).map((k) => (
          <button key={k} role="tab" aria-selected={tab === k} className={tab === k ? 'tab active' : 'tab'} onClick={() => setTab(k)}>{t(`tk.tabs.${k}`)}</button>
        ))}
      </div>
      {tab === 'events' && <EventsTab />}
      {tab === 'stadium' && <StadiumTab />}
      {tab === 'fans' && <FansTab />}
      {tab === 'seasons' && <SeasonsTab />}
    </section>
  );
}

function EventsTab() {
  const { t } = useTranslation();
  const { roles } = useAuth();
  const { dateTime } = useFormat();
  const write = roles.some((r) => TICKET_WRITERS.includes(r));
  const qc = useQueryClient();
  const [sel, setSel] = useState<string | null>(null);
  const list = useQuery({ queryKey: ['tk-events'], queryFn: () => api<SaleEvent[]>(`${T}/sale-events`) });
  const act = useMutation({
    mutationFn: ({ id, action }: { id: string; action: 'open' | 'pause' | 'close' }) => api(`${T}/sale-events/${id}/${action}`, { method: 'POST' }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['tk-events'] }),
  });
  return (
    <div>
      <ErrorBox error={list.error ?? act.error} />
      <Status loading={list.isLoading} empty={list.data?.length === 0} hint={t('tk.noEvents')} />
      <table className="table">
        <thead><tr><th>{t('tk.event')}</th><th>{t('tk.kickoff')}</th><th>{t('tk.status')}</th><th>{t('tk.limit')}</th><th /></tr></thead>
        <tbody>
          {list.data?.map((e) => (
            <tr key={e.id}>
              <td>{e.opponent} <small className="muted">{e.competition}</small></td>
              <td>{dateTime(e.kickoffAt)}</td>
              <td><Badge tone={e.status === 'Open' ? 'ok' : e.status === 'Cancelled' ? 'bad' : 'neutral'}>{t(`tk.st.${e.status}`)}</Badge></td>
              <td>{e.saleLimit}</td>
              <td>
                <button className="btn btn-small" onClick={() => setSel(sel === e.id ? null : e.id)}>{t('tk.details')}</button>{' '}
                {write && e.status !== 'Open' && ['Draft', 'Paused'].includes(e.status) && <button className="btn btn-small" onClick={() => act.mutate({ id: e.id, action: 'open' })}>{t('tk.open')}</button>}{' '}
                {write && e.status === 'Open' && <button className="btn btn-small" onClick={() => act.mutate({ id: e.id, action: 'pause' })}>{t('tk.pause')}</button>}{' '}
                {write && ['Open', 'Paused'].includes(e.status) && <button className="btn btn-small" onClick={() => act.mutate({ id: e.id, action: 'close' })}>{t('tk.close')}</button>}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      {sel && <EventDetail id={sel} write={write} />}
    </div>
  );
}

function EventDetail({ id, write }: { id: string; write: boolean }) {
  const { t } = useTranslation();
  const qc = useQueryClient();
  const stats = useQuery({ queryKey: ['tk-stats', id], queryFn: () => api<Stats>(`${T}/sale-events/${id}/stats`), refetchInterval: 10000 });
  const map = useQuery({ queryKey: ['tk-map', id], queryFn: () => api<SectorMap[]>(`${T}/sale-events/${id}/seat-map`) });
  const [prices, setPrices] = useState<Record<string, string>>({});
  const save = useMutation({
    mutationFn: () => {
      const rows = (map.data ?? []).map((s) => ({ s, price: Number(prices[s.code] ?? s.price ?? 0) })).filter((x) => x.price > 0);
      return api(`${T}/sale-events/${id}/prices`, { method: 'PUT', body: { categories: rows.map((x) => ({ name: x.s.code, price: x.price })), sectors: rows.map((x) => ({ sectorId: x.s.sectorId, category: x.s.code })) } });
    },
    onSuccess: () => { void qc.invalidateQueries({ queryKey: ['tk-map', id] }); void qc.invalidateQueries({ queryKey: ['tk-events'] }); },
  });
  return (
    <div className="card">
      <ErrorBox error={stats.error ?? save.error} />
      {stats.data && (
        <dl className="props">
          <div><dt>{t('tk.sold')}</dt><dd>{stats.data.sold} / {stats.data.saleLimit} ({stats.data.fillPercent}%)</dd></div>
          <div><dt>{t('tk.held')}</dt><dd>{stats.data.held}</dd></div>
          <div><dt>{t('tk.revenue')}</dt><dd>{stats.data.revenue.toLocaleString()} ₴</dd></div>
          <div><dt>{t('tk.scanned')}</dt><dd>{stats.data.scanned}</dd></div>
        </dl>
      )}
      <table className="table">
        <thead><tr><th>{t('tk.sector')}</th><th>{t('tk.sold')}</th><th>{t('tk.revenue')}</th><th>{t('tk.price')}</th></tr></thead>
        <tbody>
          {stats.data?.sectors.map((s) => {
            const m = map.data?.find((x) => x.code === s.code);
            return (
              <tr key={s.code}>
                <td>{s.code}</td><td>{s.sold} / {s.capacity}</td><td>{s.revenue.toLocaleString()}</td>
                <td>{write ? <input aria-label={`${t('tk.price')} ${s.code}`} type="number" min={0} style={{ width: 90 }} value={prices[s.code] ?? m?.price ?? ''}
                  onChange={(e) => setPrices({ ...prices, [s.code]: e.target.value })} /> : m?.price ?? '—'}</td>
              </tr>
            );
          })}
        </tbody>
      </table>
      {write && <button className="btn" onClick={() => save.mutate()}>{t('common.save')}</button>}
    </div>
  );
}

function StadiumTab() {
  const { t } = useTranslation();
  const [sel, setSel] = useState<string | null>(null);
  const list = useQuery({ queryKey: ['tk-stadiums'], queryFn: () => api<Stadium[]>(`${T}/stadiums`) });
  const sectors = useQuery({ queryKey: ['tk-sectors', sel], enabled: !!sel, queryFn: () => api<Sector[]>(`${T}/stadiums/${sel}/sectors`) });
  return (
    <div>
      <ErrorBox error={list.error ?? sectors.error} />
      <Status loading={list.isLoading} empty={list.data?.length === 0} hint={t('tk.noStadium')} />
      <table className="table">
        <thead><tr><th>{t('tk.stadium')}</th><th>{t('tk.city')}</th><th>{t('tk.seats')}</th><th /></tr></thead>
        <tbody>
          {list.data?.map((s) => (
            <tr key={s.id}><td>{s.name}{s.isHome && <Badge tone="ok">{t('tk.home')}</Badge>}</td><td>{s.city}</td><td>{s.seatCount}</td>
              <td><button className="btn btn-small" onClick={() => setSel(s.id)}>{t('tk.sectors')}</button></td></tr>
          ))}
        </tbody>
      </table>
      {sectors.data && (
        <table className="table">
          <thead><tr><th>{t('tk.sector')}</th><th>{t('tk.name')}</th><th>{t('tk.seats')}</th><th>{t('tk.away')}</th></tr></thead>
          <tbody>{sectors.data.map((s) => <tr key={s.id}><td>{s.code}</td><td>{s.name}</td><td>{s.seatCount}</td><td>{s.isAwayFans ? '✓' : ''}</td></tr>)}</tbody>
        </table>
      )}
    </div>
  );
}

function FansTab() {
  const { t } = useTranslation();
  const [q, setQ] = useState('');
  const list = useQuery({ queryKey: ['tk-fans', q], queryFn: () => api<{ items: Fan[]; total: number }>(`${T}/fans${qs({ q })}`) });
  return (
    <div>
      <Field label={t('common.search')}><input value={q} onChange={(e) => setQ(e.target.value)} /></Field>
      <ErrorBox error={list.error} />
      <Status loading={list.isLoading} empty={list.data?.items.length === 0} hint={t('tk.noFans')} />
      <table className="table">
        <thead><tr><th>Email</th><th>{t('tk.name')}</th><th>{t('tk.tickets')}</th><th>{t('tk.spent')}</th></tr></thead>
        <tbody>{list.data?.items.map((f) => <tr key={f.id}><td>{f.email}</td><td>{f.displayName}</td><td>{f.tickets}</td><td>{f.spent.toLocaleString()} ₴</td></tr>)}</tbody>
      </table>
    </div>
  );
}

function SeasonsTab() {
  const { t } = useTranslation();
  const { roles } = useAuth();
  const write = roles.some((r) => TICKET_WRITERS.includes(r));
  const qc = useQueryClient();
  const list = useQuery({ queryKey: ['tk-products'], queryFn: () => api<Product[]>(`${T}/season-ticket-products`) });
  const [f, setF] = useState({ season: '2026/27', kind: 'FullSeason', name: '', price: '', validFrom: '', validTo: '' });
  const create = useMutation({
    mutationFn: () => api(`${T}/season-ticket-products`, { method: 'POST', body: { ...f, price: Number(f.price), validFrom: new Date(f.validFrom).toISOString(), validTo: new Date(f.validTo).toISOString(), isActive: true } }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['tk-products'] }),
  });
  const toggle = useMutation({
    mutationFn: (p: Product) => api(`${T}/season-ticket-products/${p.id}`, { method: 'PATCH', body: { isActive: !p.isActive } }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['tk-products'] }),
  });
  return (
    <div>
      <ErrorBox error={list.error ?? create.error ?? toggle.error} />
      <Status loading={list.isLoading} empty={list.data?.length === 0} hint={t('tk.noSeasons')} />
      <table className="table">
        <thead><tr><th>{t('tk.name')}</th><th>{t('tk.season')}</th><th>{t('tk.price')}</th><th>{t('tk.status')}</th><th /></tr></thead>
        <tbody>{list.data?.map((p) => (
          <tr key={p.id}><td>{p.name}</td><td>{p.season}</td><td>{p.price} ₴</td><td>{p.isActive ? t('tk.active') : t('tk.inactive')}</td>
            <td>{write && <button className="btn btn-small" onClick={() => toggle.mutate(p)}>{p.isActive ? t('tk.deactivate') : t('tk.activate')}</button>}</td></tr>
        ))}</tbody>
      </table>
      {write && (
        <form className="card" onSubmit={(e) => { e.preventDefault(); create.mutate(); }}>
          <Field label={t('tk.name')}><input required value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} /></Field>
          <Field label={t('tk.season')}><input required value={f.season} onChange={(e) => setF({ ...f, season: e.target.value })} /></Field>
          <Field label={t('tk.kind')}>
            <select value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value })}><option value="FullSeason">{t('tk.full')}</option><option value="HalfSeason">{t('tk.half')}</option></select>
          </Field>
          <Field label={t('tk.price')}><input required type="number" min={1} value={f.price} onChange={(e) => setF({ ...f, price: e.target.value })} /></Field>
          <Field label={t('tk.validFrom')}><input required type="date" value={f.validFrom} onChange={(e) => setF({ ...f, validFrom: e.target.value })} /></Field>
          <Field label={t('tk.validTo')}><input required type="date" value={f.validTo} onChange={(e) => setF({ ...f, validTo: e.target.value })} /></Field>
          <button className="btn" type="submit">{t('tk.create')}</button>
        </form>
      )}
    </div>
  );
}
