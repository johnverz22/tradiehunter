import axios from 'axios';

/** The server's `message`, or `fallback` when the response carries none. */
export function apiMessage(err: unknown, fallback: string): string {
  if (axios.isAxiosError<{ message?: string }>(err)) return err.response?.data?.message ?? fallback;
  return fallback;
}
