namespace StarterApp.Tests.Integration;

// A built site of two files for the API to serve, as web/dist is in the API image.
public static class WebAppTestFiles
{
    public const string ShellMarker = "starterapp-test-shell";
    public const string AssetPath = "/assets/app-3f2a9c1e.js";

    private static readonly Lazy<string> Folder = new(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), $"starterapp-web-{Environment.ProcessId}");
        Directory.CreateDirectory(Path.Combine(root, "assets"));
        File.WriteAllText(Path.Combine(root, "index.html"), $"<!doctype html><html><head><script type=\"module\" src=\"{AssetPath}\"></script></head><body>{ShellMarker}</body></html>");
        File.WriteAllText(Path.Combine(root, "assets", Path.GetFileName(AssetPath)), "console.log('app')");
        return root;
    });

    public static string Root => Folder.Value;
}
