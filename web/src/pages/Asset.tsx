import { ArrowLeft, CircleAlert, FileText, Gauge, Pencil, Plus, Printer, QrCode, RotateCcw, Trash2, TriangleAlert, Upload } from 'lucide-react';
import QRCode from 'qrcode';
import { useEffect, useState } from 'react';
import { Link, useParams } from 'react-router';
import { call, readFile, useApi, type AssetDetail, type FileView, type Label, type Schedule } from '../api';
import { act } from '../offline';
import { Crit, HangTag } from '../Tag';
import { Dialog, Field, Figure, Head, Loaded, NumberInput, submit, useAction, useManages, useMe, useWords } from '../ui';
import { AssetForm } from './Equipment';
import { ReportFault } from './Faults';
import { ScheduleForm, ScheduleRows } from './Schedules';
import { NewWork, WorkTable } from './Work';

export function Qr({ token, code }: { token: string; code: string }) {
  const w = useWords();
  const [src, setSrc] = useState('');
  useEffect(() => { void QRCode.toDataURL(`${location.origin}/l/${token}`, { margin: 1, width: 320, errorCorrectionLevel: 'M' }).then(setSrc); }, [token]);
  return src ? <img className="qr" src={src} alt={w.t('label.alt', { code })} /> : <span className="qr" />;
}

function LabelCard({ label }: { label: Label }) {
  const w = useWords();
  return <li className="label-card"><i className="hole" /><Qr token={label.token} code={label.code} /><div><b>{label.code}</b><span>{label.name}</span><small>{label.location}</small><strong>{w.t('label.call')}</strong></div></li>;
}

export function Labels() {
  const w = useWords();
  const list = useApi<Label[]>('/labels');
  const [only, setOnly] = useState<string[] | null>(null);
  return <><Head title={w.t('label.many')} lead={w.t('label.lead')}><button className="btn main" onClick={() => window.print()}><Printer />{w.t('label.print')}</button></Head>
    <Loaded from={list}>{(rows) => rows.length === 0 ? <p className="empty">{w.t('asset.none')}</p> : <>
      <div className="ticks no-print">{rows.map((r) => { const on = !only || only.includes(r.id); return <label key={r.id} className="tick"><input type="checkbox" checked={on} onChange={() => setOnly((o) => { const now = o ?? rows.map((x) => x.id); return on ? now.filter((x) => x !== r.id) : [...now, r.id]; })} />{r.code}</label>; })}</div>
      <ul className="labels">{rows.filter((r) => !only || only.includes(r.id)).map((r) => <LabelCard key={r.id} label={r} />)}</ul></>}</Loaded></>;
}

function MeterDialog({ a, onClose }: { a: AssetDetail['asset']; onClose: () => void }) {
  const w = useWords();
  const me = useMe();
  const [value, setValue] = useState<number | null>(null);
  const { busy, run, note } = useAction();
  return <Dialog title={w.t('meter.new')} onClose={onClose}><form onSubmit={submit(() => run(async () => { await act(me, { kind: 'meter', assetId: a.id, value: value! }, `${a.code}: ${value} ${a.meterUnit}`); onClose(); }))}>
    <Field label={w.t('meter.value', { unit: a.meterUnit })} hint={w.t('meter.last', { n: w.exact(a.meterValue) })}><NumberInput autoFocus required value={value} onChange={setValue} /></Field>
    <div className="actions"><button className="btn main" disabled={busy}>{w.t('common.save')}</button><button type="button" className="btn" onClick={onClose}>{w.t('common.cancel')}</button></div>{note}</form></Dialog>;
}

function MeterCurve({ readings, unit }: { readings: AssetDetail['readings']; unit: string }) {
  const w = useWords();
  if (readings.length < 2) return <p className="soft">{w.t('meter.few')}</p>;
  const [first, last] = [readings[0]!, readings[readings.length - 1]!];
  const [t0, t1] = [Date.parse(first.at), Date.parse(last.at)];
  const range = last.value - first.value || 1;
  const points = readings.map((r) => [((Date.parse(r.at) - t0) / (t1 - t0 || 1)) * 280 + 10, 100 - ((r.value - first.value) / range) * 85] as const);
  return <figure className="curve"><svg viewBox="0 0 300 126" role="img" aria-label={w.t('meter.alt', { from: w.n(Math.round(first.value)), to: w.n(Math.round(last.value)), unit })}>
    <path d={`M10 100H290`} className="base" /><path d={`M${points.map((p) => p.join(' ')).join('L')}`} className="run" />{points.map((p, i) => <circle key={i} cx={p[0]} cy={p[1]} r="4"><title>{`${w.day(readings[i]!.at)}: ${w.n(readings[i]!.value)} ${unit}`}</title></circle>)}
    <text x="10" y="120">{w.day(first.at)}</text><text x="290" y="120" textAnchor="end">{w.day(last.at)}</text></svg></figure>;
}

export function Files({ files, onDelete }: { files: FileView[]; onDelete?: (f: FileView) => void }) {
  const w = useWords();
  return <ul className="files">{files.map((f) => <li key={f.id}><a href={`/api/files/${f.id}`} target="_blank" rel="noreferrer">{f.type.startsWith('image/') ? <img src={`/api/files/${f.id}`} alt="" loading="lazy" /> : <FileText />}<span><b>{f.name}</b><small>{w.t('file.size', { n: Math.max(1, Math.round(f.size / 1024)) })}</small></span></a>
    {onDelete && <button className="btn quiet square" aria-label={`${w.t('common.remove')}: ${f.name}`} onClick={() => onDelete(f)}><Trash2 /></button>}</li>)}</ul>;
}

export function AssetPage() {
  const w = useWords();
  const lead = useManages();
  const { id } = useParams();
  const page = useApi<AssetDetail>(`/assets/${id}`);
  const [open, setOpen] = useState<'edit' | 'work' | 'schedule' | 'meter' | 'fault' | 'label' | 'retire' | Schedule | null>(null);
  const { busy, run, note } = useAction();
  const close = () => setOpen(null);
  return <Loaded from={page}>{(d) => {
    const a = d.asset;
    const facts: [string, string][] = ([[w.t('asset.maker'), [d.maker, d.model].filter(Boolean).join(' ')], [w.t('asset.serial'), d.serial], [w.t('asset.bought'), d.boughtOn ? w.fullDay(d.boughtOn) : ''], [w.t('asset.price'), d.price ? w.round(d.price) : ''], [w.t('asset.book'), d.worth && d.price ? w.round(d.worth.bookValue) : ''], [w.t('asset.life'), d.lifeYears ? w.n(d.lifeYears) : '']] as [string, string][]).filter(([, v]) => v);
    return <><Link className="back" to="/equipment"><ArrowLeft />{w.t('nav.equipment')}</Link>
      <header className="asset-head"><HangTag code={a.code} state={a.state} large /><div><h1>{a.name}</h1><p className="soft">{[a.location, a.category].filter(Boolean).join(', ')}</p><Crit level={a.criticality} /></div>
        <div className="actions">{a.state !== 'retired' && <><button className="btn" onClick={() => setOpen('fault')}><TriangleAlert />{w.t('fault.new')}</button>{a.meterUnit && <button className="btn" onClick={() => setOpen('meter')}><Gauge />{w.t('meter.new')}</button>}<button className="btn main" onClick={() => setOpen('work')}><Plus />{w.t('work.new')}</button></>}</div></header>
      {note}
      {d.worth?.considerReplacing && <p className="hint"><CircleAlert /><span>{w.t('asset.replace', { share: w.percent(d.worth.costShare ?? 0), age: d.worth.ageYears })}</span></p>}
      <dl className="figures">
        <Figure label={w.t('rep.availability')} value={w.percent(d.lastYear.availability)} more={w.t('asset.lastYear')} />
        <Figure label={w.t('rep.failures')} value={w.n(d.lastYear.failures)} more={w.t('rep.stoodStill', { time: w.span(d.lastYear.downHours) })} />
        <Figure label={w.t('rep.between')} value={d.lastYear.hoursBetweenFailures === null ? '–' : w.span(d.lastYear.hoursBetweenFailures)} />
        <Figure label={w.t('rep.repair')} value={d.lastYear.hoursToRepair === null ? '–' : w.span(d.lastYear.hoursToRepair)} />
        {d.costLastYear !== null && <Figure label={w.t('asset.upkeep')} value={w.round(d.costLastYear)} more={w.t('asset.lastYear')} />}
      </dl>
      <div className="two-one"><div className="pile-up">
        <section className="card flush"><div className="card-top"><h2>{w.t('nav.work')}</h2></div><WorkTable rows={d.work.slice(0, 12)} brief hideAsset /></section>
        <section className="card flush"><div className="card-top"><h2>{w.t('nav.schedules')}</h2>{lead && a.state !== 'retired' && <button className="btn" onClick={() => setOpen('schedule')}><Plus />{w.t('schedule.new')}</button>}</div>{d.schedules.length ? <ScheduleRows rows={d.schedules} hideAsset onEdit={lead ? setOpen : undefined} /> : <p className="empty">{w.t('schedule.none')}</p>}</section>
        <section className="card"><h2>{w.t('asset.stops')}</h2>{d.outages.length === 0 ? <p className="soft">{w.t('asset.noStops')}</p> : <ul className="rows">{d.outages.map((o, i) => <li key={i}><div><b>{w.moment(o.from)}</b><small>{w.t(o.planned ? 'asset.planned' : 'asset.unplanned')}{o.work && ` #${o.work}`}</small></div><span className={o.to ? '' : 'bad'}>{o.to ? w.span((Date.parse(o.to) - Date.parse(o.from)) / 3_600_000) : w.t('asset.still')}</span></li>)}</ul>}</section>
      </div><div className="pile-up">
        {(facts.length > 0 || d.notes) && <section className="card"><h2>{w.t('asset.about')}</h2><dl className="facts">{facts.map(([k, v]) => <div key={k}><dt>{k}</dt><dd>{v}</dd></div>)}</dl>{d.notes && <p className="text">{d.notes}</p>}</section>}
        {a.meterUnit && <section className="card"><div className="card-top"><h2>{w.t('meter.title')}</h2><b className="num">{w.n(a.meterValue)} {a.meterUnit}</b></div><MeterCurve readings={d.readings} unit={a.meterUnit} />{d.meterPerDay > 0 && <p className="soft">{w.t('meter.perDay', { n: d.meterPerDay, unit: a.meterUnit })}</p>}</section>}
        <section className="card"><h2>{w.t('file.many')}</h2>{d.files.length === 0 && <p className="soft">{w.t('file.none')}</p>}<Files files={d.files} onDelete={lead ? (f) => run(async () => { await call('DELETE', `/files/${f.id}`); }) : undefined} />
          {lead && <label className="btn upload"><Upload />{w.t('file.add')}<input type="file" accept="image/jpeg,image/png,image/webp,application/pdf" disabled={busy} onChange={(e) => { const f = e.target.files?.[0]; e.target.value = ''; if (f) void run(async () => { await call('POST', `/assets/${a.id}/files`, await readFile(f)); }); }} /></label>}</section>
        {lead && <section className="card"><h2>{w.t('asset.manage')}</h2><div className="actions">{d.labelToken && a.state !== 'retired' && <button className="btn" onClick={() => setOpen('label')}><QrCode />{w.t('label.one')}</button>}<button className="btn" onClick={() => setOpen('edit')}><Pencil />{w.t('common.edit')}</button>
          {a.state === 'retired' ? <button className="btn" disabled={busy} onClick={() => run(() => call('POST', `/assets/${a.id}/retire`, { retired: false }).then(() => undefined))}><RotateCcw />{w.t('asset.return')}</button> : <button className="btn danger" onClick={() => setOpen('retire')}>{w.t('asset.retire')}</button>}</div></section>}
      </div></div>
      {open === 'edit' && <AssetForm asset={d} onClose={close} />}{open === 'work' && <NewWork asset={a.id} onClose={close} />}{open === 'schedule' && <ScheduleForm asset={a.id} onClose={close} />}{open === 'meter' && <MeterDialog a={a} onClose={close} />}
      {open === 'fault' && <ReportFault asset={a.id} onClose={close} />}{open && typeof open === 'object' && <ScheduleForm schedule={open} onClose={close} />}
      {open === 'retire' && <Dialog title={w.t('asset.retireTitle', { code: a.code })} onClose={close}><p className="soft">{w.t('asset.retireText')}</p><div className="actions"><button className="btn danger" disabled={busy} onClick={() => run(async () => { await call('POST', `/assets/${a.id}/retire`, { retired: true }); close(); })}>{w.t('asset.retire')}</button><button className="btn" onClick={close}>{w.t('common.cancel')}</button></div>{note}</Dialog>}
      {open === 'label' && d.labelToken && <Dialog title={w.t('label.one')} onClose={close}><ul className="labels"><LabelCard label={{ id: a.id, code: a.code, name: a.name, location: a.location, token: d.labelToken }} /></ul><p className="soft">{w.t('label.newText')}</p>
        <div className="actions"><Link className="btn main" to="/labels"><Printer />{w.t('label.print')}</Link><button className="btn" disabled={busy} onClick={() => run(async () => { await call('POST', `/assets/${a.id}/label`); return w.t('label.renewed'); })}><RotateCcw />{w.t('label.new')}</button><button className="btn" onClick={close}>{w.t('common.close')}</button></div>{note}</Dialog>}
    </>;
  }}</Loaded>;
}
