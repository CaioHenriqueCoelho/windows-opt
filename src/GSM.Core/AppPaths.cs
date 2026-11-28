namespace GSM.Core;

/// <summary>Where the app keeps its own data. Never inside the game SSD's user folders.</summary>
public static class AppPaths
{
    public static string DataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GamingSetupManager");

    public static string LogsDir { get; } = Path.Combine(DataDir, "logs");
}
