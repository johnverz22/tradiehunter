namespace FixoApi.Services;

/// <summary>Who an event is for. Flags so one event can reach several audiences.</summary>
[Flags]
public enum NotificationAudience
{
    None = 0,
    Homeowner = 1,
    Tradie = 2,
    Staff = 4,
}

/// <summary>
/// How an event uses email. <see cref="Fallback"/> sends mail only when push
/// is unavailable or failed; <see cref="Always"/> is the "critical" tier (money
/// moved, account or job outcome changed, a decision the user must see).
/// </summary>
public enum EmailPolicy
{
    None = 0,
    Fallback = 1,
    Always = 2,
}

/// <summary>
/// One row of the notification matrix: which audiences get the event, whether
/// it is pushed, and how email is used. <see cref="Key"/> is also sent as the
/// push <c>type</c> data field so clients can route taps.
/// </summary>
public sealed record NotificationDefinition(
    string Key,
    NotificationAudience Audiences,
    bool Push,
    EmailPolicy Email,
    string Summary)
{
    /// <summary>Critical events always email, even when the push succeeded.</summary>
    public bool IsCritical => Email == EmailPolicy.Always;

    /// <summary>Staff-facing events are alerts raised for the admin team.</summary>
    public bool IsStaffAlert => Audiences.HasFlag(NotificationAudience.Staff);
}

/// <summary>
/// Stable event keys (snake_case). Keys that already exist as push <c>type</c>
/// values keep their name so mobile routing does not change.
/// </summary>
public static class NotificationEvents
{
    // Existing critical kinds (see CriticalNotificationTypes).
    public const string RefundProcessed = CriticalNotificationTypes.RefundProcessed;
    public const string AccountSuspended = CriticalNotificationTypes.AccountSuspended;
    public const string JobCancelled = CriticalNotificationTypes.JobCancelled;
    public const string JobExpired = CriticalNotificationTypes.JobExpired;

    // Disputes (N2).
    public const string DisputeOpened = "dispute_opened";
    public const string DisputeEvidenceAdded = "dispute_evidence_added";
    public const string DisputeResolved = "dispute_resolved";
    public const string DisputeStaffAlert = "dispute_staff_alert";

    // Credentials and verification (N4).
    public const string CredentialSubmitted = "credential_submitted";
    public const string CredentialStaffAlert = "credential_staff_alert";
    public const string CredentialDecision = "credential_decision";
    public const string UserVerified = "user_verified";

    // Homeowner credential check and reports (P14).
    public const string CredentialCheckRequired = "credential_check_required";
    public const string CredentialCheckReminder = "credential_check_reminder";
    public const string CredentialCheckConfirmed = "credential_check_confirmed";
    public const string TradieReportStaffAlert = "tradie_report_staff_alert";

    // Warnings and disputes (P14).
    public const string WarningIssued = "user_warning_issued";
    public const string WarningIssuedHomeowner = "user_warning_notice";
    public const string WarningDecided = "user_warning_decided";
    public const string WarningDisputedStaffAlert = "warning_disputed_staff_alert";

    // Licence expiry (13b A6).
    public const string LicenceExpiring = "licence_expiring";
    public const string LicenceExpired = "licence_expired";
    public const string LicenceExpiredStaffAlert = "licence_expired_staff_alert";

    // Job status transitions for the counterparty (N3).
    public const string JobBooked = "job_booked";
    public const string JobInProgress = "job_in_progress";
    public const string JobAwaitingConfirmation = "job_awaiting_confirmation";
    public const string JobAwaitingPayment = "job_awaiting_payment";
    public const string JobPaymentReview = "job_payment_review";

    // Matching ran out of tradies (13b R3).
    public const string NoTradieAvailable = "no_tradie_available";
    public const string NoTradieAvailableStaffAlert = "no_tradie_available_staff_alert";

    // Offers, quotes, adjustments (N3).
    public const string OfferAccepted = "offer_accepted";
    public const string OfferDeclined = "offer_declined";
    public const string OfferExpired = "offer_expired";

    /// <summary>Homeowner withdrew the request (sent to the tradie).</summary>
    public const string OfferWithdrawn = "offer_withdrawn";

    /// <summary>Another tradie got the job; this pending offer is closed (sent to the tradie).</summary>
    public const string OfferSuperseded = "offer_superseded";
    public const string QuoteAccepted = "quote_accepted";
    public const string QuoteDeclined = "quote_declined";

    // Board (plan 10 Q7.7): a new open project is posted to the available-jobs board.
    public const string BoardJobPosted = "board_job_posted";
    // Board expiry (plan 10 Q7.6): open project expired with no valid quote.
    public const string BoardJobExpired = "board_job_expired";
    public const string AdjustmentWithdrawn = "adjustment_withdrawn";
    public const string AdjustmentExpired = "adjustment_expired";
    public const string AdjustmentReminder = "adjustment_reminder";

    // Payments and payouts (N3, N5).
    public const string ReceiptReceived = "receipt_received";
    public const string PayoutProcessed = "payout_processed";

    // Direct payment mode (P13 R3.10): receipts go between homeowner and tradie, not through staff.
    public const string DirectReceiptSubmitted = "direct_receipt_submitted";
    public const string DirectReceiptConfirmed = "direct_receipt_confirmed";
    public const string DirectReceiptRejected = "direct_receipt_rejected";
    public const string DirectReceiptAutoConfirmed = "direct_receipt_auto_confirmed";
    public const string DirectReceiptAboveCapStaff = "direct_receipt_above_cap_staff";
    public const string DirectPaymentOverdue = "direct_payment_overdue";
    public const string PaymentDueSoon = "payment_due_soon";
    public const string PaymentOverdueReminder = "payment_overdue_reminder";

    // Direct payment mode fee statements (P13 F5.2 to F5.4): what the tradie owes TradieHunter.
    public const string FeeStatementIssued = "fee_statement_issued";
    public const string FeeReceiptVerified = "fee_receipt_verified";
    public const string FeeReceiptRejected = "fee_receipt_rejected";
    public const string FeeReceiptAwaitingVerification = "fee_receipt_awaiting_verification";
    public const string FeeDueSoon = "fee_due_soon";
    public const string FeeOverdue = "fee_overdue";
    public const string FeeTradieFrozenStaff = "fee_tradie_frozen_staff";

    // Reminders, reports, reviews (N3).
    public const string PreJobReminder = "pre_job_reminder";
    public const string NoShowReported = "no_show_reported";
    public const string ReviewReceived = "review_received";
    public const string ReviewRevealed = "review_revealed";

    // Staff alerts (N5).
    public const string ReceiptAwaitingVerification = "receipt_awaiting_verification";
    public const string PaymentSlaBreach = "payment_sla_breach";
    public const string PaymentOverdueStaff = "payment_overdue_staff";
    public const string JobNeedsReview = "job_needs_review";
    public const string PayoutBatchReady = "payout_batch_ready";
    public const string PayoutBatchCompleted = "payout_batch_completed";
    public const string AccountFlagThreshold = "account_flag_threshold";
    public const string InactiveAccountsStaff = "inactive_accounts_staff";
}

/// <summary>
/// The single reviewable place where channel decisions live (plan 09 §3.3).
/// Call sites name an event; this table decides audience, push and email.
/// Decisions recorded in docs/todos/09_notification_coverage_plan.md (N0.5):
/// <list type="bullet">
/// <item>Critical (always email): money moved, account/job closed, dispute
/// opened or resolved, credential decision.</item>
/// <item>Fallback (email only if push missed): status changes and offer
/// outcomes the counterparty would otherwise miss.</item>
/// <item>Push only: time-sensitive reminders and low-stakes review events
/// (an email after the moment has passed adds nothing).</item>
/// <item>Staff alerts: email always, no push (staff work in the web admin);
/// N6 adds the in-app bell, email stays for SLA breaches and flags.</item>
/// </list>
/// </summary>
public static class NotificationPolicy
{
    private const NotificationAudience Home = NotificationAudience.Homeowner;
    private const NotificationAudience Trade = NotificationAudience.Tradie;
    private const NotificationAudience Both = NotificationAudience.Homeowner | NotificationAudience.Tradie;
    private const NotificationAudience Staff = NotificationAudience.Staff;

    private static NotificationDefinition Def(
        string key, NotificationAudience audiences, bool push, EmailPolicy email, string summary) =>
        new(key, audiences, push, email, summary);

    public static IReadOnlyList<NotificationDefinition> All { get; } = new[]
    {
        // ── Critical: always email ────────────────────────────────────────────
        Def(NotificationEvents.RefundProcessed, Home, true, EmailPolicy.Always, "Refund transferred to the homeowner."),
        Def(NotificationEvents.AccountSuspended, Both, false, EmailPolicy.Always, "Account suspended by staff (locked, so email only)."),
        Def(NotificationEvents.JobCancelled, Both, true, EmailPolicy.Always, "Job cancelled; the counterparty must know."),
        Def(NotificationEvents.JobExpired, Home, true, EmailPolicy.Always, "Job expired with no booking."),
        Def(NotificationEvents.DisputeOpened, Both, true, EmailPolicy.Always, "A dispute was opened on the job; affects payment."),
        Def(NotificationEvents.DisputeResolved, Both, true, EmailPolicy.Always, "Staff resolved the dispute (completed or cancelled)."),
        Def(NotificationEvents.CredentialDecision, Trade, true, EmailPolicy.Always, "Credential approved or rejected, with the reason."),
        Def(NotificationEvents.PayoutProcessed, Trade, true, EmailPolicy.Always, "Payout transferred to the tradie."),
        Def(NotificationEvents.LicenceExpired, Trade, true, EmailPolicy.Always, "A licence expired; its services are paused until a new one is approved."),

        // ── Fallback: email only when push did not land ───────────────────────
        Def(NotificationEvents.DisputeEvidenceAdded, Both, true, EmailPolicy.Fallback, "The other party added dispute evidence."),
        Def(NotificationEvents.CredentialSubmitted, Trade, true, EmailPolicy.Fallback, "Confirmation that a credential upload was received."),
        Def(NotificationEvents.UserVerified, Trade, true, EmailPolicy.Fallback, "Staff verified the tradie."),
        Def(NotificationEvents.LicenceExpiring, Trade, true, EmailPolicy.Fallback, "A licence expires soon; upload the renewal to keep working."),
        Def(NotificationEvents.JobBooked, Both, true, EmailPolicy.Fallback, "Job booked."),
        Def(NotificationEvents.JobInProgress, Home, true, EmailPolicy.Fallback, "Tradie checked in; work started."),
        Def(NotificationEvents.JobAwaitingConfirmation, Home, true, EmailPolicy.Fallback, "Tradie finished; homeowner must confirm."),
        Def(NotificationEvents.JobAwaitingPayment, Home, true, EmailPolicy.Fallback, "Payment is due."),
        Def(NotificationEvents.JobPaymentReview, Trade, true, EmailPolicy.Fallback, "Homeowner uploaded a receipt; staff are verifying."),
        Def(NotificationEvents.DirectReceiptSubmitted, Trade, true, EmailPolicy.Fallback, "Direct payment: the homeowner uploaded a receipt for you to confirm."),
        Def(NotificationEvents.DirectReceiptConfirmed, Home, true, EmailPolicy.Fallback, "Direct payment: the tradie confirmed your receipt."),
        Def(NotificationEvents.DirectReceiptRejected, Home, true, EmailPolicy.Fallback, "Direct payment: the tradie rejected your receipt, with the reason."),
        Def(NotificationEvents.DirectReceiptAutoConfirmed, Both, true, EmailPolicy.Fallback, "Direct payment: a receipt was auto-confirmed after the tradie did not respond."),
        Def(NotificationEvents.DirectPaymentOverdue, Both, true, EmailPolicy.Fallback, "Direct payment: the homeowner has not paid within the window."),
        Def(NotificationEvents.PaymentDueSoon, Home, true, EmailPolicy.Fallback, "A payment is due soon."),
        Def(NotificationEvents.PaymentOverdueReminder, Home, true, EmailPolicy.Fallback, "An overdue payment is still unpaid."),
        Def(NotificationEvents.FeeStatementIssued, Trade, true, EmailPolicy.Fallback, "Fee statement: this week's platform fees are ready to pay."),
        Def(NotificationEvents.FeeReceiptVerified, Trade, true, EmailPolicy.Fallback, "Fee statement: staff verified a fee payment."),
        Def(NotificationEvents.FeeReceiptRejected, Trade, true, EmailPolicy.Fallback, "Fee statement: staff rejected a fee receipt, with the reason."),
        Def(NotificationEvents.FeeDueSoon, Trade, true, EmailPolicy.Fallback, "Fee statement: due within 24 hours."),
        Def(NotificationEvents.FeeOverdue, Trade, true, EmailPolicy.Fallback, "Fee statement: overdue, new work is paused."),
        Def(NotificationEvents.OfferAccepted, Home, true, EmailPolicy.Fallback, "Tradie accepted the request."),
        Def(NotificationEvents.OfferDeclined, Home, true, EmailPolicy.Fallback, "Tradie declined the request."),
        Def(NotificationEvents.NoTradieAvailable, Home, true, EmailPolicy.Fallback, "No tradie is free yet; the job is held open."),
        Def(NotificationEvents.OfferExpired, Both, true, EmailPolicy.Fallback, "Offer window passed without a response."),
        Def(NotificationEvents.OfferWithdrawn, Trade, true, EmailPolicy.None, "Homeowner withdrew their request."),
        Def(NotificationEvents.OfferSuperseded, Trade, true, EmailPolicy.None, "Another tradie accepted the job."),
        Def(NotificationEvents.QuoteAccepted, Trade, true, EmailPolicy.Fallback, "Homeowner accepted the quote."),
        Def(NotificationEvents.QuoteDeclined, Trade, true, EmailPolicy.Fallback, "Quote not chosen."),
        Def(NotificationEvents.BoardJobPosted, Trade, true, EmailPolicy.Fallback, "A new open project matching your trade was posted nearby."),
        Def(NotificationEvents.BoardJobExpired, Home, true, EmailPolicy.Fallback, "Open project closed without receiving any quotes."),
        Def(NotificationEvents.AdjustmentWithdrawn, Home, true, EmailPolicy.Fallback, "Tradie withdrew the pending extra-cost request."),
        Def(NotificationEvents.AdjustmentExpired, Both, true, EmailPolicy.Fallback, "Extra-cost request expired unanswered."),
        Def(NotificationEvents.ReceiptReceived, Home, true, EmailPolicy.Fallback, "We received the payment receipt."),
        Def(NotificationEvents.NoShowReported, Both, true, EmailPolicy.Fallback, "A no-show was reported on the job."),

        Def(NotificationEvents.CredentialCheckRequired, Both, true, EmailPolicy.Fallback, "Licensed work booked: it cannot start until the homeowner checks the licence."),
        Def(NotificationEvents.CredentialCheckReminder, Home, true, EmailPolicy.Fallback, "Reminder: the tradie cannot start until you check their licence."),
        Def(NotificationEvents.CredentialCheckConfirmed, Trade, true, EmailPolicy.Fallback, "Homeowner confirmed the tradie's details."),

        Def(NotificationEvents.WarningDecided, Trade, true, EmailPolicy.Fallback, "Staff upheld or withdrew a warning."),

        // ── Push only ─────────────────────────────────────────────────────────
        Def(NotificationEvents.AdjustmentReminder, Home, true, EmailPolicy.None, "Reminder: extra cost awaiting approval."),
        Def(NotificationEvents.PreJobReminder, Both, true, EmailPolicy.None, "Job starts in one hour."),
        Def(NotificationEvents.ReviewReceived, Both, true, EmailPolicy.None, "A review was submitted for you."),
        Def(NotificationEvents.ReviewRevealed, Both, true, EmailPolicy.None, "A review is now visible."),
        // The warn action already emails the reason, so these add the push only.
        Def(NotificationEvents.WarningIssued, Trade, true, EmailPolicy.None, "Staff warned the tradie; it can be disputed."),
        Def(NotificationEvents.WarningIssuedHomeowner, Home, true, EmailPolicy.None, "Staff warned the homeowner."),

        // ── Staff alerts: email always, no push ───────────────────────────────
        Def(NotificationEvents.DisputeStaffAlert, Staff, false, EmailPolicy.Always, "A dispute or flag needs staff attention."),
        Def(NotificationEvents.NoTradieAvailableStaffAlert, Staff, false, EmailPolicy.Always, "Matching found no eligible tradie for a job."),
        Def(NotificationEvents.LicenceExpiredStaffAlert, Staff, false, EmailPolicy.Always, "A tradie's licence expired and its services paused."),
        Def(NotificationEvents.CredentialStaffAlert, Staff, false, EmailPolicy.Always, "A tradie credential is waiting for review."),
        Def(NotificationEvents.ReceiptAwaitingVerification, Staff, false, EmailPolicy.Always, "A payment receipt is waiting for verification."),
        Def(NotificationEvents.PaymentSlaBreach, Staff, false, EmailPolicy.Always, "A receipt has waited past the verification SLA."),
        Def(NotificationEvents.PaymentOverdueStaff, Staff, false, EmailPolicy.Always, "A homeowner payment is overdue."),
        Def(NotificationEvents.FeeReceiptAwaitingVerification, Staff, false, EmailPolicy.Always, "A tradie fee receipt is waiting for verification."),
        Def(NotificationEvents.FeeTradieFrozenStaff, Staff, false, EmailPolicy.Always, "A tradie was frozen for overdue fees."),
        Def(NotificationEvents.DirectReceiptAboveCapStaff, Staff, false, EmailPolicy.Always, "A direct receipt above the auto-confirm cap was not reviewed in time."),
        Def(NotificationEvents.InactiveAccountsStaff, Staff, false, EmailPolicy.Always, "Accounts are due for an inactivity review."),
        Def(NotificationEvents.JobNeedsReview, Staff, false, EmailPolicy.Always, "Auto-complete escalated a job for staff review."),
        Def(NotificationEvents.PayoutBatchReady, Staff, false, EmailPolicy.Always, "A payout batch is ready to process."),
        Def(NotificationEvents.PayoutBatchCompleted, Staff, false, EmailPolicy.Always, "A payout batch was completed."),
        Def(NotificationEvents.TradieReportStaffAlert, Staff, false, EmailPolicy.Always, "A homeowner reported a tradie."),
        Def(NotificationEvents.WarningDisputedStaffAlert, Staff, false, EmailPolicy.Always, "A tradie disputed a warning."),
        Def(NotificationEvents.AccountFlagThreshold, Staff, false, EmailPolicy.Always, "An account flag reached its threshold."),
    };

    private static readonly IReadOnlyDictionary<string, NotificationDefinition> ByKey =
        All.ToDictionary(d => d.Key, StringComparer.Ordinal);

    /// <summary>Look up an event; throws for an unknown key so typos fail in tests, not in prod silence.</summary>
    public static NotificationDefinition Get(string key) =>
        ByKey.TryGetValue(key, out var def)
            ? def
            : throw new KeyNotFoundException($"Unknown notification event '{key}'.");

    public static bool TryGet(string key, out NotificationDefinition definition) =>
        ByKey.TryGetValue(key, out definition!);
}
