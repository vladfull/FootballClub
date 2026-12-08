import { idbStore } from './queue';

/** Отримує дані з API, а за відсутності зв'язку повертає останню збережену копію (для офлайн-форми «Новий звіт»). */
export async function withCache<T>(key: string, fetcher: () => Promise<T>): Promise<T> {
  try {
    const data = await fetcher();
    void idbStore.setCache(key, data).catch(() => undefined);
    return data;
  } catch (e) {
    const cached = await idbStore.getCache<T>(key).catch(() => undefined);
    if (cached !== undefined) return cached;
    throw e;
  }
}
