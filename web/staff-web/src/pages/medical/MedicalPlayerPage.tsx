import { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { ApiError, api } from '../../api/client';
import type { Approver, CaseType, Checkup, Clearance, ClearanceState, MedicalCard, MedicalCase, Paged, Player, Severity } from '../../api/types';
import { Badge, ClearanceBadge, ErrorBox, Field, Status, useFormat } from '../../components/common';
import { RecordsPanel } from './RecordsPanel';
import { SeverityBadge } from './MedicalPage';
import { TRANSITIONS } from './transitions';

/** Помилка зміни допуску: загальний текст за `code` і, для `medical.invalid_transition`, пояснення за `reason`. */
export function TransitionError({ error }: { error: unknown }) {
  const { t, i18n } = useTranslation();
  if (!error) return null;
  const reason = error instanceof ApiError ? (error.extensions.reason as string | undefined) : undefined;
  if (reason && i18n.exists(`errors.medical.reason.${reason}`)) return <p role="alert" className="alert alert-error">{t(`errors.medical.reason.${reason}`)}</p>;
  return <ErrorBox error={error} />;
}

/** Медичний профіль гравця для ролі Medical: допуск, випадки, картка, огляди, записи. Кожне читання потрапляє в журнал доступу. */
export function MedicalPlayerPage() {
  const { id = '' } = useParams();
  const { t } = useTranslation();
  const player = useQuery({ queryKey: ['player', id], queryFn: () => api<Player>(`/api/v1/players/${id}`) });
  return (
    <section>
      <p><Link to="/medical">← {t('nav.medical')}</Link></p>
      <ErrorBox error={player.error} />
      <Status loading={player.isLoading} />
      {player.data && (
        <>
          <h1>{player.data.lastName} {player.data.firstName}</h1>
          <ClearancePanel player={player.data} />
          <CasesPanel playerId={id} />
          <CardPanel playerId={id} />
          <CheckupsPanel playerId={id} />
          <RecordsPanel playerId={id} />
        </>
      )}
    </section>
  );
}

/** Поточний допуск і форма переходу: лише дозволені цілі, поля залежно від цілі (restrictions, approvedBy, дата повернення). */
function ClearancePanel({ player }: { player: Player }) {
  const { t } = useTranslation();
  const qc = useQueryClient();
  const cur = useQuery({
    queryKey: ['clearance', player.teamId],
    queryFn: () => api<Clearance[]>(`/api/v1/clearance?teamId=${player.teamId}`),
    select: (rows) => rows.find((r) => r.playerId === player.id),
  });
  const cases = useQuery({ queryKey: ['medical', 'cases', 'player', player.id], queryFn: () => api<Paged<MedicalCase>>(`/api/v1/medical/cases?playerId=${player.id}&status=Open`) });
  const approvers = useQuery({ queryKey: ['medical', 'approvers'], queryFn: () => api<Approver[]>('/api/v1/medical/approvers') });
  const status: ClearanceState = cur.data?.status ?? 'Cleared';
  const [to, setTo] = useState<ClearanceState | ''>('');
  const [f, setF] = useState({ reasonPublic: '', restrictions: '', expectedReturnDate: '', approvedBy: '', caseId: '' });
  const target = to || TRANSITIONS[status][0];
  const change = useMutation({
    mutationFn: () => api(`/api/v1/medical/players/${player.id}/clearance`, {
      method: 'PUT',
      body: {
        status: target,
        reasonPublic: f.reasonPublic || undefined,
        restrictions: f.restrictions || undefined,
        expectedReturnDate: f.expectedReturnDate || undefined,
        approvedBy: f.approvedBy || undefined,
        caseId: f.caseId || undefined,
        version: cur.data?.version,
      },
    }),
    onSuccess: () => { setTo(''); void qc.invalidateQueries(); },
  });
  return (
    <div className="card">
      <h2>{t('clearance.title')}</h2>
      <p><ClearanceBadge status={status} /> {cur.data?.reasonPublic && <span>— {cur.data.reasonPublic}</span>}
        {cur.data?.expectedReturnDate && <small className="muted"> · {t('medical.expectedReturn')}: {cur.data.expectedReturnDate}</small>}</p>
      {cur.data?.restrictions && <p>{t('clearance.restrictions')}: {cur.data.restrictions}</p>}
      <form className="form" onSubmit={(e) => { e.preventDefault(); change.mutate(); }}>
        <Field label={t('clearance.newStatus')}>
          <select value={target} onChange={(e) => setTo(e.target.value as ClearanceState)}>
            {TRANSITIONS[status].map((s) => <option key={s} value={s}>{t(`clearance.status.${s}`)}</option>)}
          </select>
        </Field>
        {target !== 'Cleared' && (
          <Field label={t('clearance.reason')} hint={t('clearance.reasonHint')}>
            <input required={status === 'Cleared'} value={f.reasonPublic} onChange={(e) => setF({ ...f, reasonPublic: e.target.value })} />
          </Field>
        )}
        {target === 'LimitedClearance' && (
          <Field label={t('clearance.restrictions')}><input required value={f.restrictions} onChange={(e) => setF({ ...f, restrictions: e.target.value })} /></Field>
        )}
        {target !== 'Cleared' && (
          <Field label={t('medical.expectedReturn')}><input type="date" value={f.expectedReturnDate} onChange={(e) => setF({ ...f, expectedReturnDate: e.target.value })} /></Field>
        )}
        {status === 'IndividualTraining' && target === 'LimitedClearance' && (
          <Field label={t('clearance.approvedBy')}>
            <select required value={f.approvedBy} onChange={(e) => setF({ ...f, approvedBy: e.target.value })}>
              <option value="">—</option>
              {approvers.data?.map((a) => <option key={a.userId} value={a.userId}>{a.fullName} ({a.position})</option>)}
            </select>
          </Field>
        )}
        {status === 'Cleared' && target === 'NotCleared' && (
          <Field label={t('clearance.case')}>
            <select value={f.caseId} onChange={(e) => setF({ ...f, caseId: e.target.value })}>
              <option value="">{t('clearance.latestCase')}</option>
              {cases.data?.items.map((c) => <option key={c.id} value={c.id}>{c.bodyArea ?? c.diagnosis.slice(0, 20)} ({t(`medical.severity.${c.severity}`)})</option>)}
            </select>
          </Field>
        )}
        <div className="actions"><button className="btn btn-primary" type="submit" disabled={change.isPending}>{t('clearance.apply')}</button></div>
        <TransitionError error={change.error} />
      </form>
    </div>
  );
}

function CasesPanel({ playerId }: { playerId: string }) {
  const { t } = useTranslation();
  const fmt = useFormat();
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['medical', 'cases', 'player', playerId, 'all'], queryFn: () => api<Paged<MedicalCase>>(`/api/v1/medical/cases?playerId=${playerId}&pageSize=50`) });
  const [open, setOpen] = useState(false);
  const [f, setF] = useState({ caseType: 'Injury' as CaseType, severity: 'Moderate' as Severity, bodyArea: '', diagnosis: '', mechanism: '', expectedReturnDate: '' });
  const create = useMutation({
    mutationFn: () => api('/api/v1/medical/cases', { method: 'POST', body: { playerId, ...f, expectedReturnDate: f.expectedReturnDate || undefined } }),
    onSuccess: () => { setOpen(false); setF({ ...f, diagnosis: '', mechanism: '', bodyArea: '' }); void qc.invalidateQueries({ queryKey: ['medical'] }); },
  });
  return (
    <div>
      <div className="page-head"><h2>{t('medical.cases')}</h2><button className="btn" onClick={() => setOpen((v) => !v)}>{t('medical.newCase')}</button></div>
      {open && (
        <form className="form card" onSubmit={(e) => { e.preventDefault(); create.mutate(); }}>
          <Field label={t('medical.caseTypeLabel')}>
            <select value={f.caseType} onChange={(e) => setF({ ...f, caseType: e.target.value as CaseType })}>
              {(['Injury', 'Illness', 'Other'] as CaseType[]).map((x) => <option key={x} value={x}>{t(`medical.caseType.${x}`)}</option>)}
            </select>
          </Field>
          <Field label={t('medical.severityLabel')}>
            <select value={f.severity} onChange={(e) => setF({ ...f, severity: e.target.value as Severity })}>
              {(['Mild', 'Moderate', 'Severe'] as Severity[]).map((x) => <option key={x} value={x}>{t(`medical.severity.${x}`)}</option>)}
            </select>
          </Field>
          <Field label={t('medical.bodyArea')}><input value={f.bodyArea} onChange={(e) => setF({ ...f, bodyArea: e.target.value })} /></Field>
          <Field label={t('medical.diagnosis')}><input required value={f.diagnosis} onChange={(e) => setF({ ...f, diagnosis: e.target.value })} /></Field>
          <Field label={t('medical.mechanism')}><input value={f.mechanism} onChange={(e) => setF({ ...f, mechanism: e.target.value })} /></Field>
          <Field label={t('medical.expectedReturn')}><input type="date" value={f.expectedReturnDate} onChange={(e) => setF({ ...f, expectedReturnDate: e.target.value })} /></Field>
          <div className="actions"><button className="btn btn-primary" type="submit" disabled={create.isPending}>{t('common.save')}</button></div>
          <ErrorBox error={create.error} />
        </form>
      )}
      <ErrorBox error={q.error} />
      <Status loading={q.isLoading} empty={q.data?.items.length === 0} hint={t('medical.noCases')} />
      <ul className="notes">
        {q.data?.items.map((c) => (
          <li key={c.id}>
            <span><Link to={`/medical/cases/${c.id}`}>{c.bodyArea ?? t(`medical.caseType.${c.caseType}`)}</Link> <SeverityBadge severity={c.severity} /> <small className="muted">{fmt.date(c.openedAt)}</small></span>
            <Badge tone={c.status === 'Open' ? 'warn' : 'ok'}>{t(`medical.caseStatus.${c.status}`)}</Badge>
          </li>
        ))}
      </ul>
    </div>
  );
}

function CardPanel({ playerId }: { playerId: string }) {
  const { t } = useTranslation();
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['medical', 'card', playerId], queryFn: () => api<MedicalCard>(`/api/v1/medical/players/${playerId}/card`) });
  const [f, setF] = useState<{ bloodType: string; allergies: string; chronicConditions: string } | null>(null);
  const form = f ?? { bloodType: q.data?.bloodType ?? '', allergies: q.data?.allergies ?? '', chronicConditions: q.data?.chronicConditions ?? '' };
  const save = useMutation({
    mutationFn: () => api(`/api/v1/medical/players/${playerId}/card`, { method: 'PUT', body: form }),
    onSuccess: () => { setF(null); void qc.invalidateQueries({ queryKey: ['medical', 'card', playerId] }); },
  });
  return (
    <div>
      <h2>{t('medical.card')}</h2>
      <ErrorBox error={q.error} />
      {q.data && (
        <form className="form card" onSubmit={(e) => { e.preventDefault(); save.mutate(); }}>
          <Field label={t('medical.bloodType')}><input value={form.bloodType} onChange={(e) => setF({ ...form, bloodType: e.target.value })} /></Field>
          <Field label={t('medical.allergies')}><input value={form.allergies} onChange={(e) => setF({ ...form, allergies: e.target.value })} /></Field>
          <Field label={t('medical.chronic')}><input value={form.chronicConditions} onChange={(e) => setF({ ...form, chronicConditions: e.target.value })} /></Field>
          <div className="actions"><button className="btn" type="submit" disabled={save.isPending}>{t('common.save')}</button></div>
          <ErrorBox error={save.error} />
        </form>
      )}
    </div>
  );
}

function CheckupsPanel({ playerId }: { playerId: string }) {
  const { t } = useTranslation();
  const fmt = useFormat();
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['medical', 'checkups', 'player', playerId], queryFn: () => api<Checkup[]>(`/api/v1/medical/checkups?playerId=${playerId}`) });
  const [due, setDue] = useState('');
  const [kind, setKind] = useState('FollowUp');
  const add = useMutation({
    mutationFn: () => api('/api/v1/medical/checkups', { method: 'POST', body: { playerId, dueAt: new Date(due).toISOString(), kind } }),
    onSuccess: () => { setDue(''); void qc.invalidateQueries({ queryKey: ['medical', 'checkups'] }); },
  });
  return (
    <div>
      <h2>{t('medical.checkups')}</h2>
      <form className="inline-form" onSubmit={(e) => { e.preventDefault(); add.mutate(); }}>
        <input required type="datetime-local" aria-label={t('medical.dueAt')} value={due} onChange={(e) => setDue(e.target.value)} />
        <input required aria-label={t('medical.kind')} value={kind} onChange={(e) => setKind(e.target.value)} />
        <button className="btn btn-small" type="submit" disabled={add.isPending}>{t('medical.schedule')}</button>
      </form>
      <ErrorBox error={q.error ?? add.error} />
      <ul className="notes">
        {q.data?.map((c) => <li key={c.id}><span>{c.kind} · {fmt.dateTime(c.dueAt)}</span>{c.doneAt ? <Badge tone="ok">{t('medical.done')}</Badge> : <Badge tone="neutral">{t('medical.planned')}</Badge>}</li>)}
      </ul>
    </div>
  );
}
