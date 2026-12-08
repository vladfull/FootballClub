import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api, qs } from '../../api/client';
import type { AccessLogItem, ChangeLogItem, IdentityChange, LoginAuditItem, Paged } from '../../api/types';
import { Badge, ErrorBox, Field, Pager, Status, useFormat } from '../../components/common';
import { ChangeTable } from '../team/PlayerPage';

const ENTITY_TYPES = ['Team', 'Player', 'StaffMember', 'Match'];

/** Журнал змін: фільтри за типом сутності, ідентифікатором і періодом. */
export function AuditTab() {
  const { t } = useTranslation();
  const fmt = useFormat();
  const [f, setF] = useState({ entityType: '', entityId: '', from: '', to: '' });
  const [page, setPage] = useState(1);
  const q = useQuery({
    queryKey: ['audit-changes', f, page],
    queryFn: () => api<Paged<ChangeLogItem>>(`/api/v1/audit/changes${qs({
      entityType: f.entityType, entityId: f.entityId, from: f.from ? new Date(f.from).toISOString() : '', to: f.to ? new Date(f.to).toISOString() : '', page, pageSize: 25,
    })}`),
  });
  const set = (k: keyof typeof f) => (v: string) => { setF({ ...f, [k]: v }); setPage(1); };
  return (
    <div>
      <form className="filters" onSubmit={(e) => e.preventDefault()}>
        <Field label={t('audit.entity')}>
          <select value={f.entityType} onChange={(e) => set('entityType')(e.target.value)}>
            <option value="">{t('common.all')}</option>
            {ENTITY_TYPES.map((x) => <option key={x} value={x}>{x}</option>)}
          </select>
        </Field>
        <Field label="ID"><input value={f.entityId} onChange={(e) => set('entityId')(e.target.value)} /></Field>
        <Field label={t('audit.from')}><input type="date" value={f.from} onChange={(e) => set('from')(e.target.value)} /></Field>
        <Field label={t('audit.to')}><input type="date" value={f.to} onChange={(e) => set('to')(e.target.value)} /></Field>
      </form>
      <ErrorBox error={q.error} />
      <Status loading={q.isLoading} empty={q.data?.items.length === 0} hint={t('audit.emptyHint')} />
      {q.data && q.data.items.length > 0 && <ChangeTable items={q.data.items} fmt={fmt.dateTime} showEntity />}
      {q.data && <Pager page={q.data.page} pageSize={q.data.pageSize} total={q.data.total} onPage={setPage} />}
    </div>
  );
}

/** Журнал доступу до чутливих даних (лише Admin з MFA). */
export function AccessTab() {
  const { t } = useTranslation();
  const fmt = useFormat();
  const [resourceType, setResourceType] = useState('');
  const [page, setPage] = useState(1);
  const q = useQuery({
    queryKey: ['audit-access', resourceType, page],
    queryFn: () => api<Paged<AccessLogItem>>(`/api/v1/audit/access${qs({ resourceType, page, pageSize: 25 })}`),
  });
  return (
    <div>
      <form className="filters" onSubmit={(e) => e.preventDefault()}>
        <Field label={t('audit.resourceType')}><input value={resourceType} onChange={(e) => { setResourceType(e.target.value); setPage(1); }} /></Field>
      </form>
      <ErrorBox error={q.error} />
      <Status loading={q.isLoading} empty={q.data?.items.length === 0} hint={t('audit.emptyAccessHint')} />
      {q.data && q.data.items.length > 0 && (
        <table className="table">
          <thead><tr><th>{t('audit.at')}</th><th>{t('audit.author')}</th><th>{t('audit.resourceType')}</th><th>ID</th><th>{t('audit.action')}</th><th>IP</th></tr></thead>
          <tbody>
            {q.data.items.map((a) => (
              <tr key={a.id}>
                <td data-label={t('audit.at')}>{fmt.dateTime(a.at)}</td>
                <td data-label={t('audit.author')}>{a.userId?.slice(0, 8) ?? '—'}</td>
                <td data-label={t('audit.resourceType')}>{a.resourceType}</td>
                <td data-label="ID">{a.resourceId.slice(0, 8)}</td>
                <td data-label={t('audit.action')}>{a.action}</td>
                <td data-label="IP">{a.ip ?? '—'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {q.data && <Pager page={q.data.page} pageSize={q.data.pageSize} total={q.data.total} onPage={setPage} />}
    </div>
  );
}

/** Журнал входів і журнал змін облікових записів, ролей та команд. */
export function LoginsTab() {
  const { t } = useTranslation();
  const fmt = useFormat();
  const [login, setLogin] = useState('');
  const [success, setSuccess] = useState('');
  const [page, setPage] = useState(1);
  const q = useQuery({
    queryKey: ['login-audit', login, success, page],
    queryFn: () => api<Paged<LoginAuditItem>>(`/api/v1/admin/login-audit${qs({ login, success, page, pageSize: 25 })}`),
  });
  const changes = useQuery({ queryKey: ['identity-changes-all'], queryFn: () => api<Paged<IdentityChange>>('/api/v1/admin/identity-changes?pageSize=20') });
  return (
    <div>
      <form className="filters" onSubmit={(e) => e.preventDefault()}>
        <Field label={t('admin.logins.login')}><input value={login} onChange={(e) => { setLogin(e.target.value); setPage(1); }} /></Field>
        <Field label={t('admin.logins.result')}>
          <select value={success} onChange={(e) => { setSuccess(e.target.value); setPage(1); }}>
            <option value="">{t('common.all')}</option>
            <option value="true">{t('admin.logins.ok')}</option>
            <option value="false">{t('admin.logins.fail')}</option>
          </select>
        </Field>
      </form>
      <ErrorBox error={q.error} />
      <Status loading={q.isLoading} empty={q.data?.items.length === 0} hint={t('admin.loginsEmpty')} />
      {q.data && q.data.items.length > 0 && (
        <table className="table">
          <thead><tr><th>{t('audit.at')}</th><th>{t('admin.logins.login')}</th><th>{t('admin.logins.result')}</th><th>{t('audit.reason')}</th><th>IP</th></tr></thead>
          <tbody>
            {q.data.items.map((a) => (
              <tr key={a.id}>
                <td data-label={t('audit.at')}>{fmt.dateTime(a.at)}</td>
                <td data-label={t('admin.logins.login')}>{a.loginName}</td>
                <td data-label={t('admin.logins.result')}><Badge tone={a.success ? 'ok' : 'bad'}>{a.success ? t('admin.logins.ok') : t('admin.logins.fail')}</Badge></td>
                <td data-label={t('audit.reason')}>{a.reason ?? '—'}</td>
                <td data-label="IP">{a.ip ?? '—'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {q.data && <Pager page={q.data.page} pageSize={q.data.pageSize} total={q.data.total} onPage={setPage} />}
      <h2>{t('admin.logins.changes')}</h2>
      <ErrorBox error={changes.error} />
      {changes.data && changes.data.items.length > 0 && (
        <ul className="diff">
          {changes.data.items.map((c) => (
            <li key={c.id}>
              {fmt.dateTime(c.changedAt)} — <b>{t(`audit.actions.${c.action}`, { defaultValue: c.action })}</b> <small className="muted">{c.entityId.slice(0, 8)}</small>
              {c.changes.map((x) => <span key={x.field}> {x.field}: <del>{x.old ?? '∅'}</del> → <ins>{x.new ?? '∅'}</ins>;</span>)}
              {c.reason && <em> ({c.reason})</em>}
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
