import { ChevronRight, CircleX, CloudUpload, HardDriveDownload, Trash2 } from 'lucide-react';
import { Link } from 'react-router';
import type { WorkDetail } from '../api';
import { current, forget, store, useOnline, usePack, useWaiting } from '../offline';
import { HangTag } from '../Tag';
import { Head, useAction, useMe, useWords } from '../ui';
import { PriorityMark, StatusTag } from './Work';

const rank = { urgent: 0, high: 1, normal: 2, low: 3 } as const;

/** Everything a technician needs in the hand. It reads from the device first, so it opens with or without a network. */
export function Jobs() {
  const w = useWords();
  const me = useMe();
  const pack = usePack(me);
  const waiting = useWaiting(me);
  const online = useOnline();
  const { busy, run, note } = useAction();
  const jobs = pack ? pack.work.map((j) => current(pack, waiting, j.work.id, me)!).filter((j) => j.work.status !== 'done' && j.work.status !== 'cancelled') : [];
  const order = (a: WorkDetail, b: WorkDetail) => Number(b.work.status === 'inProgress') - Number(a.work.status === 'inProgress') || rank[a.work.priority] - rank[b.work.priority] || (a.work.dueOn ?? '9').localeCompare(b.work.dueOn ?? '9');
  const mine = jobs.filter((j) => j.work.assigneeId === me.id).sort(order);
  const free = jobs.filter((j) => !j.work.assigneeId).sort(order);
  const list = (rows: WorkDetail[]) => <ul className="jobs">{rows.map(({ work: j, assetLocation }) => <li key={j.id}><Link to={`/jobs/${j.id}`} className="card"><HangTag code={j.assetCode} state={j.assetState} /><b>{j.title}</b><small>{j.assetName}{assetLocation && `, ${assetLocation}`}</small><span className="job-foot"><StatusTag status={j.status} /><PriorityMark priority={j.priority} />{j.dueOn && <span className={j.overdue ? 'bad' : 'soft'}>{w.day(j.dueOn)}</span>}</span><ChevronRight /></Link></li>)}</ul>;
  return <><Head title={w.t('nav.jobs')} lead={pack ? w.t('jobs.stored', { time: w.moment(pack.at) }) : w.t('jobs.lead')}><button className="btn" disabled={busy || !online} onClick={() => run(async () => { await store(me); return w.t('jobs.done'); })}><HardDriveDownload />{w.t('jobs.store')}</button></Head>{note}
    {waiting.length > 0 && <section className="card unsent"><h2><CloudUpload />{w.t('offline.waiting', { n: waiting.length })}</h2><p className="soft">{w.t(online ? 'offline.sending' : 'offline.later')}</p>
      <ul className="rows">{waiting.map((a) => <li key={a.id}><div><b>{a.label}</b><small>{w.moment(new Date(a.at).toISOString())}</small>{a.error && <small className="bad"><CircleX />{w.error({ code: a.error, values: a.values })}</small>}</div>{a.error && <button className="btn quiet square" aria-label={`${w.t('common.remove')}: ${a.label}`} onClick={() => void forget(a.id)}><Trash2 /></button>}</li>)}</ul></section>}
    <h2>{w.t('jobs.mine')}</h2>{mine.length ? list(mine) : <p className="card soft">{w.t('jobs.none')}</p>}
    {free.length > 0 && <><h2>{w.t('jobs.free')}</h2>{list(free)}</>}</>;
}
