import { useMemo } from 'react';
import { adminBase, adminHeaders, usePoll } from '../adminApi';
import { Chat, type ChatBackend } from '../../shared/Chat';
import type { OverviewData } from '../types';
import { useI18n, type Key } from '../../shared/i18n';

/** The host's own test chat: same queue, model and metrics as devices, recorded as source "host". */
export function HostChat() {
  const { t } = useI18n();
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
  const disabled = o && !o.activeModelId ? t('chat.noModelHost') : null;
  return (
    <>
      <div className="main-inner">
        <div className="page-head" style={{ marginBottom: 12 }}>
          <div>
            <h1>{t('chat.title')}</h1>
            <p>{t('chat.sub')}</p>
          </div>
          {o && (
            <span className={'badge ' + (o.runtime.state === 'ready' ? 'ok' : 'warn')}>
              <span className="dot" /> {o.runtime.state === 'ready' ? t('chat.status.ready', { model: o.activeModelId ?? '', acc: o.runtime.accelerator ?? '' }) : `${o.activeModelId ?? t('chat.status.noModel')} · ${t(('runtime.' + o.runtime.state) as Key)}`}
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
