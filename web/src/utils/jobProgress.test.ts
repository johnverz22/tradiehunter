import { describe, expect, it } from 'vitest';
import { getJobProgress } from './jobProgress';
import type { AdminStatusHistory } from '../services/adminApi';

const current = (status: string, flowVersion: number) => {
  const p = getJobProgress(status, [], flowVersion);
  return [p.steps.length, p.currentIndex];
};

describe('getJobProgress', () => {
  it.each([
    ['Requested', 0],
    ['Booked', 1],
    ['InProgress', 2],
    ['AwaitingConfirmation', 3],
    ['AwaitingPayment', 4],
    ['PaymentReview', 4],
    ['Completed', 5],
  ])('flow v2: %s is step %i of 6', (status, index) => {
    expect(current(status, 2)).toEqual([6, index]);
  });

  it.each([
    ['Requested', 0],
    ['AwaitingPayment', 0],
    ['PaymentReview', 0],
    ['Booked', 1],
    ['InProgress', 2],
    ['AwaitingConfirmation', 2],
    ['Completed', 3],
  ])('flow v1: %s is step %i of 4', (status, index) => {
    expect(current(status, 1)).toEqual([4, index]);
  });

  it('halts a disputed job at the step it had reached', () => {
    const history = [
      { toStatus: 'AwaitingConfirmation', changedAtUtc: '2026-12-01T00:00:00Z' },
      { toStatus: 'Disputed', changedAtUtc: '2026-12-02T00:00:00Z' },
    ] as AdminStatusHistory[];
    const p = getJobProgress('Disputed', history, 2);
    expect([p.currentIndex, p.state]).toEqual([3, 'disputed']);
  });
});
