using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using FixoApi.Models;
using FixoApi.Enums;

namespace FixoApi.Data;

public class FixoDbContext : IdentityDbContext<ApplicationUser>
{
    public FixoDbContext(DbContextOptions<FixoDbContext> options)
        : base(options)
    {
    }

    public DbSet<TradieProfile> TradieProfiles { get; set; } = null!;
    public DbSet<DeviceTokenEntity> DeviceTokens { get; set; } = null!;
    public DbSet<Job> Jobs { get; set; } = null!;
    public DbSet<JobPhoto> JobPhotos { get; set; } = null!;
    public DbSet<ChatMessage> ChatMessages { get; set; } = null!;
    public DbSet<JobStatusHistory> JobStatusHistory { get; set; } = null!;
    public DbSet<JobOffer> JobOffers { get; set; } = null!;
    public DbSet<JobCredentialCheck> JobCredentialChecks { get; set; } = null!;
    public DbSet<TradieReport> TradieReports { get; set; } = null!;
    public DbSet<UserWarning> UserWarnings { get; set; } = null!;
    public DbSet<Payment> Payments { get; set; } = null!;
    public DbSet<DirectPaymentReceipt> DirectPaymentReceipts { get; set; } = null!;
    public DbSet<FeeLedgerEntry> FeeLedgerEntries { get; set; } = null!;
    public DbSet<FeeStatement> FeeStatements { get; set; } = null!;
    public DbSet<FeeStatementReceipt> FeeStatementReceipts { get; set; } = null!;
    public DbSet<Review> Reviews { get; set; } = null!;
    public DbSet<EmailOtp> EmailOtps { get; set; } = null!;
    public DbSet<TradieCredential> TradieCredentials { get; set; } = null!;
    public DbSet<TradieSchedule> TradieSchedules { get; set; } = null!;
    public DbSet<Service> Services { get; set; } = null!;
    public DbSet<ServiceCategory> ServiceCategories { get; set; } = null!;
    public DbSet<TradieRate> TradieRates { get; set; } = null!;
    public DbSet<Refund> Refunds { get; set; } = null!;
    public DbSet<Dispute> Disputes { get; set; } = null!;
    public DbSet<DisputeEvidence> DisputeEvidences { get; set; } = null!;
    public DbSet<AccountFlag> AccountFlags { get; set; } = null!;
    public DbSet<RefreshToken> RefreshTokens { get; set; } = null!;
    public DbSet<AuditLog> AuditLogs { get; set; } = null!;
    public DbSet<UserBlock> UserBlocks { get; set; } = null!;
    public DbSet<PayoutBatch> PayoutBatches { get; set; } = null!;
    public DbSet<TradiePayout> TradiePayouts { get; set; } = null!;
    public DbSet<JobPriceAdjustment> JobPriceAdjustments { get; set; } = null!;
    public DbSet<Quote> Quotes { get; set; } = null!;
    public DbSet<StaffNotification> StaffNotifications { get; set; } = null!;
    public DbSet<PlatformSetting> PlatformSettings { get; set; } = null!;
    public DbSet<CancellationFee> CancellationFees { get; set; } = null!;

    private static readonly Type[] ConcurrencyCheckedTypes =
    [
        typeof(Payment), typeof(TradiePayout), typeof(PayoutBatch), typeof(Refund), typeof(Dispute),
        typeof(Job), typeof(EmailOtp), typeof(RefreshToken), typeof(DirectPaymentReceipt),
        typeof(FeeStatement), typeof(FeeStatementReceipt), typeof(UserWarning),
    ];

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // BE-14: optimistic concurrency. On Npgsql a uint row version is the built-in xmin column.
        foreach (var type in ConcurrencyCheckedTypes)
            builder.Entity(type).Property<uint>("RowVersion").IsRowVersion();

        // BE-18: account numbers are encrypted at rest.
        builder.Entity<TradieProfile>().Property(p => p.BankAccountNumber)
            .HasConversion((Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter)BankAccountCipher.Converter);
        builder.Entity<TradiePayout>().Property(p => p.BankAccountNumber)
            .HasConversion((Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter)BankAccountCipher.Converter);

        builder.Entity<RefreshToken>()
            .HasIndex(r => r.TokenHash).IsUnique();

        builder.Entity<ApplicationUser>()
            .Property(u => u.Role)
            .HasConversion<string>();

        builder.Entity<TradieCredential>(entity =>
        {
            entity.Property(c => c.Type).HasConversion<string>();
            entity.Property(c => c.Status).HasConversion<string>();
            // A service is never deleted while credentials point at it; the link just clears.
            entity.HasOne(c => c.Service).WithMany().HasForeignKey(c => c.ServiceId).OnDelete(DeleteBehavior.SetNull);
            entity.HasIndex(c => c.ServiceId);
        });

        builder.Entity<ServiceCategory>(entity =>
        {
            entity.HasOne(c => c.Parent).WithMany(c => c.Children)
                .HasForeignKey(c => c.ParentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(c => c.Code).IsUnique();
            entity.ToTable("ServiceCategories", t =>
                t.HasCheckConstraint("CK_ServiceCategories_TopLevelOnly", "\"ParentId\" IS NULL"));
        });

        builder.Entity<Service>()
            .HasOne(s => s.Category).WithMany(c => c.Services)
            .HasForeignKey(s => s.CategoryId).OnDelete(DeleteBehavior.Restrict);

        builder.Entity<TradieRate>()
            .Property(r => r.HourlyRate)
            .HasColumnType("decimal(18,2)");

        builder.Entity<TradieProfile>()
            .Property(t => t.VerificationSource)
            .HasConversion<string>();

        builder.Entity<TradieProfile>()
            .HasIndex(t => t.Location)
            .HasMethod("GIST");

        builder.Entity<DeviceTokenEntity>()
            .HasIndex(dt => new { dt.UserId, dt.Token })
            .IsUnique();

        builder.Entity<Job>(entity =>
        {
            entity.Property(j => j.Status).HasConversion<string>();
            entity.Property(j => j.Urgency).HasConversion<string>();
            entity.Property(j => j.ScheduleStatus).HasConversion<string>();
            entity.Property(j => j.ScheduledTimeSlot).HasConversion<string>();
            entity.Property(j => j.CancelReasonCode).HasConversion<string>();
            entity.Property(j => j.TimingPreference).HasConversion<string>();
            entity.Property(j => j.JobType).HasConversion<string>();
            entity.Property(j => j.PaymentMode).HasConversion<string>();
            entity.Property(j => j.MaterialsBy).HasConversion<string>();
            entity.Property(j => j.AgreedPricingModel).HasConversion<string>();
            entity.Property(j => j.HourlyRate).HasColumnType("decimal(18,2)");
            entity.Property(j => j.EstimatedTotal).HasColumnType("decimal(18,2)");
            entity.Property(j => j.LabourAmount).HasColumnType("decimal(18,2)");
            entity.Property(j => j.AdjustmentsTotal).HasColumnType("decimal(18,2)");
            entity.Property(j => j.FinalAmount).HasColumnType("decimal(18,2)");
            entity.Property(j => j.FinalHours).HasColumnType("decimal(18,2)");
            entity.Property(j => j.BudgetMin).HasColumnType("decimal(18,2)");
            entity.Property(j => j.BudgetMax).HasColumnType("decimal(18,2)");

            entity.HasIndex(j => j.Location).HasMethod("GIST");
            entity.HasIndex(j => j.ReferenceCode).IsUnique();

            entity.HasOne(j => j.Homeowner)
                  .WithMany()
                  .HasForeignKey(j => j.HomeownerId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(j => j.MatchedTradie)
                  .WithMany()
                  .HasForeignKey(j => j.MatchedTradieId)
                  .IsRequired(false)
                  .OnDelete(DeleteBehavior.SetNull);

            entity.HasMany(j => j.Photos)
                  .WithOne(p => p.Job)
                  .HasForeignKey(p => p.JobId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasMany(j => j.Reviews)
                  .WithOne(r => r.Job)
                  .HasForeignKey(r => r.JobId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ChatMessage>(entity =>
        {
            entity.HasIndex(m => new { m.JobId, m.SentAtUtc });

            entity.HasOne(m => m.Job)
                  .WithMany(j => j.ChatMessages)
                  .HasForeignKey(m => m.JobId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(m => m.Sender)
                  .WithMany()
                  .HasForeignKey(m => m.SenderId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<JobStatusHistory>(entity =>
        {
            entity.Property(h => h.FromStatus).HasConversion<string>();
            entity.Property(h => h.ToStatus).HasConversion<string>();
            entity.Property(h => h.ActorRole).HasConversion<string>();
            entity.Property(h => h.ReasonCode).HasConversion<string>();

            entity.HasOne(h => h.Job)
                  .WithMany(j => j.StatusHistory)
                  .HasForeignKey(h => h.JobId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(h => h.JobId);
        });

        builder.Entity<Review>(entity =>
        {
            entity.Property(r => r.Status).HasConversion<string>();

            entity.HasIndex(r => new { r.JobId, r.ReviewerId })
                  .IsUnique();

            entity.HasOne(r => r.Reviewer)
                  .WithMany()
                  .HasForeignKey(r => r.ReviewerId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(r => r.Reviewee)
                  .WithMany()
                  .HasForeignKey(r => r.RevieweeId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.ToTable(t =>
                t.HasCheckConstraint("CK_Review_Rating", "\"Rating\" BETWEEN 1 AND 5"));
        });

        builder.Entity<JobOffer>(entity =>
        {
            entity.Property(o => o.Response).HasConversion<string>();
            entity.Property(o => o.Stage).HasConversion<string>();
            entity.Property(o => o.Kind).HasConversion<string>();
            entity.Property(o => o.HourlyRateSnapshot).HasColumnType("decimal(18,2)");

            entity.HasIndex(o => o.JobId);
            entity.HasIndex(o => new { o.JobId, o.Response });
            // A tradie is offered a given job at most once — the sequential
            // engine skips previously-offered tradies, this index backstops it.
            // Filtered unique: only one active offer per (job, tradie).
            // Withdrawn / TimedOut / Superseded / JobClosed rows are exempt so a tradie
            // can be re-contacted after their previous offer ends in one of those states.
            entity.HasIndex(o => new { o.JobId, o.TradieId })
                  .IsUnique()
                  .HasFilter("\"Response\" NOT IN ('Withdrawn', 'TimedOut', 'Superseded', 'JobClosed')");

            entity.HasOne(o => o.Job)
                  .WithMany(j => j.Offers)
                  .HasForeignKey(o => o.JobId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(o => o.Tradie)
                  .WithMany()
                  .HasForeignKey(o => o.TradieId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        // ── v1.7 (P12-17): on-demand price adjustments ─────────────────────────
        builder.Entity<JobPriceAdjustment>(entity =>
        {
            entity.Property(a => a.Kind).HasConversion<string>();
            entity.Property(a => a.Status).HasConversion<string>();
            entity.Property(a => a.Amount).HasColumnType("decimal(18,2)");

            entity.HasIndex(a => a.JobId);
            entity.HasIndex(a => new { a.JobId, a.Status });

            entity.HasOne(a => a.Job)
                  .WithMany(j => j.Adjustments)
                  .HasForeignKey(a => a.JobId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(a => a.ProposedByTradie)
                  .WithMany()
                  .HasForeignKey(a => a.ProposedByTradieId)
                  .OnDelete(DeleteBehavior.Restrict);

            // Amounts must be strictly positive — a zero/negative "extra cost"
            // is a bug, not a discount.
            entity.ToTable(t =>
                t.HasCheckConstraint("CK_Adjustment_Amount", "\"Amount\" > 0"));
        });

        // ── v1.7 (P12-23): project quotes ──────────────────────────────────────
        builder.Entity<Quote>(entity =>
        {
            entity.Property(q => q.PricingModel).HasConversion<string>();
            entity.Property(q => q.Status).HasConversion<string>();
            entity.Property(q => q.Amount).HasColumnType("decimal(18,2)");
            entity.Property(q => q.MinAmount).HasColumnType("decimal(18,2)");
            entity.Property(q => q.MaxAmount).HasColumnType("decimal(18,2)");
            entity.Property(q => q.Cap).HasColumnType("decimal(18,2)");

            entity.HasIndex(q => q.JobId);
            entity.HasIndex(q => new { q.JobId, q.Status });

            entity.HasOne(q => q.Job)
                  .WithMany(j => j.Quotes)
                  .HasForeignKey(q => q.JobId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(q => q.Tradie)
                  .WithMany()
                  .HasForeignKey(q => q.TradieId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(q => q.Offer)
                  .WithMany()
                  .HasForeignKey(q => q.OfferId)
                  .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<Payment>(entity =>
        {
            entity.Property(p => p.Status).HasConversion<string>();
            entity.Property(p => p.Amount).HasColumnType("decimal(18,2)");

            // One manual payment per job; re-uploads mutate the existing row
            // rather than appending a new one.
            entity.HasIndex(p => p.JobId).IsUnique();

            // The transfer reference is what staff match a bank line against, so
            // it has to resolve to exactly one job.
            entity.HasIndex(p => p.ProviderReference).IsUnique();

            // Catches receipt reuse: the same bank-confirmation image cannot back
            // two different payments. NULLs stay exempt until a receipt arrives.
            entity.HasIndex(p => p.ReceiptHash).IsUnique();

            entity.HasIndex(p => new { p.Status, p.SubmittedAtUtc });

            entity.HasOne(p => p.Job)
                  .WithOne(j => j.Payment)
                  .HasForeignKey<Payment>(p => p.JobId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(p => p.VerifiedByUser)
                  .WithMany()
                  .HasForeignKey(p => p.VerifiedBy)
                  .IsRequired(false)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<DirectPaymentReceipt>(entity =>
        {
            entity.ToTable("direct_payment_receipts");
            entity.Property(r => r.Status).HasConversion<string>();
            entity.Property(r => r.Amount).HasColumnType("decimal(18,2)");

            // Same rule as job payments: one bank screenshot cannot back two receipts.
            entity.HasIndex(r => r.ReceiptHash).IsUnique();
            entity.HasIndex(r => new { r.JobId, r.Status });
            entity.HasIndex(r => new { r.Status, r.SubmittedAtUtc });

            entity.HasOne(r => r.Job)
                  .WithMany()
                  .HasForeignKey(r => r.JobId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<FeeLedgerEntry>(entity =>
        {
            entity.ToTable("fee_ledger_entries");
            entity.Property(e => e.LabourBase).HasColumnType("decimal(18,2)");
            entity.Property(e => e.HomeownerFee).HasColumnType("decimal(18,2)");
            entity.Property(e => e.TradieFee).HasColumnType("decimal(18,2)");

            // Exactly one entry per completed Direct job.
            entity.HasIndex(e => e.JobId).IsUnique();
            entity.HasIndex(e => new { e.TradieId, e.StatementId });

            entity.HasOne(e => e.Job)
                  .WithMany()
                  .HasForeignKey(e => e.JobId)
                  .OnDelete(DeleteBehavior.Cascade);

            // A statement is a bill, not the source of truth: deleting one frees its entries.
            entity.HasOne(e => e.Statement)
                  .WithMany(s => s.Entries)
                  .HasForeignKey(e => e.StatementId)
                  .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<JobCredentialCheck>(entity =>
        {
            entity.ToTable("job_credential_checks");
            entity.Property(c => c.Result).HasConversion<string>();
            entity.HasIndex(c => c.JobId).IsUnique();
            entity.HasOne<Job>().WithMany().HasForeignKey(c => c.JobId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<TradieReport>(entity =>
        {
            entity.ToTable("tradie_reports");
            entity.Property(r => r.Type).HasConversion<string>();
            entity.HasIndex(r => r.JobId).IsUnique();
            entity.HasIndex(r => r.TradieId);
            entity.HasOne<Job>().WithMany().HasForeignKey(r => r.JobId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<UserWarning>(entity =>
        {
            entity.ToTable("user_warnings");
            entity.Property(w => w.Outcome).HasConversion<string>();
            entity.HasIndex(w => w.UserId);
            entity.HasIndex(w => w.ReportId).IsUnique();
        });

        builder.Entity<FeeStatement>(entity =>
        {
            entity.ToTable("fee_statements");
            entity.Property(s => s.Status).HasConversion<string>();
            entity.Property(s => s.TotalDue).HasColumnType("decimal(18,2)");
            entity.Property(s => s.CreditApplied).HasColumnType("decimal(18,2)");
            entity.Property(s => s.AmountVerified).HasColumnType("decimal(18,2)");

            // The statement job is idempotent per period: a tradie gets at most one per period end.
            entity.HasIndex(s => new { s.TradieId, s.PeriodEndUtc }).IsUnique();
            entity.HasIndex(s => new { s.Status, s.DueAtUtc });
        });

        builder.Entity<FeeStatementReceipt>(entity =>
        {
            entity.ToTable("fee_statement_receipts");
            entity.Property(r => r.Status).HasConversion<string>();
            entity.Property(r => r.DeclaredAmount).HasColumnType("decimal(18,2)");
            entity.Property(r => r.VerifiedAmount).HasColumnType("decimal(18,2)");

            // Same rule as job payments and direct receipts: one bank screenshot backs one receipt.
            entity.HasIndex(r => r.ReceiptHash).IsUnique();
            entity.HasIndex(r => new { r.StatementId, r.Status });
            entity.HasIndex(r => new { r.Status, r.SubmittedAtUtc });

            entity.HasOne(r => r.Statement)
                  .WithMany(s => s.Receipts)
                  .HasForeignKey(r => r.StatementId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Refund>(entity =>
        {
            entity.Property(r => r.Status).HasConversion<string>();
            entity.Property(r => r.SuggestedAmount).HasColumnType("decimal(18,2)");
            entity.Property(r => r.FinalAmount).HasColumnType("decimal(18,2)");
            entity.Property(r => r.Penalty).HasColumnType("decimal(18,2)");
            entity.Property(r => r.HoursWorked).HasColumnType("decimal(18,2)");
            entity.Property(r => r.HoursWorkedAmount).HasColumnType("decimal(18,2)");

            // One refund per job (1-to-0..1).
            entity.HasIndex(r => r.JobId).IsUnique();
            entity.HasIndex(r => r.Status);

            entity.HasOne(r => r.Job)
                  .WithOne(j => j.Refund)
                  .HasForeignKey<Refund>(r => r.JobId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(r => r.Payment)
                  .WithMany()
                  .HasForeignKey(r => r.PaymentId)
                  .IsRequired(false)
                  .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<Dispute>(entity =>
        {
            entity.Property(d => d.Status).HasConversion<string>();
            entity.Property(d => d.Outcome).HasConversion<string>();

            // One dispute per job (1-to-0..1 or 1-to-many? Spec says "One dispute per job")
            entity.HasIndex(d => d.JobId).IsUnique();

            entity.HasOne(d => d.Job)
                  .WithMany() // or WithOne, depends on Job model
                  .HasForeignKey(d => d.JobId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<DisputeEvidence>(entity =>
        {
            entity.Property(e => e.Type).HasConversion<string>();

            entity.HasOne(e => e.Dispute)
                  .WithMany(d => d.Evidence)
                  .HasForeignKey(e => e.DisputeId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<AccountFlag>(entity =>
        {
            entity.Property(f => f.Type).HasConversion<string>();
            entity.HasIndex(f => f.UserId);
        });

        // P10-07: Seed initial NZ catalog
        builder.Entity<ServiceCategory>().HasData(
            new ServiceCategory { Id = 1, Name = "Plumber", Code = TradeCodes.Plumber, SortOrder = 0 },
            new ServiceCategory { Id = 2, Name = "Electrician", Code = TradeCodes.Electrician, SortOrder = 1 },
            new ServiceCategory { Id = 3, Name = "Builder", Code = TradeCodes.Builder, SortOrder = 2 },
            new ServiceCategory { Id = 4, Name = "Painter", Code = TradeCodes.Painter, SortOrder = 3 },
            new ServiceCategory { Id = 5, Name = "Landscaper", Code = TradeCodes.Landscaper, SortOrder = 4 },
            new ServiceCategory { Id = 6, Name = "General", Code = TradeCodes.General, SortOrder = 5 }
        );

        builder.Entity<Service>().HasData(
            new Service { Id = 1, Name = "Plumbing", CategoryId = 1, RequiresLicence = true, LicenceBoard = "PGDB" },
            new Service { Id = 2, Name = "Gasfitting", CategoryId = 1, RequiresLicence = true, LicenceBoard = "PGDB" },
            new Service { Id = 3, Name = "Electrical Wiring", CategoryId = 2, RequiresLicence = true, LicenceBoard = "EWRB" },
            new Service { Id = 4, Name = "Appliance Repair", CategoryId = 2, RequiresLicence = false },
            new Service { Id = 5, Name = "Carpentry", CategoryId = 3, RequiresLicence = false },
            new Service { Id = 6, Name = "Decking", CategoryId = 3, RequiresLicence = false },
            new Service { Id = 7, Name = "Roofing", CategoryId = 3, RequiresLicence = false },
            new Service { Id = 8, Name = "Painting", CategoryId = 4, RequiresLicence = false },
            new Service { Id = 9, Name = "Lawn Mowing", CategoryId = 5, RequiresLicence = false },
            new Service { Id = 10, Name = "General Handyman", CategoryId = 6, RequiresLicence = false }
        );

        builder.Entity<AuditLog>(entity =>
        {
            entity.HasIndex(a => a.CreatedAtUtc);
            entity.HasIndex(a => a.UserId);
            entity.HasIndex(a => new { a.Action, a.CreatedAtUtc });
        });

        builder.Entity<UserBlock>(entity =>
        {
            entity.HasIndex(b => new { b.BlockerId, b.BlockedId }).IsUnique();
            entity.HasIndex(b => b.BlockedId);
        });

        builder.Entity<TradiePayout>(entity =>
        {
            entity.Property(p => p.Status).HasConversion<string>();
            entity.Property(p => p.GrossAmount).HasColumnType("decimal(18,2)");
            entity.Property(p => p.CommissionPercent).HasColumnType("decimal(18,2)");
            entity.Property(p => p.CommissionAmount).HasColumnType("decimal(18,2)");
            entity.Property(p => p.NetAmount).HasColumnType("decimal(18,2)");
            
            entity.HasIndex(p => p.JobId).IsUnique();
            entity.HasIndex(p => p.Status);
            
            entity.HasOne(p => p.Job)
                  .WithOne()
                  .HasForeignKey<TradiePayout>(p => p.JobId)
                  .OnDelete(DeleteBehavior.Restrict);
                  
            entity.HasOne(p => p.ProcessedBy)
                  .WithMany()
                  .HasForeignKey(p => p.ProcessedById)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<PayoutBatch>(entity =>
        {
            entity.Property(b => b.Status).HasConversion<string>();
            entity.Property(b => b.TotalAmount).HasColumnType("decimal(18,2)");
            
            entity.HasIndex(b => b.Status);
        });

        builder.Entity<StaffNotification>(entity =>
        {
            entity.HasIndex(n => new { n.UserId, n.ReadUtc, n.CreatedUtc });
            entity.HasOne<ApplicationUser>()
                  .WithMany()
                  .HasForeignKey(n => n.UserId)
                  .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
