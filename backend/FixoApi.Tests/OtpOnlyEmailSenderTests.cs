using FixoApi.Email;
using FixoApi.Options;
using FixoApi.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FixoApi.Tests;

/// <summary>Trial gate: EmailSender:OtpOnly suppresses every send except the OTP.</summary>
public class OtpOnlyEmailSenderTests
{
    [Fact]
    public async Task Only_otp_reaches_the_inner_sender()
    {
        var inner = new RecordingSender();
        var sut = new OtpOnlyEmailSender(inner, NullLogger<OtpOnlyEmailSender>.Instance);
        var notice = new CriticalNoticeModel { Heading = "h", Brand = new BrandOptions() };
        var alert = new StaffAlertModel { Heading = "h", Body = "b", Brand = new BrandOptions() };

        await sut.SendOtpAsync("user@example.com", "123456");
        await sut.SendStaffInviteAsync("staff@example.com", "tok");
        await sut.SendPaymentVerifiedAsync("user@example.com", "job", 10m, "NZD");
        await sut.SendPaymentRejectedAsync("user@example.com", "job", "bad", DateTime.UtcNow);
        await sut.SendCriticalAsync("user@example.com", "s", "b");
        await sut.SendCriticalNoticeAsync("user@example.com", notice);
        await sut.SendStaffAlertAsync("staff@example.com", alert);
        await sut.SendCredentialDecisionAsync("user@example.com", "licence", true);
        await sut.SendRefundProcessedAsync("user@example.com", "job", 10m, "NZD", "ref");
        await sut.SendAccountSuspendedAsync("user@example.com", "Sam");
        await sut.SendJobCancelledAsync("user@example.com", "job", "reason");

        Assert.Equal([("user@example.com", "123456")], inner.OtpCalls);
        Assert.Empty(inner.OtherCalls);
    }

    private sealed class RecordingSender : IEmailSender
    {
        public List<(string To, string Code)> OtpCalls { get; } = [];
        public List<string> OtherCalls { get; } = [];

        public Task SendOtpAsync(string toEmail, string otpCode)
        {
            OtpCalls.Add((toEmail, otpCode));
            return Task.CompletedTask;
        }

        public Task SendStaffSignInCodeAsync(string toEmail, string code) => Task.CompletedTask;

        private Task Skip(string name)
        {
            OtherCalls.Add(name);
            return Task.CompletedTask;
        }

        public Task SendStaffInviteAsync(string toEmail, string inviteToken) => Skip(nameof(SendStaffInviteAsync));
        public Task SendPaymentVerifiedAsync(string toEmail, string jobTitle, decimal amount, string currency,
            string? tradieName = null, string? reference = null, int? jobId = null) => Skip(nameof(SendPaymentVerifiedAsync));
        public Task SendPaymentRejectedAsync(string toEmail, string jobTitle, string reason, DateTime dueAtUtc,
            int? jobId = null) => Skip(nameof(SendPaymentRejectedAsync));
        public Task SendCriticalAsync(string toEmail, string subject, string body) => Skip(nameof(SendCriticalAsync));
        public Task SendCriticalNoticeAsync(string toEmail, CriticalNoticeModel notice) => Skip(nameof(SendCriticalNoticeAsync));
        public Task SendStaffAlertAsync(string toEmail, StaffAlertModel alert, string? entityRef = null) => Skip(nameof(SendStaffAlertAsync));
        public Task SendCredentialDecisionAsync(string toEmail, string credentialType, bool approved,
            string? rejectReason = null, int? credentialId = null) => Skip(nameof(SendCredentialDecisionAsync));
        public Task SendRefundProcessedAsync(string toEmail, string jobTitle, decimal amount, string currency,
            string reference, int? jobId = null) => Skip(nameof(SendRefundProcessedAsync));
        public Task SendAccountSuspendedAsync(string toEmail, string name) => Skip(nameof(SendAccountSuspendedAsync));
        public Task SendJobCancelledAsync(string toEmail, string jobTitle, string reason) => Skip(nameof(SendJobCancelledAsync));
    }
}
