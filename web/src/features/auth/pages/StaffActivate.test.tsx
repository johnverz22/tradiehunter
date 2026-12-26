// @vitest-environment jsdom
import { AxiosError, type InternalAxiosRequestConfig } from 'axios';
import { cleanup, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

// `post` records calls; the result comes from a plain function so a rejected promise is never
// created (or tracked) by a spy, which would surface as an unhandled rejection.
const post = vi.fn();
let respond: () => Promise<unknown> = () => Promise.resolve({ data: {} });
vi.mock('../../../services/api', () => ({
  default: {
    post: (...a: unknown[]) => {
      post(...a);
      return respond();
    },
  },
}));
vi.mock('../../branding/hooks/useBrandConfig', () => ({ useAppName: () => 'TradieHunter' }));
vi.mock('../../branding/components/BrandMark', () => ({ BrandMark: () => null }));
vi.mock('../../branding/components/BrandWordmark', () => ({ BrandWordmark: () => null }));

import { StaffActivate } from './StaffActivate';

const PASSWORD = 'E2e!Staff123456';

function renderAt(url: string) {
  return render(
    <MemoryRouter initialEntries={[url]}>
      <Routes>
        <Route path="/staff/activate" element={<StaffActivate />} />
        <Route path="/login" element={<p>login page</p>} />
      </Routes>
    </MemoryRouter>,
  );
}

async function fill(user: ReturnType<typeof userEvent.setup>, email: string, pw: string, confirm: string) {
  await user.type(screen.getByLabelText('Email Address'), email);
  await user.type(screen.getByLabelText('New password'), pw);
  await user.type(screen.getByLabelText('Confirm password'), confirm);
}

const submit = () => screen.getByRole('button', { name: 'Activate account' });

beforeEach(() => {
  post.mockReset();
  respond = () => Promise.resolve({ data: {} });
});
afterEach(cleanup);

describe('StaffActivate', () => {
  it('renders the form for an invite link', () => {
    renderAt('/staff/activate?token=abc');
    expect(screen.getByRole('heading', { name: 'Activate your account' })).toBeTruthy();
    expect(screen.getByLabelText('Email Address')).toBeTruthy();
    expect(screen.getByLabelText('New password')).toBeTruthy();
    expect(screen.getByLabelText('Confirm password')).toBeTruthy();
    expect((submit() as HTMLButtonElement).disabled).toBe(false);
  });

  it('warns and disables submit when the link has no token', () => {
    renderAt('/staff/activate');
    expect(screen.getByText('Invite link incomplete')).toBeTruthy();
    expect((submit() as HTMLButtonElement).disabled).toBe(true);
  });

  it('blocks a password mismatch without calling the API', async () => {
    const user = userEvent.setup();
    renderAt('/staff/activate?token=abc');
    await fill(user, 'new.staff@test.nz', PASSWORD, PASSWORD + 'x');
    await user.click(submit());
    expect(await screen.findByText('Passwords do not match')).toBeTruthy();
    expect(post).not.toHaveBeenCalled();
  });

  it('blocks a short password', async () => {
    const user = userEvent.setup();
    renderAt('/staff/activate?token=abc');
    await fill(user, 'new.staff@test.nz', 'Ab1!', 'Ab1!');
    await user.click(submit());
    expect(await screen.findByText(/at least 12 characters$/)).toBeTruthy();
    expect(post).not.toHaveBeenCalled();
  });

  it('submits email, token and password, then confirms with a link to /login', async () => {
    const user = userEvent.setup();
    renderAt('/staff/activate?token=abc');
    await fill(user, ' new.staff@test.nz ', PASSWORD, PASSWORD);
    await user.click(submit());

    await waitFor(() => expect(screen.getByRole('heading', { name: 'Account activated' })).toBeTruthy());
    expect(post).toHaveBeenCalledWith('/admin/staff/set-password', {
      email: 'new.staff@test.nz',
      token: 'abc',
      newPassword: PASSWORD,
    });
    await user.click(screen.getByRole('link', { name: 'Go to sign in' }));
    expect(await screen.findByText('login page')).toBeTruthy();
  });

  it('shows the backend message in a banner and keeps the form', async () => {
    respond = () => Promise.reject(
      new AxiosError('bad', 'ERR_BAD_REQUEST', { headers: {} } as InternalAxiosRequestConfig, {}, {
        status: 400,
        statusText: '',
        headers: {},
        config: { headers: {} } as InternalAxiosRequestConfig,
        data: { message: 'Invalid email or token.' },
      }),
    );
    const user = userEvent.setup();
    renderAt('/staff/activate?token=abc');
    await fill(user, 'new.staff@test.nz', PASSWORD, PASSWORD);
    await user.click(submit());

    expect(await screen.findByText('Invalid email or token.')).toBeTruthy();
    expect(screen.getByRole('heading', { name: 'Activate your account' })).toBeTruthy();
  });
});
