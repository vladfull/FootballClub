import { useEffect, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api, ApiError, fetchQr, type Ticket } from '../api';

/** QR-код квитка (завантажується з авторизацією). */
function Qr({ id }: { id: string }) {
  const [url, setUrl] = useState<string | null>(null);
  useEffect(() => {
    let u: string | null = null;
    void fetchQr(id).then((x) => { u = x; setUrl(x); }).catch(() => undefined);
    return () => { if (u) URL.revokeObjectURL(u); };
  }, [id]);
  return url ? <img className="qr" src={url} alt="QR" /> : null;
}

/** Мої квитки: QR, рішення щодо перенесеного матчу. */
export function Tickets() {
  const { t } = useTranslation();
  const qc = useQueryClient();
  const [err, setErr] = useState<string | null>(null);
  const q = useQuery({ queryKey: ['tickets'], queryFn: () => api<Ticket[]>('/me/tickets') });
  async function decide(id: string, decision: 'keep' | 'refund') {
    try { await api(`/me/tickets/${id}/decision`, { method: 'POST', body: { decision } }); setErr(null); await qc.invalidateQueries({ queryKey: ['tickets'] }); }
    catch (x) { setErr(x instanceof ApiError ? x.title : t('common.error')); }
  }
  if (q.isLoading) return <p role="status">{t('common.loading')}</p>;
  return (
    <section>
      <h1>{t('tickets.title')}</h1>
      {err && <p className="err" role="alert">{err}</p>}
      {q.data?.length === 0 && <p>{t('tickets.empty')}</p>}
      {q.data?.map((x) => (
        <div className="card" key={x.id} data-testid="ticket">
          <strong>{x.opponent}</strong> · {new Date(x.kickoffAt).toLocaleString()}
          <div>{x.sectorCode} · {t('seats.row')} {x.row} · {t('seats.seat')} {x.number} · {x.price} ₴</div>
          <div>{t(`tickets.status.${x.status}`, { defaultValue: x.status })}</div>
          {x.status === 'Active' && <Qr id={x.id} />}
          {x.status === 'PendingDecision' && (
            <div>
              <p>{t('tickets.postponed', { date: x.postponedTo ? new Date(x.postponedTo).toLocaleString() : '—' })}</p>
              <button onClick={() => void decide(x.id, 'keep')}>{t('tickets.keep')}</button>{' '}
              <button onClick={() => void decide(x.id, 'refund')}>{t('tickets.refund')}</button>
            </div>
          )}
        </div>
      ))}
    </section>
  );
}
