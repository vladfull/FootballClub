import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api } from '../../api/client';
import { ErrorBox, useFormat } from '../../components/common';
import type { Dsr } from '../admin/PrivacyTab';

/** Запити на експорт медичних даних гравця, що чекають підтвердження лікаря: без підтвердження медична частина в архів не потрапляє. */
export function MedicalPrivacyPanel() {
  const { t } = useTranslation();
  const fmt = useFormat();
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['dsr', 'awaiting'], queryFn: () => api<Dsr[]>('/api/v1/admin/data-subject-requests'), refetchInterval: 15000 });
  const confirm = useMutation({
    mutationFn: (id: string) => api<Dsr>(`/api/v1/admin/data-subject-requests/${id}/confirm-medical`, { method: 'POST' }),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ['dsr'] }),
  });
  if (q.isLoading || !q.data || q.data.length === 0) return <ErrorBox error={q.error} />;
  return (
    <div className="card" role="region" aria-label={t('dsr.medicalTitle')}>
      <h2>{t('dsr.medicalTitle')}</h2>
      <p className="muted">{t('dsr.medicalConfirmHint')}</p>
      <ErrorBox error={confirm.error} />
      <ul>
        {q.data.map((r) => (
          <li key={r.id}>
            {t('dsr.medicalItem', { id: r.subjectId.slice(0, 8), date: fmt.dateTime(r.requestedAt) })}{' '}
            <button className="btn btn-small" disabled={confirm.isPending} onClick={() => confirm.mutate(r.id)}>{t('dsr.confirmMedical')}</button>
          </li>
        ))}
      </ul>
    </div>
  );
}
