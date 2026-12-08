import { describe, expect, it } from 'vitest';
import { barHeight } from './LoadChart';

describe('barHeight', () => {
  it('масштабує пропорційно максимуму', () => {
    expect(barHeight(50, 100, 80)).toBe(40);
    expect(barHeight(100, 100, 80)).toBe(80);
  });
  it('нульовий максимум дає нуль', () => {
    expect(barHeight(10, 0, 80)).toBe(0);
  });
});
