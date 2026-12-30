import { CalendarClock, Plus, Trash2 } from 'lucide-react';
import { useState } from 'react';
import { Link } from 'react-router';
import { call, useApi, type Asset, type Check, type Interval, type Person, type Schedule } from '../api';
import { HangTag } from '../Tag';
import { Dialog, Field, Head, Loaded, NumberInput, submit, useAction, useManages, useWords } from '../ui';

export function ChecksEditor({ checks, onChange }: { checks: Check[]; onChange: (c: Check[]) => void }) {
  const w = useWords();
  const set = (i: number, part: Partial<Check>) => onChange(checks.map((c, n) => (n === i ? { ...c, ...part } : c)));
  return <fieldset><legend>{w.t('check.list')}</legend>
    {checks.map((c, i) => <div key={i} className="check-row">
      <Field label={w.t('check.text')}><input required maxLength={200} value={c.text} onChange={(e) => set(i, { text: e.target.value })} /></Field>
      <Field label={w.t('check.kind')}><select value={c.kind} onChange={(e) => set(i, { kind: e.target.value as Check['kind'], min: null, max: null, unit: null })}>{(['tick', 'number', 'text'] as const).map((k) => <option key={k} value={k}>{w.t(k === 'text' ? 'check.words' : `check.${k}`)}</option>)}</select></Field>
      {c.kind === 'number' && <><Field label={w.t('check.min')}><NumberInput min={undefined} value={c.min} onChange={(min) => set(i, { min })} /></Field><Field label={w.t('check.max')}><NumberInput min={undefined} value={c.max} onChange={(max) => set(i, { max })} /></Field><Field label={w.t('part.unit')}><input maxLength={10} value={c.unit ?? ''} onChange={(e) => set(i, { unit: e.target.value })} /></Field></>}
      <label className="tick"><input type="checkbox" checked={c.required} onChange={(e) => set(i, { required: e.target.checked })} />{w.t('check.required')}</label>
      <button type="button" className="btn quiet square" aria-label={w.t('check.remove', { text: c.text })} onClick={() => onChange(checks.filter((_, n) => n !== i))}><Trash2 /></button>
    </div>)}
    <button type="button" className="link" onClick={() => onChange([...checks, { text: '', kind: 'tick', required: true, unit: null, min: null, max: null, answer: null }])}><Plus />{w.t('check.add')}</button>
  </fieldset>;
}

export function every(w: ReturnType<typeof useWords>, s: Pick<Schedule, 'every' | 'unit' | 'everyMeter' | 'meterUnit'>) {
  const parts = [s.every !== null && (s.every === 1 ? w.t(`every.one.${s.unit}`) : w.t(`every.${s.unit}`, { n: s.every })), s.everyMeter !== null && w.t('every.meter', { n: s.everyMeter, unit: s.meterUnit })].filter(Boolean);
  return parts.join(` ${w.t('every.or')} `);
}

export function ScheduleForm({ schedule, asset, onClose }: { schedule?: Schedule; asset?: string; onClose: () => void }) {
  const w = useWords();
  const assets = useApi<Asset[]>('/assets');
  const people = useApi<Person[]>('/people');
  const [form, setForm] = useState({ assetId: schedule?.assetId ?? asset ?? '', title: schedule?.title ?? '', description: schedule?.description ?? '', every: schedule ? schedule.every : 1, unit: schedule?.unit ?? ('month' as Interval), everyMeter: schedule?.everyMeter ?? null, lastOn: schedule?.lastOn ?? '', lastMeter: schedule?.lastMeter ?? null, leadDays: schedule?.leadDays ?? 7, assigneeId: schedule?.assigneeId ?? '', stopsMachine: schedule?.stopsMachine ?? false, active: schedule?.active ?? true });
  const [checks, setChecks] = useState<Check[]>(schedule?.checks ?? []);
  const { busy, run, note } = useAction();
  const unit = assets.data?.find((a) => a.id === form.assetId)?.meterUnit ?? schedule?.meterUnit ?? '';
  const save = () => run(async () => { await call(schedule ? 'PUT' : 'POST', schedule ? `/schedules/${schedule.id}` : '/schedules', { ...form, leadDays: form.leadDays ?? 0, assigneeId: form.assigneeId || null, lastOn: form.lastOn || null, checks }); onClose(); });
  return <Dialog title={w.t(schedule ? 'schedule.edit' : 'schedule.new')} onClose={onClose} wide><form onSubmit={submit(save)}>
    <div className="pair">
      <Field label={w.t('work.what')}><input autoFocus required maxLength={160} value={form.title} onChange={(e) => setForm({ ...form, title: e.target.value })} /></Field>
      <Field label={w.t('asset.one')}><select required disabled={!!schedule} value={form.assetId} onChange={(e) => setForm({ ...form, assetId: e.target.value, everyMeter: null })}><option value="" />{assets.data?.map((a) => <option key={a.id} value={a.id}>{a.code} {a.name}</option>)}</select></Field>
    </div>
    <div className="pair">
      <Field label={w.t('schedule.every')}><NumberInput step={1} min={1} value={form.every} onChange={(v) => setForm({ ...form, every: v })} /></Field>
      <Field label={w.t('schedule.unit')}><select value={form.unit} onChange={(e) => setForm({ ...form, unit: e.target.value as Interval })}>{(['day', 'week', 'month', 'year'] as const).map((u) => <option key={u} value={u}>{w.t(`unit.${u}`)}</option>)}</select></Field>
      {unit && <Field label={w.t('schedule.everyMeter', { unit })}><NumberInput value={form.everyMeter} onChange={(v) => setForm({ ...form, everyMeter: v })} /></Field>}
    </div>
    <p className="soft">{w.t(unit ? 'schedule.firstWins' : 'schedule.noMeter')}</p>
    <div className="pair">
      <Field label={w.t('schedule.last')}><input type="date" value={form.lastOn} onChange={(e) => setForm({ ...form, lastOn: e.target.value })} /></Field>
      {unit && form.everyMeter !== null && <Field label={w.t('schedule.lastMeter', { unit })}><NumberInput value={form.lastMeter} onChange={(v) => setForm({ ...form, lastMeter: v })} /></Field>}
      <Field label={w.t('schedule.lead')}><NumberInput step={1} value={form.leadDays} onChange={(v) => setForm({ ...form, leadDays: v as number })} /></Field>
      <Field label={w.t('work.assignee')}><select value={form.assigneeId} onChange={(e) => setForm({ ...form, assigneeId: e.target.value })}><option value="">{w.t('work.nobody')}</option>{people.data?.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}</select></Field>
    </div>
    <Field label={w.t('work.description')}><textarea rows={2} maxLength={4000} value={form.description} onChange={(e) => setForm({ ...form, description: e.target.value })} /></Field>
    <div className="ticks"><label className="tick"><input type="checkbox" checked={form.stopsMachine} onChange={(e) => setForm({ ...form, stopsMachine: e.target.checked })} />{w.t('work.stops')}</label>
      <label className="tick"><input type="checkbox" checked={form.active} onChange={(e) => setForm({ ...form, active: e.target.checked })} />{w.t('schedule.active')}</label></div>
    <ChecksEditor checks={checks} onChange={setChecks} />
    <div className="actions"><button className="btn main" disabled={busy}>{w.t('common.save')}</button><button type="button" className="btn" onClick={onClose}>{w.t('common.cancel')}</button></div>{note}
  </form></Dialog>;
}

export function ScheduleRows({ rows, onEdit, hideAsset }: { rows: Schedule[]; onEdit?: (s: Schedule) => void; hideAsset?: boolean }) {
  const w = useWords();
  const today = new Date().toISOString().slice(0, 10);
  return <div className="scroll"><table className="cards"><thead><tr><th>{w.t('schedule.next')}</th><th>{w.t('schedule.what')}</th>{!hideAsset && <th>{w.t('asset.one')}</th>}<th>{w.t('schedule.rhythm')}</th><th>{w.t('schedule.last')}</th>{onEdit && <th />}</tr></thead>
    <tbody>{rows.map((s) => <tr key={s.id} className={s.active ? '' : 'faded'}>
      <td>{!s.active ? w.t('schedule.paused') : s.dueOn ? <b className={s.dueOn <= today ? 'bad' : ''}>{w.fullDay(s.dueOn)}</b> : '–'}</td>
      <td className="main-cell"><b>{s.title}</b><small>{s.checks.length > 0 && w.t('schedule.checks', { n: s.checks.length })}</small></td>
      {!hideAsset && <td><Link to={`/equipment/${s.assetId}`} className="plain"><HangTag code={s.assetCode} /></Link></td>}<td>{every(w, s)}</td><td>{w.day(s.lastOn)}</td>
      {onEdit && <td className="end"><button className="btn" onClick={() => onEdit(s)}>{w.t('common.edit')}</button></td>}</tr>)}</tbody></table></div>;
}

export function Schedules() {
  const w = useWords();
  const lead = useManages();
  const list = useApi<Schedule[]>('/schedules');
  const [editing, setEditing] = useState<Schedule | 'new' | null>(null);
  return <><Head title={w.t('nav.schedules')} lead={w.t('schedule.lead2')}>{lead && <button className="btn main" onClick={() => setEditing('new')}><Plus />{w.t('schedule.new')}</button>}</Head>
    <section className="card flush"><Loaded from={list}>{(rows) => rows.length === 0 ? <div className="empty"><CalendarClock /><p>{w.t('schedule.none')}</p></div> : <ScheduleRows rows={rows} onEdit={lead ? setEditing : undefined} />}</Loaded></section>
    {editing && <ScheduleForm schedule={editing === 'new' ? undefined : editing} onClose={() => setEditing(null)} />}</>;
}
