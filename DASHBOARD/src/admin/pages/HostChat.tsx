import { useMemo } from 'react';
import { adminBase, adminHeaders, usePoll } from '../adminApi';
import { Chat, type ChatBackend } from '../../shared/Chat';
import type { OverviewData } from '../types';

/** The host's own test chat: same queue, model and metrics as devices, recorded as source "host". */
export function HostChat() {
  const ov = usePoll<OverviewData>('/overview', 5000);
  const backend = useMemo<ChatBackend>(
    () => ({
      headers: adminHeaders,
      listUrl: adminBase() + '/api/admin/chat/conversations',
      conversationUrl: (id) => `${adminBase()}/api/admin/chat/conversations/${encodeURIComponent(id)}`,
      streamUrl: adminBase() + '/api/admin/chat/stream',
      cancelUrl: (r) => `${adminBase()}/api/admin/chat/${encodeURIComponent(r)}/cancel`,
    }),
    [],
  );
  const o = ov.data;
  const disabled = o && !o.activeModelId ? 'No AI model is installed yet. Open the AI page to download one.' : null;
  return (
    <>
      <div className="main-inner">
        <div className="page-head" style={{ marginBottom: 12 }}>
          <div>
            <h1>Chat</h1>
            <p>Test the AI from this computer. Devices use the same model, queue and limits.</p>
          </div>
          {o && (
            <span className={'badge ' + (o.runtime.state === 'ready' ? 'ok' : 'warn')}>
              <span className="dot" /> {o.activeModelId ?? 'no model'} · {o.runtime.state === 'ready' ? `ready on ${o.runtime.accelerator}` : o.runtime.state}
            </span>
          )}
        </div>
      </div>
      <div className="chat-frame">
        <Chat backend={backend} disabledReason={disabled} />
      </div>
    </>
  );
}
