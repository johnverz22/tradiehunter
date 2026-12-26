// @vitest-environment jsdom
import { AxiosError, type AxiosResponse, type InternalAxiosRequestConfig } from 'axios';
import { cleanup, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import api from '../../services/api';
import { setStepUpPrompt } from '../../services/stepUp';
import { AdminLogin } from './AdminLogin';

vi.mock('../branding/hooks/useBrandConfig', () => ({ useAppName: () => 'TradieHunter' }));
vi.mock('../branding/components/BrandMark', () => ({ BrandMark: () => null }));
vi.mock('../branding/components/BrandWordmark', () => ({ BrandWordmark: () => null }));

const realAdapter = api.defaults.adapter;
afterEach(() => {
  api.defaults.adapter = realAdapter;
  cleanup();
});

const ok = (config: InternalAxiosRequestConfig, data: unknown = {}): AxiosResponse => ({
  data,
  status: 200,
  statusText: 'OK',
  headers: {},
  config,
});

const stepUpRequired = (config: InternalAxiosRequestConfig) =>
  new AxiosError('forbidden', 'ERR_BAD_REQUEST', config, {}, {
    ...ok(config, { code: 'step_up_required' }),
    status: 403,
  });

describe('staff sign-in', () => {
  it('asks for the emailed code after the password and only then opens the console', async () => {
    const calls: [string | undefined, unknown][] = [];
    api.defaults.adapter = async (config) => {
      calls.push([config.url, JSON.parse(config.data as string)]);
      return ok(config, { challenge: 'abc' });
    };
    const user = userEvent.setup();
    render(
      <MemoryRouter initialEntries={['/login']}>
        <Routes>
          <Route path="/login" element={<AdminLogin />} />
          <Route path="/dashboard" element={<p>dashboard</p>} />
        </Routes>
      </MemoryRouter>,
    );

    await user.type(screen.getByLabelText('Email Address'), 'staff@test.nz');
    await user.type(screen.getByLabelText('Password'), 'secret-password');
    await user.click(screen.getByRole('button', { name: 'Sign in' }));
    await user.type(await screen.findByLabelText('Sign-in code'), '123456');
    await user.click(screen.getByRole('button', { name: 'Verify code' }));

    await waitFor(() => expect(screen.getByText('dashboard')).toBeTruthy());
    expect(calls[1]).toEqual([
      '/auth/admin-verify-code',
      { email: 'staff@test.nz', challenge: 'abc', code: '123456' },
    ]);
  });
});

describe('step-up retry', () => {
  it('repeats the refused request once a code is accepted', async () => {
    let attempts = 0;
    api.defaults.adapter = async (config) => {
      if (++attempts === 1) throw stepUpRequired(config);
      return ok(config, 'done');
    };
    const unregister = setStepUpPrompt(async () => {});

    await expect(api.post('/admin/payouts/1/process', {})).resolves.toMatchObject({ data: 'done' });
    expect(attempts).toBe(2);
    unregister();
  });

  it('gives back the refusal when the dialog is cancelled', async () => {
    api.defaults.adapter = async (config) => {
      throw stepUpRequired(config);
    };
    const unregister = setStepUpPrompt(() => Promise.reject(new Error('cancelled')));

    await expect(api.post('/admin/staff/invite', {})).rejects.toMatchObject({ response: { status: 403 } });
    unregister();
  });
});
