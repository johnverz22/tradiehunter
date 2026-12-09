import axios from 'axios';

/** The API's `message` when it sent one. */
export function describeError(error: unknown): string {
  if (axios.isAxiosError(error)) {
    const data: unknown = error.response?.data;
    if (typeof data === 'object' && data !== null && 'message' in data) {
      return String((data as { message: unknown }).message);
    }
  }
  return 'Please try again.';
}
