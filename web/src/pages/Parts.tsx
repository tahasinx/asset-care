import { ArrowLeft, Package, PackagePlus, Pencil, Plus, Scale } from 'lucide-react';
import { useState } from 'react';
import { Link, useParams } from 'react-router';
import { call, useApi, type Part, type PartDetail } from '../api';
import { Dialog, Field, Figure, Head, Loaded, MoneyInput, NumberInput, submit, useAction, useManages, useWords } from '../ui';

function PartForm({ part, onClose }: { part?: Part; onClose: () => void }) {
  const w = useWords();
  const [form, setForm] = useState({ code: part?.code ?? '', name: part?.name ?? '', unit: part?.unit ?? w.t('part.pcs'), shelf: part?.shelf ?? '', minimum: (part?.minimum ?? 0) as number | null, active: part?.active ?? true });
  const { busy, run, note } = useAction();
  const text = (key: 'code' | 'name' | 'unit' | 'shelf', max: number) => ({ maxLength: max, value: form[key], onChange: (e: React.ChangeEvent<HTMLInputElement>) => setForm({ ...form, [key]: e.target.value }) });
  return <Dialog title={w.t(part ? 'part.edit' : 'part.new')} onClose={onClose}><form onSubmit={submit(() => run(async () => { await call(part ? 'PUT' : 'POST', part ? `/parts/${part.id}` : '/parts', { ...form, minimum: form.minimum ?? 0 }); onClose(); }))}>
    <div className="pair"><Field label={w.t('part.code')}><input required autoFocus={!part} disabled={!!part} className="upper" {...text('code', 40)} /></Field><Field label={w.t('part.name')}><input required {...text('name', 120)} /></Field></div>
    <div className="pair"><Field label={w.t('part.unit')}><input {...text('unit', 10)} /></Field><Field label={w.t('part.shelf')}><input {...text('shelf', 40)} /></Field><Field label={w.t('part.minimum')}><NumberInput value={form.minimum} onChange={(minimum) => setForm({ ...form, minimum })} /></Field></div>
    {part && <label className="tick"><input type="checkbox" checked={form.active} onChange={(e) => setForm({ ...form, active: e.target.checked })} />{w.t('part.active')}</label>}
    <div className="actions"><button className="btn main" disabled={busy}>{w.t('common.save')}</button><button type="button" className="btn" onClick={onClose}>{w.t('common.cancel')}</button></div>{note}</form></Dialog>;
}

function StockForm({ part, kind, onClose }: { part: Part; kind: 'receive' | 'count'; onClose: () => void }) {
  const w = useWords();
  const [quantity, setQuantity] = useState<number | null>(null);
  const [unitCost, setCost] = useState<number | null>(part.averageCost);
  const { busy, run, note } = useAction();
  return <Dialog title={w.t(`part.${kind}`)} onClose={onClose}><form onSubmit={submit(() => run(async () => { await call('POST', `/parts/${part.id}/stock`, { kind, quantity, unitCost: unitCost ?? 0 }); onClose(); }))}>
    <Field label={w.t(kind === 'receive' ? 'part.arrived' : 'part.found', { unit: part.unit })} hint={w.t('part.now', { n: w.exact(part.quantity), unit: part.unit })}><NumberInput autoFocus required value={quantity} onChange={setQuantity} /></Field>
    {kind === 'receive' && <Field label={w.t('part.price', { unit: part.unit })}><MoneyInput required value={unitCost} onChange={setCost} /></Field>}
    <div className="actions"><button className="btn main" disabled={busy}>{w.t('common.save')}</button><button type="button" className="btn" onClick={onClose}>{w.t('common.cancel')}</button></div>{note}</form></Dialog>;
}

const Level = ({ part }: { part: Part }) => <span className="level" aria-hidden="true"><i className={part.low ? 'low' : ''} style={{ width: `${Math.min(100, (part.quantity / Math.max(part.minimum * 2, part.quantity, 1)) * 100)}%` }} />{part.minimum > 0 && <s style={{ left: `${(part.minimum / Math.max(part.minimum * 2, part.quantity, 1)) * 100}%` }} />}</span>;

export function Parts() {
  const w = useWords();
  const lead = useManages();
  const list = useApi<Part[]>('/parts');
  const [adding, setAdding] = useState(false);
  return <><Head title={w.t('nav.parts')} lead={w.t('part.lead')}>{lead && <button className="btn main" onClick={() => setAdding(true)}><Plus />{w.t('part.new')}</button>}</Head>
    <section className="card flush"><Loaded from={list}>{(rows) => rows.length === 0 ? <div className="empty"><Package /><p>{w.t('part.none')}</p></div> : <div className="scroll"><table className="cards"><thead><tr><th>{w.t('part.one')}</th><th>{w.t('part.shelf')}</th><th>{w.t('part.stock')}</th><th className="num">{w.t('part.minimum')}</th>{lead && <><th className="num">{w.t('part.average')}</th><th className="num">{w.t('part.value')}</th></>}</tr></thead>
      <tbody>{rows.map((p) => <tr key={p.id} className={p.active ? '' : 'faded'}><td className="main-cell"><Link to={`/parts/${p.id}`}><b>{p.name}</b></Link><small>{p.code}</small></td><td>{p.shelf || '–'}</td><td className="stock"><b className={p.low ? 'bad' : ''}>{w.exact(p.quantity)} {p.unit}</b><Level part={p} />{p.low && <small className="bad">{w.t('part.low')}</small>}</td><td className="num">{w.exact(p.minimum)}</td>{lead && <><td className="num">{w.money(p.averageCost!)}</td><td className="num">{w.round(p.value!)}</td></>}</tr>)}</tbody></table></div>}</Loaded></section>
    {adding && <PartForm onClose={() => setAdding(false)} />}</>;
}

export function PartPage() {
  const w = useWords();
  const lead = useManages();
  const { id } = useParams();
  const page = useApi<PartDetail>(`/parts/${id}`);
  const [open, setOpen] = useState<'edit' | 'receive' | 'count' | null>(null);
  return <><Link className="back" to="/parts"><ArrowLeft />{w.t('nav.parts')}</Link><Loaded from={page}>{({ part: p, moves }) => <>
    <Head title={p.name} lead={p.code}>{lead && <><button className="btn" onClick={() => setOpen('edit')}><Pencil />{w.t('common.edit')}</button><button className="btn" onClick={() => setOpen('count')}><Scale />{w.t('part.count')}</button><button className="btn main" onClick={() => setOpen('receive')}><PackagePlus />{w.t('part.receive')}</button></>}</Head>
    <dl className="figures"><Figure label={w.t('part.stock')} value={`${w.exact(p.quantity)} ${p.unit}`} tone={p.low ? 'bad' : undefined} more={p.low ? w.t('part.low') : undefined} /><Figure label={w.t('part.minimum')} value={w.exact(p.minimum)} /><Figure label={w.t('part.shelf')} value={p.shelf || '–'} />{lead && <Figure label={w.t('part.average')} value={w.money(p.averageCost!)} more={w.t('part.valueIs', { value: w.round(p.value!) })} />}</dl>
    <section className="card flush"><div className="card-top"><h2>{w.t('part.moves')}</h2></div>{moves.length === 0 ? <p className="empty">{w.t('part.noMoves')}</p> : <div className="scroll"><table><thead><tr><th>{w.t('common.when')}</th><th>{w.t('common.what')}</th><th className="num">{w.t('part.change')}</th><th className="num">{w.t('part.after')}</th><th>{w.t('common.who')}</th></tr></thead>
      <tbody>{moves.map((m, i) => <tr key={i}><td>{w.moment(m.at)}</td><td>{w.t(`move.${m.kind}`)}{m.workId && <> <Link to={`/jobs/${m.workId}`}>#{m.work}</Link></>}</td><td className="num">{m.quantity > 0 ? '+' : ''}{w.exact(m.quantity)}</td><td className="num">{w.exact(m.after)}</td><td>{m.by}</td></tr>)}</tbody></table></div>}</section>
    {open === 'edit' && <PartForm part={p} onClose={() => setOpen(null)} />}{(open === 'receive' || open === 'count') && <StockForm part={p} kind={open} onClose={() => setOpen(null)} />}</>}</Loaded></>;
}
