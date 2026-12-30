import { expect, test } from 'vitest';
import type { WorkDetail } from './api';
import { apply } from './offline';

const me = { id: 'me', name: 'Arif' };
const check = (text: string, kind: 'tick' | 'number' | 'text', required = true) => ({ text, kind, required, unit: null, min: kind === 'number' ? 2 : null, max: kind === 'number' ? 4 : null, answer: null });
const job: WorkDetail = {
  work: { id: 'w', number: 1, title: 'x', kind: 'repair', priority: 'normal', status: 'open', assetId: 'a', assetCode: 'A', assetName: 'A', assetState: 'running', assigneeId: null, assignee: null, dueOn: null, overdue: false, createdAt: '', doneAt: null, cost: null },
  description: '', stopsMachine: false, startedAt: null, cause: '', resolution: '', checks: [check('Clean', 'tick'), check('Pressure', 'number'), check('Remarks', 'text', false)], outOfRange: [false, false, false], entries: [], assetLocation: '', meterUnit: '', meterValue: 0,
};
const code = (work: () => unknown) => { try { work(); return ''; } catch (e) { return (e as { code: string }).code; } };

test('a job on the phone follows the same steps as on the server', () => {
  expect(code(() => apply(job, { kind: 'finish', text: 'ok' }, me))).toBe('work.step');
  const started = apply(job, { kind: 'start' }, me);
  expect(started.work).toMatchObject({ status: 'inProgress', assigneeId: 'me', assignee: 'Arif' });
  expect(code(() => apply(started, { kind: 'finish', text: 'ok' }, me))).toBe('work.checksOpen');
  const checked = apply(apply(started, { kind: 'check', check: 0, answer: 'yes' }, me), { kind: 'check', check: 1, answer: '4.6' }, me);
  expect(checked.outOfRange).toEqual([false, true, false]);
  expect(code(() => apply(checked, { kind: 'finish', text: ' ' }, me))).toBe('work.resolution');
  const done = apply(checked, { kind: 'finish', text: 'Cleaned', cause: 'Dirt' }, me);
  expect(done).toMatchObject({ resolution: 'Cleaned', cause: 'Dirt', work: { status: 'done' } });
  expect(code(() => apply(done, { kind: 'note', text: 'late' }, me))).toBe('work.closed');
  expect(job.work.status).toBe('open');
});
