import api from './api';

// ── Shared ────────────────────────────────────────────────────────────────────

export interface PagedResult<T> {
  items: T[];
  totalCount: number;
  page: number;
  pageSize: number;
  totalPages: number;
}

// ── Stats ─────────────────────────────────────────────────────────────────────

export interface AdminStats {
  totalUsers: number;
  activeJobs: number;
  pendingDisputes: number;
  todaySignups: number;
  jobsByStatus: Record<string, number>;
  signupsOverTime: Record<string, number>;
}

export const fetchStats = (): Promise<AdminStats> =>
  api.get('/admin/stats').then((r) => r.data);

// ── Metrics ───────────────────────────────────────────────────────────────────

export interface MetricsWindow {
  activationRatePct: number;
  avgMatchToConfirmationHours: number;
  avgMatchToAwaitingPaymentHours?: number;
  avgPaymentVerificationHours?: number;
  tradieResponseRatePct: number;
  reviewCompletionRatePct: number;
  totalJobs: number;
  totalSignups: number;
}

export interface AdminMetrics {
  last7Days: MetricsWindow;
  last30Days: MetricsWindow;
  allTime: MetricsWindow;
}

export const fetchMetrics = (): Promise<AdminMetrics> =>
  api.get('/admin/metrics').then((r) => r.data);

// ── Users ─────────────────────────────────────────────────────────────────────

export interface AdminUserListItem {
  id: string;
  fullName: string;
  email: string;
  role: string;
  isActive: boolean;
  isVerified: boolean;
  verificationSource?: 'Staff' | 'Auto' | null;
  createdAtUtc: string;
  jobCount: number;
}

export interface AdminReviewSummary {
  id: string;
  jobId: number;
  reviewerName: string;
  rating: number;
  comment?: string;
  createdAtUtc: string;
}

export interface AdminJobSummary {
  id: number;
  title: string;
  category: string;
  status: string;
  homeownerName: string;
  tradeName?: string;
  createdAtUtc: string;
  updatedAtUtc: string;
}


export interface AccountFlag {
  id: number;
  userId: string;
  type: 'RepeatCanceller' | 'RepeatNoShow' | 'Abuse' | 'Manual';
  counter: number;
  thresholdHit: boolean;
  createdBy?: string;
  createdAtUtc: string;
  note?: string;
  resolved: boolean;
  resolvedAtUtc?: string;
}

export interface AdminAccountStatusNote {
  note: string;
  byName?: string;
  atUtc: string;
}

export interface AdminCredential {
  id: number;
  /** Short-lived (15 min) read link for the uploaded file. */
  downloadUrl?: string;
  type: string;
  status: 'Pending' | 'Approved' | 'Rejected' | string;
  originalFileName: string;
  rejectReason?: string;
  rejectReasonCode?: string | null;
  reviewedAtUtc?: string;
  submittedAtUtc?: string;
  licenceBoard?: string | null;
  licenceClass?: string | null;
  licenceNumber?: string | null;
  licenceExpiresUtc?: string | null;
  /** Service the credential was uploaded for. Null for Identity/Other and for older uploads. */
  serviceId?: number | null;
  serviceName?: string | null;
  /** Set when the credential does not line up with the services the tradie offers. */
  eligibilityWarning?: string | null;
}

export interface AdminTradieRate {
  serviceId: number;
  serviceName: string;
  requiresLicence: boolean;
  hourlyRate: number;
}

export interface AdminScheduleSlot {
  /** 0 = Sunday … 6 = Saturday. */
  weekday: number;
  startTime: string;
  endTime: string;
}

export interface AdminTradieDetails {
  bio?: string;
  registrationNumber?: string;
  isAvailable: boolean;
  online: boolean;
  lastSeenAtUtc: string | null;
  hasInsurance: boolean;
  isGstRegistered: boolean;
  address?: string;
  serviceRadiusKm: number;
  cancellationCount: number;
  bankAccountName?: string;
  bankAccountMasked?: string;
  bankAccountVerified: boolean;
  credentials: AdminCredential[];
  rates: AdminTradieRate[];
  schedule: AdminScheduleSlot[];
  isOfferable: boolean;
  /** How many listed services have no licence/insurance block. */
  offerableServiceCount: number;
  eligibilityIssues: string[];
  /** Same codes as the server-side eligibility rule (13b A8). */
  eligibilityReasons: EligibilityReason[];
  /** Set when staff verified the tradie by hand (13b A4). */
  verifiedOverrideReason?: string | null;
  verifiedOverrideAtUtc?: string | null;
  /** When staff last confirmed the payout account (13b A7). */
  bankVerifiedAtUtc?: string | null;
}

export type EligibilityReasonCode =
  | 'account_not_active'
  | 'unavailable'
  | 'offline'
  | 'no_location'
  | 'no_rate_for_service'
  | 'not_licensed';

export interface EligibilityReason {
  code: EligibilityReasonCode | string;
  message: string;
  serviceId?: number | null;
  serviceName?: string | null;
}

export interface AdminUserDetail extends AdminUserListItem {
  flags: AccountFlag[];
  tradeType?: string;
  businessName?: string;
  averageRating: number;
  reviewCount: number;
  completedJobCount: number;
  disputeCount: number;
  phoneNumber?: string;
  emailVerified: boolean;
  emailBouncedAtUtc?: string;
  deactivation?: AdminAccountStatusNote;
  reactivation?: AdminAccountStatusNote;
  tradieDetails?: AdminTradieDetails;
  /** Star ("1".."5") → number of reviews. */
  ratingBreakdown: Record<string, number>;
  recentJobs: AdminJobSummary[];
  topReviews: AdminReviewSummary[];
  recentReviews: AdminReviewSummary[];
}

export interface UserStatusChangeResult {
  emailSent: boolean;
}

export interface UserListParams {
  search?: string;
  flaggedOnly?: boolean;
  role?: string;
  isActive?: boolean;
  page?: number;
  pageSize?: number;
  sortBy?: string;
  sortDesc?: boolean;
}

export const fetchUsers = (params: UserListParams = {}): Promise<PagedResult<AdminUserListItem>> =>
  api.get('/admin/users', { params }).then((r) => r.data);

export const fetchUserDetail = (id: string): Promise<AdminUserDetail> =>
  api.get(`/admin/users/${id}`).then((r) => r.data);

// ── Application review (13b A3/A4/A7) ─────────────────────────────────────────

export type SlaColour = 'green' | 'amber' | 'red';
export type ReadinessState = 'incomplete' | 'waiting_for_review' | 'action_needed' | 'live';

export interface ApplicationClaim {
  claimedById: string;
  claimedByName: string;
  claimedAtUtc: string;
  isMine: boolean;
}

export interface ApplicationListItem {
  tradieUserId: string;
  tradieName: string;
  tradieEmail: string;
  tradeType: string;
  businessName?: string | null;
  state: ReadinessState;
  pendingCount: number;
  oldestSubmittedAtUtc?: string | null;
  waitingMinutes: number;
  sla: SlaColour;
  claim?: ApplicationClaim | null;
}

export interface ApplicationCredential extends AdminCredential {
  downloadUrl: string;
  submittedAtUtc: string;
}

export interface ReadinessItem {
  code: string;
  done: boolean;
  required: boolean;
  detail?: string | null;
}

export interface RejectReasonCodeOption {
  code: string;
  label: string;
}

export interface ApplicationDetail {
  tradieUserId: string;
  tradieName: string;
  tradieEmail: string;
  phone?: string | null;
  tradeType: string;
  businessName?: string | null;
  registrationNumber?: string | null;
  isVerified: boolean;
  readiness: { state: ReadinessState; items: ReadinessItem[]; missing: string[] };
  waitingMinutes: number;
  sla: SlaColour;
  claim?: ApplicationClaim | null;
  credentials: ApplicationCredential[];
  eligibilityReasons: EligibilityReason[];
  /** True when the tradie can be suggested for at least one listed service. */
  isOfferable: boolean;
  /** How many listed services have no licence/insurance block. */
  offerableServiceCount: number;
  /** How many distinct services the tradie has rates for. */
  serviceCount: number;
  verifiedOverrideReason?: string | null;
  verifiedOverrideAtUtc?: string | null;
  verifiedOverrideByName?: string | null;
  verificationSource?: 'Staff' | 'Auto' | null;
  bankAccountName?: string | null;
  bankAccountMasked?: string | null;
  bankAccountVerified: boolean;
  bankVerifiedAtUtc?: string | null;
  rejectReasonCodes: RejectReasonCodeOption[];
}

export const fetchApplications = (
  params: { page?: number; pageSize?: number } = {},
): Promise<PagedResult<ApplicationListItem>> =>
  api.get('/admin/applications', { params }).then((r) => r.data);

export const fetchApplication = (userId: string): Promise<ApplicationDetail> =>
  api.get(`/admin/applications/${userId}`).then((r) => r.data);

export const claimApplication = (userId: string, takeOver = false): Promise<void> =>
  api
    .post(`/admin/applications/${userId}/claim`, null, { params: { takeOver } })
    .then(() => undefined);

export const releaseApplication = (userId: string): Promise<void> =>
  api.delete(`/admin/applications/${userId}/claim`).then(() => undefined);

export const overrideVerifyUser = (userId: string, reason: string): Promise<void> =>
  api.post(`/admin/applications/${userId}/verify-override`, { reason }).then(() => undefined);

export const revokeVerifyOverride = (userId: string, reason: string): Promise<void> =>
  api
    .post(`/admin/applications/${userId}/verify-override/revoke`, { reason })
    .then(() => undefined);

export const verifyBankAccount = (
  userId: string,
  verified: boolean,
  note?: string,
): Promise<void> =>
  api
    .post(`/admin/applications/${userId}/bank-verification`, { verified, note })
    .then(() => undefined);

export const deactivateUser = (id: string, reason: string): Promise<UserStatusChangeResult> =>
  api.post(`/admin/users/${id}/deactivate`, { reason }).then((r) => r.data);

export const reactivateUser = (id: string, note: string): Promise<UserStatusChangeResult> =>
  api.post(`/admin/users/${id}/reactivate`, { note }).then((r) => r.data);

export const warnUser = (id: string, reason: string, reportId?: number): Promise<void> =>
  api.post(`/admin/users/${id}/warn`, { reason, reportId }).then(() => undefined);

// ── P14: reports and warnings (SPECS §16) ────────────────────────────────────

export interface TradieReport {
  id: number;
  jobId: number;
  jobTitle?: string | null;
  type: 'CredentialRejected' | 'InsuranceNotShown' | 'CredentialConcern' | string;
  text: string;
  createdAtUtc: string;
  reviewedAtUtc?: string | null;
  warningId?: number | null;
}

export interface UserWarning {
  id: number;
  reason: string;
  issuedAtUtc: string;
  disputeDeadlineUtc: string;
  canDispute: boolean;
  jobId?: number | null;
  jobTitle?: string | null;
  disputeText?: string | null;
  disputedAtUtc?: string | null;
  attachmentUrls: string[];
  outcome?: 'Upheld' | 'Withdrawn' | null;
  decisionNote?: string | null;
  decidedAtUtc?: string | null;
}

export const fetchTradieReports = (userId: string): Promise<TradieReport[]> =>
  api.get(`/admin/users/${userId}/reports`).then((r) => r.data);

export const reviewTradieReport = (reportId: number): Promise<void> =>
  api.post(`/admin/reports/${reportId}/review`).then(() => undefined);

export const fetchUserWarnings = (userId: string): Promise<UserWarning[]> =>
  api.get(`/admin/users/${userId}/warnings`).then((r) => r.data);

export const decideWarning = (
  warningId: number,
  outcome: 'Upheld' | 'Withdrawn',
  note: string,
): Promise<UserWarning> =>
  api.post(`/admin/warnings/${warningId}/decide`, { outcome, note }).then((r) => r.data);

export const suspendUser = (id: string, reason: string): Promise<void> =>
  api.post(`/admin/users/${id}/suspend`, { reason }).then(() => undefined);

export const resolveUserFlags = (id: string): Promise<void> =>
  api.post(`/admin/users/${id}/flags/resolve`).then(() => undefined);

// ── Jobs ──────────────────────────────────────────────────────────────────────

export interface AdminChatMessage {
  id: number;
  senderName: string;
  senderId: string;
  content: string;
  sentAtUtc: string;
  readAtUtc?: string;
}

export interface AdminStatusHistory {
  id: number;
  fromStatus: string;
  toStatus: string;
  changedByUserId: string;
  changedByName?: string;
  changedAtUtc: string;
  reason?: string;
}

export interface JobPhoto {
  id: number;
  url: string;
  originalFileName?: string;
}

/** Factor values 0 to 1 saved with an offer (13b R2). `hours` and `load` are null for a flexible job. */
export interface AdminMatchFactors {
  distance: number;
  rating: number;
  hours: number | null;
  responsiveness: number;
  reliability: number;
  trust: number;
  load: number | null;
  newTradieBoost: number;
}

/** Why a tradie was asked, as saved when the offer was made. It never changes afterwards. */
export interface AdminMatchSnapshot {
  version: number;
  score: number;
  distanceKm: number;
  rating: number;
  hoursFit: number;
  factors: AdminMatchFactors;
  reasonCodes: string[];
}

export interface AdminJobOffer {
  id: number;
  tradieId: string;
  tradieName: string;
  offeredAtUtc: string;
  respondedAtUtc?: string | null;
  response: string;
  stage: string;
  matchScore?: number | null;
  /** Null for offers made before the snapshot existed, or ones the ranking could not explain. */
  match?: AdminMatchSnapshot | null;
}

export interface AdminJobDetail extends AdminJobSummary {
  homeownerId: string;
  matchedTradieId?: string;
  description: string;
  urgency: string;
  address?: string;
  scheduledDateUtc?: string;
  scheduleStatus: string;
  photos: JobPhoto[];
  chatTranscript: AdminChatMessage[];
  statusHistory: AdminStatusHistory[];
  /** 1 = legacy upfront payment, 2 = pay at completion. Absent from an older API. */
  flowVersion?: number;
  cancellationFee?: AdminCancellationFee | null;
  /** Every offer made on the job, oldest first. Absent from an older API. */
  offers?: AdminJobOffer[];
  /** P13: "Platform" or "Direct". Absent from an older API. */
  paymentMode?: 'Platform' | 'Direct';
  feeWaived?: boolean | null;
  homeownerFee?: number | null;
  tradieFee?: number | null;
  amountDue?: number | null;
  directReceipts?: DirectReceipt[];
  hasDispute?: boolean;
}

export interface JobListParams {
  status?: string;
  search?: string;
  page?: number;
  pageSize?: number;
  sortBy?: string;
  sortDesc?: boolean;
}

export const fetchJobs = (params: JobListParams = {}): Promise<PagedResult<AdminJobSummary>> =>
  api.get('/admin/jobs', { params }).then((r) => r.data);

export const fetchJobDetail = (id: number): Promise<AdminJobDetail> =>
  api.get(`/admin/jobs/${id}`).then((r) => r.data);

// ── Disputes ──────────────────────────────────────────────────────────────────

export interface AdminDisputeListItem {
  jobId: number;
  jobTitle: string;
  homeownerName: string;
  tradieName?: string;
  status: string;
  disputeStatus: string;
  flagReason?: string;
  flaggedAtUtc: string;
}


export interface DisputeEvidence {
  id: number;
  submittedBy: string;
  type: 'Photo' | 'Text' | 'Document';
  fileKey?: string;
  downloadUrl?: string; // for Photo/Document
  textContent?: string; // for Text
  createdAtUtc: string;
}

export interface AdminTimeLog {
  id: number;
  jobId: number;
  tradieUserId: string;
  checkInAtUtc: string;
  checkOutAtUtc?: string;
}

export interface AdminDisputeDetail extends AdminDisputeListItem {
  evidence: DisputeEvidence[];
  timeLogs: AdminTimeLog[];
  chatTranscript: AdminChatMessage[];
  homeownerDetail?: AdminUserDetail;
  tradieDetail?: AdminUserDetail;
  /** P13: resolving a Direct job waiting for payment needs a payment decision. */
  needsPaymentDecision?: boolean;
  amountDue?: number | null;
  receiptsTotal?: number | null;
}

export type PaymentDecision = 'Paid' | 'NotPaid' | 'CloseUnpaid';

export interface ResolveDisputeRequest {
  outcome: 'FullRefund' | 'PartialRefund' | 'NoRefund' | 'None';
  note?: string;
  paymentDecision?: PaymentDecision;
}

export const fetchDisputes = (params: {
  disputeStatus?: string;
  page?: number;
  pageSize?: number;
}): Promise<PagedResult<AdminDisputeListItem>> =>
  api.get('/admin/disputes', { params }).then((r) => r.data);

export const fetchDisputeDetail = (jobId: number): Promise<AdminDisputeDetail> =>
  api.get(`/admin/disputes/${jobId}`).then((r) => r.data);

export const resolveDispute = (jobId: number, body: ResolveDisputeRequest): Promise<void> =>
  api.post(`/admin/disputes/${jobId}/resolve`, body).then(() => undefined);

// ── Settings ──────────────────────────────────────────────────────────────────

export interface AdminSettings {
  currency: string;
  currencySymbol: string;
  timezone: string;
  phoneFormat: string;
  defaultMatchRadiusKm: number;
  featureChatEnabled: boolean;
  featureReviewsEnabled: boolean;
  featureSchedulingEnabled: boolean;
}

export const fetchSettings = (): Promise<AdminSettings> =>
  api.get('/admin/settings').then((r) => r.data);

export const updateSettings = (body: AdminSettings): Promise<AdminSettings> =>
  api.put('/admin/settings', body).then((r) => r.data);

/** Plan 10 (Q7.2): quote time windows, in hours (Superadmin to change). */
export interface QuoteSettings {
  boardWindowHours: number;
  validityHours: number;
}

export const fetchQuoteSettings = (): Promise<QuoteSettings> =>
  api.get('/admin/settings/quotes').then((r) => r.data);

export const updateQuoteSettings = (body: QuoteSettings): Promise<QuoteSettings> =>
  api.put('/admin/settings/quotes', body).then((r) => r.data);

// ── Credential verification (P1-10) ───────────────────────────────────────────

/** `Identity` | `License` | `Insurance` | `Certification` | `Other` — server serializes the enum name. */
export type CredentialType = 'Identity' | 'License' | 'Insurance' | 'Certification' | 'Other';

export interface PendingCredential {
  id: number;
  type: CredentialType;
  tradieUserId: string;
  tradieName: string;
  tradieEmail: string;
  tradeType?: string;
  businessName?: string;
  originalFileName: string;
  submittedAtUtc: string;
  /** Licence details captured at approval (null on other types and before approval). */
  licenceBoard?: string | null;
  licenceClass?: string | null;
  licenceNumber?: string | null;
  licenceExpiresUtc?: string | null;
  /** Service the tradie picked at upload (null on Identity/Other and on older uploads). */
  serviceId?: number | null;
  serviceName?: string | null;
  /** Set when the credential does not line up with the services the tradie offers. */
  eligibilityWarning?: string | null;
  /** Private-bucket SAS URL; expires 15 minutes after the queue was fetched. */
  downloadUrl: string;
}

export interface ReviewedCredential extends PendingCredential {
  status: 'Approved' | 'Rejected';
  rejectReason?: string;
  reviewedById?: string;
  reviewedAtUtc?: string;
  /** Resulting verification state of the tradie (only an Identity review changes it). */
  tradieIsVerified: boolean;
}

export interface CredentialQueueParams {
  page?: number;
  pageSize?: number;
}

export const fetchPendingCredentials = (
  params: CredentialQueueParams = {},
): Promise<PagedResult<PendingCredential>> =>
  api.get('/admin/credentials/pending', { params }).then((r) => r.data);

export interface ReviewCredentialRequest {
  status: 'Approved' | 'Rejected';
  /** Required when Status is `Rejected` unless a `rejectReasonCode` is given (then it is the note). */
  rejectReason?: string;
  /** One of the codes from `fetchRejectCodes` (13b A3). */
  rejectReasonCode?: string;
  /** Required when approving a `License`: board, number and expiry day (`YYYY-MM-DDT00:00:00`). */
  licenceBoard?: string;
  licenceClass?: string;
  licenceNumber?: string;
  licenceExpiresOn?: string;
  /** Link (or re-link) the credential to a service while reviewing. Ignored for Identity/Other. */
  serviceId?: number;
}

// ── Service requirements (13b D1/D2) ──────────────────────────────────────────

export interface AdminService {
  id: number;
  name: string;
  /** Top-level category code. */
  category: string;
  categoryId: number;
  categoryPath: string[];
  requiresLicence: boolean;
  licenceBoard?: string | null;
  requiresInsurance: boolean;
  /** Extra credential types required for the service (Certification, Other). */
  requiredCredentialTypes: CredentialType[];
}

export interface SaveServiceRequest {
  name: string;
  categoryId: number;
  requiresLicence: boolean;
  /** Required when `requiresLicence` is true. The server stores it upper case. */
  licenceBoard: string | null;
  requiresInsurance: boolean;
  requiredCredentialTypes: CredentialType[];
}

export interface ServiceCategory {
  id: number;
  name: string;
  description: string | null;
  parentId: number | null;
  sortOrder: number;
  isActive: boolean;
  /** One of the six original trades: cannot be moved or deleted. */
  isBuiltIn: boolean;
  serviceCount: number;
  children: ServiceCategory[];
}

export interface SaveCategoryRequest {
  name: string;
  description: string | null;
  parentId: number | null;
  /** Position among siblings from 0; omit to keep it (or append). */
  sortOrder?: number;
  isActive: boolean;
}

/** Credential types a service can require besides the licence and insurance flags. */
export const REQUIRABLE_CREDENTIAL_TYPES: CredentialType[] = ['Certification', 'Other'];

/** Only these types say anything about a trade, so only these carry a service link. */
export const SERVICE_LINKABLE_TYPES: CredentialType[] = ['License', 'Insurance', 'Certification'];

export const fetchAdminServices = (): Promise<AdminService[]> =>
  api.get('/admin/services').then((r) => r.data);

export const createService = (body: SaveServiceRequest): Promise<AdminService> =>
  api.post('/admin/services', body).then((r) => r.data);

export const updateService = (id: number, body: SaveServiceRequest): Promise<AdminService> =>
  api.put(`/admin/services/${id}`, body).then((r) => r.data);

export const deleteService = (id: number): Promise<void> =>
  api.delete(`/admin/services/${id}`).then(() => undefined);

export const fetchServiceCategories = (): Promise<ServiceCategory[]> =>
  api.get('/admin/service-categories').then((r) => r.data);

export const createServiceCategory = (body: SaveCategoryRequest): Promise<ServiceCategory> =>
  api.post('/admin/service-categories', body).then((r) => r.data);

export const updateServiceCategory = (
  id: number,
  body: SaveCategoryRequest,
): Promise<ServiceCategory> =>
  api.put(`/admin/service-categories/${id}`, body).then((r) => r.data);

export const deleteServiceCategory = (id: number): Promise<void> =>
  api.delete(`/admin/service-categories/${id}`).then(() => undefined);

export const reviewCredential = (
  id: number,
  body: ReviewCredentialRequest,
): Promise<ReviewedCredential> =>
  api.post(`/admin/credentials/${id}/review`, body).then((r) => r.data);

// ── Manual payment queue (P4-08) ──────────────────────────────────────────────

/** Payment state: Pending | Submitted | Verified | Rejected | Expired. */
export type PaymentState = 'Pending' | 'Submitted' | 'Verified' | 'Rejected' | 'Expired';

export interface PendingPayment {
  id: number;
  jobId: number;
  jobTitle: string;
  homeownerName: string;
  homeownerEmail: string;
  amount: number;
  currency: string;
  /** Transfer reference to match against the bank statement. */
  reference: string;
  status: PaymentState;
  method?: string;
  submittedAtUtc?: string;
  /** P10-16: server-computed wait, used for the queue's urgency thresholds. */
  minutesSinceSubmission?: number;
  /** Times staff have already sent this payment back. */
  reUploadCount: number;
  /** Private-container SAS URL for the receipt image; expires 15 minutes after load. */
  receiptUrl: string;
  // ── v1.7 (P12-16): payments now relate to finished work. Optional so older
  // payloads (pre-flag backend, in-flight legacy jobs) still render. ──
  /** Homeowner-approved total: labour + approved adjustments. */
  finalAmount?: number;
  /** Labour component of the final amount, from the tradie's rate snapshot. */
  labourAmount?: number;
  /** Sum of approved price adjustments (materials, extra work, travel). */
  adjustmentsTotal?: number;
  /** Original estimate the final amount can be compared against. */
  estimatedTotal?: number;
  /** When the tradie marked the work done — shown as "work completed on <date>". */
  completionSubmittedAtUtc?: string;
}

/**
 * Shape returned by verify/reject — the homeowner's view of the payment afterwards.
 * v1.7: a successful verify leaves the job `Completed` (payment is the last step)
 * and a pending payout created; reject sends the job back to AwaitingPayment.
 */
export interface PaymentResult {
  paymentId: number;
  jobId: number;
  jobStatus: string;
  amount: number;
  currency: string;
  reference: string;
  status: PaymentState;
  rejectReason?: string;
  reUploadCount: number;
  verifiedAtUtc?: string;
}

export interface PaymentQueueParams {
  page?: number;
  pageSize?: number;
}

export const fetchPendingPayments = (
  params: PaymentQueueParams = {},
): Promise<PagedResult<PendingPayment>> =>
  api.get('/admin/payments/pending', { params }).then((r) => r.data);

export const verifyPayment = (id: number): Promise<PaymentResult> =>
  api.post(`/admin/payments/${id}/verify`).then((r) => r.data);

export interface RejectPaymentBody {
  /** Required by the backend, and shown verbatim to the homeowner. */
  reason: string;
}

export const rejectPayment = (id: number, body: RejectPaymentBody): Promise<PaymentResult> =>
  api.post(`/admin/payments/${id}/reject`, body).then((r) => r.data);

// ── Overdue payments (v1.7 / P12-16) ─────────────────────────────────────────

/**
 * A job still in AwaitingPayment past its PaymentDueAtUtc. Work is already done
 * (payment is the last step in v1.7), so staff follow up with the homeowner
 * rather than cancel — the tradie's payout waits on this payment.
 */
export interface OverduePayment {
  jobId: number;
  jobTitle?: string;
  homeownerName?: string;
  homeownerEmail?: string;
  amount?: number;
  currency?: string;
  /** When the payment window closed — "overdue by" is measured from here. */
  paymentDueAtUtc?: string;
  /** Server-computed day count, when provided. Falls back to client maths. */
  daysOverdue?: number;
  /** When the tradie marked the work done, if job info is included. */
  completionSubmittedAtUtc?: string;
  /** The related payment row, when the job has one already. */
  paymentId?: number;
}

export interface OverduePaymentsParams {
  page?: number;
  pageSize?: number;
}

/**
 * GET /admin/payments/overdue — jobs in AwaitingPayment past their due date.
 * Normalises both a paged result and a bare array so the view stays renderable
 * whatever shape the backend ships, and degrades to an empty page (never a
 * crash) when the response has no rows or unexpected fields.
 */
export const fetchOverduePayments = async (
  params: OverduePaymentsParams = {},
): Promise<PagedResult<OverduePayment>> => {
  const data: unknown = await api
    .get('/admin/payments/overdue', { params })
    .then((r) => r.data);

  if (Array.isArray(data)) {
    return {
      items: data as OverduePayment[],
      totalCount: data.length,
      page: 1,
      pageSize: data.length || 1,
      totalPages: 1,
    };
  }

  const paged = (data ?? {}) as Partial<PagedResult<OverduePayment>>;
  return {
    items: Array.isArray(paged.items) ? paged.items : [],
    totalCount: paged.totalCount ?? 0,
    page: paged.page ?? 1,
    pageSize: paged.pageSize ?? 1,
    totalPages: paged.totalPages ?? 1,
  };
};

// ── Audit log (P8-07) ─────────────────────────────────────────────────────────

export interface AuditLogEntry {
  id: number;
  userId?: string;
  action: string;
  entityType?: string;
  entityId?: string;
  oldValues?: string;
  newValues?: string;
  ipAddress?: string;
  createdAtUtc: string;
}

export interface AuditLogParams {
  fromUtc?: string;
  toUtc?: string;
  action?: string;
  userId?: string;
  page?: number;
  pageSize?: number;
}

export const fetchAuditLogs = (
  params: AuditLogParams = {},
): Promise<PagedResult<AuditLogEntry>> =>
  api.get('/admin/audit-logs', { params }).then((r) => r.data);

// ── Refund queue (P6-04 / P6-05) ─────────────────────────────────────────────

export type RefundStatus = 'None' | 'Pending' | 'Processed';

export interface RefundSummary {
  id: string;
  jobId: number;
  jobTitle: string;
  homeownerName: string;
  homeownerEmail: string;
  paymentId?: number;
  suggestedAmount: number;
  finalAmount: number;
  penalty: number;
  hoursWorked: number;
  hoursWorkedAmount: number;
  status: RefundStatus;
  cancelReasonCode?: string;
  createdAtUtc: string;
  processedAtUtc?: string;
  transferReference?: string;
  /** P8-03: short-lived signed URL for the proof-of-transfer file. */
  proofDownloadUrl?: string;
}

export interface RefundQueueParams {
  page?: number;
  pageSize?: number;
}

export const fetchPendingRefunds = (
  params: RefundQueueParams = {},
): Promise<PagedResult<RefundSummary>> =>
  api.get('/admin/refunds/pending', { params }).then((r) => r.data);

export interface ProcessRefundBody {
  finalAmount: number;
  penalty: number;
  hoursWorked: number;
  transferReference: string;
  /** Optional proof-of-transfer file. */
  proof?: File;
}

export const processRefund = (id: string, body: ProcessRefundBody): Promise<RefundSummary> => {
  const form = new FormData();
  form.append('finalAmount', String(body.finalAmount));
  form.append('penalty', String(body.penalty));
  form.append('hoursWorked', String(body.hoursWorked));
  form.append('transferReference', body.transferReference);
  if (body.proof) form.append('proof', body.proof);
  return api.post(`/admin/refunds/${id}/process`, form, {
    headers: { 'Content-Type': 'multipart/form-data' },
  }).then((r) => r.data);
};

// ── Payout queue (P10-03 / P10-06) ────────────────────────────────────────────

/** Payout state: Pending | Scheduled | Processed | Failed. */
export type PayoutStatus = 'Pending' | 'Scheduled' | 'Processed' | 'Failed';

/** Batch state: Open | Processing | Completed. */
export type PayoutBatchStatus = 'Open' | 'Processing' | 'Completed';

export interface PayoutQueueItem {
  id: string;
  tradieId: string;
  tradieName: string;
  jobId: number;
  jobReferenceCode: string;
  jobTitle: string;
  grossAmount: number;
  commissionPercent: number;
  commissionAmount: number;
  /** Gross minus commission — what the tradie actually receives. */
  netAmount: number;
  status: PayoutStatus;
  payoutBatchId?: string | null;
  bankAccountName?: string | null;
  /** Last four digits only; the full number is never sent to a client. */
  bankAccountLast4?: string | null;
  /** False when the payout was created before the tradie supplied bank details. */
  hasBankDetails: boolean;
  /** Staff have checked the account name; unchecked accounts are left out of payout batches. */
  bankAccountVerified: boolean;
  createdAtUtc: string;
  processedAtUtc?: string | null;
  transferReference?: string | null;
}

export interface PayoutBatchSummary {
  id: string;
  periodStartUtc: string;
  periodEndUtc: string;
  totalAmount: number;
  payoutCount: number;
  processedCount: number;
  status: PayoutBatchStatus;
  createdAtUtc: string;
  completedAtUtc?: string | null;
}

export interface PayoutBatchDetail extends PayoutBatchSummary {
  payouts: PayoutQueueItem[];
}

export interface PayoutQueueParams {
  page?: number;
  pageSize?: number;
}

export const fetchPendingPayouts = (
  params: PayoutQueueParams = {},
): Promise<PagedResult<PayoutQueueItem>> =>
  api.get('/admin/payouts/pending', { params }).then((r) => r.data);

export const fetchPayoutBatches = (
  params: PayoutQueueParams = {},
): Promise<PagedResult<PayoutBatchSummary>> =>
  api.get('/admin/payouts/batches', { params }).then((r) => r.data);

export const fetchPayoutBatch = (id: string): Promise<PayoutBatchDetail> =>
  api.get(`/admin/payouts/batches/${id}`).then((r) => r.data);

/** 204 on success — the processed payout leaves the queue. */
export const processPayout = (id: string, transferReference: string): Promise<void> =>
  api.post(`/admin/payouts/${id}/process`, { transferReference }).then((r) => r.data);

export const completePayoutBatch = (id: string): Promise<{ message: string }> =>
  api.post(`/admin/payouts/batches/${id}/complete`).then((r) => r.data);

// ── White-label brand config (P10-15 / P10-28) ───────────────────────────────

export interface BrandConfig {
  appName: string;
  supportEmail: string;
  supportHoursDisplay: string;
}

export interface LocaleConfig {
  defaultCurrency: string;
  currencySymbol: string;
  phoneCountryCode: string;
  defaultTimezone: string;
  distanceUnit: string;
  materialsDisclaimer: string;
  [key: string]: unknown;
}

export interface AppConfig {
  locale: LocaleConfig;
  commissionPercent: number;
  brand: BrandConfig;
}

/**
 * Public (unauthenticated) so the login screen can render the right wordmark —
 * the brand name is not secret and must not be hardcoded per white-label partner.
 */
export const fetchAppConfig = (): Promise<AppConfig> =>
  api.get('/config/locale').then((r) => r.data);

// ── Staff notifications (plan 09 N6) ─────────────────────────────────────────

export interface StaffNotification {
  id: number;
  type: string;
  entityType: string;
  entityId: string;
  title: string;
  body: string;
  adminPath?: string | null;
  createdUtc: string;
  readUtc?: string | null;
}

export interface StaffNotificationList {
  items: StaffNotification[];
  unreadCount: number;
}

export const fetchStaffNotifications = (
  params: { unreadOnly?: boolean; limit?: number } = {},
): Promise<StaffNotificationList> =>
  api.get('/admin/notifications', { params }).then((r) => r.data);

export const markStaffNotificationRead = (id: number): Promise<void> =>
  api.post(`/admin/notifications/${id}/read`).then(() => undefined);

export const markAllStaffNotificationsRead = (): Promise<void> =>
  api.post('/admin/notifications/read-all').then(() => undefined);

// ── P4: Cancellation policy & fees ────────────────────────────────────────────

export interface CancellationSettings {
  graceMinutes: number;
  freeBeforeStartHours: number;
  bookedFeePercent: number;
  bookedFeeMin: number;
  bookedFeeMax: number;
  minBillableHours: number;
  hoursRounding: number;
  capPercentOfEstimate: number;
  tradieSharePercent: number;
  waivedReasonCodes?: string | null;
}

export interface FeeBreakdownLine {
  label: string;
  amount: number;
}

export interface AdminCancellationFee {
  id: number;
  jobId: number;
  jobTitle: string;
  homeownerId: string;
  matchedTradieId?: string | null;
  fee: number;
  tradieShare: number;
  platformShare: number;
  status: 'Pending' | 'Paid' | 'Waived' | string;
  waivedReason?: string | null;
  createdAtUtc: string;
  dueAtUtc?: string | null;
  breakdown: FeeBreakdownLine[];
}

export const fetchCancellationSettings = (): Promise<CancellationSettings> =>
  api.get('/admin/settings/cancellation').then((r) => r.data);

export const updateCancellationSettings = (dto: CancellationSettings): Promise<CancellationSettings> =>
  api.put('/admin/settings/cancellation', dto).then((r) => r.data);

export const fetchCancellationFees = (params: { status?: string; page?: number; pageSize?: number } = {}): Promise<PagedResult<AdminCancellationFee>> =>
  api.get('/admin/cancellation-fees', { params }).then((r) => r.data);

export const waiveCancellationFee = (id: number, reason: string): Promise<AdminCancellationFee> =>
  api.post(`/admin/cancellation-fees/${id}/waive`, { reason }).then((r) => r.data);

export const markCancellationFeePaid = (id: number, note?: string): Promise<AdminCancellationFee> =>
  api.post(`/admin/cancellation-fees/${id}/mark-paid`, { note }).then((r) => r.data);

// ── P13: Direct payment settings (SPECS §15) ─────────────────────────────────

export interface PaymentSettings {
  mode: 'Platform' | 'Direct';
  homeownerPercent: number;
  tradiePercent: number;
  trialActive: boolean;
  periodDay: string;
  dueDays: number;
  autoConfirmHours: number;
  accountName?: string | null;
  accountNumber?: string | null;
  referenceFormat?: string | null;
}

export const fetchPaymentSettings = (): Promise<PaymentSettings> =>
  api.get('/admin/settings/payments').then((r) => r.data);

export const updatePaymentSettings = (dto: PaymentSettings): Promise<PaymentSettings> =>
  api.put('/admin/settings/payments', dto).then((r) => r.data);

// ── P14: Verification settings (SPECS §16) ───────────────────────────────────

export interface VerificationSettings {
  adminEnabled: boolean;
  disputeWindowDays: number;
  checkReminderHours: number;
}

export const fetchVerificationSettings = (): Promise<VerificationSettings> =>
  api.get('/admin/settings/verification').then((r) => r.data);

export const updateVerificationSettings = (
  dto: VerificationSettings,
): Promise<VerificationSettings> =>
  api.put('/admin/settings/verification', dto).then((r) => r.data);

// ── P13 fee statements and ledger (W7.1, W7.2) ───────────────────────────────

export type FeeStatementStatus = 'Issued' | 'Submitted' | 'Settled' | 'Overdue';

export interface FeeStatementSummary {
  id: number;
  currency: string;
  periodStartUtc: string;
  periodEndUtc: string;
  dueAtUtc: string;
  status: FeeStatementStatus;
  jobCount: number;
  totalDue: number;
  creditApplied: number;
  netDue: number;
  amountVerified: number;
  balance: number;
  pendingReceiptCount: number;
  createdAtUtc: string;
  settledAtUtc?: string | null;
  tradieId?: string | null;
  tradieName?: string | null;
}

export interface FeeStatementEntry {
  jobId: number;
  jobTitle: string;
  completedAtUtc: string;
  labourBase: number;
  homeownerFee: number;
  tradieFee: number;
  platformOwed: number;
}

export interface FeeStatementReceipt {
  id: number;
  declaredAmount: number;
  status: 'Submitted' | 'Verified' | 'Rejected';
  verifiedAmount?: number | null;
  rejectReason?: string | null;
  submittedAtUtc: string;
  reviewedAtUtc?: string | null;
  receiptUrl?: string | null;
}

export interface FeeStatementDetail extends FeeStatementSummary {
  payTo?: { accountName: string; accountNumber: string; reference: string } | null;
  contactSupport: boolean;
  entries: FeeStatementEntry[];
  receipts: FeeStatementReceipt[];
}

export const fetchFeeStatements = (status?: FeeStatementStatus): Promise<FeeStatementSummary[]> =>
  api.get('/admin/fee-statements', { params: { status, take: 200 } }).then((r) => r.data);

export const fetchFeeStatement = (id: number): Promise<FeeStatementDetail> =>
  api.get(`/admin/fee-statements/${id}`).then((r) => r.data);

export const verifyFeeReceipt = (
  statementId: number,
  receiptId: number,
  amountReceived: number,
): Promise<FeeStatementDetail> =>
  api
    .post(`/admin/fee-statements/${statementId}/receipts/${receiptId}/verify`, { amountReceived })
    .then((r) => r.data);

export const rejectFeeReceipt = (
  statementId: number,
  receiptId: number,
  reason: string,
): Promise<FeeStatementDetail> =>
  api
    .post(`/admin/fee-statements/${statementId}/receipts/${receiptId}/reject`, { reason })
    .then((r) => r.data);

export interface FeeLedgerRow {
  id: number;
  jobId: number;
  jobTitle: string;
  tradieId: string;
  tradieName?: string | null;
  completedAtUtc: string;
  labourBase: number;
  homeownerFee: number;
  tradieFee: number;
  platformOwed: number;
  waived: boolean;
  statementId?: number | null;
}

export interface FeeLedgerPage {
  currency: string;
  items: FeeLedgerRow[];
  totalCount: number;
  page: number;
  pageSize: number;
  totals: { entryCount: number; waivedCount: number; labourBase: number; platformOwed: number };
}

export interface FeeLedgerParams {
  tradieId?: string;
  fromUtc?: string;
  toUtc?: string;
  waived?: boolean;
  page?: number;
  pageSize?: number;
}

export const fetchFeeLedger = (params: FeeLedgerParams): Promise<FeeLedgerPage> =>
  api.get('/admin/fee-ledger', { params }).then((r) => r.data);

// ── Open items behind the mode-aware menu (W7.3) ─────────────────────────────

export interface AdminOpenItems {
  pendingPayments: number;
  pendingRefunds: number;
  pendingPayouts: number;
  pendingFeeReceipts: number;
  overdueFeeStatements: number;
  pendingCredentials?: number;
}

export const fetchOpenItems = (): Promise<AdminOpenItems> =>
  api.get('/admin/open-items').then((r) => r.data);

// ── Direct payment info on the job detail (W7.4) ─────────────────────────────

export interface DirectReceipt {
  id: number;
  amount: number;
  status: 'Submitted' | 'Confirmed' | 'Rejected';
  rejectReason?: string | null;
  autoConfirmed: boolean;
  submittedAtUtc: string;
  reviewedAtUtc?: string | null;
  receiptUrl?: string | null;
}
