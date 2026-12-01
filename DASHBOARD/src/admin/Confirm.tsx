import { useCallback, useEffect, useRef, useState } from 'react';

type Ask = { title: string; body?: string; ok: string; danger?: boolean };

/** In-page confirmation dialog: `const [dialog, ask] = useConfirm(); if (await ask({...})) …` */
export function useConfirm(): [React.ReactNode, (a: Ask) => Promise<boolean>] {
  const [state, setState] = useState<(Ask & { resolve: (v: boolean) => void }) | null>(null);
  const ref = useRef<HTMLDialogElement>(null);
  useEffect(() => {
    if (state && ref.current && !ref.current.open) ref.current.showModal();
  }, [state]);
  const ask = useCallback((a: Ask) => new Promise<boolean>((resolve) => setState({ ...a, resolve })), []);
  const close = (v: boolean) => {
    ref.current?.close();
    state?.resolve(v);
    setState(null);
  };
  const node = state ? (
    <dialog ref={ref} onCancel={() => close(false)} aria-labelledby="confirm-title">
      <h2 id="confirm-title">{state.title}</h2>
      {state.body && <p className="muted">{state.body}</p>}
      <div className="row" style={{ justifyContent: 'flex-end', marginTop: 16 }}>
        <button className="btn" onClick={() => close(false)}>
          Cancel
        </button>
        <button className={'btn ' + (state.danger ? 'danger' : 'primary')} onClick={() => close(true)} autoFocus>
          {state.ok}
        </button>
      </div>
    </dialog>
  ) : null;
  return [node, ask];
}
