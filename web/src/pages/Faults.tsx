import { Camera, CircleCheck, CircleX, OctagonAlert, Plus, TriangleAlert } from 'lucide-react';
import { useState } from 'react';
import { Link, useNavigate } from 'react-router';
import { call, readFile, useApi, type Asset, type Fault, type FileInput, type Person, type Priority } from '../api';
import { act, usePack } from '../offline';
import { HangTag } from '../Tag';
import { Dialog, Field, Head, Loaded, submit, Tag, useAction, useManages, useMe, useWords } from '../ui';
import { PlanFields } from './Work';

export function PhotoPick({ value, onChange }: { value: FileInput | null; onChange: (f: FileInput | null) => void }) {
  const w = useWords();
  const { run, note } = useAction();
  return <div><label className="btn upload"><Camera />{w.t(value ? 'photo.change' : 'photo.add')}<input type="file" accept="image/*" capture="environment" onChange={(e) => { const f = e.target.files?.[0]; if (f) void run(async () => onChange(await readFile(f))); }} /></label>{value && <img className="preview" src={`data:image/*;base64,${value.data}`} alt={w.t('photo.yours')} />}{note}</div>;
}

export function ReportFault({ asset, onClose }: { asset?: string; onClose: () => void }) {
  const w = useWords();
  const me = useMe();
  const pack = usePack(me);
  const list = useApi<Asset[]>('/assets');
  const assets = list.data ?? pack?.assets ?? [];
  const [form, setForm] = useState({ assetId: asset ?? '', text: '', flag: false });
  const [file, setFile] = useState<FileInput | null>(null);
  const { busy, run, note } = useAction();
  const save = () => run(async () => { const code = assets.find((a) => a.id === form.assetId)?.code ?? ''; await act(me, { kind: 'fault', ...form, ...(file && { file }) }, `${code}: ${form.text}`); onClose(); });
  return <Dialog title={w.t('fault.new')} onClose={onClose}><form onSubmit={submit(save)}>
    {!asset && <Field label={w.t('asset.one')}><select required value={form.assetId} onChange={(e) => setForm({ ...form, assetId: e.target.value })}><option value="" />{assets.map((a) => <option key={a.id} value={a.id}>{a.code} {a.name}</option>)}</select></Field>}
    <Field label={w.t('fault.what')}><textarea autoFocus required rows={3} maxLength={1000} value={form.text} onChange={(e) => setForm({ ...form, text: e.target.value })} /></Field>
    <label className="tick"><input type="checkbox" checked={form.flag} onChange={(e) => setForm({ ...form, flag: e.target.checked })} />{w.t('fault.stops')}</label>
    <PhotoPick value={file} onChange={setFile} />
    <div className="actions"><button className="btn main" disabled={busy}>{w.t('fault.send')}</button><button type="button" className="btn" onClick={onClose}>{w.t('common.cancel')}</button></div>{note}
  </form></Dialog>;
}

function Accept({ fault, onClose }: { fault: Fault; onClose: () => void }) {
  const w = useWords();
  const go = useNavigate();
  const people = useApi<Person[]>('/people');
  const [title, setTitle] = useState(fault.text.split('\n')[0]!.slice(0, 160));
  const [plan, setPlan] = useState({ priority: (fault.stopsMachine ? 'urgent' : 'normal') as Priority, assigneeId: '', dueOn: '' });
  const { busy, run, note } = useAction();
  return <Dialog title={w.t('fault.accept')} onClose={onClose}><form onSubmit={submit(() => run(async () => { const id = await call<string>('POST', `/faults/${fault.id}/accept`, { title, priority: plan.priority, assigneeId: plan.assigneeId || null, dueOn: plan.dueOn || null }); void go(`/jobs/${id}`); }))}>
    <Field label={w.t('work.what')}><input autoFocus required maxLength={160} value={title} onChange={(e) => setTitle(e.target.value)} /></Field><PlanFields value={plan} onChange={setPlan} people={people.data ?? []} />
    <div className="actions"><button className="btn main" disabled={busy}>{w.t('fault.accept')}</button><button type="button" className="btn" onClick={onClose}>{w.t('common.cancel')}</button></div>{note}</form></Dialog>;
}

function Decline({ fault, onClose }: { fault: Fault; onClose: () => void }) {
  const w = useWords();
  const [answer, setAnswer] = useState('');
  const { busy, run, note } = useAction();
  return <Dialog title={w.t('fault.decline')} onClose={onClose}><form onSubmit={submit(() => run(async () => { await call('POST', `/faults/${fault.id}/decline`, { answer }); onClose(); }))}>
    <Field label={w.t('fault.why')} hint={w.t('fault.whyHint')}><textarea autoFocus required rows={2} maxLength={500} value={answer} onChange={(e) => setAnswer(e.target.value)} /></Field>
    <div className="actions"><button className="btn main" disabled={busy}>{w.t('fault.decline')}</button><button type="button" className="btn" onClick={onClose}>{w.t('common.cancel')}</button></div>{note}</form></Dialog>;
}

export function Faults() {
  const w = useWords();
  const lead = useManages();
  const reporter = useMe().role === 'reporter';
  const list = useApi<Fault[]>('/faults');
  const [open, setOpen] = useState<'new' | ['accept' | 'decline', Fault] | null>(null);
  return <><Head title={w.t('nav.faults')} lead={w.t(reporter ? 'fault.leadMine' : 'fault.lead')}><button className="btn main" onClick={() => setOpen('new')}><Plus />{w.t('fault.new')}</button></Head>
    <Loaded from={list}>{(rows) => rows.length === 0 ? <div className="card empty"><TriangleAlert /><p>{w.t('fault.none')}</p></div> : <ul className="faults">{rows.map((f) => <li key={f.id} className={`card ${f.status}`}>
      <div className="fault-top"><HangTag code={f.assetCode} state={f.stopsMachine && f.status === 'new' ? 'down' : 'running'} /><b>{f.assetName}</b>{f.stopsMachine && !f.repaired && f.status !== 'declined' && <Tag tone="bad" icon={OctagonAlert}>{w.t('fault.stopped')}</Tag>}{f.status === 'accepted' && <Tag tone="good" icon={CircleCheck}>{w.t(f.repaired ? 'fault.repaired' : 'fault.accepted')}</Tag>}{f.status === 'declined' && <Tag tone="plain" icon={CircleX}>{w.t('fault.declined')}</Tag>}</div>
      <p className="text">{f.text}</p>
      {f.photos.length > 0 && <div className="photos">{f.photos.map((p) => <a key={p.id} href={`/api/files/${p.id}`} target="_blank" rel="noreferrer"><img src={`/api/files/${p.id}`} alt={w.t('photo.of', { name: f.assetName })} loading="lazy" /></a>)}</div>}
      <small>{f.reporter}{f.contact && ` (${f.contact})`}, {w.moment(f.at)}</small>
      {f.answer && <p className="answer">{f.answer}</p>}
      <div className="actions">{lead && f.status === 'new' && <><button className="btn main" onClick={() => setOpen(['accept', f])}>{w.t('fault.accept')}</button><button className="btn" onClick={() => setOpen(['decline', f])}>{w.t('fault.decline')}</button></>}{f.workId && !reporter && <Link className="link" to={`/jobs/${f.workId}`}>{w.t('fault.toWork', { n: String(f.work) })}</Link>}</div>
    </li>)}</ul>}</Loaded>
    {open === 'new' && <ReportFault onClose={() => setOpen(null)} />}{Array.isArray(open) && (open[0] === 'accept' ? <Accept fault={open[1]} onClose={() => setOpen(null)} /> : <Decline fault={open[1]} onClose={() => setOpen(null)} />)}</>;
}
