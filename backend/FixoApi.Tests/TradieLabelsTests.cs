using FixoApi.DTOs;
using FixoApi.Enums;
using FixoApi.Models;
using FixoApi.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static FixoApi.Tests.DirectTestDoubles;

namespace FixoApi.Tests;

public class TradieLabelsTests
{
    [Fact]
    public async Task Auto_identity_and_declared_insurance_are_flagged()
    {
        var db = NewDb();
        await SeedDirectJobAsync(db);
        (await db.TradieProfiles.SingleAsync()).VerificationSource = VerificationSource.Auto;
        db.TradieCredentials.Add(new TradieCredential
        {
            TradieProfileId = 1, Type = CredentialType.Insurance, Status = CredentialStatus.Declared,
            OriginalFileName = "",
        });
        await db.SaveChangesAsync();
        var row = new TradieListDto { TradieId = "tr" };

        await TradieLabels.ApplyAsync(db, new[] { row });

        Assert.True(row.NotYetChecked);
        Assert.True(row.InsuranceSelfDeclared);
    }
}
