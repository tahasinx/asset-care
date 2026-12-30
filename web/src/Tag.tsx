import type { ReactNode } from 'react';
import type { AssetState, Criticality } from './api';
import { useWords } from './ui';

/** The tag that hangs on every machine: its code, and whether it runs. */
export function HangTag({ code, state = 'running', large, children }: { code: string; state?: AssetState; large?: boolean; children?: ReactNode }) {
  const w = useWords();
  return <span className={`hang ${state} ${large ? 'large' : ''}`} title={w.t(`state.${state}`)}><i aria-hidden="true" /><b>{code}</b>{large && <small>{w.t(`state.${state}`)}</small>}{children}</span>;
}
export function Crit({ level }: { level: Criticality }) {
  const w = useWords();
  const n = { low: 1, medium: 2, high: 3 }[level];
  return <span className="crit" title={w.t('asset.criticality')}><span aria-hidden="true">{[1, 2, 3].map((i) => <i key={i} className={i <= n ? 'on' : ''} />)}</span>{w.t(`level.${level}`)}</span>;
}
