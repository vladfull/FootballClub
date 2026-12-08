import { useState, type FormEvent } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api, qs } from '../../api/client';
import { useTeams } from '../../api/hooks';
import type { AdminUser, Paged } from '../../api/types';
import { Badge, ErrorBox, Field, Pager, Status, useFormat } from '../../components/common';

/** Перелік ролей із сервера (`GET /api/v1/admin/roles`). */
function useRoles() {
  return useQuery({ queryKey: ['admin-roles'], queryFn: () => api<{ roles: string[]; mfaRequired: string[] }>('/api/v1/admin/roles'), staleTime: 300_000 });
}

/** Чекбокси для вибору кількох значень. */
function Checks({ options, value, onChange }: { options: { id: string; label: string }[]; value: string[]; onChange: (v: string[]) => void }) {
  return (
    <div className="checks">
      {options.map((o) => (
        <label key={o.id} className="check">
          <input type="checkbox" checked={value.includes(o.id)} onChange={(e) => onChange(e.target.checked ? [...value, o.id] : value.filter((x) => x !== o.id))} />
          {o.label}
        </label>
      ))}
    </div>
  );
}

/** Користувачі: пошук, фільтри, створення, зміна ролей і команд, деактивація/активація/розблокування. */
export function UsersTab() {
  const { t } = useTranslation();
  const [q, setQ] = useState('');
  const [role, setRole] = useState('');
  const [active, setActive] = useState('');
  const [page, setPage] = useState(1);
  const [creating, setCreating] = useState(false);
  const [selected, setSelected] = useState<string | null>(null);
  const roles = useRoles();
  const teams = useTeams();
  const list = useQuery({
    queryKey: ['admin-users', q, role, active, page],
    queryFn: () => api<Paged<AdminUser>>(`/api/v1/admin/users${qs({ q, role, active, page, pageSize: 25 })}`),
  });
  const reset = (fn: () => void) => { fn(); setPage(1); };

  return (
    <div>
      <div className="page-head">
        <span />
        <button className="btn btn-primary" onClick={() => setCreating((v) => !v)}>{t('admin.users.add')}</button>
      </div>
      {creating && <CreateUser roles={roles.data?.roles ?? []} onDone={() => setCreating(false)} />}
      <form className="filters" onSubmit={(e) => e.preventDefault()}>
        <Field label={t('common.search')}><input type="search" value={q} onChange={(e) => reset(() => setQ(e.target.value))} placeholder="email" /></Field>
        <Field label={t('admin.users.role')}>
          <select value={role} onChange={(e) => reset(() => setRole(e.target.value))}>
            <option value="">{t('common.all')}</option>
            {roles.data?.roles.map((r) => <option key={r} value={r}>{t(`roles.${r}`, { defaultValue: r })}</option>)}
          </select>
        </Field>
        <Field label={t('admin.users.state')}>
          <select value={active} onChange={(e) => reset(() => setActive(e.target.value))}>
            <option value="">{t('common.all')}</option>
            <option value="true">{t('admin.users.active')}</option>
            <option value="false">{t('admin.users.inactive')}</option>
          </select>
        </Field>
      </form>
      <ErrorBox error={list.error} />
      <Status loading={list.isLoading} empty={list.data?.items.length === 0} hint={t('admin.usersEmpty')} />
      {list.data && list.data.items.length > 0 && (
        <table className="table">
          <thead><tr><th>Email</th><th>{t('admin.users.roles')}</th><th>{t('admin.users.teams')}</th><th>{t('admin.users.state')}</th><th /></tr></thead>
          <tbody>
            {list.data.items.map((u) => (
              <tr key={u.id}>
                <td data-label="Email">{u.email}</td>
                <td data-label={t('admin.users.roles')}>{u.roles.map((r) => t(`roles.${r}`, { defaultValue: r })).join(', ') || <span className="muted">{t('admin.users.noRoles')}</span>}</td>
                <td data-label={t('admin.users.teams')}>{u.teamIds.map((id) => teams.data?.find((x) => x.id === id)?.name ?? id.slice(0, 8)).join(', ') || '—'}</td>
                <td data-label={t('admin.users.state')}>
                  {!u.isActive ? <Badge tone="bad">{t('admin.users.inactive')}</Badge>
                    : u.lockedUntil ? <Badge tone="warn">{t('admin.users.locked')}</Badge>
                    : <Badge tone="ok">{t('admin.users.active')}</Badge>}
                </td>
                <td><button className="btn btn-small" aria-expanded={selected === u.id} onClick={() => setSelected(selected === u.id ? null : u.id)}>{t('common.edit')}</button></td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {selected && list.data?.items.find((u) => u.id === selected) && (
        <UserEditor key={selected} user={list.data.items.find((u) => u.id === selected)!} roles={roles.data?.roles ?? []} />
      )}
      {list.data && <Pager page={list.data.page} pageSize={list.data.pageSize} total={list.data.total} onPage={setPage} />}
    </div>
  );
}

function CreateUser({ roles, onDone }: { roles: string[]; onDone: () => void }) {
  const { t } = useTranslation();
  const qc = useQueryClient();
  const teams = useTeams();
  const [f, setF] = useState({ email: '', password: '', locale: 'uk' });
  const [sel, setSel] = useState<string[]>([]);
  const [selTeams, setSelTeams] = useState<string[]>([]);
  const create = useMutation({
    mutationFn: () => api('/api/v1/admin/users', { method: 'POST', body: { ...f, roles: sel, teamIds: selTeams } }),
    onSuccess: () => { void qc.invalidateQueries({ queryKey: ['admin-users'] }); onDone(); },
  });
  return (
    <form className="form card" onSubmit={(e: FormEvent) => { e.preventDefault(); create.mutate(); }}>
      <Field label="Email"><input required type="email" value={f.email} onChange={(e) => setF({ ...f, email: e.target.value })} /></Field>
      <Field label={t('admin.users.password')} hint={t('admin.users.passwordHint')}>
        <input required type="password" minLength={12} autoComplete="new-password" value={f.password} onChange={(e) => setF({ ...f, password: e.target.value })} />
      </Field>
      <Field label={t('common.language')}>
        <select value={f.locale} onChange={(e) => setF({ ...f, locale: e.target.value })}><option value="uk">UK</option><option value="en">EN</option></select>
      </Field>
      <fieldset><legend>{t('admin.users.roles')}</legend>
        <Checks options={roles.map((r) => ({ id: r, label: t(`roles.${r}`, { defaultValue: r }) }))} value={sel} onChange={setSel} />
      </fieldset>
      <fieldset><legend>{t('admin.users.teams')}</legend>
        <Checks options={(teams.data ?? []).map((x) => ({ id: x.id, label: x.name }))} value={selTeams} onChange={setSelTeams} />
      </fieldset>
      <div className="actions"><button className="btn btn-primary" type="submit" disabled={create.isPending}>{t('common.save')}</button></div>
      <ErrorBox error={create.error} />
    </form>
  );
}

/** Редактор ролей і команд користувача та дій над обліковим записом; кожна зміна фіксується в журналі з причиною. */
function UserEditor({ user, roles }: { user: AdminUser; roles: string[] }) {
  const { t } = useTranslation();
  const qc = useQueryClient();
  const teams = useTeams();
  const [selRoles, setSelRoles] = useState(user.roles);
  const [selTeams, setSelTeams] = useState(user.teamIds);
  const [reason, setReason] = useState('');
  const done = () => void qc.invalidateQueries({ queryKey: ['admin-users'] });
  const saveRoles = useMutation({ mutationFn: () => api(`/api/v1/admin/users/${user.id}/roles`, { method: 'PUT', body: { roles: selRoles, reason } }), onSuccess: done });
  const saveTeams = useMutation({ mutationFn: () => api(`/api/v1/admin/users/${user.id}/teams`, { method: 'PUT', body: { teamIds: selTeams, reason } }), onSuccess: done });
  const act = useMutation({ mutationFn: (a: 'deactivate' | 'activate' | 'unlock') => api(`/api/v1/admin/users/${user.id}/${a}`, { method: 'POST', body: { reason } }), onSuccess: done });
  const mfaNote = roles.length > 0 && selRoles.some((r) => ['Admin', 'Medical', 'Legal', 'Finance', 'SportingDirector'].includes(r));
  return (
    <div className="card">
      <h2>{user.email}</h2>
      <Field label={t('audit.reason')}><input value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
      <fieldset><legend>{t('admin.users.roles')}</legend>
        <Checks options={roles.map((r) => ({ id: r, label: t(`roles.${r}`, { defaultValue: r }) }))} value={selRoles} onChange={setSelRoles} />
        {mfaNote && <p className="muted">{t('admin.users.mfaNote')}</p>}
        <button className="btn btn-primary btn-small" onClick={() => saveRoles.mutate()} disabled={saveRoles.isPending}>{t('admin.users.saveRoles')}</button>
      </fieldset>
      <fieldset><legend>{t('admin.users.teams')}</legend>
        <Checks options={(teams.data ?? []).map((x) => ({ id: x.id, label: x.name }))} value={selTeams} onChange={setSelTeams} />
        <button className="btn btn-primary btn-small" onClick={() => saveTeams.mutate()} disabled={saveTeams.isPending}>{t('admin.users.saveTeams')}</button>
      </fieldset>
      <div className="actions">
        {user.isActive
          ? <button className="btn btn-danger" onClick={() => act.mutate('deactivate')}>{t('admin.users.deactivate')}</button>
          : <button className="btn" onClick={() => act.mutate('activate')}>{t('admin.users.activate')}</button>}
        {user.lockedUntil && <button className="btn" onClick={() => act.mutate('unlock')}>{t('admin.users.unlock')}</button>}
      </div>
      <ErrorBox error={saveRoles.error ?? saveTeams.error ?? act.error} />
      <IdentityHistory userId={user.id} />
    </div>
  );
}

function IdentityHistory({ userId }: { userId: string }) {
  const { t } = useTranslation();
  const fmt = useFormat();
  const h = useQuery({ queryKey: ['identity-changes', userId], queryFn: () => api<Paged<import('../../api/types').IdentityChange>>(`/api/v1/admin/identity-changes${qs({ userId, pageSize: 20 })}`) });
  if (!h.data || h.data.items.length === 0) return null;
  return (
    <div>
      <h3>{t('admin.users.history')}</h3>
      <ul className="diff">
        {h.data.items.map((c) => (
          <li key={c.id}>
            {fmt.dateTime(c.changedAt)} — <b>{t(`audit.actions.${c.action}`, { defaultValue: c.action })}</b>
            {c.changes.map((x) => <span key={x.field}> {x.field}: <del>{x.old ?? '∅'}</del> → <ins>{x.new ?? '∅'}</ins>;</span>)}
            {c.reason && <em> ({c.reason})</em>}
          </li>
        ))}
      </ul>
    </div>
  );
}
