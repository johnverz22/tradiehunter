namespace FixoApi.Options;

/// <summary>P11: retention periods behind Privacy Policy §7. Financial records are never purged.</summary>
public class DataRetentionOptions
{
    /// <summary>False = dry run: the purge only logs what it would delete.</summary>
    public bool Enabled { get; set; }

    public int ChatAndPhotoMonths { get; set; } = 24;
    public int InactiveAccountMonths { get; set; } = 24;
    public int DeviceTokenStaleDays { get; set; } = 270;

    /// <summary>Most chat messages, photos and tokens (each) removed in one run.</summary>
    public int BatchSize { get; set; } = 500;
}
