import React from 'react';
import { Routes, Route, Navigate } from 'react-router-dom';

import AdminLayout from './layout/AdminLayout';
import { PaymentModeGate } from './layout/PaymentModeGate';
import { AdminLogin } from './features/auth/AdminLogin';
import { StaffActivate } from './features/auth/pages/StaffActivate';
import Forbidden from './pages/Forbidden';

// ── Lazy-loaded feature pages ─────────────────────────────────────────────────
const Dashboard = React.lazy(() =>
  import('./features/dashboard/pages/DashboardPage').then((m) => ({ default: m.DashboardPage })),
);
const UserList = React.lazy(() =>
  import('./features/users/pages/UserListPage').then((m) => ({ default: m.UserListPage })),
);
const UserDetail = React.lazy(() =>
  import('./features/users/pages/UserDetailPage').then((m) => ({ default: m.UserDetailPage })),
);
const JobList = React.lazy(() =>
  import('./features/jobs/pages/JobListPage').then((m) => ({ default: m.JobListPage })),
);
const JobDetail = React.lazy(() =>
  import('./features/jobs/pages/JobDetailPage').then((m) => ({ default: m.JobDetailPage })),
);
const Disputes = React.lazy(() =>
  import('./features/disputes/pages/DisputesPage').then((m) => ({ default: m.DisputesPage })),
);
const ApplicationList = React.lazy(() =>
  import('./features/applications/pages/ApplicationList').then((m) => ({
    default: m.ApplicationList,
  })),
);
const ApplicationDetail = React.lazy(() =>
  import('./features/applications/pages/ApplicationDetail').then((m) => ({
    default: m.ApplicationDetail,
  })),
);
const CredentialQueue = React.lazy(() =>
  import('./features/credentials/pages/CredentialQueue').then((m) => ({
    default: m.CredentialQueue,
  })),
);
const DisputeDetail = React.lazy(() =>
  import('./features/disputes/pages/DisputeDetailPage').then((m) => ({
    default: m.DisputeDetailPage,
  })),
);
const PaymentQueue = React.lazy(() =>
  import('./features/payments/pages/PaymentQueue').then((m) => ({
    default: m.PaymentQueue,
  })),
);
const OverduePayments = React.lazy(() =>
  import('./features/payments/pages/OverduePayments').then((m) => ({
    default: m.OverduePayments,
  })),
);
const FeeStatements = React.lazy(() =>
  import('./features/fees/pages/FeeStatementsPage').then((m) => ({ default: m.FeeStatementsPage })),
);
const FeeStatementDetail = React.lazy(() =>
  import('./features/fees/pages/FeeStatementDetailPage').then((m) => ({
    default: m.FeeStatementDetailPage,
  })),
);
const FeeLedger = React.lazy(() =>
  import('./features/fees/pages/FeeLedgerPage').then((m) => ({ default: m.FeeLedgerPage })),
);
const Settings = React.lazy(() =>
  import('./features/settings/pages/SettingsPage').then((m) => ({ default: m.SettingsPage })),
);
const Services = React.lazy(() =>
  import('./features/settings/pages/ServicesPage').then((m) => ({ default: m.ServicesPage })),
);
const RefundQueue = React.lazy(() =>
  import('./features/refunds/pages/RefundQueue').then((m) => ({ default: m.RefundQueue })),
);
const PayoutQueue = React.lazy(() =>
  import('./features/payouts/pages/PayoutQueue').then((m) => ({ default: m.PayoutQueue })),
);
const PayoutBatches = React.lazy(() =>
  import('./features/payouts/pages/PayoutBatches').then((m) => ({ default: m.PayoutBatches })),
);
const PayoutBatchDetail = React.lazy(() =>
  import('./features/payouts/pages/PayoutBatchDetail').then((m) => ({
    default: m.PayoutBatchDetail,
  })),
);
const AuditLogs = React.lazy(() =>
  import('./features/admin/AuditLogs').then((m) => ({ default: m.AuditLogs })),
);

import { useEffect, useState } from 'react';
import api from './services/api';
import { AdminSessionContext, isStaffRole, type AdminSession } from './features/auth/session';

// ── Route guards ──────────────────────────────────────────────────────────────

/**
 * Requires an active AdminCookie session for a staff role.
 * Checks via GET /api/auth/admin-me on mount and shares the answer with the pages below.
 */
const RequireAdmin: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const [session, setSession] = useState<AdminSession | 'anonymous' | 'forbidden' | null>(null);

  useEffect(() => {
    api
      .get<{ name?: string; role?: string }>('/auth/admin-me')
      .then(({ data }) =>
        setSession(
          isStaffRole(data.role) ? { name: data.name || 'Admin', role: data.role } : 'forbidden',
        ),
      )
      .catch((error) =>
        setSession(error?.response?.status === 403 ? 'forbidden' : 'anonymous'),
      );
  }, []);

  if (session === null) {
    return (
      <div className="min-h-screen flex items-center justify-center bg-[var(--paper)]">
        <span role="status" className="text-[var(--ink-soft)] text-sm">Checking session…</span>
      </div>
    );
  }

  if (session === 'anonymous') return <Navigate to="/login" replace />;
  if (session === 'forbidden') return <Navigate to="/403" replace />;

  return <AdminSessionContext.Provider value={session}>{children}</AdminSessionContext.Provider>;
};

// ── App ───────────────────────────────────────────────────────────────────────

function App() {
  return (
    <React.Suspense
      fallback={
        <div className="min-h-screen flex items-center justify-center bg-[var(--paper)]">
          <span role="status" className="text-[var(--ink-soft)] text-sm">Loading…</span>
        </div>
      }
    >
      <Routes>
        {/* Public */}
        <Route path="/login" element={<AdminLogin />} />
        <Route path="/staff/activate" element={<StaffActivate />} />
        <Route path="/403" element={<Forbidden />} />
        <Route path="/" element={<Navigate to="/dashboard" replace />} />

        {/* Protected admin routes */}
        <Route
          element={
            <RequireAdmin>
              <AdminLayout />
            </RequireAdmin>
          }
        >
          <Route path="dashboard" element={<Dashboard />} />
          <Route path="users" element={<UserList />} />
          <Route path="users/:id" element={<UserDetail />} />
          <Route path="jobs" element={<JobList />} />
          <Route path="jobs/:id" element={<JobDetail />} />
          <Route path="applications" element={<ApplicationList />} />
          <Route path="applications/:userId" element={<ApplicationDetail />} />
          <Route path="credentials" element={<CredentialQueue />} />
          <Route
            path="payments"
            element={
              <PaymentModeGate to="/payments">
                <PaymentQueue />
              </PaymentModeGate>
            }
          />
          <Route
            path="payments/overdue"
            element={
              <PaymentModeGate to="/payments">
                <OverduePayments />
              </PaymentModeGate>
            }
          />
          <Route
            path="payouts"
            element={
              <PaymentModeGate to="/payouts">
                <PayoutQueue />
              </PaymentModeGate>
            }
          />
          <Route
            path="payouts/batches"
            element={
              <PaymentModeGate to="/payouts">
                <PayoutBatches />
              </PaymentModeGate>
            }
          />
          <Route
            path="payouts/batches/:id"
            element={
              <PaymentModeGate to="/payouts">
                <PayoutBatchDetail />
              </PaymentModeGate>
            }
          />
          <Route path="disputes" element={<Disputes />} />
          <Route path="disputes/:jobId" element={<DisputeDetail />} />
          <Route
            path="refunds"
            element={
              <PaymentModeGate to="/refunds">
                <RefundQueue />
              </PaymentModeGate>
            }
          />
          <Route
            path="fee-statements"
            element={
              <PaymentModeGate to="/fee-statements">
                <FeeStatements />
              </PaymentModeGate>
            }
          />
          <Route
            path="fee-statements/:id"
            element={
              <PaymentModeGate to="/fee-statements">
                <FeeStatementDetail />
              </PaymentModeGate>
            }
          />
          <Route
            path="fee-ledger"
            element={
              <PaymentModeGate to="/fee-ledger">
                <FeeLedger />
              </PaymentModeGate>
            }
          />
          <Route path="audit-logs" element={<AuditLogs />} />
          <Route path="settings" element={<Settings />} />
          <Route path="settings/services" element={<Services />} />
        </Route>

        {/* Catch-all */}
        <Route path="*" element={<Navigate to="/dashboard" replace />} />
      </Routes>
    </React.Suspense>
  );
}

export default App;
