import { useEffect, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useNavigate, useParams } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { api, ApiError, type Hold, type SeatMapSeat, type SeatMapSector } from '../api';

/** Схема стадіону: вибір сектора й місць, утримання з таймером, перехід до оплати. */
export function Seats() {
  const { id } = useParams();
  const { t } = useTranslation();
  const nav = useNavigate();
  const [sector, setSector] = useState<string | null>(null);
  const [sel, setSel] = useState<string[]>([]);
  const [hold, setHold] = useState<Hold | null>(null);
  const [err, setErr] = useState<string | null>(null);
  const [left, setLeft] = useState(0);
  const sectors = useQuery({ queryKey: ['map', id], queryFn: () => api<SeatMapSector[]>(`/sale-events/${id}/seat-map`) });
  const seats = useQuery({ queryKey: ['seats', id, sector], enabled: !!sector, queryFn: () => api<SeatMapSeat[]>(`/sale-events/${id}/seat-map/${sector}`), refetchInterval: 10000 });

  useEffect(() => {
    if (!hold) return;
    const tick = () => {
      const s = Math.max(0, Math.round((new Date(hold.expiresAt).getTime() - Date.now()) / 1000));
      setLeft(s);
      if (s === 0) { setHold(null); setSel([]); setErr(t('seats.holdExpired')); }
    };
    tick();
    const h = setInterval(tick, 1000);
    return () => clearInterval(h);
  }, [hold, t]);

  const adm = sessionStorage.getItem(`adm:${id}`) ?? '';
  function fail(x: unknown) {
    if (x instanceof ApiError && x.code === 'ticketing.queue.not_admitted') { nav(`/events/${id}`, { replace: true }); return; }
    setErr(x instanceof ApiError ? x.title : t('common.error'));
  }
  async function reserve() {
    setErr(null);
    try { setHold(await api<Hold>('/holds', { method: 'POST', body: { saleEventId: id, seatIds: sel }, headers: { 'X-Admission-Token': adm } })); }
    catch (x) { fail(x); void seats.refetch(); }
  }
  async function release() {
    if (!hold) return;
    await api(`/holds/${hold.holdId}`, { method: 'DELETE' }).catch(() => undefined);
    setHold(null); setSel([]); void seats.refetch();
  }
  async function pay() {
    if (!hold) return;
    try {
      const o = await api<{ orderId: string; paymentUrl: string }>('/orders', { method: 'POST', body: { holdId: hold.holdId }, headers: { 'Idempotency-Key': `hold-${hold.holdId}` } });
      window.location.href = o.paymentUrl;
    } catch (x) { fail(x); }
  }
  const toggle = (sid: string) => setSel((s) => (s.includes(sid) ? s.filter((x) => x !== sid) : [...s, sid]));
  const rows = Object.entries((seats.data ?? []).reduce<Record<number, SeatMapSeat[]>>((a, s) => { (a[s.row] ??= []).push(s); return a; }, {}));

  return (
    <section>
      <h1>{t('seats.title')}</h1>
      {err && <p className="err" role="alert">{err}</p>}
      {hold ? (
        <div className="card" data-testid="hold-box">
          <p>{t('seats.holdTimer', { m: Math.floor(left / 60), s: String(left % 60).padStart(2, '0') })}</p>
          <ul>{hold.seats.map((s) => <li key={s.seatId}>{s.sectorCode} · {t('seats.row')} {s.row} · {t('seats.seat')} {s.number} — {s.price} ₴</li>)}</ul>
          <p><strong>{t('seats.total', { total: hold.total })}</strong></p>
          <button onClick={() => void pay()}>{t('seats.pay')}</button>{' '}
          <button onClick={() => void release()}>{t('seats.release')}</button>
        </div>
      ) : (
        <>
          <p>{t('seats.chooseSector')}</p>
          <div className="sectors">
            {sectors.data?.map((s) => (
              <button key={s.sectorId} disabled={!s.isOpen || s.available === 0} aria-pressed={sector === s.code}
                onClick={() => { setSector(s.code); setSel([]); }}>{s.code} ({s.available})</button>
            ))}
          </div>
          {sector && (
            <div className="seats">
              {rows.map(([r, list]) => (
                <div key={r} className="seat-row">
                  <div className="row-label">{t('seats.row')} {r}</div>
                  <div className="seat-grid">
                    {list.map((s) => (
                      <button key={s.seatId} className={`seat${sel.includes(s.seatId) ? ' sel' : ''}`} disabled={s.status !== 'Available'}
                        aria-label={`${t('seats.row')} ${s.row} ${t('seats.seat')} ${s.number}`} onClick={() => toggle(s.seatId)}>{s.number}</button>
                    ))}
                  </div>
                </div>
              ))}
            </div>
          )}
          <p className="reserve-bar"><button disabled={sel.length === 0} onClick={() => void reserve()}>{t('seats.reserve', { n: sel.length })}</button></p>
        </>
      )}
    </section>
  );
}
