using System.Security.Cryptography;
using System.Text;

namespace FixoApi.Services;

/// <summary>
/// BE-18: hashes short codes with a server pepper, so a copy of the database alone cannot be used
/// to work out a 6-digit code. Also used for the one-time registration and staff sign-in tokens.
/// </summary>
public static class OtpHasher
{
    private const int MinPepperLength = 32;

    // Random until configured, so nothing is ever hashed with a known key.
    private static byte[] _pepper = RandomNumberGenerator.GetBytes(32);

    /// <param name="pepper">Security:OtpPepper. When unset, one is derived from the signing secret.</param>
    public static void Configure(string? pepper, string signingSecret)
    {
        if (string.IsNullOrWhiteSpace(pepper))
        {
            _pepper = HMACSHA256.HashData(
                Encoding.UTF8.GetBytes(signingSecret), "TradieHunter.OtpPepper.v1"u8.ToArray());
            return;
        }
        if (pepper.Length < MinPepperLength)
            throw new InvalidOperationException($"Security:OtpPepper must be at least {MinPepperLength} characters.");
        _pepper = Encoding.UTF8.GetBytes(pepper);
    }

    public static string Hash(string value) => Convert.ToHexString(Compute(value));

    public static bool Matches(string value, string expectedHash) =>
        CryptographicOperations.FixedTimeEquals(Compute(value), Convert.FromHexString(expectedHash));

    private static byte[] Compute(string value) =>
        HMACSHA256.HashData(_pepper, Encoding.UTF8.GetBytes(value));
}
