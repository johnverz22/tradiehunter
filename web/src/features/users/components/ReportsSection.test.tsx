// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import * as api from '../../../services/adminApi';
import { navItemsFor } from '../../../layout/navItems';
import { identityLabel } from '../lib/identityLabel';
import { ReportsCard, WarningsCard } from './ReportsSection';

vi.mock('../../../services/adminApi', () => ({
  fetchTradieReports: vi.fn(),
  reviewTradieReport: vi.fn(),
  fetchUserWarnings: vi.fn(),
  decideWarning: vi.fn(),
  warnUser: vi.fn(),
}));

const report = {
  id: 4,
  jobId: 12,
  jobTitle: 'Leaking tap',
  type: 'CredentialConcern',
  text: 'No licence card',
  createdAtUtc: '2026-12-01T00:00:00Z',
};

const warning = {
  id: 9,
  reason: 'No licence card on site',
  issuedAtUtc: '2026-12-01T00:00:00Z',
  disputeDeadlineUtc: '2026-12-08T00:00:00Z',
  canDispute: false,
  disputedAtUtc: '2026-12-02T00:00:00Z',
  disputeText: 'I showed it',
  attachmentUrls: [],
};

const show = (node: React.ReactElement) =>
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <MemoryRouter>{node}</MemoryRouter>
    </QueryClientProvider>,
  );

beforeEach(() => {
  vi.mocked(api.fetchTradieReports).mockResolvedValue([report]);
  vi.mocked(api.fetchUserWarnings).mockResolvedValue([warning]);
  vi.mocked(api.reviewTradieReport).mockResolvedValue(undefined);
  vi.mocked(api.warnUser).mockResolvedValue(undefined);
  vi.mocked(api.decideWarning).mockResolvedValue(warning);
});

afterEach(() => {
  cleanup();
  vi.clearAllMocks();
});

it('marks a report reviewed with no action', async () => {
  show(<ReportsCard userId="tr" />);

  fireEvent.click(await screen.findByRole('button', { name: 'No action' }));

  await waitFor(() => expect(api.reviewTradieReport).toHaveBeenCalledWith(4));
});

it('warns from a report with its id', async () => {
  show(<ReportsCard userId="tr" />);

  fireEvent.click(await screen.findByRole('button', { name: 'Warn from report' }));
  fireEvent.change(screen.getByRole('textbox'), { target: { value: 'Carry your card' } });
  fireEvent.click(screen.getByRole('button', { name: 'Send warning' }));

  await waitFor(() => expect(api.warnUser).toHaveBeenCalledWith('tr', 'Carry your card', 4));
});

it('decides a disputed warning with a note', async () => {
  show(<WarningsCard userId="tr" />);

  fireEvent.click(await screen.findByRole('button', { name: 'Withdraw' }));
  fireEvent.change(screen.getByRole('textbox'), { target: { value: 'Card confirmed' } });
  fireEvent.click(screen.getByRole('button', { name: 'Withdraw warning' }));

  await waitFor(() => expect(api.decideWarning).toHaveBeenCalledWith(9, 'Withdrawn', 'Card confirmed'));
});

it('labels identity by how it was checked', () => {
  expect(identityLabel({ isVerified: true, verificationSource: 'Auto' })).toBe('Not yet checked');
  expect(identityLabel({ isVerified: true, verificationSource: 'Staff' })).toBe('Verified');
  expect(identityLabel({ isVerified: false })).toBe('Unverified');
});

it('hides the review queues only while off and empty', () => {
  const open = {
    pendingPayments: 0,
    pendingRefunds: 0,
    pendingPayouts: 0,
    pendingFeeReceipts: 0,
    overdueFeeStatements: 0,
    pendingCredentials: 0,
  };
  const labels = (on: boolean, pendingCredentials: number) =>
    navItemsFor('Platform', { ...open, pendingCredentials }, on).map((i) => i.label);

  expect(labels(false, 0)).not.toContain('Credentials');
  expect(labels(false, 0)).not.toContain('Applications');
  expect(labels(false, 2)).toContain('Credentials');
  expect(labels(true, 0)).toContain('Applications');
});
