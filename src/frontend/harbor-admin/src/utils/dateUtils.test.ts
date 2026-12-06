import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { format, formatDistanceToNow } from './dateUtils';

describe('harbor-admin dateUtils', () => {
  beforeEach(() => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date(2026, 5, 15, 12, 0, 0));
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it('formats valid dates across supported tokens', () => {
    const date = new Date(2026, 2, 5, 9, 4, 7);
    expect(format(date, 'yyyy-MM-dd HH:mm:ss')).toBe('2026-03-05 09:04:07');
    expect(format(date, 'MMM d, yyyy')).toBe('Mar 5, 2026');
  });

  it('returns empty string for invalid dates', () => {
    expect(format('not-a-date', 'yyyy-MM-dd')).toBe('');
    expect(formatDistanceToNow('invalid')).toBe('');
  });

  it('formats relative distances accurately across units', () => {
    const now = Date.now();
    expect(formatDistanceToNow(now + 10_000)).toBe('just now');
    expect(formatDistanceToNow(now - 30_000, { addSuffix: true })).toBe('30 seconds ago');
    expect(formatDistanceToNow(now - 60_000, { addSuffix: true })).toBe('1 minute ago');
    expect(formatDistanceToNow(now - 5 * 60_000)).toBe('5 minutes');
    expect(formatDistanceToNow(now - 3600_000, { addSuffix: true })).toBe('1 hour ago');
    expect(formatDistanceToNow(now - 2 * 86_400_000, { addSuffix: true })).toBe('2 days ago');
    expect(formatDistanceToNow(now - 65 * 86_400_000)).toBe('2 months');
    expect(formatDistanceToNow(now - 400 * 86_400_000, { addSuffix: true })).toBe('1 year ago');
  });
});
