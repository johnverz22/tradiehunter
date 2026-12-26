import { describe, expect, it } from 'vitest';
import { canManageAccount } from './session';

const staff = { name: 'S', role: 'Staff' } as const;
const superadmin = { name: 'A', role: 'Superadmin' } as const;

describe('canManageAccount', () => {
  it('keeps staff accounts for a Superadmin', () => {
    for (const target of ['Staff', 'Superadmin']) {
      expect(canManageAccount(staff, target)).toBe(false);
      expect(canManageAccount(null, target)).toBe(false);
      expect(canManageAccount(superadmin, target)).toBe(true);
    }
  });

  it('lets any staff member manage homeowners and tradies', () => {
    expect(canManageAccount(staff, 'Homeowner')).toBe(true);
    expect(canManageAccount(staff, 'Tradie')).toBe(true);
  });
});
