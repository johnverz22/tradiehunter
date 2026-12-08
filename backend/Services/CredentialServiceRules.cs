using FixoApi.Data;
using FixoApi.Enums;
using FixoApi.Models;
using Microsoft.EntityFrameworkCore;

namespace FixoApi.Services;

/// <summary>
/// Which credentials can be tied to a service, and which extra credential types a service can demand.
/// </summary>
public static class CredentialServiceRules
{
    /// <summary>Only these types say anything about a trade. Identity and Other never carry a service.</summary>
    public static bool CanLinkToService(CredentialType type) =>
        type is CredentialType.License or CredentialType.Insurance or CredentialType.Certification;

    /// <summary>Types staff may demand on top of the licence and insurance flags.</summary>
    public static bool CanBeRequired(CredentialType type) =>
        type is CredentialType.Certification or CredentialType.Other;

    public static IReadOnlyList<CredentialType> ParseRequired(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return [];
        var list = new List<CredentialType>();
        foreach (var part in stored.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (Enum.TryParse<CredentialType>(part, ignoreCase: true, out var t) && CanBeRequired(t) && !list.Contains(t))
                list.Add(t);
        return list;
    }

    public static string? Serialise(IEnumerable<CredentialType> types)
    {
        var distinct = types.Where(CanBeRequired).Distinct().OrderBy(t => t).ToList();
        return distinct.Count == 0 ? null : string.Join(',', distinct);
    }

    /// <summary>
    /// Validates a requested set of required types. Returns the parsed list, or an error message.
    /// </summary>
    public static (IReadOnlyList<CredentialType>? Types, string? Error) ParseRequest(IEnumerable<string>? names)
    {
        var list = new List<CredentialType>();
        foreach (var n in names ?? [])
        {
            if (!Enum.TryParse<CredentialType>(n, ignoreCase: true, out var t))
                return (null, $"Unknown credential type '{n}'.");
            if (!CanBeRequired(t))
                return (null, $"{t} cannot be set as a required type here. Use the licence and insurance options, or choose Certification or Other.");
            if (!list.Contains(t)) list.Add(t);
        }
        return (list, null);
    }

    /// <summary>A service as the review warning needs to see it.</summary>
    public sealed record ServiceFact(
        int Id, string Name, bool RequiresLicence, string? LicenceBoard, bool RequiresInsurance, string? RequiredCredentialTypes);

    public static async Task<List<ServiceFact>> LoadFactsAsync(FixoDbContext db)
    {
        var rows = await db.Services.AsNoTracking()
            .Select(s => new { s.Id, s.Name, s.RequiresLicence, s.LicenceBoard, s.RequiresInsurance, s.RequiredCredentialTypes })
            .ToListAsync();
        return rows.Select(s => new ServiceFact(
            s.Id, s.Name, s.RequiresLicence, s.LicenceBoard, s.RequiresInsurance, s.RequiredCredentialTypes)).ToList();
    }

    /// <summary>
    /// The warning staff see beside a credential when it does not line up with what the tradie offers,
    /// or null when it does (or the type says nothing about a trade). Pure so it can be tested.
    /// </summary>
    public static string? EligibilityWarning(
        CredentialType type, int? linkedServiceId, string? licenceBoard,
        IReadOnlySet<int> offeredServiceIds, IReadOnlyList<ServiceFact> services)
    {
        if (!CanLinkToService(type)) return null;
        var board = LicenceRules.NormaliseBoard(licenceBoard);

        if (linkedServiceId is int linked)
        {
            var svc = services.FirstOrDefault(x => x.Id == linked);
            if (svc is null) return null;
            if (!offeredServiceIds.Contains(linked))
                return $"This tradie has no rate for {svc.Name}, so this {Label(type)} will not unlock anything until they offer it.";
            if (type == CredentialType.License && svc.RequiresLicence)
            {
                var need = LicenceRules.NormaliseBoard(svc.LicenceBoard);
                if (need != null && board != null && need != board)
                    return $"{svc.Name} needs a {need} licence, but this one is from {board}.";
            }
            return null;
        }

        // Not linked to a service: check it could still satisfy something the tradie offers.
        var candidates = services.Where(x => type switch
        {
            CredentialType.License => x.RequiresLicence &&
                (LicenceRules.NormaliseBoard(x.LicenceBoard) is not string need || board == null || need == board),
            CredentialType.Insurance => x.RequiresInsurance,
            CredentialType.Certification => ParseRequired(x.RequiredCredentialTypes).Contains(CredentialType.Certification),
            _ => false,
        }).ToList();
        if (candidates.Count == 0) return null;
        if (candidates.Any(x => offeredServiceIds.Contains(x.Id))) return null;

        var names = string.Join(", ", candidates.Take(3).Select(x => x.Name)) + (candidates.Count > 3 ? "…" : "");
        return $"This {Label(type)} is not linked to a service and could only cover {names}, but the tradie offers none of them.";
    }

    private static string Label(CredentialType type) => type == CredentialType.License ? "licence" : type.ToString().ToLowerInvariant();
}
