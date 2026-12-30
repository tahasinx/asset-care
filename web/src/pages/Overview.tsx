import { CalendarClock, ChevronRight, CircleCheck, ClipboardList, Package, TriangleAlert, type LucideIcon } from 'lucide-react';
import type { ReactNode } from 'react';
import { Link } from 'react-router';
import { useApi, type MonthCost, type Overview } from '../api';
import type { Key } from '../messages';
import { HangTag } from '../Tag';
import { Head, hoursSince, Loaded, useManages, useWords } from '../ui';
import { WorkTable } from './Work';

/** Round steps for the axis, so its labels stay easy to read. */
export function scale(max: number) {
  const unit = 10 ** Math.floor(Math.log10(Math.max(max, 1)));
  const step = [0.25, 0.5, 1, 2, 2.5].map((m) => m * unit).find((s) => max / s <= 4) ?? unit * 2.5;
  const ticks = Math.max(1, Math.ceil(max / step));
  return { step, ticks, top: step * ticks };
}

export function CostChart({ months }: { months: MonthCost[] }) {
  const w = useWords();
  const { step, ticks, top } = scale(Math.max(100, ...months.map((m) => m.repair + m.planned)));
  const compact = new Intl.NumberFormat(w.lang === 'bn' ? 'bn-BD' : 'en-GB', { notation: 'compact', maximumFractionDigits: 1 });
  return <figure>
    <div className="chart">
      <div className="axis" aria-hidden="true">{Array.from({ length: ticks + 1 }, (_, i) => <span key={i}>{compact.format((step * i) / 100)}</span>)}</div>
      <div className="cols" style={{ '--ticks': ticks } as React.CSSProperties}>{months.map((m) => <button key={m.month} aria-label={`${w.month(m.month)}: ${w.t('cost.repair')} ${w.round(m.repair)}, ${w.t('cost.planned')} ${w.round(m.planned)}`}>
        <span className="stack-bar"><i className="repair" style={{ height: `${(m.repair / top) * 100}%` }} /><i style={{ height: `${(m.planned / top) * 100}%` }} /></span>
        <span className="tip" aria-hidden="true"><b>{w.month(m.month)}</b><span>{w.t('cost.repair')}<b>{w.round(m.repair)}</b></span><span>{w.t('cost.planned')}<b>{w.round(m.planned)}</b></span></span></button>)}</div>
      <div className="ends" aria-hidden="true">{months.map((m) => <span key={m.month}>{w.month(m.month)}</span>)}</div>
    </div>
    <figcaption><i className="key repair" />{w.t('cost.repair')}<i className="key" />{w.t('cost.planned')}</figcaption>
  </figure>;
}

export function OverviewPage() {
  const w = useWords();
  const lead = useManages();
  const page = useApi<Overview>('/overview');
  return <Loaded from={page}>{(o) => {
    const asks = ([
      [o.newFaults, 'over.newFaults', '/faults', TriangleAlert], [o.overdue, 'over.overdue', '/work', ClipboardList], [o.dueThisWeek, 'over.thisWeek', '/work', CalendarClock], [o.lowParts, 'over.lowParts', '/parts', Package],
    ] as [number, Key, string, LucideIcon][]).filter(([n]) => n > 0);
    const most = Math.max(1, ...o.week.map((d) => d.jobs));
    const box = (title: ReactNode, more: ReactNode, body: ReactNode) => <section className="card"><div className="card-top"><h2>{title}</h2>{more}</div>{body}</section>;
    return <>
      <Head title={w.t('nav.overview')} lead={w.t('over.lead', { day: w.fullDay(o.today), up: o.assets - o.down, all: o.assets, share: w.percent(o.availability) })} />
      {o.assets === 0 && lead && <section className="card start"><div><h2>{w.t('over.start')}</h2><p className="soft">{w.t('over.startText')}</p></div><Link className="btn main" to="/equipment">{w.t('nav.equipment')}<ChevronRight /></Link></section>}
      <section className={`stand ${o.down ? '' : 'calm'}`} aria-label={w.t('over.down')}>
        {o.downAssets.map((a) => <Link key={a.id} to={`/equipment/${a.id}`} className="standing"><HangTag code={a.code} state="down" /><span><b>{a.name}</b><small>{a.location}</small></span><strong>{a.downSince && w.span(hoursSince(a.downSince))}</strong></Link>)}
        {o.down === 0 && <p><CircleCheck />{w.t('over.allRun')}</p>}
      </section>
      <div className="two-one">
        <div className="pile-up">
          {box(w.t('over.next'), <Link className="link" to="/work">{w.t('over.allWork')}<ChevronRight /></Link>, <WorkTable rows={o.next} brief />)}
          {o.months && box(w.t('over.cost'), <Link className="link" to="/reports">{w.t('nav.reports')}<ChevronRight /></Link>, <CostChart months={o.months} />)}
        </div>
        <div className="pile-up">
          {box(w.t('over.asks'), null, <ul className="list">{asks.map(([n, key, to, Icon]) => <li key={key}><Icon /><Link to={to}>{w.t(key, { n })}</Link><ChevronRight /></li>)}{asks.length === 0 && <li className="soft">{w.t('over.nothing')}</li>}</ul>)}
          {box(w.t('over.fortnight'), null, <ol className="days">{o.week.map((d) => <li key={d.day} className={d.day === o.today ? 'today' : ''}><small>{w.weekday(d.day)} {w.day(d.day)}</small><span><i style={{ width: `${(d.jobs / most) * 100}%` }} /></span><b>{d.jobs ? w.n(d.jobs) : ''}</b></li>)}</ol>)}
        </div>
      </div>
    </>;
  }}</Loaded>;
}
