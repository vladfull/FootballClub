import { useQuery } from '@tanstack/react-query';
import { Link, useParams } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { api, type MyOrder } from '../api';

/** Стан замовлення після повернення з платіжної сторінки. */
export function OrderPage() {
  const { id } = useParams();
  const { t } = useTranslation();
  const q = useQuery({
    queryKey: ['order', id],
    queryFn: async () => (await api<MyOrder[]>('/me/orders')).find((o) => o.id === id) ?? null,
    refetchInterval: (query) => (query.state.data?.status === 'PendingPayment' ? 2000 : false),
  });
  if (q.isLoading) return <p role="status">{t('common.loading')}</p>;
  const o = q.data;
  if (!o) return <p className="err" role="alert">{t('common.error')}</p>;
  return (
    <section>
      <h1>{t('order.title')}</h1>
      <p data-testid="order-status">{t(`order.status.${o.status}`, { defaultValue: o.status })}</p>
      <p>{o.opponent} · {o.total} ₴ · {t('order.seats', { n: o.seats })}</p>
      {o.status === 'PendingPayment' && o.paymentUrl && <a href={o.paymentUrl}>{t('order.payNow')}</a>}
      {o.status === 'Paid' && <p><Link to="/tickets">{t('order.toTickets')}</Link></p>}
    </section>
  );
}
