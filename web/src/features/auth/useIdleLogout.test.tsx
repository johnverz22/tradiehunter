// @vitest-environment jsdom
import { renderHook } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import api from '../../services/api';
import { IDLE_LIMIT_MS, markActivity } from './lib/idle';
import { useIdleLogout } from './useIdleLogout';

const assign = vi.fn();

describe('useIdleLogout', () => {
  beforeEach(() => {
    vi.useFakeTimers();
    localStorage.clear();
    vi.spyOn(api, 'post').mockResolvedValue({});
    vi.stubGlobal('location', { assign });
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
    assign.mockClear();
  });

  it('signs out once after 15 minutes without input', async () => {
    const { unmount } = renderHook(() => useIdleLogout());
    await vi.advanceTimersByTimeAsync(IDLE_LIMIT_MS - 15_000);
    expect(api.post).not.toHaveBeenCalled();

    await vi.advanceTimersByTimeAsync(60_000);
    expect(api.post).toHaveBeenCalledTimes(1);
    expect(api.post).toHaveBeenCalledWith('/auth/admin-logout');
    expect(assign).toHaveBeenCalledWith('/login?reason=idle');
    unmount();
  });

  it('input restarts the clock', async () => {
    const { unmount } = renderHook(() => useIdleLogout());
    await vi.advanceTimersByTimeAsync(IDLE_LIMIT_MS - 60_000);
    window.dispatchEvent(new Event('keydown'));
    await vi.advanceTimersByTimeAsync(IDLE_LIMIT_MS - 60_000);
    expect(api.post).not.toHaveBeenCalled();
    unmount();
  });

  it('signs out on return when the stored record is stale', async () => {
    markActivity(Date.now() - IDLE_LIMIT_MS);
    const { unmount } = renderHook(() => useIdleLogout());
    await vi.advanceTimersByTimeAsync(0);
    expect(api.post).toHaveBeenCalledTimes(1);
    unmount();
  });
});
