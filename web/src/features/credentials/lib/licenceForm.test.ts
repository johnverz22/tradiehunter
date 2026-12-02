import { describe, expect, it } from 'vitest';
import {
  EMPTY_LICENCE_FORM,
  insuranceFormError,
  insuranceRequestFields,
  licenceFormError,
  licenceRequestFields,
  todayIso,
  type LicenceFormValues,
} from './licenceForm';

const TODAY = '2026-12-02';

const complete: LicenceFormValues = {
  board: 'EWRB',
  licenceClass: '',
  number: 'EL-12345',
  expiresOn: '2027-06-30',
};

describe('licenceFormError (approving a licence)', () => {
  it('accepts a complete form', () => {
    expect(licenceFormError(complete, TODAY)).toBeNull();
  });

  it('asks for the board first, then the number, then the date', () => {
    expect(licenceFormError(EMPTY_LICENCE_FORM, TODAY)).toMatch(/board/i);
    expect(licenceFormError({ ...EMPTY_LICENCE_FORM, board: 'EWRB' }, TODAY)).toMatch(/number/i);
    expect(licenceFormError({ ...EMPTY_LICENCE_FORM, board: 'EWRB', number: '1' }, TODAY)).toMatch(/expiry/i);
  });

  it('treats a board or number of only spaces as missing', () => {
    expect(licenceFormError({ ...complete, board: '   ' }, TODAY)).toMatch(/board/i);
    expect(licenceFormError({ ...complete, number: '  ' }, TODAY)).toMatch(/number/i);
  });

  it('allows a licence that expires today and refuses one that expired yesterday', () => {
    expect(licenceFormError({ ...complete, expiresOn: TODAY }, TODAY)).toBeNull();
    expect(licenceFormError({ ...complete, expiresOn: '2026-12-01' }, TODAY)).toMatch(/expired/i);
  });

  it('does not need a licence class', () => {
    expect(licenceFormError({ ...complete, licenceClass: '' }, TODAY)).toBeNull();
  });
});

describe('licenceRequestFields', () => {
  it('upper-cases and trims the board and number, and sends the expiry as a day', () => {
    const fields = licenceRequestFields({
      board: ' pgdb ',
      licenceClass: '',
      number: ' PG-9 ',
      expiresOn: '2027-01-15',
    });
    expect(fields).toEqual({
      licenceBoard: 'PGDB',
      licenceClass: undefined,
      licenceNumber: 'PG-9',
      licenceExpiresOn: '2027-01-15T00:00:00',
    });
  });

  it('keeps a class when one is given', () => {
    expect(licenceRequestFields({ ...complete, licenceClass: ' Class 1 ' }).licenceClass).toBe('Class 1');
  });
});

describe('insuranceFormError (approving insurance)', () => {
  it('needs only a future expiry date', () => {
    expect(insuranceFormError(EMPTY_LICENCE_FORM, TODAY)).toMatch(/expiry/i);
    expect(insuranceFormError({ ...EMPTY_LICENCE_FORM, expiresOn: '2026-12-01' }, TODAY)).toMatch(/expired/i);
    expect(insuranceFormError({ ...EMPTY_LICENCE_FORM, expiresOn: TODAY }, TODAY)).toBeNull();
  });

  it('sends the expiry in the licence field the API reads', () => {
    expect(insuranceRequestFields({ ...EMPTY_LICENCE_FORM, expiresOn: '2027-03-01' })).toEqual({
      licenceExpiresOn: '2027-03-01T00:00:00',
    });
  });
});

describe('todayIso', () => {
  it('uses the local calendar day with zero padding', () => {
    expect(todayIso(new Date(2026, 0, 5, 23, 59))).toBe('2026-01-05');
    expect(todayIso(new Date(2026, 11, 2, 0, 1))).toBe('2026-12-02');
  });
});
