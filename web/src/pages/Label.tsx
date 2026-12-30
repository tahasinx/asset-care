import { CircleCheck, LogIn } from 'lucide-react';
import { useContext, useState } from 'react';
import { Link, Navigate, useParams } from 'react-router';
import { call, useApi, type Asset, type FileInput, type PublicAsset } from '../api';
import { Preferences } from '../Preferences';
import { Mark } from '../Shell';
import { HangTag } from '../Tag';
import { AppContext, Field, Loaded, submit, useAction, useWords } from '../ui';
import { PhotoPick } from './Faults';

/** What opens when somebody scans the label on a machine. People of the company go on to the machine itself. */
export function LabelPage() {
  const w = useWords();
  const { me } = useContext(AppContext);
  const { token } = useParams();
  const page = useApi<PublicAsset>(`/label/${token}`);
  const crew = me && me.role !== 'reporter' && me.role !== 'platform';
  const mine = useApi<Asset[]>(crew ? '/assets' : null);
  const known = page.data && page.data.company === me?.company?.name ? mine.data?.find((a) => a.code === page.data!.code) : undefined;
  if (known) return <Navigate to={`/equipment/${known.id}`} replace />;
  return <div className="public"><header><Link className="brand" to="/"><Mark /><b>{w.t('app.name')}</b></Link><span className="gap" /><Preferences /></header>
    <main><Loaded from={page}>{(a) => <Form asset={a} token={token!} />}</Loaded>{!me && <p className="soft"><Link className="link" to="/login"><LogIn />{w.t('label.staff')}</Link></p>}</main></div>;
}

function Form({ asset, token }: { asset: PublicAsset; token: string }) {
  const w = useWords();
  const [form, setForm] = useState({ text: '', name: '', contact: '', stopsMachine: false });
  const [photo, setPhoto] = useState<FileInput | null>(null);
  const [sent, setSent] = useState(false);
  const { busy, run, note } = useAction();
  return <><div className="asset-head"><HangTag code={asset.code} state={asset.down ? 'down' : 'running'} large /><div><h1>{asset.name}</h1><p className="soft">{asset.company}</p></div></div>
    {sent ? <div className="card thanks"><CircleCheck /><h2>{w.t('label.thanks')}</h2><p className="soft">{w.t('label.thanksText')}</p><button className="btn" onClick={() => { setSent(false); setForm({ ...form, text: '', stopsMachine: false }); setPhoto(null); }}>{w.t('label.another')}</button></div>
      : <form className="card" onSubmit={submit(() => run(async () => { await call('POST', `/label/${token}`, { ...form, photo }); setSent(true); }))}>
        <h2>{w.t('label.report')}</h2>{asset.down && <p className="hint">{w.t('label.alreadyDown')}</p>}
        <Field label={w.t('fault.what')}><textarea required rows={3} maxLength={1000} value={form.text} onChange={(e) => setForm({ ...form, text: e.target.value })} /></Field>
        <label className="tick"><input type="checkbox" checked={form.stopsMachine} onChange={(e) => setForm({ ...form, stopsMachine: e.target.checked })} />{w.t('fault.stops')}</label>
        <PhotoPick value={photo} onChange={setPhoto} />
        <div className="pair"><Field label={w.t('user.yourName')}><input required maxLength={80} autoComplete="name" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} /></Field><Field label={w.t('label.contact')}><input maxLength={80} value={form.contact} onChange={(e) => setForm({ ...form, contact: e.target.value })} /></Field></div>
        <button className="btn main big" disabled={busy}>{w.t('fault.send')}</button>{note}
      </form>}</>;
}
