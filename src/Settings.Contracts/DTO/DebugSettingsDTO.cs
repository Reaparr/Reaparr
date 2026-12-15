namespace Reaparr.Settings.Contracts;

public class DebugSettingsDTO : IDebugSettings
{
    public required bool DebugModeEnabled { get; set; }

    public required bool MaskServerNames { get; set; }

    public required bool MaskLibraryNames { get; set; }

    public required bool MaskAccountNames { get; set; }

    public required bool AliasServerNames { get; set; }

    public required bool AliasLibraryNames { get; set; }

    public required bool AliasAccountNames { get; set; }
}
