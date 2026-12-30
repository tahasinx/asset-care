import { ChevronDown, Cog, MapPin, Pencil, Plus, QrCode, Search, Trash2 } from 'lucide-react';
import { useState } from 'react';
import { Link, useNavigate } from 'react-router';
import { call, useApi, type Asset, type AssetDetail, type Criticality, type Place } from '../api';
import { Crit, HangTag } from '../Tag';
import { Dialog, Field, Head, hoursSince, Loaded, MoneyInput, NumberInput, submit, useAction, useManages, useWords } from '../ui';

export function AssetForm({ asset, onClose }: { asset?: AssetDetail; onClose: () => void }) {
  const w = useWords();
  const go = useNavigate();
  const places = useApi<Place[]>('/locations');
  const a = asset?.asset;
  const [form, setForm] = useState({ code: a?.code ?? '', name: a?.name ?? '', locationId: asset?.locationId ?? '', category: a?.category ?? '', maker: asset?.maker ?? '', model: asset?.model ?? '', serial: asset?.serial ?? '', boughtOn: asset?.boughtOn ?? '', price: asset?.price ?? null, lifeYears: asset?.lifeYears ?? null, criticality: a?.criticality ?? ('medium' as Criticality), meterUnit: a?.meterUnit ?? '', notes: asset?.notes ?? '' });
  const { busy, run, note } = useAction();
  const text = (key: 'name' | 'category' | 'maker' | 'model' | 'serial', max: number) => ({ maxLength: max, value: form[key], onChange: (e: React.ChangeEvent<HTMLInputElement>) => setForm({ ...form, [key]: e.target.value }) });
  const save = () => run(async () => {
    const id = await call<string>(a ? 'PUT' : 'POST', a ? `/assets/${a.id}` : '/assets', { ...form, price: form.price ?? 0, locationId: form.locationId || null, boughtOn: form.boughtOn || null });
    onClose(); if (!a) void go(`/equipment/${id}`);
  });
  return <Dialog title={w.t(a ? 'asset.edit' : 'asset.new')} onClose={onClose} wide><form onSubmit={submit(save)}>
    <div className="pair">
      <Field label={w.t('asset.code')} hint={a ? undefined : w.t('asset.codeHint')}><input autoFocus={!a} required disabled={!!a} maxLength={40} className="upper" value={form.code} onChange={(e) => setForm({ ...form, code: e.target.value })} /></Field>
      <Field label={w.t('asset.name')}><input required {...text('name', 120)} /></Field>
    </div>
    <div className="pair">
      <Field label={w.t('asset.location')}><select value={form.locationId} onChange={(e) => setForm({ ...form, locationId: e.target.value })}><option value="" />{places.data?.map((p) => <option key={p.id} value={p.id}>{p.path}</option>)}</select></Field>
      <Field label={w.t('asset.category')}><input {...text('category', 60)} /></Field>
      <Field label={w.t('asset.criticality')}><select value={form.criticality} onChange={(e) => setForm({ ...form, criticality: e.target.value as Criticality })}>{(['low', 'medium', 'high'] as const).map((l) => <option key={l} value={l}>{w.t(`level.${l}`)}</option>)}</select></Field>
    </div>
    <div className="pair"><Field label={w.t('asset.maker')}><input {...text('maker', 80)} /></Field><Field label={w.t('asset.model')}><input {...text('model', 80)} /></Field><Field label={w.t('asset.serial')}><input {...text('serial', 80)} /></Field></div>
    <div className="pair">
      <Field label={w.t('asset.bought')}><input type="date" value={form.boughtOn} onChange={(e) => setForm({ ...form, boughtOn: e.target.value })} /></Field>
      <Field label={w.t('asset.price')}><MoneyInput value={form.price} onChange={(price) => setForm({ ...form, price })} /></Field>
      <Field label={w.t('asset.life')}><NumberInput step={1} min={1} value={form.lifeYears} onChange={(lifeYears) => setForm({ ...form, lifeYears })} /></Field>
      <Field label={w.t('asset.meter')} hint={w.t('asset.meterHint')}><input maxLength={10} value={form.meterUnit} onChange={(e) => setForm({ ...form, meterUnit: e.target.value })} /></Field>
    </div>
    <Field label={w.t('asset.notes')}><textarea rows={3} maxLength={2000} value={form.notes} onChange={(e) => setForm({ ...form, notes: e.target.value })} /></Field>
    <div className="actions"><button className="btn main" disabled={busy}>{w.t('common.save')}</button><button type="button" className="btn" onClick={onClose}>{w.t('common.cancel')}</button></div>{note}
  </form></Dialog>;
}

function Places({ onClose }: { onClose: () => void }) {
  const w = useWords();
  const places = useApi<Place[]>('/locations');
  const [form, setForm] = useState({ id: '', name: '', parentId: '' });
  const { busy, run, note } = useAction();
  return <Dialog title={w.t('place.many')} onClose={onClose}>
    <ul className="rows">{places.data?.map((p) => <li key={p.id}><div><b>{p.path}</b><small>{w.t('place.assets', { n: p.assets })}</small></div>
      <span className="actions tight"><button className="btn quiet square" aria-label={`${w.t('common.edit')}: ${p.path}`} onClick={() => setForm({ id: p.id, name: p.name, parentId: p.parentId ?? '' })}><Pencil /></button>
        <button className="btn quiet square" aria-label={`${w.t('common.remove')}: ${p.path}`} disabled={busy} onClick={() => run(async () => { await call('DELETE', `/locations/${p.id}`); })}><Trash2 /></button></span></li>)}</ul>
    <form onSubmit={submit(() => run(async () => { await call(form.id ? 'PUT' : 'POST', form.id ? `/locations/${form.id}` : '/locations', { name: form.name, parentId: form.parentId || null }); setForm({ id: '', name: '', parentId: form.parentId }); }))}>
      <div className="pair"><Field label={w.t(form.id ? 'place.rename' : 'place.new')}><input required maxLength={80} value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} /></Field>
        <Field label={w.t('place.inside')}><select value={form.parentId} onChange={(e) => setForm({ ...form, parentId: e.target.value })}><option value="">{w.t('place.top')}</option>{places.data?.filter((p) => p.id !== form.id).map((p) => <option key={p.id} value={p.id}>{p.path}</option>)}</select></Field></div>
      <div className="actions"><button className="btn main" disabled={busy}>{w.t(form.id ? 'common.save' : 'common.add')}</button><button type="button" className="btn" onClick={onClose}>{w.t('common.close')}</button></div>{note}
    </form></Dialog>;
}

export function Equipment() {
  const w = useWords();
  const lead = useManages();
  const [retired, setRetired] = useState(false);
  const [find, setFind] = useState('');
  const [open, setOpen] = useState<'new' | 'places' | null>(null);
  const list = useApi<Asset[]>(`/assets?retired=${retired}`);
  const words = find.trim().toLowerCase().split(/\s+/);
  const matches = (a: Asset) => words.every((x) => `${a.code} ${a.name} ${a.category} ${a.location}`.toLowerCase().includes(x));
  return <><Head title={w.t('nav.equipment')} lead={w.t('asset.lead')}>{lead && <><button className="btn" onClick={() => setOpen('places')}><MapPin />{w.t('place.many')}</button><Link className="btn" to="/labels"><QrCode />{w.t('label.many')}</Link><button className="btn main" onClick={() => setOpen('new')}><Plus />{w.t('asset.new')}</button></>}</Head>
    <div className="filters"><label className="find"><Search /><input type="search" value={find} placeholder={w.t('asset.find')} aria-label={w.t('asset.find')} onChange={(e) => setFind(e.target.value)} /></label>
      <div className="tabs"><button aria-pressed={!retired} onClick={() => setRetired(false)}>{w.t('asset.inUse')}</button><button aria-pressed={retired} onClick={() => setRetired(true)}>{w.t('state.retired')}</button></div></div>
    <Loaded from={list}>{(all) => {
      const rows = all.filter(matches);
      if (rows.length === 0) return <div className="card empty"><Cog /><p>{w.t(all.length === 0 && !retired ? 'asset.none' : 'asset.noMatch')}</p></div>;
      const groups = [...rows.reduce((all, a) => all.set(a.location, [...(all.get(a.location) ?? []), a]), new Map<string, Asset[]>())].sort(([a], [b]) => a.localeCompare(b));
      return <>{groups.map(([place, assets]) => <details key={place} open className="place"><summary><ChevronDown /><b>{place || w.t('place.none')}</b><small>{w.n(assets.length)}</small></summary>
        <ul>{assets.map((a) => <li key={a.id}><Link to={`/equipment/${a.id}`}><HangTag code={a.code} state={a.state} /><span className="who-is"><b>{a.name}</b><small>{a.category}</small></span>
          <span className="meter">{a.meterUnit && <>{w.n(Math.round(a.meterValue))} {a.meterUnit}</>}</span><Crit level={a.criticality} />
          <span className={a.state === 'down' ? 'bad' : 'soft'}>{a.downSince ? w.t('asset.downFor', { time: w.span(hoursSince(a.downSince)) }) : a.openWork > 0 ? w.t('asset.openWork', { n: a.openWork }) : ''}</span></Link></li>)}</ul></details>)}</>;
    }}</Loaded>
    {open === 'new' && <AssetForm onClose={() => setOpen(null)} />}{open === 'places' && <Places onClose={() => setOpen(null)} />}</>;
}
