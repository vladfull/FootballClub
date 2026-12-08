import { describe, expect, it } from 'vitest';
import type { ReportInput } from '../api/types';
import { enqueueReport, isRetryable, MemoryQueueStore, syncQueue } from './queue';

const body = (id: string): ReportInput => ({
  clientGeneratedId: id, candidateId: 'c1', matchObserved: 'A — B', observedAt: '2026-01-01T10:00:00Z', ratings: { pace: 7 }, overallRating: 7, potentialRating: 8,
  recommendation: 'Monitor', comment: null, videoLinks: [], createdOffline: false,
});

describe('офлайн-черга звітів (FR-10)', () => {
  it('зберігає звіт із createdOffline=true та ключем clientGeneratedId', async () => {
    const s = new MemoryQueueStore();
    const it1 = await enqueueReport(s, body('id-1'), 'Іваненко');
    expect(it1.id).toBe('id-1');
    expect(it1.body.createdOffline).toBe(true);
    expect((await s.all())[0].status).toBe('pending');
  });

  it('повторне додавання того самого звіту не створює другого елемента', async () => {
    const s = new MemoryQueueStore();
    await enqueueReport(s, body('same')); await enqueueReport(s, body('same'));
    expect(await s.all()).toHaveLength(1);
  });

  it('синхронізує по черзі й не відправляє вже синхронізовані', async () => {
    const s = new MemoryQueueStore();
    await enqueueReport(s, body('a')); await enqueueReport(s, body('b'));
    const sent: string[] = [];
    const r1 = await syncQueue(s, async (b) => { sent.push(b.clientGeneratedId); return { kind: 'ok' }; });
    const r2 = await syncQueue(s, async (b) => { sent.push(b.clientGeneratedId); return { kind: 'ok' }; });
    expect(r1).toEqual({ synced: 2, failed: 0, remaining: 0 });
    expect(r2.synced).toBe(0);
    expect(sent).toEqual(['a', 'b']);
  });

  it('обрив мережі зупиняє цикл, елементи лишаються pending і доходять наступною спробою без дублів', async () => {
    const s = new MemoryQueueStore();
    await enqueueReport(s, body('a')); await enqueueReport(s, body('b'));
    const r1 = await syncQueue(s, async () => ({ kind: 'retry' }));
    expect(r1).toEqual({ synced: 0, failed: 0, remaining: 2 });
    const r2 = await syncQueue(s, async () => ({ kind: 'ok' }));
    expect(r2.synced).toBe(2);
  });

  it('відхилений сервером (4xx) звіт позначається failed з кодом і не повторюється', async () => {
    const s = new MemoryQueueStore();
    await enqueueReport(s, body('bad'));
    const r = await syncQueue(s, async () => ({ kind: 'rejected', code: 'scouting.report.rating_range' }));
    expect(r.failed).toBe(1);
    const [item] = await s.all();
    expect(item.status).toBe('failed'); expect(item.error).toBe('scouting.report.rating_range');
    let calls = 0;
    await syncQueue(s, async () => { calls++; return { kind: 'ok' }; });
    expect(calls).toBe(0);
  });

  it('isRetryable: мережеві й серверні збої так, помилки валідації ні', () => {
    expect(isRetryable(new TypeError('Failed to fetch'))).toBe(true);
    expect(isRetryable({ status: 401 })).toBe(true);
    expect(isRetryable({ status: 503 })).toBe(true);
    expect(isRetryable({ status: 400 })).toBe(false);
    expect(isRetryable({ status: 422 })).toBe(false);
  });
});
