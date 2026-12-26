import { useEffect } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import * as signalR from '@microsoft/signalr';

// VITE_API_URL includes the /api suffix (e.g. http://localhost:5000/api);
// the hub lives on the same host outside /api.
const API_BASE = (import.meta.env.VITE_API_URL ?? 'http://localhost:5000/api').replace(/\/+$/, '');
const HUB_URL = `${API_BASE.replace(/\/api$/, '')}/hubs/jobs`;

/**
 * Subscribes to staff realtime events on the jobs hub (cookie auth, same as
 * the REST client). When a tradie's profile or presence changes in the app —
 * e.g. they toggle availability — the admin user/application queries are
 * invalidated so open pages refresh without a manual reload.
 */
export const useUserRealtime = () => {
  const qc = useQueryClient();

  useEffect(() => {
    const connection = new signalR.HubConnectionBuilder()
      .withUrl(HUB_URL, {
        withCredentials: true,
        // The API refuses cookie-authenticated POSTs (the hub negotiate) without it.
        headers: { 'X-Requested-With': 'XMLHttpRequest' },
      })
      .withAutomaticReconnect()
      .build();

    connection.on('UserProfileChanged', () => {
      qc.invalidateQueries({ queryKey: ['admin', 'users'] });
      qc.invalidateQueries({ queryKey: ['admin', 'applications'] });
    });

    connection.start().catch(() => {
      // Realtime is best-effort; pages still work on normal query refreshes.
    });

    return () => {
      void connection.stop();
    };
  }, [qc]);
};
