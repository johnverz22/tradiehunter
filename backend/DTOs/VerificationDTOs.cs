namespace FixoApi.DTOs;

/// <summary>P14: admin-editable verification settings.</summary>
public class VerificationSettingsDto
{
    public bool AdminEnabled { get; set; }
    public int DisputeWindowDays { get; set; } = 7;
    public int CheckReminderHours { get; set; } = 24;
}

/// <summary>P14: the part of the verification settings that signed-in clients may read.</summary>
public class VerificationConfigDto
{
    public bool AdminEnabled { get; set; }
}
