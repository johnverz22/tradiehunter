import { useEffect } from 'react';
import api from '../../services/api';
import { isIdle, markActivity } from './lib/idle';

const INPUT_EVENTS = ['pointerdown', 'pointermove', 'keydown', 'wheel', 'touchstart'] as const;
const CHECK_EVERY_MS = 15_000;
const WRITE_EVERY_MS = 5_000;

/**
 * Signs the console out after 15 minutes without input. The queues poll and keep the
 * cookie alive on their own, so only input from a person counts.
 */
export function useIdleLogout(): void {
  useEffect(() => {
    let signingOut = false;
    let lastWrite = 0;

    const expire = async () => {
      if (signingOut) return;
      signingOut = true;
      try {
        await api.post('/auth/admin-logout');
      } finally {
        // A full load drops everything the console had cached.
        window.location.assign('/login?reason=idle');
      }
    };

    const check = () => {
      if (isIdle()) void expire().catch(() => {});
    };

    const onInput = () => {
      // Look before writing: the first input after the computer slept must not revive the session.
      if (signingOut || isIdle()) return check();
      const now = Date.now();
      if (now - lastWrite < WRITE_EVERY_MS) return;
      lastWrite = now;
      markActivity(now);
    };

    // A stale record (tab closed, then reopened) signs out here.
    onInput();
    INPUT_EVENTS.forEach((e) => window.addEventListener(e, onInput, { capture: true, passive: true }));
    document.addEventListener('visibilitychange', check);
    const timer = window.setInterval(check, CHECK_EVERY_MS);

    return () => {
      INPUT_EVENTS.forEach((e) => window.removeEventListener(e, onInput, { capture: true }));
      document.removeEventListener('visibilitychange', check);
      window.clearInterval(timer);
    };
  }, []);
}
