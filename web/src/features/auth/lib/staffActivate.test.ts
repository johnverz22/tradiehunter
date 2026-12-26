import { AxiosError, type InternalAxiosRequestConfig } from 'axios';
import { describe, expect, it } from 'vitest';
import {
  activationErrorMessage,
  activationRequest,
  hasErrors,
  validateActivation,
} from './staffActivate';

const ok = { email: 'new.staff@test.nz', password: 'E2e!Staff123456', confirm: 'E2e!Staff123456' };

function axiosError(status: number, data: unknown): AxiosError {
  return new AxiosError('failed', 'ERR_BAD_REQUEST', { headers: {} } as InternalAxiosRequestConfig, {}, {
    status,
    statusText: '',
    headers: {},
    config: { headers: {} } as InternalAxiosRequestConfig,
    data,
  });
}

describe('validateActivation', () => {
  it('accepts a valid form', () => {
    expect(validateActivation(ok)).toEqual({});
  });

  it('requires every field', () => {
    const e = validateActivation({ email: '', password: '', confirm: '' });
    expect(Object.keys(e).sort()).toEqual(['confirm', 'email', 'password']);
    expect(hasErrors(e)).toBe(true);
  });

  it('rejects a malformed email', () => {
    expect(validateActivation({ ...ok, email: 'not-an-email' }).email).toMatch(/valid email/);
  });

  it('rejects a password under 12 characters', () => {
    expect(validateActivation({ ...ok, password: 'Ab1!', confirm: 'Ab1!' }).password).toMatch(/at least 12/);
  });

  it('accepts exactly 12 characters', () => {
    expect(validateActivation({ ...ok, password: 'Ab1!Cd2@Ef3#', confirm: 'Ab1!Cd2@Ef3#' })).toEqual({});
  });

  it('blocks a mismatched confirmation', () => {
    expect(validateActivation({ ...ok, confirm: 'different' }).confirm).toBe('Passwords do not match');
  });
});

describe('activationRequest', () => {
  it('trims the email and maps the password to newPassword', () => {
    expect(activationRequest({ ...ok, email: '  new.staff@test.nz ' }, 'tok')).toEqual({
      email: 'new.staff@test.nz',
      token: 'tok',
      newPassword: ok.password,
    });
  });
});

describe('activationErrorMessage', () => {
  it('shows the backend message for a bad token', () => {
    expect(activationErrorMessage(axiosError(400, { message: 'Invalid email or token.' }))).toBe(
      'Invalid email or token.',
    );
  });

  it('shows the already-activated message', () => {
    expect(
      activationErrorMessage(axiosError(400, { message: 'Account is already activated. Please log in.' })),
    ).toBe('Account is already activated. Please log in.');
  });

  it('joins FluentValidation messages', () => {
    const msg = activationErrorMessage(
      axiosError(400, [{ errorMessage: 'A' }, { errorMessage: 'B' }, { other: 1 }]),
    );
    expect(msg).toBe('A B');
  });

  it('falls back when the body has nothing usable', () => {
    expect(activationErrorMessage(axiosError(500, ''))).toMatch(/Could not activate/);
    expect(activationErrorMessage(new Error('boom'))).toMatch(/Could not activate/);
  });

  it('says the API is unreachable when there was no response', () => {
    const err = new AxiosError('Network Error', 'ERR_NETWORK', { baseURL: 'http://x/api', headers: {} } as InternalAxiosRequestConfig);
    expect(activationErrorMessage(err)).toMatch(/Cannot reach the API at http:\/\/x\/api/);
  });
});
