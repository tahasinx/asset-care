import { useEffect, useSyncExternalStore } from 'react';
import { ApiError, call, type Check, type FileInput, type Me, type Pack, type WorkDetail, type WorkStatus } from './api';

export type Action = {
  kind: 'start' | 'wait' | 'finish' | 'cancel' | 'reopen' | 'check' | 'note' | 'time' | 'part' | 'partBack' | 'cost' | 'photo' | 'meter' | 'fault';
  workId?: string; assetId?: string; text?: string; cause?: string; check?: number; answer?: string; minutes?: number; partId?: string; quantity?: number; value?: number; cost?: number; flag?: boolean; file?: FileInput;
};
/** An action that has not reached the server yet, or that the server handed back. */
export type Waiting = Action & { id: string; at: number; by: string; label: string; error?: string; values?: string[] };
type Outcome = { id: string; status: 'saved' | 'duplicate' | 'refused'; error: string | null; values: string[] };

const steps: Record<WorkStatus, WorkStatus[]> = { open: ['inProgress', 'cancelled'], inProgress: ['waiting', 'done', 'cancelled'], waiting: ['inProgress', 'cancelled'], done: ['inProgress'], cancelled: ['open'] };
const target = { start: 'inProgress', wait: 'waiting', finish: 'done', cancel: 'cancelled' } as const;
export const outOfRange = (c: Check) => c.kind === 'number' && !!c.answer && ((c.min !== null && Number(c.answer) < c.min) || (c.max !== null && Number(c.answer) > c.max));

/** What a job looks like after an action. The same rules the server applies, so that nobody is surprised later. */
export function apply(job: WorkDetail, action: Action, me: Pick<Me, 'id' | 'name'>, at = new Date().toISOString()): WorkDetail {
  const now = job.work.status;
  const entry = (kind: WorkDetail['entries'][number]['kind'], more: Partial<WorkDetail['entries'][number]> = {}) => ({ ...job, entries: [...job.entries, { id: `local-${job.entries.length}`, kind, at, by: me.name, text: '', minutes: 0, partId: null, part: null, quantity: 0, cost: null, fileId: null, ...more }] });
  if (action.kind === 'start' || action.kind === 'wait' || action.kind === 'finish' || action.kind === 'cancel') {
    const next = target[action.kind];
    if (!steps[now].includes(next)) throw new ApiError('work.step', [now, next]);
    if (action.kind === 'finish') {
      const open = job.checks.filter((c) => c.required && !(c.kind === 'tick' ? c.answer === 'yes' : c.answer)).length;
      if (open > 0) throw new ApiError('work.checksOpen', [String(open)]);
      if (!action.text?.trim()) throw new ApiError('work.resolution');
    }
    const after = entry('status', { text: action.kind === 'wait' || action.kind === 'cancel' ? `${next}: ${action.text ?? ''}` : next });
    const mine = action.kind === 'start' && !job.work.assigneeId;
    return { ...after, startedAt: action.kind === 'start' ? (job.startedAt ?? at) : job.startedAt, resolution: action.kind === 'finish' ? action.text! : job.resolution, cause: action.kind === 'finish' ? (action.cause ?? '') : job.cause,
      work: { ...job.work, status: next, doneAt: next === 'done' ? at : null, ...(mine && { assigneeId: me.id, assignee: me.name }) } };
  }
  if (!['open', 'inProgress', 'waiting'].includes(now)) throw new ApiError('work.closed');
  if (action.kind === 'check') {
    const checks = job.checks.map((c, i) => (i === action.check ? { ...c, answer: action.answer?.trim() || null } : c));
    return { ...job, checks, outOfRange: checks.map(outOfRange) };
  }
  if (action.kind === 'note') return entry('note', { text: action.text });
  if (action.kind === 'time') return entry('time', { minutes: action.minutes, text: action.text });
  if (action.kind === 'part') return entry('part', { partId: action.partId, quantity: action.quantity });
  if (action.kind === 'photo') return entry('photo', { text: action.text });
  return job;
}

const open = () => new Promise<IDBDatabase>((done, fail) => {
  const request = indexedDB.open('asset-care', 1);
  request.onupgradeneeded = () => { request.result.createObjectStore('actions', { keyPath: 'id' }); request.result.createObjectStore('pack'); };
  request.onsuccess = () => done(request.result);
  request.onerror = () => fail(request.error);
});
let connection: Promise<IDBDatabase> | undefined;

/** Runs one transaction and waits until the device has really written it. */
async function use<T>(stores: string[], mode: IDBTransactionMode, work: (t: IDBTransaction) => IDBRequest<T> | void): Promise<T> {
  const db = await (connection ??= open());
  return new Promise((done, fail) => {
    const t = db.transaction(stores, mode);
    const request = work(t);
    t.oncomplete = () => done(request?.result as T);
    t.onerror = t.onabort = () => fail(t.error);
  });
}

type Stored = Pack & { by: string };
let actions: Waiting[] = [];
let pack: Stored | null = null;
const watchers = new Set<() => void>();
const watch = (w: () => void) => { watchers.add(w); return () => watchers.delete(w); };
async function refresh() {
  actions = (await use<Waiting[]>(['actions'], 'readonly', (t) => t.objectStore('actions').getAll())).sort((a, b) => a.at - b.at);
  pack = (await use<Stored | undefined>(['pack'], 'readonly', (t) => t.objectStore('pack').get('mine'))) ?? null;
  watchers.forEach((w) => w());
}
/** Another person's unsent work on a shared phone stays there until that person signs in again. */
export const useWaiting = (me: Me) => useSyncExternalStore(watch, () => actions).filter((a) => a.by === me.id);
const nothing = (_: Me): Stored | null => null;
export function usePack(me: Me): Stored | null {
  const kept = useSyncExternalStore(watch, () => pack);
  return kept?.by === me.id ? kept : nothing(me);
}

/** A stored job with everything that is still waiting to be sent already done to it. */
export function current(kept: Pack, waiting: Waiting[], id: string, me: Me): WorkDetail | null {
  const job = kept.work.find((j) => j.work.id === id);
  if (!job) return null;
  return waiting.filter((a) => a.workId === id && !a.error).reduce((done, a) => { try { return apply(done, a, me, new Date(a.at).toISOString()); } catch { return done; } }, job);
}

/** Copies this person's jobs, the machines and the parts to the device. */
export async function store(me: Me) {
  const fresh = await call<Pack>('GET', '/phone');
  await use(['pack'], 'readwrite', (t) => { t.objectStore('pack').put({ ...fresh, by: me.id } satisfies Stored, 'mine'); });
  await refresh();
}

let last: Promise<unknown> = Promise.resolve();
/** Does something now if the server can be reached, and keeps it on the device otherwise. One after the other, however fast somebody taps. */
export function act(me: Me, action: Action, label: string): Promise<'sent' | 'kept'> {
  const mine = last.then(() => doOne(me, action, label));
  last = mine.catch(() => undefined);
  return mine;
}
async function doOne(me: Me, action: Action, label: string): Promise<'sent' | 'kept'> {
  const id = crypto.randomUUID();
  // Actions go out in the order they were made. While older ones are waiting, this one waits too.
  if (navigator.onLine && !actions.some((a) => a.by === me.id && !a.error)) {
    try {
      const [answer] = await call<Outcome[]>('POST', '/actions', [{ ...action, id }]);
      if (answer!.status === 'refused') throw new ApiError(answer!.error ?? 'unknown', answer!.values);
      return 'sent';
    } catch (e) { if (!(e instanceof ApiError) || e.code !== 'network') throw e; }
  }
  if (action.workId) {
    const job = pack?.by === me.id ? current(pack, actions.filter((a) => a.by === me.id), action.workId, me) : null;
    if (!job) throw new ApiError('offline.unknown');
    apply(job, action, me);
  }
  await use(['actions'], 'readwrite', (t) => { t.objectStore('actions').put({ ...action, id, at: Date.now(), by: me.id, label } satisfies Waiting); });
  await refresh();
  return 'kept';
}

let sending: Promise<void> | undefined;
/** Sends what is waiting. An action leaves this device only after the server has said what became of it. */
function send(me: Me): Promise<void> {
  return (sending ??= (async () => {
    for (;;) {
      const waiting = actions.filter((a) => a.by === me.id && !a.error);
      if (waiting.length === 0) return;
      // Pictures travel alone, so that one slow upload does not hold up a whole day's work.
      const first = waiting.findIndex((a) => a.file);
      const batch = first === 0 ? waiting.slice(0, 1) : waiting.slice(0, Math.min(first < 0 ? 100 : first, 100));
      const answers = await call<Outcome[]>('POST', '/actions', batch.map(({ at, by: _by, label: _label, ...a }) => ({ ...a, ageSeconds: Math.max(0, (Date.now() - at) / 1000) })));
      await use(['actions'], 'readwrite', (t) => {
        const box = t.objectStore('actions');
        for (const a of answers) {
          if (a.status === 'refused') box.put({ ...batch.find((x) => x.id === a.id)!, error: a.error ?? 'unknown', values: a.values });
          else box.delete(a.id);
        }
      });
      await refresh();
    }
  })().finally(() => { sending = undefined; }));
}

export async function forget(id: string) {
  await use(['actions'], 'readwrite', (t) => { t.objectStore('actions').delete(id); });
  await refresh();
}

/** Sends in the background and keeps the copy on the device fresh, for as long as somebody is signed in. */
export function useSync(me: Me) {
  useEffect(() => {
    const works = me.role !== 'reporter' && me.role !== 'platform';
    let last = 0;
    const round = async (force = false) => {
      await refresh();
      if (!navigator.onLine) return;
      const before = actions.length;
      await send(me);
      if (works && (force || before > 0 || Date.now() - last > 120_000)) { await store(me); last = Date.now(); }
    };
    const quiet = (force?: boolean) => void round(force).catch(() => undefined);
    quiet(true);
    const timer = setInterval(() => quiet(), 10_000);
    const now = () => quiet(true);
    window.addEventListener('online', now);
    return () => { clearInterval(timer); window.removeEventListener('online', now); };
  }, [me]);
}
const connected = (w: () => void) => { window.addEventListener('online', w); window.addEventListener('offline', w); return () => { window.removeEventListener('online', w); window.removeEventListener('offline', w); }; };
export const useOnline = () => useSyncExternalStore(connected, () => navigator.onLine);
