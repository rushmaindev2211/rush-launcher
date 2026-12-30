using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Rush;

// Fortnite writes down why it crashed. This reads only the reason and where in the code it
// happened, so a player can show it to whoever runs the server. Nothing is sent anywhere.
public static partial class CrashReport
{
    private const int MaxPlaces = 18;

    private static readonly string LocalFiles = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    // The crash window saves its files a moment after the game is gone.
    public static async Task<string?> WaitForAsync(int processId, DateTime started, string version)
    {
        for (var i = 0; i < 20; i++)
        {
            if (Find(processId, started, version, LocalFiles) is { } report) return report;
            await Task.Delay(1000);
        }
        return null;
    }

    public static string? Find(int processId, DateTime started, string version, string localFiles)
    {
        foreach (var program in new[] { "FortniteGame", "CrashReportClient" })
        {
            var folder = new DirectoryInfo(Path.Combine(localFiles, program, "Saved", "Crashes"));
            if (!folder.Exists) continue;

            foreach (var crash in folder.EnumerateDirectories().Where(crash => crash.LastWriteTimeUtc >= started.ToUniversalTime()).OrderByDescending(crash => crash.LastWriteTimeUtc))
            {
                try
                {
                    var file = Path.Combine(crash.FullName, "CrashContext.runtime-xml");
                    if (File.Exists(file) && Read(File.ReadAllText(file), processId, version) is { } report) return report;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or XmlException)
                {
                    // Still being written: the next round reads it.
                }
            }
        }
        return null;
    }

    private static string? Read(string xml, int processId, string version)
    {
        var about = XDocument.Parse(xml).Descendants("RuntimeProperties").FirstOrDefault();
        string Value(string name) => about?.Element(name)?.Value.Trim() ?? "";
        if (Value("ProcessId") != processId.ToString()) return null; // another game's crash

        // "Program 0x00007ff77bfc0000 + 5aa5e27", one after the other
        var places = Place().Matches(Value("PCallStack")).Select(place => $"{place.Groups[1].Value} + {place.Groups[2].Value}").Take(MaxPlaces);
        var error = Value("ErrorMessage");

        var text = new StringBuilder();
        text.AppendLine($"Fortnite {version}, {Value("CrashType")}, after {Value("SecondsSinceStart")} seconds");
        text.AppendLine(error == "" ? "No message" : error.Length > 700 ? error[..700] : error);
        text.AppendLine();
        text.AppendJoin(Environment.NewLine, places);
        return text.ToString().Trim();
    }

    [GeneratedRegex(@"(\S+)\s+0x[0-9a-fA-F]+\s+\+\s+([0-9a-fA-F]+)")]
    private static partial Regex Place();
}
