import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api, ApiError, type SeasonProduct, type SeasonTicket } from '../api';
import { useAuth } from '../auth/AuthProvider';

/** Абонементи: каталог (анонімно), покупка за seatId і власні абонементи. */
export function Seasons() {
  const { t } = useTranslation();
  const { user, login } = useAuth();
  const [err, setErr] = useState<string | null>(null);
  const [seatId, setSeatId] = useState('');
  const products = useQuery({ queryKey: ['products'], queryFn: () => api<SeasonProduct[]>('/season-ticket-products') });
  const mine = useQuery({ queryKey: ['my-seasons'], enabled: !!user, queryFn: () => api<SeasonTicket[]>('/me/season-tickets') });
  async function buy(p: SeasonProduct) {
    if (!user) { await login(); return; }
    try {
      const o = await api<{ paymentUrl: string }>('/season-tickets', { method: 'POST', body: { productId: p.id, seatId }, headers: { 'Idempotency-Key': `season-${p.id}-${seatId}` } });
      window.location.href = o.paymentUrl;
    } catch (x) { setErr(x instanceof ApiError ? x.title : t('common.error')); }
  }
  return (
    <section>
      <h1>{t('seasons.title')}</h1>
      {err && <p className="err" role="alert">{err}</p>}
      <label>{t('seasons.seatId')} <input value={seatId} onChange={(e) => setSeatId(e.target.value.trim())} /></label>
      {products.data?.map((p) => (
        <div className="card" key={p.id}>
          <strong>{p.name}</strong> · {p.season} · {p.price} ₴
          <div>{new Date(p.validFrom).toLocaleDateString()} — {new Date(p.validTo).toLocaleDateString()}</div>
          <button disabled={!seatId && !!user} onClick={() => void buy(p)}>{t('seasons.buy')}</button>
        </div>
      ))}
      {mine.data && mine.data.length > 0 && <h2>{t('seasons.mine')}</h2>}
      {mine.data?.map((s) => (
        <div className="card" key={s.id}>{s.season} · {s.sectorCode} · {t('seats.row')} {s.row} · {t('seats.seat')} {s.number} · {s.status}</div>
      ))}
    </section>
  );
}
