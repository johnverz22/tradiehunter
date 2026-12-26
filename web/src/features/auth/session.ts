import { createContext, useContext } from 'react';

/** Who is signed in, from `GET /auth/admin-me`. The API enforces every rule; this only shapes the UI. */
export interface AdminSession {
  name: string;
  role: 'Staff' | 'Superadmin';
}

export const AdminSessionContext = createContext<AdminSession | null>(null);

export const useAdminSession = () => useContext(AdminSessionContext);

export const isStaffRole = (role: unknown): role is AdminSession['role'] =>
  role === 'Staff' || role === 'Superadmin';

/** Only a Superadmin may warn, suspend, deactivate or reactivate a staff account. */
export function canManageAccount(session: AdminSession | null, targetRole: string): boolean {
  return session?.role === 'Superadmin' || !isStaffRole(targetRole);
}
