import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api, download, saveBlob } from '../../api/client';
import type { Paged } from '../../api/types';
import { ErrorBox, Field, Status, useFormat } from '../../components/common';

interface Batch { id: string; period: string; createdAt: string; rowCount: number }
interface Revenue { id: string; postedOn: string; type: string; amount: number }

const currentPeriod = () => new Date().toISOString().slice(0, 7);

/** Фінанси: надходження, місячні нарахування за контрактами й експорт CSV для облікової програми. */
export function FinancePage() {
  const { t } = useTranslation();
  const fmt = useFormat();
  const qc = useQueryClient();
  const [period, setPeriod] = useState(currentPeriod());
  const [info, setInfo] = useState<string | null>(null);
  const batches = useQuery({ queryKey: ['fin', 'batches'], queryFn: () => api<Batch[]>('/api/v1/finance/exports') });
  const revenue = useQuery({ queryKey: ['fin', 'revenue'], queryFn: () => api<Paged<Revenue>>('/api/v1/finance/revenue?pageSize=20') });
  const run = useMutation({
    mutationFn: () => api<{ accrued: number }>(`/api/v1/finance/accruals/run?period=${period}`, { method: 'POST' }),
    onSuccess: (r) => setInfo(t('fin.accrued', { n: r.accrued })),
  });
  const exp = useMutation({
    mutationFn: async () => { const f = await download(`/api/v1/finance/exports?period=${period}`); saveBlob(f.blob, f.name); },
    onSuccess: () => { setInfo(t('fin.exported')); void qc.invalidateQueries({ queryKey: ['fin'] }); },
  });
  return (
    <section>
      <h1>{t('nav.finance')}</h1>
      <div className="card">
        <Field label={t('fin.period')}><input type="month" value={period} onChange={(e) => setPeriod(e.target.value)} /></Field>
        <button className="btn" disabled={run.isPending} onClick={() => run.mutate()}>{t('fin.runAccruals')}</button>{' '}
        <button className="btn btn-primary" disabled={exp.isPending} onClick={() => exp.mutate()}>{t('fin.export')}</button>
        <ErrorBox error={run.error ?? exp.error} />
        {info && <p role="status">{info}</p>}
        <p className="muted">{t('fin.exportHint')}</p>
      </div>
      <h2>{t('fin.batches')}</h2>
      <Status loading={batches.isLoading} empty={batches.data?.length === 0} hint={t('fin.noBatches')} />
      {batches.data && batches.data.length > 0 && (
        <table className="table">
          <thead><tr><th>{t('fin.period')}</th><th>{t('fin.createdAt')}</th><th>{t('fin.rows')}</th></tr></thead>
          <tbody>{batches.data.map((b) => <tr key={b.id}><td data-label={t('fin.period')}>{b.period}</td><td data-label={t('fin.createdAt')}>{fmt.dateTime(b.createdAt)}</td><td data-label={t('fin.rows')}>{b.rowCount}</td></tr>)}</tbody>
        </table>
      )}
      <h2>{t('fin.revenue')}</h2>
      <ErrorBox error={revenue.error} />
      <Status loading={revenue.isLoading} empty={revenue.data?.items.length === 0} hint={t('fin.noRevenue')} />
      {revenue.data && revenue.data.items.length > 0 && (
        <table className="table">
          <thead><tr><th>{t('fin.date')}</th><th>{t('fin.type')}</th><th>{t('fin.amount')}</th></tr></thead>
          <tbody>{revenue.data.items.map((r) => <tr key={r.id}><td data-label={t('fin.date')}>{r.postedOn}</td><td data-label={t('fin.type')}>{r.type}</td><td data-label={t('fin.amount')}>{r.amount.toLocaleString()}</td></tr>)}</tbody>
        </table>
      )}
    </section>
  );
}
