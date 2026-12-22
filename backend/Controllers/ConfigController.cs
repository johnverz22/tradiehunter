using FixoApi.DTOs;
using FixoApi.Models;
using FixoApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace FixoApi.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ConfigController : ControllerBase
{
    private readonly LocaleOptions _localeOptions;
    private readonly FixoApi.Options.PayoutOptions _payoutOptions;
    private readonly FixoApi.Options.BrandOptions _brandOptions;
    private readonly IPaymentSettings _paymentSettings;

    public ConfigController(
        IOptions<LocaleOptions> localeOptions,
        IOptions<FixoApi.Options.PayoutOptions> payoutOptions,
        IOptions<FixoApi.Options.BrandOptions> brandOptions,
        IPaymentSettings paymentSettings)
    {
        _localeOptions = localeOptions.Value;
        _payoutOptions = payoutOptions.Value;
        _brandOptions = brandOptions.Value;
        _paymentSettings = paymentSettings;
    }

    [HttpGet("locale")]
    public IActionResult GetLocale()
    {
        var response = new
        {
            Locale = _localeOptions,
            CommissionPercent = _payoutOptions.CommissionPercent,
            Brand = _brandOptions
        };
        
        return Ok(response);
    }

    /// <summary>P13: payment mode, trial flag and fee percentages for signed-in users. Never account details.</summary>
    [HttpGet("payments")]
    [Authorize]
    [ProducesResponseType<PaymentConfigDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPayments(CancellationToken ct)
    {
        var s = await _paymentSettings.GetAsync(ct);
        return Ok(new PaymentConfigDto
        {
            Mode = s.Mode.ToString(),
            TrialActive = s.TrialActive,
            HomeownerPercent = s.HomeownerPercent,
            TradiePercent = s.TradiePercent,
        });
    }

    /// <summary>P14: whether staff verify tradie credentials, for signed-in users.</summary>
    [HttpGet("verification")]
    [Authorize]
    [ProducesResponseType<VerificationConfigDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetVerification(
        [FromServices] IVerificationSettings settings, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        return Ok(new VerificationConfigDto { AdminEnabled = s.AdminEnabled });
    }
}
