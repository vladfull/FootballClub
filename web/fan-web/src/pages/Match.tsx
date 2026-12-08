import { useQuery } from '@tanstack/react-query';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api, ApiError, type SaleEvent, type SeatMapSector } from '../api';
import { useAuth } from '../auth/AuthProvider';

/** Сторінка матчу: стан продажу, схема секторів (анонімно), вхід у чергу. */
export function Match() {
  const { id } = useParams();
  const { t } = useTranslation();
  const { user, login } = useAuth();
  const nav = useNavigate();
  const [err, setErr] = useState<string | null>(null);
  const ev = useQuery({ queryKey: ['event', id], queryFn: () => api<SaleEvent>(`/sale-events/${id}`) });
  const map = useQuery({ queryKey: ['map', id], queryFn: () => api<SeatMapSector[]>(`/sale-events/${id}/seat-map`), refetchInterval: 15000 });
  if (ev.isLoading) return <p role="status">{t('common.loading')}</p>;
  if (ev.isError || !ev.data) return <p className="err" role="alert">{t('common.error')}</p>;
  const e = ev.data;

  async function join() {
    if (!user) { await login(); return; }
    try {
      const r = await api<{ queueToken: string; position: number }>(`/sale-events/${id}/queue`, { method: 'POST' });
      sessionStorage.setItem(`q:${id}`, r.queueToken);
      nav(`/events/${id}/queue`);
    } catch (x) {
      setErr(x instanceof ApiError ? x.title : t('common.error'));
    }
  }

  return (
    <section>
      <h1>{e.opponent}</h1>
      <p>{e.competition} · {new Date(e.kickoffAt).toLocaleString()}</p>
      <p data-testid="sale-status">{t(`status.${e.status}`)}</p>
      {e.status === 'Postponed' && e.postponedTo && <p>{t('match.postponedTo', { date: new Date(e.postponedTo).toLocaleString() })}</p>}
      {e.status === 'Open'
        ? <button onClick={() => void join()}>{t('match.enterQueue')}</button>
        : <p>{t('match.notOpen')}</p>}
      {err && <p className="err" role="alert">{err}</p>}
      <h2>{t('match.sectors')}</h2>
      {map.data?.map((s) => (
        <div className="card" key={s.sectorId}>
          <strong>{s.code}</strong> {s.name}{s.isAwayFans && ` (${t('match.away')})`}
          {' · '}{s.isOpen ? t('match.available', { n: s.available, total: s.capacity }) : t('match.closed')}
          {s.price != null && <> · {s.price} ₴</>}
        </div>
      ))}
      <p><Link to="/">← {t('nav.matches')}</Link></p>
    </section>
  );
}
