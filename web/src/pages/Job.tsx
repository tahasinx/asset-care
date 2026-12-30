import { ArrowLeft, Ban, Camera, CirclePause, Clock, MessageSquareText, Package, PackageMinus, Pencil, Play, Receipt, RotateCcw, SquareCheckBig, TriangleAlert, type LucideIcon } from 'lucide-react';
import { useEffect, useState } from 'react';
import { Link, useParams } from 'react-router';
import { call, readFile, useApi, type Check, type Part, type PartChoice, type Person, type WorkDetail } from '../api';
import type { Key } from '../messages';
import { act, current, outOfRange, usePack, useWaiting, type Action } from '../offline';
import { HangTag } from '../Tag';
import { Dialog, Field, Head, Loaded, MoneyInput, NumberInput, submit, useAction, useManages, useMe, useWords } from '../ui';
import { PlanFields, PriorityMark, StatusTag } from './Work';

type Do = (action: Action, label: string) => Promise<void>;
const icons: Record<WorkDetail['entries'][number]['kind'], LucideIcon> = { note: MessageSquareText, time: Clock, part: Package, partBack: PackageMinus, cost: Receipt, status: Play, photo: Camera };

function CheckLine({ check, index, disabled, onAnswer }: { check: Check; index: number; disabled: boolean; onAnswer: (answer: string) => Promise<boolean> }) {
  const w = useWords();
  const [text, setText] = useState(check.answer ?? '');
  useEffect(() => setText(check.answer ?? ''), [check.answer]);
  const range = check.kind === 'number' && (check.min !== null || check.max !== null) ? w.t('check.range', { min: check.min === null ? '–' : w.exact(check.min), max: check.max === null ? '–' : w.exact(check.max), unit: check.unit ?? '' }) : check.required ? '' : w.t('check.optional');
  const id = `check-${index}`;
  // Shown at once. If it is refused, the line goes back to what it was.
  const answer = (value: string) => { setText(value); if (value !== (check.answer ?? '')) void onAnswer(value).then((ok) => { if (!ok) setText(check.answer ?? ''); }); };
  const send = () => answer(text);
  if (check.kind === 'tick') return <li><label className="tick big-tick"><input type="checkbox" disabled={disabled} checked={text === 'yes'} onChange={(e) => answer(e.target.checked ? 'yes' : '')} /><span>{check.text}{range && <small>{range}</small>}</span></label></li>;
  return <li><label htmlFor={id}>{check.text}<small>{range}</small></label><span className="answer-box"><input id={id} disabled={disabled} inputMode={check.kind === 'number' ? 'decimal' : 'text'} value={text} onChange={(e) => setText(e.target.value)} onBlur={send} onKeyDown={(e) => e.key === 'Enter' && send()} />{check.unit && <span>{check.unit}</span>}</span>{outOfRange(check) && <strong className="bad"><TriangleAlert />{w.t('check.out')}</strong>}</li>;
}

function Finish({ job, act: go, onClose }: { job: WorkDetail; act: Do; onClose: () => void }) {
  const w = useWords();
  const [text, setText] = useState('');
  const [cause, setCause] = useState('');
  const [runs, setRuns] = useState(true);
  const { busy, run, note } = useAction();
  return <Dialog title={w.t('job.finish')} onClose={onClose}><form onSubmit={submit(() => run(async () => { await go({ kind: 'finish', workId: job.work.id, text, cause, flag: runs }, w.t('job.finish')); onClose(); }))}>
    <Field label={w.t('job.result')}><textarea autoFocus required rows={3} maxLength={4000} value={text} onChange={(e) => setText(e.target.value)} /></Field>
    {job.work.kind === 'repair' && <Field label={w.t('job.cause')} hint={w.t('job.causeHint')}><input maxLength={200} list="causes" value={cause} onChange={(e) => setCause(e.target.value)} /></Field>}
    <datalist id="causes">{(['wear', 'dirt', 'electrical', 'setting', 'operation'] as const).map((c) => <option key={c} value={w.t(`cause.${c}`)} />)}</datalist>
    {job.work.assetState !== 'retired' && <label className="tick"><input type="checkbox" checked={runs} onChange={(e) => setRuns(e.target.checked)} />{w.t('job.runs', { code: job.work.assetCode })}</label>}
    <div className="actions"><button className="btn main" disabled={busy}>{w.t('job.finish')}</button><button type="button" className="btn" onClick={onClose}>{w.t('common.cancel')}</button></div>{note}</form></Dialog>;
}

function Note({ title, label, onSave, onClose }: { title: string; label: string; onSave: (text: string) => Promise<void>; onClose: () => void }) {
  const w = useWords();
  const [text, setText] = useState('');
  const { busy, run, note } = useAction();
  return <Dialog title={title} onClose={onClose}><form onSubmit={submit(() => run(async () => { await onSave(text); onClose(); }))}><Field label={label}><textarea autoFocus required rows={3} maxLength={500} value={text} onChange={(e) => setText(e.target.value)} /></Field>
    <div className="actions"><button className="btn main" disabled={busy}>{w.t('common.save')}</button><button type="button" className="btn" onClick={onClose}>{w.t('common.cancel')}</button></div>{note}</form></Dialog>;
}

function TimeForm({ job, act: go, onClose }: { job: WorkDetail; act: Do; onClose: () => void }) {
  const w = useWords();
  const [minutes, setMinutes] = useState<number | null>(null);
  const [text, setText] = useState('');
  const { busy, run, note } = useAction();
  return <Dialog title={w.t('job.time')} onClose={onClose}><form onSubmit={submit(() => run(async () => { await go({ kind: 'time', workId: job.work.id, minutes: minutes!, text }, w.t('time.minutes', { n: minutes! })); onClose(); }))}>
    <Field label={w.t('job.minutes')}><NumberInput autoFocus required step={1} min={1} max={1440} value={minutes} onChange={setMinutes} /></Field><div className="actions tight">{[15, 30, 60, 120].map((m) => <button key={m} type="button" className="btn" onClick={() => setMinutes(m)}>{w.span(m / 60)}</button>)}</div>
    <Field label={w.t('job.forWhat')}><input maxLength={500} value={text} onChange={(e) => setText(e.target.value)} /></Field>
    <div className="actions"><button className="btn main" disabled={busy}>{w.t('common.save')}</button><button type="button" className="btn" onClick={onClose}>{w.t('common.cancel')}</button></div>{note}</form></Dialog>;
}

function PartForm({ job, act: go, onClose, stored }: { job: WorkDetail; act: Do; onClose: () => void; stored: PartChoice[] }) {
  const w = useWords();
  const live = useApi<Part[]>('/parts');
  const parts: PartChoice[] = live.data?.filter((p) => p.active) ?? stored;
  const used = job.entries.filter((e) => e.partId).reduce((sum, e) => sum.set(e.partId!, (sum.get(e.partId!) ?? 0) + (e.kind === 'part' ? e.quantity : -e.quantity)), new Map<string, number>());
  const [form, setForm] = useState<{ partId: string; quantity: number | null; back: boolean }>({ partId: '', quantity: 1, back: false });
  const { busy, run, note } = useAction();
  const choice = parts.find((p) => p.id === form.partId);
  const options = form.back ? parts.filter((p) => (used.get(p.id) ?? 0) > 0) : parts;
  return <Dialog title={w.t('job.part')} onClose={onClose}><form onSubmit={submit(() => run(async () => { await go({ kind: form.back ? 'partBack' : 'part', workId: job.work.id, partId: form.partId, quantity: form.quantity! }, `${form.back ? '+' : '−'}${form.quantity} ${choice?.unit ?? ''} ${choice?.name ?? ''}`); onClose(); }))}>
    <div className="tabs"><button type="button" aria-pressed={!form.back} onClick={() => setForm({ ...form, back: false, partId: '' })}>{w.t('job.take')}</button><button type="button" aria-pressed={form.back} onClick={() => setForm({ ...form, back: true, partId: '' })}>{w.t('job.putBack')}</button></div>
    <Field label={w.t('part.one')}><select required value={form.partId} onChange={(e) => setForm({ ...form, partId: e.target.value })}><option value="" />{options.map((p) => <option key={p.id} value={p.id}>{p.code} {p.name}</option>)}</select></Field>
    <Field label={w.t('part.quantity')} hint={choice && w.t('part.there', { n: w.exact(form.back ? (used.get(choice.id) ?? 0) : choice.quantity), unit: choice.unit, shelf: choice.shelf || '–' })}><NumberInput required value={form.quantity} onChange={(quantity) => setForm({ ...form, quantity })} /></Field>
    <div className="actions"><button className="btn main" disabled={busy}>{w.t('common.save')}</button><button type="button" className="btn" onClick={onClose}>{w.t('common.cancel')}</button></div>{note}</form></Dialog>;
}

function CostForm({ job, act: go, onClose }: { job: WorkDetail; act: Do; onClose: () => void }) {
  const w = useWords();
  const [cost, setCost] = useState<number | null>(null);
  const [text, setText] = useState('');
  const { busy, run, note } = useAction();
  return <Dialog title={w.t('job.bill')} onClose={onClose}><form onSubmit={submit(() => run(async () => { await go({ kind: 'cost', workId: job.work.id, cost: cost!, text }, `${text}: ${w.money(cost!)}`); onClose(); }))}>
    <Field label={w.t('job.forWhat')}><input autoFocus required maxLength={200} value={text} onChange={(e) => setText(e.target.value)} /></Field><Field label={w.t('job.amount')}><MoneyInput required value={cost} onChange={setCost} /></Field>
    <div className="actions"><button className="btn main" disabled={busy}>{w.t('common.save')}</button><button type="button" className="btn" onClick={onClose}>{w.t('common.cancel')}</button></div>{note}</form></Dialog>;
}

function Edit({ job, onClose }: { job: WorkDetail; onClose: () => void }) {
  const w = useWords();
  const people = useApi<Person[]>('/people');
  const [form, setForm] = useState({ title: job.work.title, description: job.description, priority: job.work.priority, assigneeId: job.work.assigneeId ?? '', dueOn: job.work.dueOn ?? '' });
  const { busy, run, note } = useAction();
  return <Dialog title={w.t('job.plan')} onClose={onClose}><form onSubmit={submit(() => run(async () => { await call('PUT', `/work/${job.work.id}`, { ...form, assigneeId: form.assigneeId || null, dueOn: form.dueOn || null }); onClose(); }))}>
    <Field label={w.t('work.what')}><input required maxLength={160} value={form.title} onChange={(e) => setForm({ ...form, title: e.target.value })} /></Field><PlanFields value={form} onChange={(v) => setForm({ ...form, ...v })} people={people.data ?? []} />
    <Field label={w.t('work.description')}><textarea rows={4} maxLength={4000} value={form.description} onChange={(e) => setForm({ ...form, description: e.target.value })} /></Field>
    <div className="actions"><button className="btn main" disabled={busy}>{w.t('common.save')}</button><button type="button" className="btn" onClick={onClose}>{w.t('common.cancel')}</button></div>{note}</form></Dialog>;
}

export function Job() {
  const w = useWords();
  const me = useMe();
  const lead = useManages();
  const { id } = useParams();
  const pack = usePack(me);
  const waiting = useWaiting(me);
  const live = useApi<WorkDetail>(`/work/${id}`);
  const [open, setOpen] = useState<'finish' | 'wait' | 'cancel' | 'note' | 'time' | 'part' | 'cost' | 'edit' | null>(null);
  const { busy, run, fail, clear, note } = useAction();
  // What the server says, unless something done here has not reached it yet or it cannot be asked.
  const kept = pack && current(pack, waiting, id!, me);
  const pending = waiting.some((a) => a.workId === id && !a.error);
  const stored = (pending || (!live.data && live.error?.code === 'network')) && kept ? kept : null;
  const page = stored ? { ...live, data: stored, error: undefined } : live;
  const go: Do = async (action, label) => { await act(me, action, `#${page.data?.work.number} ${label}`); await live.reload(); };
  const quick = (action: Action, label: string) => run(() => go(action, label));
  return <><Link className="back" to="/jobs"><ArrowLeft />{w.t('nav.jobs')}</Link><Loaded from={page}>{(d) => {
    const j = d.work;
    const active = j.status === 'open' || j.status === 'inProgress' || j.status === 'waiting';
    const place = <HangTag code={j.assetCode} state={j.assetState} large />;
    const parts = pack?.parts ?? [];
    return <><Head title={j.title} lead={<>#{j.number} {w.t(`kind.${j.kind}`)}</>}>
        {lead && active && <button className="btn" onClick={() => setOpen('edit')}><Pencil />{w.t('job.plan')}</button>}</Head>
      <div className="two-one job-page"><div className="pile-up">
        <section className="card job-now"><div className="job-asset">{navigator.onLine ? <Link className="plain" to={`/equipment/${j.assetId}`}>{place}</Link> : place}<div><b>{j.assetName}</b><small>{d.assetLocation}</small></div></div>
          <div className="job-tags"><StatusTag status={j.status} /><PriorityMark priority={j.priority} />{j.dueOn && <span className={j.overdue ? 'bad' : 'soft'}>{w.t('work.due')} {w.day(j.dueOn)}</span>}<span className="soft">{j.assignee ?? w.t('work.nobody')}</span></div>
          {d.stopsMachine && active && j.kind !== 'repair' && <p className="hint">{w.t('job.stopsNote')}</p>}
          <div className="actions">{(j.status === 'open' || j.status === 'waiting') && <button className="btn main big" disabled={busy} onClick={() => quick({ kind: 'start', workId: j.id }, w.t('job.start'))}><Play />{w.t(j.status === 'open' ? 'job.start' : 'job.resume')}</button>}
            {j.status === 'inProgress' && <><button className="btn main big" onClick={() => setOpen('finish')}><SquareCheckBig />{w.t('job.finish')}</button><button className="btn big" onClick={() => setOpen('wait')}><CirclePause />{w.t('job.wait')}</button></>}
            {lead && active && <button className="btn quiet danger" onClick={() => setOpen('cancel')}><Ban />{w.t('job.cancel')}</button>}
            {lead && !active && <button className="btn" disabled={busy} onClick={() => quick({ kind: 'reopen', workId: j.id }, w.t('job.reopen'))}><RotateCcw />{w.t('job.reopen')}</button>}</div>{note}
        </section>
        {d.description && <section className="card"><h2>{w.t('work.description')}</h2><p className="text">{d.description}</p></section>}
        {j.status === 'done' && <section className="card"><h2>{w.t('job.result')}</h2><p className="text">{d.resolution}</p>{d.cause && <p className="soft">{w.t('job.cause')}: {d.cause}</p>}</section>}
        {d.checks.length > 0 && <section className="card"><div className="card-top"><h2>{w.t('check.list')}</h2><small>{w.t('check.progress', { n: d.checks.filter((c) => c.answer).length, all: d.checks.length })}</small></div><ol className="checks">{d.checks.map((c, i) => <CheckLine key={i} check={c} index={i} disabled={!active} onAnswer={(answer) => { clear(); return go({ kind: 'check', workId: j.id, check: i, answer }, c.text).then(() => true, (e: unknown) => { fail(e); return false; }); }} />)}</ol></section>}
      </div><div className="pile-up">
        {active && <section className="card"><h2>{w.t('job.add')}</h2><div className="adders">
          {([['note', MessageSquareText, 'job.note'], ['time', Clock, 'job.time'], ['part', Package, 'job.part'], ['cost', Receipt, 'job.bill']] as ['note' | 'time' | 'part' | 'cost', LucideIcon, Key][]).map(([k, Icon, key]) => <button key={k} className="btn" onClick={() => setOpen(k)}><Icon />{w.t(key)}</button>)}
          <label className="btn upload"><Camera />{w.t('photo.add')}<input type="file" accept="image/*" capture="environment" disabled={busy} onChange={(e) => { const f = e.target.files?.[0]; e.target.value = ''; if (f) void run(async () => go({ kind: 'photo', workId: j.id, file: await readFile(f) }, w.t('photo.one'))); }} /></label></div></section>}
        <section className="card"><div className="card-top"><h2>{w.t('job.story')}</h2>{j.cost !== null && j.cost > 0 && <b className="num">{w.money(j.cost)}</b>}</div>
          {d.entries.length === 0 ? <p className="soft">{w.t('job.nothing')}</p> : <ol className="story-list">{[...d.entries].reverse().map((e) => {
            const Icon = icons[e.kind];
            const [state, ...why] = e.text.split(': ');
            const status = state!.charAt(0).toLowerCase() + state!.slice(1);
            const part = e.part ?? parts.find((p) => p.id === e.partId)?.name ?? '';
            return <li key={e.id}><Icon /><div>{e.kind === 'status' ? <><b>{w.t(`status.${status}` as Key)}</b>{why.length > 0 && <span>{why.join(': ')}</span>}</> : e.kind === 'time' ? <><b>{w.span(e.minutes / 60)}</b>{e.text && <span>{e.text}</span>}</> : e.kind === 'part' || e.kind === 'partBack' ? <b>{w.t(e.kind === 'part' ? 'job.took' : 'job.returned', { n: w.exact(e.quantity), part })}</b> : e.kind === 'photo' ? (e.fileId ? <a href={`/api/files/${e.fileId}`} target="_blank" rel="noreferrer"><img src={`/api/files/${e.fileId}`} alt={w.t('photo.of', { name: j.assetName })} loading="lazy" /></a> : <b>{w.t('photo.waiting')}</b>) : <span>{e.text}</span>}
              <small>{e.by}, {w.moment(e.at)}</small></div>{e.cost ? <span className="num">{w.money(e.cost)}</span> : null}</li>;
          })}</ol>}</section>
      </div></div>
      {open === 'finish' && <Finish job={d} act={go} onClose={() => setOpen(null)} />}{open === 'time' && <TimeForm job={d} act={go} onClose={() => setOpen(null)} />}{open === 'part' && <PartForm job={d} act={go} onClose={() => setOpen(null)} stored={parts} />}{open === 'cost' && <CostForm job={d} act={go} onClose={() => setOpen(null)} />}{open === 'edit' && <Edit job={d} onClose={() => setOpen(null)} />}
      {open === 'note' && <Note title={w.t('job.note')} label={w.t('job.note')} onClose={() => setOpen(null)} onSave={(text) => go({ kind: 'note', workId: j.id, text }, text)} />}
      {open === 'wait' && <Note title={w.t('job.wait')} label={w.t('job.waitFor')} onClose={() => setOpen(null)} onSave={(text) => go({ kind: 'wait', workId: j.id, text }, w.t('job.wait'))} />}
      {open === 'cancel' && <Note title={w.t('job.cancel')} label={w.t('job.why')} onClose={() => setOpen(null)} onSave={(text) => go({ kind: 'cancel', workId: j.id, text }, w.t('job.cancel'))} />}
    </>;
  }}</Loaded></>;
}
