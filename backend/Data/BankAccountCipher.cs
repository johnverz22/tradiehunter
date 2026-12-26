using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace FixoApi.Data;

/// <summary>
/// BE-18: bank account numbers are encrypted in the database with the Data Protection key ring,
/// so losing <c>DataProtection:KeysPath</c> loses them. Code reads and writes plain numbers; the
/// EF converter does the rest. Static because EF builds the model once for the whole process.
/// </summary>
public static class BankAccountCipher
{
    public const string Prefix = "dp1:";
    private static IDataProtector? _protector;
    private static ILogger? _logger;

    public static readonly ValueConverter<string, string> Converter =
        new(v => Protect(v), v => Unprotect(v));

    /// <summary>Called once at startup. Until then (unit tests) values pass through unchanged.</summary>
    public static void Configure(IDataProtectionProvider provider, ILogger logger)
    {
        _protector = provider.CreateProtector("TradieHunter.BankAccountNumber.v1");
        _logger = logger;
    }

    public static string Protect(string value) =>
        _protector == null || string.IsNullOrWhiteSpace(value) ? value : Prefix + _protector.Protect(value);

    public static string Unprotect(string stored)
    {
        // No prefix: a row written before encryption.
        if (!stored.StartsWith(Prefix, StringComparison.Ordinal)) return stored;
        if (_protector == null) return string.Empty;
        try
        {
            return _protector.Unprotect(stored[Prefix.Length..]);
        }
        catch (CryptographicException ex)
        {
            // Shown as missing, never as ciphertext. The stored value is left alone.
            _logger?.LogError(ex, "A bank account number could not be decrypted. Check the Data Protection keys.");
            return string.Empty;
        }
    }
}
