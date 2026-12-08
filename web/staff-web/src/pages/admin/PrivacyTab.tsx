import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api } from '../../api/client';
import { Badge, ErrorBox, Field, Status, useFormat } from '../../components/common';

/** Запит суб'єкта даних (відповідь API). */
export interface Dsr {
  id: string; subjectType: 'Player' | 'Staff' | 'Fan'; subjectId: string; kind: 'Export' | 'Anonymize';
  status: 'Pending' | 'AwaitingMedicalConfirmation' | 'Completed' | 'Failed'; source: string; requestedAt: string;
  completedAt?: string; medicalConfirmedBy?: string; error?: string; downloadUrl?: string;
}
const URL = '/api/v1/admin/data-subject-requests';

/** Бейдж стану запиту. */
export function DsrStatus({ status }: { status: Dsr['status'] }) {
  const { t } = useTranslation();
  return <Badge tone={status === 'Completed' ? 'ok' : status === 'Failed' ? 'bad' : 'warn'}>{t(`dsr.status.${status}`)}</Badge>;
}

/** Запити суб'єктів даних: створення експорту/анонімізації, стан, посилання на архів. Медичну частину підтверджує користувач Medical. */
export function PrivacyTab() {
  const { t } = useTranslation();
  const fmt = useFormat();
  const qc = useQueryClient();
  const [type, setType] = useState<Dsr['subjectType']>('Fan');
  const [kind, setKind] = useState<Dsr['kind']>('Export');
  const [subjectId, setSubjectId] = useState('');
  const [reason, setReason] = useState('');
  const [confirm, setConfirm] = useState(false);
  const list = useQuery({ queryKey: ['dsr'], queryFn: () => api<Dsr[]>(URL), refetchInterval: 10000 });
  const create = useMutation({
    mutationFn: () => api<Dsr>(URL, { method: 'POST', body: { subjectType: type, subjectId: subjectId.trim(), kind, reason: reason || undefined } }),
    onSuccess: () => { setSubjectId(''); setReason(''); setConfirm(false); void qc.invalidateQueries({ queryKey: ['dsr'] }); },
  });
  const open = useMutation({
    mutationFn: (id: string) => api<Dsr>(`${URL}/${id}`),
    onSuccess: (d) => { if (d.downloadUrl) window.open(d.downloadUrl, '_blank', 'noopener'); },
  });
  const valid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(subjectId.trim());
  const needsConfirm = kind === 'Anonymize';
  return (
    <div>
      <h2>{t('dsr.title')}</h2>
      <form className="card" onSubmit={(e) => { e.preventDefault(); create.mutate(); }}>
        <Field label={t('dsr.subjectType')}>
          <select value={type} onChange={(e) => setType(e.target.value as Dsr['subjectType'])}>
            {(['Fan', 'Player', 'Staff'] as const).map((x) => <option key={x} value={x}>{t(`dsr.subject.${x}`)}</option>)}
          </select>
        </Field>
        <Field label={t('dsr.subjectId')} hint={t('dsr.subjectIdHint')}><input value={subjectId} onChange={(e) => setSubjectId(e.target.value)} /></Field>
        <Field label={t('dsr.kind')}>
          <select value={kind} onChange={(e) => setKind(e.target.value as Dsr['kind'])}>
            {(['Export', 'Anonymize'] as const).map((x) => <option key={x} value={x}>{t(`dsr.kindName.${x}`)}</option>)}
          </select>
        </Field>
        <Field label={t('dsr.reason')}><input value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
        {needsConfirm && <label className="field"><input type="checkbox" checked={confirm} onChange={(e) => setConfirm(e.target.checked)} /> {t('dsr.anonymizeWarning')}</label>}
        {type === 'Player' && kind === 'Export' && <p className="muted">{t('dsr.medicalHint')}</p>}
        <ErrorBox error={create.error} />
        <button className="btn btn-primary" disabled={!valid || create.isPending || (needsConfirm && !confirm)}>{t('dsr.create')}</button>
      </form>
      <ErrorBox error={list.error ?? open.error} />
      <Status loading={list.isLoading} empty={list.data?.length === 0} hint={t('dsr.empty')} />
      {list.data && list.data.length > 0 && (
        <table className="table">
          <thead><tr><th>{t('dsr.subjectType')}</th><th>{t('dsr.kind')}</th><th>{t('dsr.statusLabel')}</th><th>{t('dsr.requestedAt')}</th><th /></tr></thead>
          <tbody>
            {list.data.map((r) => (
              <tr key={r.id}>
                <td data-label={t('dsr.subjectType')}>{t(`dsr.subject.${r.subjectType}`)} <small className="muted">{r.subjectId.slice(0, 8)}</small></td>
                <td data-label={t('dsr.kind')}>{t(`dsr.kindName.${r.kind}`)}{r.source === 'Retention' ? ` (${t('dsr.retention')})` : ''}</td>
                <td data-label={t('dsr.statusLabel')}><DsrStatus status={r.status} /></td>
                <td data-label={t('dsr.requestedAt')}>{fmt.dateTime(r.requestedAt)}</td>
                <td>{r.kind === 'Export' && r.status === 'Completed' && <button className="btn btn-small" onClick={() => open.mutate(r.id)}>{t('dsr.download')}</button>}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </div>
  );
}
