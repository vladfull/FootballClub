import { createContext, useContext, useEffect, useState, type ReactNode } from 'react';
import { HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import { useQueryClient } from '@tanstack/react-query';
import { apiBase, userManager } from '../auth/config';
import { useAuth } from '../auth/AuthProvider';

/** Стан з'єднання з хабом `/hubs/staff`. */
export type RealtimeStatus = 'off' | 'connecting' | 'connected' | 'reconnecting';

const Ctx = createContext<RealtimeStatus>('off');

/** Поточний стан реального часу (для індикатора в шапці). */
export const useRealtimeStatus = () => useContext(Ctx);

/** Ролі, яким дозволено підключення до хабу (збігається з `StaffHub`). */
const HUB_ROLES = ['Admin', 'Coach', 'Medical', 'SportsScience', 'Scout', 'SportingDirector', 'Legal', 'HR', 'TicketManager', 'Marketing', 'Finance', 'Executive'];

/**
 * Підключає SignalR: JWT іде в `access_token`, події `ClearanceChanged`, `SquadNeedsReview`,
 * `NotificationCreated` скидають кеш відповідних запитів — екрани оновлюються без перезавантаження сторінки.
 */
export function RealtimeProvider({ children }: { children: ReactNode }) {
  const { user, roles } = useAuth();
  const qc = useQueryClient();
  const [status, setStatus] = useState<RealtimeStatus>('off');
  const sub = user?.profile?.sub;
  const allowed = roles.some((r) => HUB_ROLES.includes(r));

  useEffect(() => {
    if (!sub || !allowed) { setStatus('off'); return; }
    const conn = new HubConnectionBuilder()
      .withUrl(`${apiBase}/hubs/staff`, { accessTokenFactory: async () => (await userManager.getUser())?.access_token ?? '' })
      .withAutomaticReconnect()
      .configureLogging(LogLevel.Warning)
      .build();
    const refreshClearance = () => {
      void qc.invalidateQueries({ queryKey: ['clearance'] });
      void qc.invalidateQueries({ queryKey: ['squad'] });
      void qc.invalidateQueries({ queryKey: ['medical'] });
      void qc.invalidateQueries({ queryKey: ['player-history'] });
    };
    conn.on('ClearanceChanged', refreshClearance);
    conn.on('SquadNeedsReview', (m: { matchId: string }) => void qc.invalidateQueries({ queryKey: ['squad', m.matchId] }));
    conn.on('ImportCompleted', (m: { batchId: string }) => {
      void qc.invalidateQueries({ queryKey: ['imports'] });
      void qc.invalidateQueries({ queryKey: ['load'] });
      void qc.invalidateQueries({ queryKey: ['import', m.batchId] });
    });
    conn.on('NotificationCreated', () => void qc.invalidateQueries({ queryKey: ['notifications'] }));
    conn.onreconnecting(() => setStatus('reconnecting'));
    conn.onreconnected(() => { setStatus('connected'); void qc.invalidateQueries(); });
    conn.onclose(() => setStatus('off'));
    setStatus('connecting');
    let stopped = false;
    conn.start().then(() => { if (!stopped) setStatus('connected'); }).catch(() => { if (!stopped) setStatus('off'); });
    return () => { stopped = true; if (conn.state !== HubConnectionState.Disconnected) void conn.stop(); };
  }, [sub, allowed, qc]);

  return <Ctx.Provider value={status}>{children}</Ctx.Provider>;
}
