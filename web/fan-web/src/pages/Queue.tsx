import { useEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { api, ApiError } from '../api';

/** Віртуальна черга: опитування стану кожні 5 с, після допуску — перехід до вибору місць. */
export function Queue() {
  const { id } = useParams();
  const { t } = useTranslation();
  const nav = useNavigate();
  const [pos, setPos] = useState<number | null>(null);
  const [err, setErr] = useState<string | null>(null);
  useEffect(() => {
    const token = sessionStorage.getItem(`q:${id}`);
    if (!token) { nav(`/events/${id}`, { replace: true }); return; }
    let stop = false;
    async function poll() {
      try {
        const r = await api<{ position: number; admitted: boolean; admissionToken?: string }>(`/queue/${token}`);
        if (stop) return;
        if (r.admitted && r.admissionToken) {
          sessionStorage.setItem(`adm:${id}`, r.admissionToken);
          nav(`/events/${id}/seats`, { replace: true });
          return;
        }
        setPos(r.position);
      } catch (x) {
        if (!stop) setErr(x instanceof ApiError ? x.title : t('common.error'));
      }
    }
    void poll();
    const h = setInterval(() => void poll(), 5000);
    return () => { stop = true; clearInterval(h); };
  }, [id, nav, t]);
  return (
    <section>
      <h1>{t('queue.title')}</h1>
      {err ? <p className="err" role="alert">{err}</p> : <p role="status" data-testid="queue-position">{pos == null ? t('common.loading') : t('queue.position', { n: pos })}</p>}
      <p>{t('queue.hint')}</p>
    </section>
  );
}
