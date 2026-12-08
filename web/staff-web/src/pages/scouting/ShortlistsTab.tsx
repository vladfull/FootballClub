import { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api } from '../../api/client';
import type { Candidate, Comparison, Paged, Shortlist } from '../../api/types';
import { useAuth } from '../../auth/AuthProvider';
import { ErrorBox, Status } from '../../components/common';
import { POSITIONS } from './ScoutingPage';

/** Вкладка «Шорт-листи»: список і створення (створює лише SportingDirector). */
export function ShortlistsTab() {
  const { t } = useTranslation();
  const { roles } = useAuth();
  const qc = useQueryClient();
  const canWrite = roles.includes('SportingDirector');
  const list = useQuery({ queryKey: ['shortlists'], queryFn: () => api<Shortlist[]>('/api/v1/shortlists') });
  const [f, setF] = useState({ title: '', position: 'ST', season: '2026/27' });
  const create = useMutation({
    mutationFn: () => api<Shortlist>('/api/v1/shortlists', { method: 'POST', body: f }),
    onSuccess: () => { setF({ ...f, title: '' }); void qc.invalidateQueries({ queryKey: ['shortlists'] }); },
  });
  return (
    <div>
      {canWrite && (
        <form className="inline-form card" onSubmit={(e) => { e.preventDefault(); create.mutate(); }}>
          <input required aria-label={t('scouting.shortlistTitle')} placeholder={t('scouting.shortlistTitle')} value={f.title} onChange={(e) => setF({ ...f, title: e.target.value })} />
          <select aria-label={t('scouting.position')} value={f.position} onChange={(e) => setF({ ...f, position: e.target.value })}>{POSITIONS.map((p) => <option key={p}>{p}</option>)}</select>
          <input required aria-label={t('scouting.season')} value={f.season} onChange={(e) => setF({ ...f, season: e.target.value })} />
          <button className="btn btn-primary" type="submit">{t('scouting.createShortlist')}</button>
        </form>
      )}
      <ErrorBox error={list.error ?? create.error} />
      <Status loading={list.isLoading} empty={list.data?.length === 0} hint={t('scouting.noShortlists')} />
      <ul className="notes">
        {list.data?.map((s) => <li key={s.id}><Link to={`/scouting/shortlists/${s.id}`}>{s.title}</Link><span className="muted">{s.position} · {s.season}</span></li>)}
      </ul>
    </div>
  );
}

/** Шорт-лист: склад, додавання кандидатів, порівняння 2–4 кандидатів. */
export function ShortlistPage() {
  const { id } = useParams();
  const { t, i18n } = useTranslation();
  const { roles } = useAuth();
  const qc = useQueryClient();
  const canWrite = roles.includes('SportingDirector');
  const sl = useQuery({ queryKey: ['shortlist', id], queryFn: () => api<Shortlist>(`/api/v1/shortlists/${id}`) });
  const all = useQuery({ queryKey: ['candidates', 'all'], queryFn: () => api<Paged<Candidate>>('/api/v1/candidates?pageSize=100'), enabled: canWrite });
  const [picked, setPicked] = useState<string[]>([]);
  const [add, setAdd] = useState('');
  const items = sl.data?.items ?? [];
  const put = useMutation({
    mutationFn: (next: { candidateId: string; rank: number; note: string | null }[]) => api(`/api/v1/shortlists/${id}/items`, { method: 'PUT', body: { items: next } }),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ['shortlist', id] }),
  });
  const base = items.map((i) => ({ candidateId: i.candidateId, rank: i.rank, note: i.note }));
  const cmp = useQuery({
    queryKey: ['compare', id, picked.join(',')], enabled: picked.length >= 2 && picked.length <= 4,
    queryFn: () => api<Comparison>(`/api/v1/shortlists/${id}/compare?candidateIds=${picked.join(',')}`),
  });
  const toggle = (cid: string) => setPicked((p) => (p.includes(cid) ? p.filter((x) => x !== cid) : [...p, cid]));
  return (
    <section>
      <p><Link to="/scouting">← {t('nav.scouting')}</Link></p>
      <ErrorBox error={sl.error} />
      <Status loading={sl.isLoading} />
      {sl.data && (
        <>
          <h1>{sl.data.title} <small className="muted">{sl.data.position} · {sl.data.season}</small></h1>
          {canWrite && (
            <div className="inline-form card">
              <select aria-label={t('scouting.candidate')} value={add} onChange={(e) => setAdd(e.target.value)}>
                <option value="">—</option>
                {all.data?.items.filter((c) => !items.some((i) => i.candidateId === c.id)).map((c) => <option key={c.id} value={c.id}>{c.lastName} {c.firstName}</option>)}
              </select>
              <button className="btn" disabled={!add} onClick={() => { put.mutate([...base, { candidateId: add, rank: items.length + 1, note: null }]); setAdd(''); }}>{t('scouting.addToShortlist')}</button>
            </div>
          )}
          <Status loading={false} empty={items.length === 0} hint={t('scouting.emptyShortlist')} />
          <ul className="pick">
            {items.map((i) => (
              <li key={i.candidateId}>
                <label className="check">
                  <input type="checkbox" checked={picked.includes(i.candidateId)} onChange={() => toggle(i.candidateId)} />
                  <span>{i.rank}. <Link to={`/scouting/candidates/${i.candidateId}`}>{i.name ?? i.candidateId.slice(0, 8)}</Link></span>
                </label>
                {canWrite && <button className="btn btn-small btn-danger" onClick={() => put.mutate(base.filter((b) => b.candidateId !== i.candidateId).map((b, n) => ({ ...b, rank: n + 1 })))}>{t('common.remove')}</button>}
              </li>
            ))}
          </ul>
          <p className="muted">{t('scouting.compareHint')}</p>
          <ErrorBox error={put.error ?? cmp.error} />
          {cmp.data && (
            <div className="table-wrap">
              <table className="table" data-testid="compare-table">
                <thead><tr><th>{t('scouting.criteria')}</th>{cmp.data.candidates.map((c) => <th key={c.candidateId}>{c.name}</th>)}</tr></thead>
                <tbody>
                  <tr><td>{t('scouting.reports')}</td>{cmp.data.candidates.map((c) => <td key={c.candidateId}>{c.reports}</td>)}</tr>
                  <tr><td>{t('scouting.overall')}</td>{cmp.data.candidates.map((c) => <td key={c.candidateId}>{c.avgOverall?.toFixed(1) ?? '—'}</td>)}</tr>
                  <tr><td>{t('scouting.potential')}</td>{cmp.data.candidates.map((c) => <td key={c.candidateId}>{c.avgPotential?.toFixed(1) ?? '—'}</td>)}</tr>
                  {cmp.data.criteria.map((k) => (
                    <tr key={k.key}><td>{i18n.language === 'en' ? k.nameEn : k.nameUk}</td>{cmp.data!.candidates.map((c) => <td key={c.candidateId}>{c.ratings[k.key]?.toFixed(1) ?? '—'}</td>)}</tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </>
      )}
    </section>
  );
}
