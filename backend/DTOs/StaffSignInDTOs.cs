using System.ComponentModel.DataAnnotations;

namespace FixoApi.DTOs;

public class AdminVerifyCodeRequest
{
    [Required, EmailAddress] public string Email { get; set; } = "";
    [Required, StringLength(128)] public string Challenge { get; set; } = "";
    [Required, StringLength(12)] public string Code { get; set; } = "";
}

public class StepUpVerifyRequest
{
    [Required, StringLength(12)] public string Code { get; set; } = "";
}
