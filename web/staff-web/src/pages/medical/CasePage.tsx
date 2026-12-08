import { Link, useParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api } from '../../api/client';
import type { MedicalCase } from '../../api/types';
import { Badge, ErrorBox, Status, useFormat } from '../../components/common';
import { RecordsPanel } from './RecordsPanel';
import { SeverityBadge } from './MedicalPage';

/** Картка медичного випадку: діагноз, тяжкість, дата повернення, записи випадку, закриття. */
export function CasePage() {
  const { id } = useParams();
  const { t } = useTranslation();
  const fmt = useFormat();
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['medical', 'case', id], queryFn: () => api<MedicalCase>(`/api/v1/medical/cases/${id}`) });
  const close = useMutation({
    mutationFn: () => api(`/api/v1/medical/cases/${id}/close`, { method: 'POST' }),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ['medical'] }),
  });
  const c = q.data;
  return (
    <section>
      <p><Link to="/medical">← {t('nav.medical')}</Link></p>
      <ErrorBox error={q.error} />
      <Status loading={q.isLoading} />
      {c && (
        <>
          <div className="page-head">
            <h1>{c.playerName}</h1>
            <Badge tone={c.status === 'Open' ? 'warn' : 'ok'}>{t(`medical.caseStatus.${c.status}`)}</Badge>
            <SeverityBadge severity={c.severity} />
          </div>
          <dl className="props">
            <div><dt>{t('medical.diagnosis')}</dt><dd>{c.diagnosis}</dd></div>
            <div><dt>{t('medical.caseTypeLabel')}</dt><dd>{t(`medical.caseType.${c.caseType}`)}</dd></div>
            <div><dt>{t('medical.bodyArea')}</dt><dd>{c.bodyArea ?? '—'}</dd></div>
            <div><dt>{t('medical.mechanism')}</dt><dd>{c.mechanism ?? '—'}</dd></div>
            <div><dt>{t('medical.expectedReturn')}</dt><dd>{c.expectedReturnDate ?? '—'}</dd></div>
            <div><dt>{t('medical.opened')}</dt><dd>{fmt.dateTime(c.openedAt)}</dd></div>
            {c.closedAt && <div><dt>{t('medical.closed')}</dt><dd>{fmt.dateTime(c.closedAt)}</dd></div>}
          </dl>
          <div className="actions">
            <Link className="btn" to={`/medical/players/${c.playerId}`}>{t('medical.openPlayer')}</Link>
            {c.status === 'Open' && <button className="btn btn-danger" onClick={() => { if (window.confirm(t('medical.closeConfirm'))) close.mutate(); }}>{t('medical.closeCase')}</button>}
          </div>
          <ErrorBox error={close.error} />
          <RecordsPanel playerId={c.playerId} caseId={c.id} />
        </>
      )}
    </section>
  );
}
