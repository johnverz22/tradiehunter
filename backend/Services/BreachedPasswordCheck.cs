using System.Security.Cryptography;
using System.Text;

namespace FixoApi.Services;

public interface IBreachedPasswordCheck
{
    Task<bool> IsBreachedAsync(string password, CancellationToken ct = default);
}

/// <summary>
/// Plan 17 P3.4: Have I Been Pwned range lookup. Only the first five characters of the password's
/// SHA-1 leave the server. If the service cannot be reached the password is accepted and a warning
/// logged, so an outage there does not block staff activation.
/// </summary>
public sealed class PwnedPasswordsCheck(
    HttpClient http, IConfiguration config, ILogger<PwnedPasswordsCheck> logger) : IBreachedPasswordCheck
{
    public async Task<bool> IsBreachedAsync(string password, CancellationToken ct = default)
    {
        if (!config.GetValue("StaffSignIn:BreachedPasswordCheck", true))
            return false;

        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(password)));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"range/{hash[..5]}");
            request.Headers.Add("Add-Padding", "true");
            using var response = await http.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            return ContainsSuffix(await response.Content.ReadAsStringAsync(ct), hash[5..]);
        }
        catch (Exception ex) when (ex is HttpRequestException
            || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning(ex, "Breached-password check unavailable; password accepted without it.");
            return false;
        }
    }

    /// <summary>Lines are "SUFFIX:COUNT". Padding lines have a count of 0.</summary>
    internal static bool ContainsSuffix(string body, string suffix) =>
        body.Split('\n').Any(line =>
        {
            var parts = line.Trim().Split(':');
            return parts.Length == 2
                && string.Equals(parts[0], suffix, StringComparison.OrdinalIgnoreCase)
                && parts[1] != "0";
        });
}
