import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api, upload } from '../../api/client';
import type { ImportReport } from '../../api/types';
import { Badge, ErrorBox, Field, Status, useFormat } from '../../components/common';
import { addDays, ymd } from './weekUtils';

/** Звіт про імпорт: підсумки й таблиця помилок рядків. */
export function ReportView({ report }: { report: ImportReport }) {
  const { t } = useTranslation();
  const { dateTime } = useFormat();
  return (
    <div data-testid="import-report">
      <p>
        <Badge tone={report.rowsFailed === 0 ? 'ok' : 'warn'}>{t('import.source_' + report.source)}</Badge>{' '}
        {dateTime(report.importedAt)} — {t('import.total')}: <strong data-testid="rows-total">{report.rowsTotal}</strong>,{' '}
        {t('import.ok')}: <strong data-testid="rows-ok">{report.rowsOk}</strong>, {t('import.failed')}: <strong data-testid="rows-failed">{report.rowsFailed}</strong>
      </p>
      {report.errors.length > 0 && (
        <table className="table">
          <thead><tr><th>{t('import.row')}</th><th>{t('import.code')}</th><th>{t('import.message')}</th></tr></thead>
          <tbody>
            {report.errors.map((e, i) => (
              <tr key={i}><td data-label={t('import.row')}>{e.row}</td><td data-label={t('import.code')}><code>{e.code}</code></td><td data-label={t('import.message')}>{e.message}</td></tr>
            ))}
          </tbody>
        </table>
      )}
    </div>
  );
}

/** Імпорт навантаження: CSV-файл чи вибірка з API провайдера; звіт, історія останніх імпортів оновлюється через `ImportCompleted`. */
export function ImportPanel() {
  const { t } = useTranslation();
  const qc = useQueryClient();
  const [file, setFile] = useState<File | null>(null);
  const [from, setFrom] = useState(ymd(addDays(new Date(), -7)));
  const [to, setTo] = useState(ymd(addDays(new Date(), -1)));
  const [last, setLast] = useState<ImportReport | null>(null);
  const history = useQuery({ queryKey: ['imports'], queryFn: () => api<ImportReport[]>('/api/v1/load-imports') });
  const done = (r: ImportReport) => { setLast(r); void qc.invalidateQueries({ queryKey: ['imports'] }); void qc.invalidateQueries({ queryKey: ['load'] }); };
  const csv = useMutation({ mutationFn: (f: File) => upload<ImportReport>('/api/v1/load-imports', f), onSuccess: done });
  const viaApi = useMutation({ mutationFn: () => api<ImportReport>('/api/v1/load-imports', { method: 'POST', body: { source: 'Api', from, to } }), onSuccess: done });
  return (
    <div>
      <h2>{t('import.csvTitle')}</h2>
      <p className="muted">{t('import.csvHint')}</p>
      <div className="actions">
        <input type="file" accept=".csv,text/csv" aria-label={t('import.file')} data-testid="csv-file" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
        <button className="btn btn-primary" disabled={!file || csv.isPending} onClick={() => file && csv.mutate(file)}>{t('import.upload')}</button>
      </div>
      <h2>{t('import.apiTitle')}</h2>
      <div className="form">
        <Field label={t('import.from')}><input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
        <Field label={t('import.to')}><input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
      </div>
      <div className="actions"><button className="btn" disabled={viaApi.isPending} onClick={() => viaApi.mutate()}>{t('import.fetch')}</button></div>
      <ErrorBox error={csv.error ?? viaApi.error ?? history.error} />
      {last && <><h2>{t('import.report')}</h2><ReportView report={last} /></>}
      <h2>{t('import.history')}</h2>
      <Status loading={history.isLoading} empty={history.data?.length === 0} hint={t('import.noHistory')} />
      <ul className="pick" data-testid="import-history">
        {history.data?.map((r) => (
          <li key={r.id}>
            <span>{t('import.source_' + r.source)} · {new Date(r.importedAt).toLocaleString()}</span>
            <span><Badge tone={r.rowsFailed === 0 ? 'ok' : 'warn'}>{r.rowsOk}/{r.rowsTotal}</Badge></span>
          </li>
        ))}
      </ul>
    </div>
  );
}
