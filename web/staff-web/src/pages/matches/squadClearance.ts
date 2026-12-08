import type { Clearance } from '../../api/types';

/** Статус допуску гравця; `undefined`, доки дані не отримано (невідомий статус не можна показувати як «Допущений»). */
export function clearanceOf(playerId: string, loaded: (Clearance[] | undefined)[]): Clearance['status'] | undefined {
  for (const list of loaded) {
    if (!list) continue;
    const found = list.find((c) => c.playerId === playerId);
    if (found) return found.status;
  }
  return undefined;
}
