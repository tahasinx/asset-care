import { CircleAlert, CircleCheck, CircleDashed, CirclePause, CircleX, Play, Plus, type LucideIcon } from 'lucide-react';
import { useState } from 'react';
import { Link, useNavigate } from 'react-router';
import { call, useApi, type Asset, type Check, type Person, type Priority, type Work, type WorkKind, type WorkStatus } from '../api';
import { Dialog, Field, Head, Loaded, submit, Tag, useAction, useManages, useWords } from '../ui';
import { HangTag } from '../Tag';
import { ChecksEditor } from './Schedules';

const icons: Record<WorkStatus, [LucideIcon, 'plain' | 'good' | 'warn']> = { open: [CircleDashed, 'plain'], inProgress: [Play, 'good'], waiting: [CirclePause, 'warn'], done: [CircleCheck, 'good'], cancelled: [CircleX, 'plain'] };
export function StatusTag({ status }: { status: WorkStatus }) {
  const w = useWords();
  const [icon, tone] = icons[status];
  return <Tag tone={tone} icon={icon}>{w.t(`status.${status}`)}</Tag>;
}
export function PriorityMark({ priority }: { priority: Priority }) {
  const w = useWords();
  return <span className={`prio ${priority}`}>{(priority === 'urgent' || priority === 'high') && <CircleAlert />}{w.t(`priority.${priority}`)}</span>;
}

export function WorkTable({ rows, brief, hideAsset }: { rows: Work[]; brief?: boolean; hideAsset?: boolean }) {
  const w = useWords();
  const lead = useManages();
  if (rows.length === 0) return <p className="empty">{w.t('work.none')}</p>;
  return <div className="scroll"><table className="cards"><thead><tr><th>{w.t('work.one')}</th>{!hideAsset && <th>{w.t('asset.one')}</th>}<th>{w.t('work.priority')}</th><th>{w.t('work.due')}</th><th>{w.t('work.status')}</th>{!brief && <th>{w.t('work.assignee')}</th>}{!brief && lead && <th className="num">{w.t('work.cost')}</th>}</tr></thead>
    <tbody>{rows.map((r) => <tr key={r.id}>
      <td className="main-cell"><Link to={`/jobs/${r.id}`}><b>{r.title}</b></Link><small>#{r.number} {w.t(`kind.${r.kind}`)}</small></td>
      {!hideAsset && <td><HangTag code={r.assetCode} state={r.assetState} /></td>}<td><PriorityMark priority={r.priority} /></td>
      <td className={r.overdue ? 'bad' : ''}>{r.dueOn ? w.day(r.dueOn) : '–'}{r.overdue && <small className="bad">{w.t('work.overdue')}</small>}</td><td><StatusTag status={r.status} /></td>
      {!brief && <td>{r.assignee ?? <span className="soft">{w.t('work.nobody')}</span>}</td>}{!brief && lead && <td className="num">{r.cost ? w.round(r.cost) : '–'}</td>}</tr>)}</tbody></table></div>;
}

export function NewWork({ asset, onClose }: { asset?: string; onClose: () => void }) {
  const w = useWords();
  const go = useNavigate();
  const assets = useApi<Asset[]>('/assets');
  const people = useApi<Person[]>('/people');
  const [form, setForm] = useState({ assetId: asset ?? '', title: '', description: '', kind: 'repair' as WorkKind, priority: 'normal' as Priority, assigneeId: '', dueOn: '', stopsMachine: false });
  const [checks, setChecks] = useState<Check[]>([]);
  const { busy, run, note } = useAction();
  const save = () => run(async () => { const id = await call<string>('POST', '/work', { ...form, assigneeId: form.assigneeId || null, dueOn: form.dueOn || null, checks }); void go(`/jobs/${id}`); });
  return <Dialog title={w.t('work.new')} onClose={onClose} wide><form onSubmit={submit(save)}>
    <Field label={w.t('work.what')}><input autoFocus required maxLength={160} value={form.title} onChange={(e) => setForm({ ...form, title: e.target.value })} /></Field>
    <div className="pair">
      <Field label={w.t('asset.one')}><select required value={form.assetId} onChange={(e) => setForm({ ...form, assetId: e.target.value })}><option value="" />{assets.data?.map((a) => <option key={a.id} value={a.id}>{a.code} {a.name}</option>)}</select></Field>
      <Field label={w.t('work.kind')}><select value={form.kind} onChange={(e) => setForm({ ...form, kind: e.target.value as WorkKind })}>{(['repair', 'preventive', 'inspection', 'improvement'] as const).map((k) => <option key={k} value={k}>{w.t(`kind.${k}`)}</option>)}</select></Field>
    </div>
    <PlanFields value={form} onChange={(v) => setForm({ ...form, ...v })} people={people.data ?? []} />
    <Field label={w.t('work.description')}><textarea rows={3} maxLength={4000} value={form.description} onChange={(e) => setForm({ ...form, description: e.target.value })} /></Field>
    <label className="tick"><input type="checkbox" checked={form.stopsMachine} onChange={(e) => setForm({ ...form, stopsMachine: e.target.checked })} />{w.t('work.stops')}</label>
    <ChecksEditor checks={checks} onChange={setChecks} />
    <div className="actions"><button className="btn main" disabled={busy}>{w.t('work.create')}</button><button type="button" className="btn" onClick={onClose}>{w.t('common.cancel')}</button></div>{note}
  </form></Dialog>;
}

type PlanValue = { priority: Priority; assigneeId: string; dueOn: string };
export function PlanFields({ value, onChange, people }: { value: PlanValue; onChange: (v: PlanValue) => void; people: Person[] }) {
  const w = useWords();
  return <div className="pair">
    <Field label={w.t('work.priority')}><select value={value.priority} onChange={(e) => onChange({ ...value, priority: e.target.value as Priority })}>{(['low', 'normal', 'high', 'urgent'] as const).map((p) => <option key={p} value={p}>{w.t(`priority.${p}`)}</option>)}</select></Field>
    <Field label={w.t('work.assignee')}><select value={value.assigneeId} onChange={(e) => onChange({ ...value, assigneeId: e.target.value })}><option value="">{w.t('work.nobody')}</option>{people.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}</select></Field>
    <Field label={w.t('work.due')}><input type="date" value={value.dueOn} onChange={(e) => onChange({ ...value, dueOn: e.target.value })} /></Field>
  </div>;
}

export function WorkList() {
  const w = useWords();
  const [show, setShow] = useState<'open' | 'done' | 'cancelled'>('open');
  const [person, setPerson] = useState('');
  const [adding, setAdding] = useState(false);
  const people = useApi<Person[]>('/people');
  const list = useApi<Work[]>(`/work?show=${show}${person ? `&assignee=${person}` : ''}`);
  return <><Head title={w.t('nav.work')} lead={w.t('work.lead')}><button className="btn main" onClick={() => setAdding(true)}><Plus />{w.t('work.new')}</button></Head>
    <div className="filters"><div className="tabs">{(['open', 'done', 'cancelled'] as const).map((s) => <button key={s} aria-pressed={show === s} onClick={() => setShow(s)}>{w.t(s === 'open' ? 'work.current' : `status.${s}`)}</button>)}</div>
      <select aria-label={w.t('work.assignee')} value={person} onChange={(e) => setPerson(e.target.value)}><option value="">{w.t('work.everyone')}</option>{people.data?.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}</select></div>
    <section className="card flush"><Loaded from={list}>{(rows) => <WorkTable rows={rows} />}</Loaded></section>
    {adding && <NewWork onClose={() => setAdding(false)} />}</>;
}
