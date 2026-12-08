import { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api } from '../../api/client';
import type { Paged, Participation, Player, TrainingSession } from '../../api/types';
import { useAuth } from '../../auth/AuthProvider';
import { Badge, ClearanceBadge, ErrorBox, Field, Status, useFormat } from '../../components/common';

const PARTS: Participation[] = ['Full', 'Modified', 'Individual', 'Absent'];

/** Сторінка тренування: вправи, учасники, попередження про допуск, скасування й копіювання. */
export function SessionPage() {
  const { id = '' } = useParams();
  const { t } = useTranslation();
  const { dateTime } = useFormat();
  const { roles } = useAuth();
  const qc = useQueryClient();
  const canWrite = roles.some((r) => ['Coach', 'SportsScience'].includes(r));
  const q = useQuery({ queryKey: ['session', id], queryFn: () => api<TrainingSession>(`/api/v1/sessions/${id}`) });
  const s = q.data;
  const editable = canWrite && s?.status === 'Planned' && new Date(s.startsAt) > new Date();
  const players = useQuery({
    queryKey: ['players', 'team', s?.teamId],
    queryFn: () => api<Paged<Player>>(`/api/v1/players?status=Active&pageSize=100&teamId=${s!.teamId}`),
    enabled: !!s && canWrite,
  });
  const refresh = () => { void qc.invalidateQueries({ queryKey: ['session', id] }); void qc.invalidateQueries({ queryKey: ['sessions'] }); };
  const [ex, setEx] = useState({ name: '', durationMin: 15, intensity: 5 });
  const addEx = useMutation({ mutationFn: () => api(`/api/v1/sessions/${id}/exercises`, { method: 'POST', body: ex }), onSuccess: () => { setEx({ ...ex, name: '' }); refresh(); } });
  const delEx = useMutation({ mutationFn: (eid: string) => api(`/api/v1/sessions/${id}/exercises/${eid}`, { method: 'DELETE' }), onSuccess: refresh });
  const parts = new Map(s?.participants?.map((p) => [p.playerId, p.participation]) ?? []);
  const setParts = useMutation({
    mutationFn: (next: Map<string, Participation>) =>
      api(`/api/v1/sessions/${id}/participants`, { method: 'PUT', body: { participants: [...next].map(([playerId, participation]) => ({ playerId, participation })) } }),
    onSuccess: refresh,
  });
  const change = (pid: string, v: Participation | '') => { const n = new Map(parts); if (v === '') n.delete(pid); else n.set(pid, v); setParts.mutate(n); };
  const [reason, setReason] = useState('');
  const cancel = useMutation({ mutationFn: () => api(`/api/v1/sessions/${id}/cancel`, { method: 'POST', body: { reason } }), onSuccess: refresh });
  const complete = useMutation({ mutationFn: () => api(`/api/v1/sessions/${id}/complete`, { method: 'POST' }), onSuccess: refresh });
  const [copyAt, setCopyAt] = useState('');
  const copy = useMutation({ mutationFn: () => api<TrainingSession>(`/api/v1/sessions/${id}/copy`, { method: 'POST', body: { startsAt: new Date(copyAt).toISOString() } }), onSuccess: () => { setCopyAt(''); void qc.invalidateQueries({ queryKey: ['sessions'] }); } });
  const started = !!s && new Date(s.startsAt) <= new Date();
  return (
    <section>
      <p><Link to="/training">← {t('nav.training')}</Link></p>
      <ErrorBox error={q.error ?? addEx.error ?? delEx.error ?? setParts.error ?? cancel.error ?? complete.error ?? copy.error} />
      <Status loading={q.isLoading} />
      {s && (
        <>
          <div className="page-head">
            <h1>{s.type} · {dateTime(s.startsAt)}</h1>
            <Badge tone={s.status === 'Done' ? 'ok' : s.status === 'Cancelled' ? 'bad' : 'neutral'}>{t(`training.status.${s.status}`)}</Badge>
          </div>
          <p>{s.durationMin} {t('training.min')} · {t('training.plannedLoad')}: <strong>{s.plannedLoad}</strong></p>
          {s.cancelReason && <p className="muted">{t('training.cancelReason')}: {s.cancelReason}</p>}
          {s.warnings && s.warnings.length > 0 && (
            <div role="alert" className="alert-warn" data-testid="clearance-warnings">
              <strong>{t('training.warningsTitle')}</strong>
              <ul>
                {s.warnings.map((w) => (
                  <li key={w.playerId}>{w.playerName} <ClearanceBadge status={w.status} />{w.restrictions ? ` — ${w.restrictions}` : ''}{w.expectedReturnDate ? ` (${t('training.returnDate')}: ${w.expectedReturnDate})` : ''}</li>
                ))}
              </ul>
            </div>
          )}
          <h2>{t('training.exercises')}</h2>
          <Status loading={false} empty={(s.exercises?.length ?? 0) === 0} hint={t('training.noExercises')} />
          <ul className="pick">
            {s.exercises?.map((e) => (
              <li key={e.id}>
                <span>{e.order}. {e.name} — {e.durationMin} {t('training.min')} × {e.intensity} = {e.plannedLoad}</span>
                {editable && <button className="btn btn-small" onClick={() => delEx.mutate(e.id)}>{t('squad.remove')}</button>}
              </li>
            ))}
          </ul>
          {editable && (
            <form className="form" onSubmit={(e) => { e.preventDefault(); addEx.mutate(); }}>
              <Field label={t('training.exerciseName')}><input value={ex.name} required maxLength={200} onChange={(e) => setEx({ ...ex, name: e.target.value })} /></Field>
              <Field label={t('training.duration')}><input type="number" min={1} max={300} value={ex.durationMin} onChange={(e) => setEx({ ...ex, durationMin: Number(e.target.value) })} /></Field>
              <Field label={t('training.intensity')}><input type="number" min={1} max={10} value={ex.intensity} onChange={(e) => setEx({ ...ex, intensity: Number(e.target.value) })} /></Field>
              <div className="actions"><button className="btn btn-primary" disabled={addEx.isPending}>{t('training.addExercise')}</button></div>
            </form>
          )}
          <h2>{t('training.participants')}</h2>
          {canWrite && s.status !== 'Cancelled' && s.status !== 'Done'
            ? (
              <ul className="pick">
                {players.data?.items.map((p) => (
                  <li key={p.id}>
                    <span>{p.lastName} {p.firstName}</span>
                    <select aria-label={`${p.lastName} ${p.firstName}`} value={parts.get(p.id) ?? ''} onChange={(e) => change(p.id, e.target.value as Participation | '')}>
                      <option value="">—</option>
                      {PARTS.map((x) => <option key={x} value={x}>{t(`training.part_${x}`)}</option>)}
                    </select>
                  </li>
                ))}
              </ul>
            )
            : (
              <ul className="pick">
                {s.participants?.map((p) => <li key={p.playerId}><span>{p.playerName}</span><small>{t(`training.part_${p.participation}`)}</small></li>)}
              </ul>
            )}
          {canWrite && (
            <>
              <h2>{t('training.actions')}</h2>
              <div className="actions">
                {s.status === 'Planned' && !started && (
                  <>
                    <input aria-label={t('training.cancelReason')} placeholder={t('training.cancelReason')} value={reason} onChange={(e) => setReason(e.target.value)} />
                    <button className="btn" disabled={!reason.trim() || cancel.isPending} onClick={() => cancel.mutate()}>{t('training.cancel')}</button>
                  </>
                )}
                {s.status === 'Planned' && started && <button className="btn btn-primary" disabled={complete.isPending} onClick={() => complete.mutate()}>{t('training.complete')}</button>}
              </div>
              <div className="actions">
                <Field label={t('training.copyAt')}><input type="datetime-local" value={copyAt} onChange={(e) => setCopyAt(e.target.value)} /></Field>
                <button className="btn" disabled={!copyAt || copy.isPending} onClick={() => copy.mutate()}>{t('training.copySession')}</button>
              </div>
              {copy.isSuccess && <p role="status">{t('training.copied')}</p>}
            </>
          )}
        </>
      )}
    </section>
  );
}
