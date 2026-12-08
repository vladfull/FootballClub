import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { api, type SaleEvent } from '../api';

/** Список матчів із подіями продажу — доступний анонімно. */
export function Matches() {
  const { t } = useTranslation();
  const q = useQuery({ queryKey: ['events'], queryFn: () => api<SaleEvent[]>('/sale-events') });
  if (q.isLoading) return <p role="status">{t('common.loading')}</p>;
  if (q.isError) return <p className="err" role="alert">{t('common.error')}</p>;
  return (
    <section>
      <h1>{t('matches.title')}</h1>
      {q.data!.length === 0 && <p>{t('matches.empty')}</p>}
      {q.data!.map((e) => (
        <div className="card" key={e.id}>
          <Link to={`/events/${e.id}`}><strong>{e.opponent}</strong></Link> · {e.competition}
          <div>{new Date(e.kickoffAt).toLocaleString()}</div>
          <div>{t(`status.${e.status}`)}{e.minPrice != null && <> · {t('matches.from', { price: e.minPrice })}</>}</div>
        </div>
      ))}
    </section>
  );
}
