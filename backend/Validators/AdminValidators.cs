using FluentValidation;
using FixoApi.DTOs;
using FixoApi.Enums;

namespace FixoApi.Validators;

public class ReviewCredentialRequestValidator : AbstractValidator<ReviewCredentialRequest>
{
    public ReviewCredentialRequestValidator()
    {
        RuleFor(x => x.Status)
            .NotEmpty()
            .Must(s => Enum.TryParse<CredentialStatus>(s, true, out var parsed)
                       && parsed is CredentialStatus.Approved or CredentialStatus.Rejected)
            .WithMessage("Status must be Approved or Rejected.");

        RuleFor(x => x.RejectReason)
            .NotEmpty()
            .When(x => string.Equals(x.Status, nameof(CredentialStatus.Rejected),
                StringComparison.OrdinalIgnoreCase) &&
                FixoApi.Services.ApplicationReview.FindRejectCode(x.RejectReasonCode) == null)
            .WithMessage("RejectReason or a valid RejectReasonCode is required when rejecting a credential.");
        RuleFor(x => x.RejectReason).MaximumLength(500);

        RuleFor(x => x.RejectReasonCode)
            .Must(c => string.IsNullOrWhiteSpace(c) || FixoApi.Services.ApplicationReview.FindRejectCode(c) != null)
            .WithMessage("RejectReasonCode is not a known code.");

        RuleFor(x => x.LicenceBoard).MaximumLength(20);
        RuleFor(x => x.LicenceClass).MaximumLength(50);
        RuleFor(x => x.LicenceNumber).MaximumLength(50);
    }
}
