import { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api, upload } from '../../api/client';
import { useTeams } from '../../api/hooks';
import type { Download, Transfer, TransferDetail, TransferStatus } from '../../api/types';
import { useAuth } from '../../auth/AuthProvider';
import { Badge, ErrorBox, Field, Status, useFormat } from '../../components/common';
import { TRANSFER_WRITERS } from './ContractsPage';

const STAGES: TransferStatus[] = ['Negotiation', 'TermsAgreed', 'Signed', 'SubmittedForRegistration', 'Registered'];
const DOC_READERS = ['SportingDirector', 'Legal', 'Finance'];

/** Картка трансферу: степпер етапів, чого бракує для наступного, документи, просування й скасування. */
export function TransferPage() {
  const { id } = useParams();
  const { t } = useTranslation();
  const { roles } = useAuth();
  const fmt = useFormat();
  const qc = useQueryClient();
  const teams = useTeams();
  const canWrite = roles.some((r) => TRANSFER_WRITERS.includes(r));
  const q = useQuery({ queryKey: ['transfer', id], queryFn: () => api<TransferDetail>(`/api/v1/transfers/${id}`) });
  const refresh = () => { void qc.invalidateQueries({ queryKey: ['transfer', id] }); void qc.invalidateQueries({ queryKey: ['transfers'] }); };
  const [teamId, setTeamId] = useState('');
  const [firstNameEn, setFirstNameEn] = useState('');
  const [lastNameEn, setLastNameEn] = useState('');
  const advance = useMutation({
    mutationFn: () => api<Transfer>(`/api/v1/transfers/${id}/advance`, { method: 'POST', body: { teamId: teamId || null, firstNameEn: firstNameEn || null, lastNameEn: lastNameEn || null } }),
    onSuccess: refresh,
  });
  const cancel = useMutation({ mutationFn: () => api<Transfer>(`/api/v1/transfers/${id}/cancel`, { method: 'POST', body: { reason: null } }), onSuccess: refresh });
  const [docType, setDocType] = useState('');
  const [file, setFile] = useState<File | null>(null);
  const up = useMutation({
    mutationFn: () => upload(`/api/v1/transfers/${id}/documents`, file!, { docType }),
    onSuccess: () => { setFile(null); refresh(); },
  });
  const tr = q.data?.transfer;
  const terminal = tr?.status === 'Registered' || tr?.status === 'Cancelled';
  const stageIdx = tr ? STAGES.indexOf(tr.status) : -1;
  const types = [...new Set(q.data?.requirements.map((r) => r.docType))];
  const needsTeam = !!tr && tr.direction === 'In' && !tr.playerId && tr.nextStage === 'Registered';
  return (
    <section>
      <p><Link to="/contracts">← {t('nav.contracts')}</Link></p>
      <ErrorBox error={q.error} />
      <Status loading={q.isLoading} />
      {tr && q.data && (
        <>
          <div className="page-head">
            <h1>{tr.subjectName ?? '—'}</h1>
            <Badge tone={tr.status === 'Registered' ? 'ok' : tr.status === 'Cancelled' ? 'bad' : 'warn'}>{t(`transfers.statuses.${tr.status}`)}</Badge>
          </div>
          <p className="muted">{t(`transfers.dir.${tr.direction}`)} · {t(`transfers.kinds.${tr.kind}`)} · {tr.counterpartyClub}{tr.fee !== null && ` · ${tr.fee.toLocaleString()}`}</p>
          <ol className="stepper" aria-label={t('transfers.stages')} data-testid="stepper">
            {STAGES.map((s, i) => (
              <li key={s} className={tr.status === 'Cancelled' ? 'step' : i < stageIdx ? 'step done' : i === stageIdx ? 'step current' : 'step'} aria-current={i === stageIdx ? 'step' : undefined}>{t(`transfers.statuses.${s}`)}</li>
            ))}
          </ol>
          {tr.nextStage && (
            <div className="card">
              <h3>{t('transfers.nextStage', { stage: t(`transfers.statuses.${tr.nextStage}`) })}</h3>
              {tr.missingForNext.length > 0
                ? <div role="alert" className="alert alert-warn" data-testid="missing-docs">{t('transfers.missingDocs')}: {tr.missingForNext.map((d) => t(`transfers.docTypes.${d}`, { defaultValue: d })).join(', ')}</div>
                : <p className="muted">{t('transfers.readyToAdvance')}</p>}
              {canWrite && (
                <>
                  {needsTeam && tr.missingForNext.length === 0 && (
                    <div className="form">
                      <Field label={t('player.team')}><select value={teamId} onChange={(e) => setTeamId(e.target.value)}><option value="">—</option>{teams.data?.map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}</select></Field>
                      <Field label={t('player.firstNameEn')}><input value={firstNameEn} onChange={(e) => setFirstNameEn(e.target.value)} /></Field>
                      <Field label={t('player.lastNameEn')}><input value={lastNameEn} onChange={(e) => setLastNameEn(e.target.value)} /></Field>
                    </div>
                  )}
                  <div className="actions">
                    <button className="btn btn-primary" onClick={() => advance.mutate()} disabled={advance.isPending}>{t('transfers.advance')}</button>
                    <button className="btn btn-danger" onClick={() => cancel.mutate()} disabled={cancel.isPending}>{t('transfers.cancel')}</button>
                  </div>
                </>
              )}
              <ErrorBox error={advance.error} />
              <ErrorBox error={cancel.error} />
            </div>
          )}
          {tr.status === 'Registered' && tr.playerId && <p><Link className="btn" to={`/team/${tr.playerId}`}>{t('scouting.openPlayer')}</Link></p>}
          {roles.some((r) => DOC_READERS.includes(r)) && (
            <>
              <h2>{t('contracts.documents')}</h2>
              {canWrite && !terminal && (
                <form className="inline-form card" onSubmit={(e) => { e.preventDefault(); if (file && docType) up.mutate(); }}>
                  <select required aria-label={t('transfers.docType')} value={docType} onChange={(e) => setDocType(e.target.value)}>
                    <option value="">{t('transfers.docType')}</option>
                    {types.map((d) => <option key={d} value={d}>{t(`transfers.docTypes.${d}`, { defaultValue: d })}</option>)}
                  </select>
                  <input type="file" aria-label={t('contracts.file')} onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
                  <button className="btn btn-primary" type="submit" disabled={!file || !docType || up.isPending}>{t('transfers.upload')}</button>
                </form>
              )}
              <ErrorBox error={up.error} />
              <Status loading={false} empty={q.data.documents.length === 0} hint={t('contracts.noDocuments')} />
              <ul className="notes">
                {q.data.documents.map((d) => (
                  <li key={d.id}>
                    <span><strong>{t(`transfers.docTypes.${d.docType}`, { defaultValue: d.docType })}</strong> · {d.fileName} · {fmt.dateTime(d.uploadedAt)}</span>
                    <button className="btn btn-small" onClick={() => void api<Download>(`/api/v1/transfers/${tr.id}/documents/${d.id}/download`).then((x) => window.open(x.url, '_blank', 'noopener'))}>{t('contracts.download')}</button>
                  </li>
                ))}
              </ul>
            </>
          )}
        </>
      )}
    </section>
  );
}
