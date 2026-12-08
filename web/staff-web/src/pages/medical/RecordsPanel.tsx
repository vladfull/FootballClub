import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api } from '../../api/client';
import type { MedicalRecord, RecordType } from '../../api/types';
import { ErrorBox, Field, Status, useFormat } from '../../components/common';

const TYPES: RecordType[] = ['Examination', 'Imaging', 'Treatment', 'Rehab', 'Note'];

/** Хронологія медичних записів гравця: записи не редагуються й не видаляються, лише додаються або анулюються з поясненням. */
export function RecordsPanel({ playerId, caseId }: { playerId: string; caseId?: string }) {
  const { t } = useTranslation();
  const fmt = useFormat();
  const qc = useQueryClient();
  const key = ['medical', 'records', playerId, caseId ?? 'all'];
  const list = useQuery({ queryKey: key, queryFn: () => api<MedicalRecord[]>(`/api/v1/medical/players/${playerId}/records${caseId ? `?caseId=${caseId}` : ''}`) });
  const [type, setType] = useState<RecordType>('Examination');
  const [notes, setNotes] = useState('');
  const [voiding, setVoiding] = useState<string | null>(null);
  const [reason, setReason] = useState('');
  const refresh = () => void qc.invalidateQueries({ queryKey: ['medical', 'records', playerId] });
  const add = useMutation({
    mutationFn: () => api('/api/v1/medical/records', { method: 'POST', body: { playerId, caseId, recordType: type, clinicalNotes: notes } }),
    onSuccess: () => { setNotes(''); refresh(); },
  });
  const voidIt = useMutation({
    mutationFn: (id: string) => api(`/api/v1/medical/records/${id}/void`, { method: 'POST', body: { reason } }),
    onSuccess: () => { setVoiding(null); setReason(''); refresh(); },
  });
  return (
    <div>
      <h2>{t('medical.records')}</h2>
      <form className="form card" onSubmit={(e) => { e.preventDefault(); add.mutate(); }}>
        <Field label={t('medical.recordType')}>
          <select value={type} onChange={(e) => setType(e.target.value as RecordType)}>
            {TYPES.map((x) => <option key={x} value={x}>{t(`medical.recordTypes.${x}`)}</option>)}
          </select>
        </Field>
        <Field label={t('medical.notes')}><textarea required rows={3} value={notes} onChange={(e) => setNotes(e.target.value)} /></Field>
        <div className="actions"><button className="btn btn-primary" type="submit" disabled={add.isPending}>{t('medical.addRecord')}</button></div>
        <ErrorBox error={add.error} />
      </form>
      <ErrorBox error={list.error ?? voidIt.error} />
      <Status loading={list.isLoading} empty={list.data?.length === 0} hint={t('medical.noRecords')} />
      <ul className="timeline">
        {list.data?.map((r) => (
          <li key={r.id} className={r.voidedAt ? 'voided' : undefined}>
            <b>{t(`medical.recordTypes.${r.recordType}`)}</b> · <small className="muted">{fmt.dateTime(r.recordedAt)}</small>
            <div>{r.clinicalNotes}</div>
            {r.voidedAt && <small className="void-note">{t('medical.voided')}: {r.voidReason} ({fmt.dateTime(r.voidedAt)})</small>}
            {!r.voidedAt && (voiding === r.id
              ? (
                <form className="inline-form" onSubmit={(e) => { e.preventDefault(); voidIt.mutate(r.id); }}>
                  <input required placeholder={t('medical.voidReason')} aria-label={t('medical.voidReason')} value={reason} onChange={(e) => setReason(e.target.value)} />
                  <button className="btn btn-danger btn-small" type="submit">{t('medical.void')}</button>
                </form>)
              : <button className="btn btn-small" onClick={() => setVoiding(r.id)}>{t('medical.void')}</button>)}
          </li>
        ))}
      </ul>
    </div>
  );
}
