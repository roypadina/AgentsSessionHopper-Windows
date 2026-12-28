namespace SessionHopper.App;

/// <summary>What the anonymous daily report and a bug report say about this app: switches, choices and counts, never a name or a text of the user.</summary>
internal static class UsageFacts
{
    internal static IReadOnlyDictionary<string, string> Settings(AppModel app) => new Dictionary<string, string>();
    internal static IReadOnlyList<string> Diagnostics(AppModel app) => [];
}
