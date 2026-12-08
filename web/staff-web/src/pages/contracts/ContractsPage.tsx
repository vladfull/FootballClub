import { useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api, qs } from '../../api/client';
import type { Candidate, Contract, ContractsSummary, Paged, Player, Transfer, TransferWindow } from '../../api/types';
import { useAuth } from '../../auth/AuthProvider';
import { Badge, ErrorBox, Field, Pager, Status, useFormat } from '../../components/common';

/** Ролі з правом запису контрактів / трансферів. */
export const CONTRACT_WRITERS = ['Legal'];
export const TRANSFER_WRITERS = ['SportingDirector', 'Legal'];
const TRANSFER_READERS = ['SportingDirector', 'Legal', 'Finance', 'Executive'];

type Tab = 'contracts' | 'expiring' | 'transfers' | 'windows';

/** Тон бейджа статусу контракту. */
export const contractTone = (s: Contract['status']) => (s === 'Active' ? 'ok' : s === 'Draft' ? 'neutral' : s === 'Expired' ? 'warn' : 'bad');

/** Розділ «Контракти й трансфери». Executive бачить лише агрегати без сум. */
export function ContractsPage() {
  const { t } = useTranslation();
  const { roles } = useAuth();
  const [tab, setTab] = useState<Tab>('contracts');
  const exec = roles.includes('Executive') && !roles.some((r) => ['SportingDirector', 'Legal', 'HR', 'Finance'].includes(r));
  const tabs: Tab[] = exec ? ['contracts', 'transfers'] : roles.some((r) => TRANSFER_READERS.includes(r)) ? ['contracts', 'expiring', 'transfers', 'windows'] : ['contracts', 'expiring'];
  return (
    <section>
      <h1>{t('nav.contracts')}</h1>
      <div role="tablist" className="tabs">
        {tabs.map((k) => (
          <button key={k} role="tab" aria-selected={tab === k} className={tab === k ? 'tab active' : 'tab'} onClick={() => setTab(k)}>{t(`contracts.tabs.${k}`)}</button>
        ))}
      </div>
      {tab === 'contracts' && (exec ? <SummaryPanel /> : <ContractsTab />)}
      {tab === 'expiring' && <ExpiringTab />}
      {tab === 'transfers' && <TransfersTab />}
      {tab === 'windows' && <WindowsTab />}
    </section>
  );
}

function SummaryPanel() {
  const { t } = useTranslation();
  const s = useQuery({ queryKey: ['contracts-summary'], queryFn: () => api<ContractsSummary>('/api/v1/contracts/summary') });
  return (
    <div>
      <ErrorBox error={s.error} />
      <Status loading={s.isLoading} />
      {s.data && (
        <dl className="props">
          <div><dt>{t('contracts.summary.active')}</dt><dd>{s.data.active}</dd></div>
          <div><dt>{t('contracts.summary.draft')}</dt><dd>{s.data.draft}</dd></div>
          <div><dt>{t('contracts.summary.expiring')}</dt><dd>{s.data.expiringIn180Days}</dd></div>
          {Object.entries(s.data.payrollByCurrency).map(([cur, v]) => <div key={cur}><dt>{t('contracts.summary.payroll')} ({cur})</dt><dd>{v.toLocaleString()}</dd></div>)}
        </dl>
      )}
    </div>
  );
}

function ContractRows({ items }: { items: Contract[] }) {
  const { t } = useTranslation();
  const fmt = useFormat();
  return (
    <table className="table">
      <thead><tr><th>{t('contracts.party')}</th><th>{t('contracts.type')}</th><th>{t('contracts.period')}</th><th>{t('contracts.salary')}</th><th>{t('contracts.status')}</th><th>{t('contracts.daysLeft')}</th></tr></thead>
      <tbody>
        {items.map((c) => (
          <tr key={c.id}>
            <td><Link to={`/contracts/${c.id}`}>{c.partyName ?? t(`contracts.partyType.${c.partyType}`)}</Link></td>
            <td>{t(`contracts.types.${c.contractType}`)}</td>
            <td>{fmt.date(c.startDate)} — {fmt.date(c.endDate)}</td>
            <td>{c.salary === null ? '—' : `${c.salary.toLocaleString()} ${c.currency}`}</td>
            <td><Badge tone={contractTone(c.status)}>{t(`contracts.statuses.${c.status}`)}</Badge></td>
            <td>{c.status === 'Active' ? c.daysLeft : '—'}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

function ContractsTab() {
  const { t } = useTranslation();
  const { roles } = useAuth();
  const [status, setStatus] = useState('');
  const [page, setPage] = useState(1);
  const [adding, setAdding] = useState(false);
  const list = useQuery({ queryKey: ['contracts', status, page], queryFn: () => api<Paged<Contract>>(`/api/v1/contracts${qs({ status, page, pageSize: 20 })}`) });
  return (
    <div>
      <div className="filters">
        <Field label={t('contracts.status')}>
          <select value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }}>
            <option value="">{t('common.all')}</option>
            {['Draft', 'Active', 'Expired', 'Terminated'].map((s) => <option key={s} value={s}>{t(`contracts.statuses.${s}`)}</option>)}
          </select>
        </Field>
        {roles.some((r) => CONTRACT_WRITERS.includes(r)) && <button className="btn btn-primary" onClick={() => setAdding((v) => !v)}>{t('contracts.add')}</button>}
      </div>
      {adding && <ContractForm onDone={() => setAdding(false)} />}
      <ErrorBox error={list.error} />
      <Status loading={list.isLoading} empty={list.data?.items.length === 0} hint={t('contracts.none')} />
      {list.data && list.data.items.length > 0 && <ContractRows items={list.data.items} />}
      {list.data && <Pager page={page} pageSize={20} total={list.data.total} onPage={setPage} />}
    </div>
  );
}

function ExpiringTab() {
  const { t } = useTranslation();
  const [days, setDays] = useState(180);
  const list = useQuery({ queryKey: ['contracts-expiring', days], queryFn: () => api<Contract[]>(`/api/v1/contracts/expiring?withinDays=${days}`) });
  return (
    <div>
      <div className="filters">
        <Field label={t('contracts.withinDays')}>
          <select value={days} onChange={(e) => setDays(Number(e.target.value))}>{[30, 90, 180, 365].map((d) => <option key={d} value={d}>{d}</option>)}</select>
        </Field>
      </div>
      <ErrorBox error={list.error} />
      <Status loading={list.isLoading} empty={list.data?.length === 0} hint={t('contracts.noneExpiring')} />
      {list.data && list.data.length > 0 && <ContractRows items={list.data} />}
    </div>
  );
}

function ContractForm({ onDone }: { onDone: () => void }) {
  const { t } = useTranslation();
  const qc = useQueryClient();
  const nav = useNavigate();
  const players = useQuery({ queryKey: ['players', 'all'], queryFn: () => api<Paged<Player>>('/api/v1/players?pageSize=100') });
  const [f, setF] = useState({ partyType: 'Player', partyId: '', contractType: 'Professional', startDate: '', endDate: '', salary: '', currency: 'EUR', bonusTerms: '' });
  const set = (k: keyof typeof f) => (e: React.ChangeEvent<HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement>) => setF({ ...f, [k]: e.target.value });
  const create = useMutation({
    mutationFn: () => api<Contract>('/api/v1/contracts', { method: 'POST', body: { ...f, salary: Number(f.salary), bonusTerms: f.bonusTerms || null } }),
    onSuccess: (c) => { void qc.invalidateQueries({ queryKey: ['contracts'] }); onDone(); nav(`/contracts/${c.id}`); },
  });
  return (
    <form className="form card" onSubmit={(e) => { e.preventDefault(); create.mutate(); }}>
      <Field label={t('contracts.partyTypeLabel')}>
        <select value={f.partyType} onChange={(e) => setF({ ...f, partyType: e.target.value, partyId: '', contractType: e.target.value === 'Staff' ? 'Staff' : 'Professional' })}>
          {['Player', 'Staff'].map((p) => <option key={p} value={p}>{t(`contracts.partyType.${p}`)}</option>)}
        </select>
      </Field>
      <Field label={t('contracts.party')}>
        {f.partyType === 'Player'
          ? <select required value={f.partyId} onChange={set('partyId')}><option value="">—</option>{players.data?.items.map((p) => <option key={p.id} value={p.id}>{p.lastName} {p.firstName}</option>)}</select>
          : <input required value={f.partyId} onChange={set('partyId')} placeholder="GUID" />}
      </Field>
      <Field label={t('contracts.type')}>
        <select value={f.contractType} onChange={set('contractType')}>{['Professional', 'Youth', 'Loan', 'Staff'].map((x) => <option key={x} value={x}>{t(`contracts.types.${x}`)}</option>)}</select>
      </Field>
      <Field label={t('contracts.start')}><input required type="date" value={f.startDate} onChange={set('startDate')} /></Field>
      <Field label={t('contracts.end')}><input required type="date" value={f.endDate} onChange={set('endDate')} /></Field>
      <Field label={t('contracts.salary')}><input required type="number" min={0} step="0.01" value={f.salary} onChange={set('salary')} /></Field>
      <Field label={t('contracts.currency')}><input required maxLength={3} value={f.currency} onChange={set('currency')} /></Field>
      <Field label={t('contracts.bonus')}><textarea rows={2} value={f.bonusTerms} onChange={set('bonusTerms')} /></Field>
      <div className="actions"><button className="btn btn-primary" type="submit" disabled={create.isPending}>{t('common.save')}</button></div>
      <ErrorBox error={create.error} />
    </form>
  );
}

const tToneOf = (s: Transfer['status']) => (s === 'Registered' ? 'ok' : s === 'Cancelled' ? 'bad' : 'warn');

function TransfersTab() {
  const { t } = useTranslation();
  const { roles } = useAuth();
  const [status, setStatus] = useState('');
  const [page, setPage] = useState(1);
  const [adding, setAdding] = useState(false);
  const list = useQuery({ queryKey: ['transfers', status, page], queryFn: () => api<Paged<Transfer>>(`/api/v1/transfers${qs({ status, page, pageSize: 20 })}`) });
  const canWrite = roles.some((r) => TRANSFER_WRITERS.includes(r));
  return (
    <div>
      <div className="filters">
        <Field label={t('contracts.status')}>
          <select value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }}>
            <option value="">{t('common.all')}</option>
            {['Negotiation', 'TermsAgreed', 'Signed', 'SubmittedForRegistration', 'Registered', 'Cancelled'].map((s) => <option key={s} value={s}>{t(`transfers.statuses.${s}`)}</option>)}
          </select>
        </Field>
        {canWrite && <button className="btn btn-primary" onClick={() => setAdding((v) => !v)}>{t('transfers.add')}</button>}
      </div>
      {adding && <TransferForm onDone={() => setAdding(false)} />}
      <ErrorBox error={list.error} />
      <Status loading={list.isLoading} empty={list.data?.items.length === 0} hint={t('transfers.none')} />
      {list.data && list.data.items.length > 0 && (
        <table className="table">
          <thead><tr><th>{t('transfers.subject')}</th><th>{t('transfers.direction')}</th><th>{t('transfers.club')}</th><th>{t('transfers.fee')}</th><th>{t('contracts.status')}</th></tr></thead>
          <tbody>
            {list.data.items.map((x) => (
              <tr key={x.id}>
                <td><Link to={`/transfers/${x.id}`}>{x.subjectName ?? '—'}</Link></td>
                <td>{t(`transfers.dir.${x.direction}`)} · {t(`transfers.kinds.${x.kind}`)}</td>
                <td>{x.counterpartyClub}</td><td>{x.fee === null ? '—' : x.fee.toLocaleString()}</td>
                <td><Badge tone={tToneOf(x.status)}>{t(`transfers.statuses.${x.status}`)}</Badge>{x.missingForNext.length > 0 && <small className="muted"> {t('transfers.missing', { count: x.missingForNext.length })}</small>}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {list.data && <Pager page={page} pageSize={20} total={list.data.total} onPage={setPage} />}
    </div>
  );
}

function TransferForm({ onDone }: { onDone: () => void }) {
  const { t } = useTranslation();
  const qc = useQueryClient();
  const nav = useNavigate();
  const windows = useQuery({ queryKey: ['windows'], queryFn: () => api<TransferWindow[]>('/api/v1/transfer-windows') });
  const cands = useQuery({ queryKey: ['candidates', 'all'], queryFn: () => api<Paged<Candidate>>('/api/v1/candidates?pageSize=100'), retry: false });
  const players = useQuery({ queryKey: ['players', 'all'], queryFn: () => api<Paged<Player>>('/api/v1/players?pageSize=100'), retry: false });
  const [f, setF] = useState({ direction: 'In', kind: 'Permanent', subject: '', counterpartyClub: '', fee: '', windowId: '' });
  const set = (k: keyof typeof f) => (e: React.ChangeEvent<HTMLInputElement | HTMLSelectElement>) => setF({ ...f, [k]: e.target.value });
  const isCandidate = f.direction === 'In' && cands.data?.items.some((c) => c.id === f.subject);
  const create = useMutation({
    mutationFn: () => api<Transfer>('/api/v1/transfers', {
      method: 'POST',
      body: { direction: f.direction, kind: f.kind, candidateId: isCandidate ? f.subject : null, playerId: isCandidate ? null : f.subject, counterpartyClub: f.counterpartyClub, fee: f.fee ? Number(f.fee) : null, windowId: f.windowId },
    }),
    onSuccess: (x) => { void qc.invalidateQueries({ queryKey: ['transfers'] }); onDone(); nav(`/transfers/${x.id}`); },
  });
  const kinds = f.direction === 'In' ? ['Permanent', 'LoanIn'] : ['Permanent', 'LoanOut'];
  return (
    <form className="form card" onSubmit={(e) => { e.preventDefault(); create.mutate(); }}>
      <Field label={t('transfers.direction')}>
        <select value={f.direction} onChange={(e) => setF({ ...f, direction: e.target.value, kind: 'Permanent', subject: '' })}>{['In', 'Out'].map((d) => <option key={d} value={d}>{t(`transfers.dir.${d}`)}</option>)}</select>
      </Field>
      <Field label={t('transfers.kind')}><select value={f.kind} onChange={set('kind')}>{kinds.map((k) => <option key={k} value={k}>{t(`transfers.kinds.${k}`)}</option>)}</select></Field>
      <Field label={t('transfers.subject')}>
        <select required value={f.subject} onChange={set('subject')}>
          <option value="">—</option>
          {f.direction === 'In' && <optgroup label={t('transfers.candidates')}>{cands.data?.items.filter((c) => !c.convertedPlayerId).map((c) => <option key={c.id} value={c.id}>{c.lastName} {c.firstName}</option>)}</optgroup>}
          <optgroup label={t('transfers.players')}>{players.data?.items.map((p) => <option key={p.id} value={p.id}>{p.lastName} {p.firstName}</option>)}</optgroup>
        </select>
      </Field>
      <Field label={t('transfers.club')}><input required value={f.counterpartyClub} onChange={set('counterpartyClub')} /></Field>
      <Field label={t('transfers.fee')}><input type="number" min={0} step="0.01" value={f.fee} onChange={set('fee')} /></Field>
      <Field label={t('transfers.window')}>
        <select required value={f.windowId} onChange={set('windowId')}><option value="">—</option>{windows.data?.map((w) => <option key={w.id} value={w.id}>{w.name}</option>)}</select>
      </Field>
      <div className="actions"><button className="btn btn-primary" type="submit" disabled={create.isPending}>{t('common.save')}</button></div>
      <ErrorBox error={create.error} />
    </form>
  );
}

function WindowsTab() {
  const { t } = useTranslation();
  const { roles } = useAuth();
  const fmt = useFormat();
  const qc = useQueryClient();
  const list = useQuery({ queryKey: ['windows'], queryFn: () => api<TransferWindow[]>('/api/v1/transfer-windows') });
  const [f, setF] = useState({ name: '', opensAt: '', closesAt: '', registrationDeadline: '' });
  const set = (k: keyof typeof f) => (e: React.ChangeEvent<HTMLInputElement>) => setF({ ...f, [k]: e.target.value });
  const create = useMutation({
    mutationFn: () => api<TransferWindow>('/api/v1/transfer-windows', { method: 'POST', body: f }),
    onSuccess: () => { setF({ name: '', opensAt: '', closesAt: '', registrationDeadline: '' }); void qc.invalidateQueries({ queryKey: ['windows'] }); },
  });
  const canWrite = roles.some((r) => TRANSFER_WRITERS.includes(r));
  return (
    <div>
      {canWrite && (
        <form className="form card" onSubmit={(e) => { e.preventDefault(); create.mutate(); }}>
          <Field label={t('transfers.windowName')}><input required value={f.name} onChange={set('name')} /></Field>
          <Field label={t('transfers.opensAt')}><input required type="date" value={f.opensAt} onChange={set('opensAt')} /></Field>
          <Field label={t('transfers.closesAt')}><input required type="date" value={f.closesAt} onChange={set('closesAt')} /></Field>
          <Field label={t('transfers.registrationDeadline')}><input required type="date" value={f.registrationDeadline} onChange={set('registrationDeadline')} /></Field>
          <div className="actions"><button className="btn btn-primary" type="submit">{t('common.save')}</button></div>
        </form>
      )}
      <ErrorBox error={list.error ?? create.error} />
      <Status loading={list.isLoading} empty={list.data?.length === 0} hint={t('transfers.noWindows')} />
      <ul className="notes">
        {list.data?.map((w) => <li key={w.id}><strong>{w.name}</strong><span className="muted">{fmt.date(w.opensAt)} — {fmt.date(w.closesAt)} · {t('transfers.registrationDeadline')}: {fmt.date(w.registrationDeadline)}</span></li>)}
      </ul>
    </div>
  );
}
