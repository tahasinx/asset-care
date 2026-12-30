import { Download } from 'lucide-react';
import { useState } from 'react';
import { Link } from 'react-router';
import { useApi, type Report } from '../api';
import { HangTag } from '../Tag';
import { Field, Figure, Head, Loaded, useWords } from '../ui';
import { CostChart } from './Overview';

const iso = (d: Date) => new Date(d.getTime() - d.getTimezoneOffset() * 60_000).toISOString().slice(0, 10);
/** A cell that starts like a formula would be run by a spreadsheet, so it is made plain text. */
const cell = (v: string | number) => (typeof v === 'number' ? String(v) : `"${(/^[=+\-@\t\r]/.test(v) ? `'${v}` : v).replaceAll('"', '""')}"`);
export const csv = (rows: (string | number)[][]) => `\ufeff${rows.map((r) => r.map(cell).join(',')).join('\r\n')}\r\n`;

export function Reports() {
  const w = useWords();
  const today = new Date();
  const back = (months: number) => { const d = new Date(today); d.setMonth(d.getMonth() - months); return iso(d); };
  const [range, setRange] = useState({ from: back(3), to: iso(today) });
  const page = useApi<Report>(`/reports?from=${range.from}&to=${range.to}`);
  const save = (r: Report) => {
    const rows = [[w.t('asset.code'), w.t('asset.name'), w.t('rep.availability'), w.t('rep.failures'), w.t('rep.downHours'), w.t('rep.betweenHours'), w.t('rep.repairHours'), w.t('work.cost')], ...r.assets.map((a) => [a.code, a.name, a.figures.availability, a.figures.failures, a.figures.downHours, a.figures.hoursBetweenFailures ?? '', a.figures.hoursToRepair ?? '', a.cost / 100].map((v) => (typeof v === 'number' ? Math.round(v * 10_000) / 10_000 : v)))];
    const link = document.createElement('a');
    link.href = URL.createObjectURL(new Blob([csv(rows)], { type: 'text/csv' }));
    link.download = `equipment-${r.from}-${r.to}.csv`;
    link.click();
    setTimeout(() => URL.revokeObjectURL(link.href), 10_000);
  };
  return <><Head title={w.t('nav.reports')} lead={w.t('rep.lead')}>{page.data && <button className="btn" onClick={() => save(page.data!)}><Download />{w.t('rep.csv')}</button>}</Head>
    <div className="filters report-range"><div className="tabs">{([1, 3, 12] as const).map((m) => <button key={m} aria-pressed={range.from === back(m) && range.to === iso(today)} onClick={() => setRange({ from: back(m), to: iso(today) })}>{w.t(`rep.months${m}`)}</button>)}</div>
      <Field label={w.t('rep.from')}><input type="date" value={range.from} max={range.to} onChange={(e) => e.target.value && setRange({ ...range, from: e.target.value })} /></Field><Field label={w.t('rep.to')}><input type="date" value={range.to} min={range.from} max={iso(today)} onChange={(e) => e.target.value && setRange({ ...range, to: e.target.value })} /></Field></div>
    <Loaded from={page}>{(r) => {
      const total = r.labour + r.parts + r.other;
      return <><dl className="figures">
        <Figure label={w.t('rep.availability')} value={w.percent(r.availability)} more={w.t('rep.stoodStill', { time: w.span(r.downHours) })} />
        <Figure label={w.t('rep.failures')} value={w.n(r.failures)} />
        <Figure label={w.t('rep.between')} value={r.hoursBetweenFailures === null ? '–' : w.span(r.hoursBetweenFailures)} more={w.t('rep.betweenHint')} />
        <Figure label={w.t('rep.repair')} value={r.hoursToRepair === null ? '–' : w.span(r.hoursToRepair)} more={w.t('rep.repairHint')} />
        <Figure label={w.t('rep.onTime')} value={r.done ? w.percent(r.doneInTime / r.done) : '–'} more={w.t('rep.done', { n: r.done, planned: r.plannedDone })} />
      </dl>
      <div className="two-one"><section className="card"><div className="card-top"><h2>{w.t('over.cost')}</h2></div><CostChart months={r.months} /></section>
        <div className="pile-up"><section className="card"><div className="card-top"><h2>{w.t('rep.where')}</h2><b className="num">{w.round(total)}</b></div><ul className="bars">{([['rep.labour', r.labour], ['rep.parts', r.parts], ['rep.other', r.other]] as const).map(([k, v]) => <li key={k}><span>{w.t(k)}</span><span className="track"><i style={{ width: `${total ? (v / total) * 100 : 0}%` }} /></span><b>{w.round(v)}</b></li>)}</ul></section>
          <section className="card"><h2>{w.t('rep.causes')}</h2>{r.causes.length === 0 ? <p className="soft">{w.t('rep.noCauses')}</p> : <ul className="bars">{r.causes.map((c) => <li key={c.cause}><span>{c.cause}</span><span className="track"><i style={{ width: `${(c.jobs / r.causes[0]!.jobs) * 100}%` }} /></span><b>{w.n(c.jobs)}</b></li>)}</ul>}</section></div></div>
      <section className="card flush"><div className="card-top"><h2>{w.t('rep.machines')}</h2></div><div className="scroll"><table><thead><tr><th>{w.t('asset.one')}</th><th className="num">{w.t('rep.availability')}</th><th className="num">{w.t('rep.failures')}</th><th className="num">{w.t('rep.down')}</th><th className="num">{w.t('rep.between')}</th><th className="num">{w.t('rep.repair')}</th><th className="num">{w.t('work.cost')}</th></tr></thead>
        <tbody>{r.assets.map((a) => <tr key={a.id}><td><Link className="plain with-tag" to={`/equipment/${a.id}`}><HangTag code={a.code} /><span>{a.name}</span></Link></td><td className="num">{w.percent(a.figures.availability)}</td><td className="num">{w.n(a.figures.failures)}</td><td className="num">{w.span(a.figures.downHours)}</td><td className="num">{a.figures.hoursBetweenFailures === null ? '–' : w.span(a.figures.hoursBetweenFailures)}</td><td className="num">{a.figures.hoursToRepair === null ? '–' : w.span(a.figures.hoursToRepair)}</td><td className="num">{w.round(a.cost)}</td></tr>)}</tbody></table></div></section></>;
    }}</Loaded></>;
}
