import { useRef, useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api, ApiError } from '../../api/client';
import type { Candidate, Criterion, Paged, Recommendation, ReportInput, ScoutReport } from '../../api/types';
import { ErrorBox, Field } from '../../components/common';
import { withCache } from '../../offline/cache';
import { queueChanged, syncNow } from '../../offline/OfflineSync';
import { enqueueReport, idbStore, isRetryable } from '../../offline/queue';

const RECS: Recommendation[] = ['Sign', 'Monitor', 'Reject'];
const localNow = () => new Date(Date.now() - new Date().getTimezoneOffset() * 60000).toISOString().slice(0, 16);

/** Форма «Новий звіт». Працює офлайн: довідники беруться з IndexedDB, звіт без зв'язку кладеться в чергу й синхронізується ідемпотентно за `clientGeneratedId`. */
export function ReportForm() {
  const { t, i18n } = useTranslation();
  const nav = useNavigate();
  const [params] = useSearchParams();
  const candidates = useQuery({
    queryKey: ['report-form', 'candidates'], retry: false,
    queryFn: () => withCache('candidates', () => api<Paged<Candidate>>('/api/v1/candidates?pageSize=100').then((p) => p.items)),
  });
  const criteria = useQuery({
    queryKey: ['report-form', 'criteria'], retry: false,
    queryFn: () => withCache('criteria', () => api<Criterion[]>('/api/v1/rating-criteria')),
  });
  const clientId = useRef(crypto.randomUUID());
  const [f, setF] = useState({ candidateId: params.get('candidateId') ?? '', match: '', observedAt: localNow(), overall: '7', potential: '7', rec: 'Monitor' as Recommendation, comment: '', videos: '' });
  const [ratings, setRatings] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const [saved, setSaved] = useState<'online' | 'queued' | null>(null);
  const set = (k: keyof typeof f) => (e: React.ChangeEvent<HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement>) => setF({ ...f, [k]: e.target.value });

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    setBusy(true); setError(null); setSaved(null);
    const body: ReportInput = {
      clientGeneratedId: clientId.current, candidateId: f.candidateId, matchObserved: f.match, observedAt: new Date(f.observedAt).toISOString(),
      ratings: Object.fromEntries(Object.entries(ratings).filter(([, v]) => v !== '').map(([k, v]) => [k, Number(v)])),
      overallRating: Number(f.overall), potentialRating: Number(f.potential), recommendation: f.rec, comment: f.comment || null,
      videoLinks: f.videos.split(/\s+/).filter(Boolean), createdOffline: !navigator.onLine,
    };
    const name = candidates.data?.find((c) => c.id === f.candidateId);
    const queue = async () => { await enqueueReport(idbStore, body, name ? `${name.lastName} ${name.firstName}` : undefined); queueChanged(); setSaved('queued'); void syncNow(); };
    try {
      if (!navigator.onLine) await queue();
      else {
        try { await api<ScoutReport>('/api/v1/scout-reports', { method: 'POST', body }); setSaved('online'); }
        catch (err) { if (isRetryable(err)) await queue(); else throw err; }
      }
      clientId.current = crypto.randomUUID();
      setF({ ...f, match: '', comment: '', videos: '' }); setRatings({});
    } catch (err) { setError(err); } finally { setBusy(false); }
  }

  const name = (c: Criterion) => (i18n.language === 'en' ? c.nameEn : c.nameUk);
  return (
    <section>
      <p><Link to="/scouting">← {t('nav.scouting')}</Link></p>
      <h1>{t('scouting.newReport')}</h1>
      {candidates.isError && <ErrorBox error={candidates.error} />}
      <form className="form" onSubmit={(e) => void submit(e)}>
        <Field label={t('scouting.candidate')}>
          <select required value={f.candidateId} onChange={set('candidateId')}>
            <option value="">—</option>
            {candidates.data?.map((c) => <option key={c.id} value={c.id}>{c.lastName} {c.firstName}</option>)}
          </select>
        </Field>
        <Field label={t('scouting.match')}><input required value={f.match} onChange={set('match')} /></Field>
        <Field label={t('scouting.observedAt')}><input required type="datetime-local" value={f.observedAt} onChange={set('observedAt')} /></Field>
        <Field label={t('scouting.recommendation')}>
          <select value={f.rec} onChange={set('rec')}>{RECS.map((r) => <option key={r} value={r}>{t(`scouting.rec.${r}`)}</option>)}</select>
        </Field>
        <Field label={t('scouting.overall')}><input required type="number" min={1} max={10} value={f.overall} onChange={set('overall')} /></Field>
        <Field label={t('scouting.potential')}><input required type="number" min={1} max={10} value={f.potential} onChange={set('potential')} /></Field>
        <fieldset>
          <legend>{t('scouting.criteria')}</legend>
          <div className="criteria">
            {criteria.data?.map((c) => (
              <label key={c.key} className="field">
                <span>{name(c)}</span>
                <input type="number" min={1} max={10} value={ratings[c.key] ?? ''} onChange={(e) => setRatings({ ...ratings, [c.key]: e.target.value })} />
              </label>
            ))}
          </div>
        </fieldset>
        <Field label={t('scouting.comment')}><textarea rows={3} value={f.comment} onChange={set('comment')} /></Field>
        <Field label={t('scouting.videos')} hint={t('scouting.videosHint')}><textarea rows={2} value={f.videos} onChange={set('videos')} /></Field>
        <div className="actions"><button className="btn btn-primary" type="submit" disabled={busy}>{t('scouting.saveReport')}</button></div>
      </form>
      {saved === 'online' && <p role="status" className="alert alert-warn" data-testid="report-saved">{t('scouting.savedOnline')} <button className="btn btn-small" onClick={() => nav(`/scouting/candidates/${f.candidateId}`)}>{t('scouting.openCandidate')}</button></p>}
      {saved === 'queued' && <p role="status" className="alert alert-warn" data-testid="report-queued">{t('scouting.savedOffline')}</p>}
      {error instanceof ApiError || error instanceof TypeError ? <ErrorBox error={error} /> : null}
    </section>
  );
}
