import { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api, upload } from '../../api/client';
import type { Contract, ContractDocument, Download, DocumentCompare } from '../../api/types';
import { useAuth } from '../../auth/AuthProvider';
import { Badge, ErrorBox, Status, useFormat } from '../../components/common';
import { CONTRACT_WRITERS, contractTone } from './ContractsPage';

const DOC_READERS = ['SportingDirector', 'Legal', 'HR', 'Finance'];

/** Картка контракту: дані, статус, версії документів і порівняння двох версій. */
export function ContractPage() {
  const { id } = useParams();
  const { t } = useTranslation();
  const { roles } = useAuth();
  const fmt = useFormat();
  const qc = useQueryClient();
  const canWrite = roles.some((r) => CONTRACT_WRITERS.includes(r));
  const c = useQuery({ queryKey: ['contract', id], queryFn: () => api<Contract>(`/api/v1/contracts/${id}`) });
  const act = useMutation({
    mutationFn: (a: 'activate' | 'terminate') => api<Contract>(`/api/v1/contracts/${id}/${a}`, { method: 'POST' }),
    onSuccess: () => { void qc.invalidateQueries({ queryKey: ['contract', id] }); void qc.invalidateQueries({ queryKey: ['contracts'] }); },
  });
  const d = c.data;
  return (
    <section>
      <p><Link to="/contracts">← {t('nav.contracts')}</Link></p>
      <ErrorBox error={c.error} />
      <Status loading={c.isLoading} />
      {d && (
        <>
          <div className="page-head">
            <h1>{d.partyName ?? t(`contracts.partyType.${d.partyType}`)}</h1>
            <Badge tone={contractTone(d.status)}>{t(`contracts.statuses.${d.status}`)}</Badge>
          </div>
          <dl className="props">
            <div><dt>{t('contracts.type')}</dt><dd>{t(`contracts.types.${d.contractType}`)}</dd></div>
            <div><dt>{t('contracts.period')}</dt><dd>{fmt.date(d.startDate)} — {fmt.date(d.endDate)}</dd></div>
            <div><dt>{t('contracts.salary')}</dt><dd>{d.salary === null ? t('contracts.hidden') : `${d.salary.toLocaleString()} ${d.currency}`}</dd></div>
            <div><dt>{t('contracts.bonus')}</dt><dd>{d.bonusTerms ?? (d.salary === null ? t('contracts.hidden') : '—')}</dd></div>
            <div><dt>{t('contracts.releaseClause')}</dt><dd>{d.releaseClause?.toLocaleString() ?? '—'}</dd></div>
            <div><dt>{t('contracts.extension')}</dt><dd>{d.extensionOptionUntil ? fmt.date(d.extensionOptionUntil) : '—'}</dd></div>
          </dl>
          {canWrite && (
            <div className="actions">
              {d.status === 'Draft' && <button className="btn btn-primary" onClick={() => act.mutate('activate')}>{t('contracts.activate')}</button>}
              {(d.status === 'Draft' || d.status === 'Active') && <button className="btn btn-danger" onClick={() => act.mutate('terminate')}>{t('contracts.terminate')}</button>}
            </div>
          )}
          <ErrorBox error={act.error} />
          {roles.some((r) => DOC_READERS.includes(r)) && <Documents contractId={d.id} canWrite={canWrite} />}
        </>
      )}
    </section>
  );
}

/** Відкриває файл за короткочасним підписаним посиланням. */
async function openDownload(path: string) {
  const dl = await api<Download>(path);
  window.open(dl.url, '_blank', 'noopener');
}

function Documents({ contractId, canWrite }: { contractId: string; canWrite: boolean }) {
  const { t } = useTranslation();
  const fmt = useFormat();
  const qc = useQueryClient();
  const docs = useQuery({ queryKey: ['contract-docs', contractId], queryFn: () => api<ContractDocument[]>(`/api/v1/contracts/${contractId}/documents`) });
  const [file, setFile] = useState<File | null>(null);
  const [note, setNote] = useState('');
  const up = useMutation({
    mutationFn: () => upload<ContractDocument>(`/api/v1/contracts/${contractId}/documents`, file!, { note }),
    onSuccess: () => { setFile(null); setNote(''); void qc.invalidateQueries({ queryKey: ['contract-docs', contractId] }); },
  });
  const [from, setFrom] = useState(0);
  const [to, setTo] = useState(0);
  const versions = docs.data?.map((x) => x.version) ?? [];
  const cmp = useQuery({
    queryKey: ['contract-compare', contractId, from, to], enabled: from > 0 && to > 0 && from !== to,
    queryFn: () => api<DocumentCompare>(`/api/v1/contracts/${contractId}/documents/compare?from=${from}&to=${to}`),
  });
  return (
    <div>
      <h2>{t('contracts.documents')}</h2>
      {canWrite && (
        <form className="inline-form card" onSubmit={(e) => { e.preventDefault(); if (file) up.mutate(); }}>
          <input type="file" aria-label={t('contracts.file')} onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
          <input aria-label={t('contracts.note')} placeholder={t('contracts.note')} value={note} onChange={(e) => setNote(e.target.value)} />
          <button className="btn btn-primary" type="submit" disabled={!file || up.isPending}>{t('contracts.uploadVersion')}</button>
        </form>
      )}
      <ErrorBox error={docs.error ?? up.error} />
      <Status loading={docs.isLoading} empty={docs.data?.length === 0} hint={t('contracts.noDocuments')} />
      <ul className="notes">
        {docs.data?.map((x) => (
          <li key={x.version}>
            <span><strong>v{x.version}</strong> · {x.fileName} · {(x.sizeBytes / 1024).toFixed(1)} KB · {fmt.dateTime(x.uploadedAt)}{x.note && <small className="muted"> — {x.note}</small>}</span>
            <button className="btn btn-small" onClick={() => void openDownload(`/api/v1/contracts/${contractId}/documents/${x.version}/download`)}>{t('contracts.download')}</button>
          </li>
        ))}
      </ul>
      {versions.length >= 2 && (
        <div className="card">
          <h3>{t('contracts.compare')}</h3>
          <div className="inline-form">
            <select aria-label={t('contracts.from')} value={from} onChange={(e) => setFrom(Number(e.target.value))}><option value={0}>{t('contracts.from')}</option>{versions.map((v) => <option key={v} value={v}>v{v}</option>)}</select>
            <select aria-label={t('contracts.to')} value={to} onChange={(e) => setTo(Number(e.target.value))}><option value={0}>{t('contracts.to')}</option>{versions.map((v) => <option key={v} value={v}>v{v}</option>)}</select>
          </div>
          <ErrorBox error={cmp.error} />
          {cmp.data && (
            <div data-testid="doc-compare">
              <p>{cmp.data.identical ? <Badge tone="ok">{t('contracts.identical')}</Badge> : <Badge tone="warn">{t('contracts.different')}</Badge>} {t('contracts.sizeDelta', { bytes: cmp.data.sizeDelta })}</p>
              {cmp.data.textDiff
                ? <pre className="diff-view">{cmp.data.textDiff.map((l, i) => <div key={i} className={l.startsWith('+') ? 'diff-add' : l.startsWith('-') ? 'diff-del' : ''}>{l}</div>)}</pre>
                : !cmp.data.identical && <p className="muted">{t('contracts.noTextDiff')}</p>}
              <div className="actions">
                <a className="btn btn-small" href={cmp.data.fromDownload.url} target="_blank" rel="noopener noreferrer">v{cmp.data.from.version}</a>
                <a className="btn btn-small" href={cmp.data.toDownload.url} target="_blank" rel="noopener noreferrer">v{cmp.data.to.version}</a>
              </div>
            </div>
          )}
        </div>
      )}
    </div>
  );
}
