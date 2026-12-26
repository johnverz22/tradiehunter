using FixoApi.Email;

namespace FixoApi.Services;

/// <summary>
/// Trial-launch gate (EmailSender:OtpOnly): only the sign-up/login OTP reaches
/// the relay — every other IEmailSender call is logged and dropped. All
/// user-facing communication moves to in-app + push for the trial; flip the
/// config flag off to restore full email without a redeploy.
/// </summary>
public class OtpOnlyEmailSender : IEmailSender
{
    private readonly IEmailSender _inner;
    private readonly ILogger<OtpOnlyEmailSender> _logger;

    public OtpOnlyEmailSender(IEmailSender inner, ILogger<OtpOnlyEmailSender> logger)
    {
        _inner = inner;
        _logger = logger;
    }

    public Task SendOtpAsync(string toEmail, string otpCode) =>
        _inner.SendOtpAsync(toEmail, otpCode);

    // Staff cannot sign in without it, so it is a sign-in code like the OTP.
    public Task SendStaffSignInCodeAsync(string toEmail, string code) =>
        _inner.SendStaffSignInCodeAsync(toEmail, code);

    public Task SendStaffInviteAsync(string toEmail, string inviteToken) =>
        Skip(nameof(SendStaffInviteAsync), toEmail);

    public Task SendPaymentVerifiedAsync(
        string toEmail, string jobTitle, decimal amount, string currency,
        string? tradieName = null, string? reference = null, int? jobId = null) =>
        Skip(nameof(SendPaymentVerifiedAsync), toEmail);

    public Task SendPaymentRejectedAsync(
        string toEmail, string jobTitle, string reason, DateTime dueAtUtc, int? jobId = null) =>
        Skip(nameof(SendPaymentRejectedAsync), toEmail);

    public Task SendCriticalAsync(string toEmail, string subject, string body) =>
        Skip(nameof(SendCriticalAsync), toEmail);

    public Task SendCriticalNoticeAsync(string toEmail, CriticalNoticeModel notice) =>
        Skip(nameof(SendCriticalNoticeAsync), toEmail);

    public Task SendStaffAlertAsync(string toEmail, StaffAlertModel alert, string? entityRef = null) =>
        Skip(nameof(SendStaffAlertAsync), toEmail);

    public Task SendCredentialDecisionAsync(
        string toEmail, string credentialType, bool approved,
        string? rejectReason = null, int? credentialId = null) =>
        Skip(nameof(SendCredentialDecisionAsync), toEmail);

    public Task SendRefundProcessedAsync(
        string toEmail, string jobTitle, decimal amount, string currency,
        string reference, int? jobId = null) =>
        Skip(nameof(SendRefundProcessedAsync), toEmail);

    public Task SendAccountSuspendedAsync(string toEmail, string name) =>
        Skip(nameof(SendAccountSuspendedAsync), toEmail);

    public Task SendJobCancelledAsync(string toEmail, string jobTitle, string reason) =>
        Skip(nameof(SendJobCancelledAsync), toEmail);

    private Task Skip(string method, string toEmail)
    {
        _logger.LogInformation(
            "EmailSender:OtpOnly — {Method} to {To} suppressed (in-app + push only)",
            method, toEmail);
        return Task.CompletedTask;
    }
}
