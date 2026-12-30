using System.IO;
using System.Text.Json;

namespace Rush;

// Have is -1 when the file isn't there.
public sealed record BrokenFile(string Name, long Size, long Have);

// Compares a build with the names and sizes of a complete one (games/<version>.json).
public static class GameFiles
{
    // Null when there is no list for this version.
    public static List<BrokenFile>? Check(string folder, string version)
    {
        using var list = typeof(GameFiles).Assembly.GetManifestResourceStream(version + ".json");
        if (list is null) return null;

        var broken = new List<BrokenFile>();
        foreach (var (name, size) in JsonSerializer.Deserialize<Dictionary<string, long>>(list)!)
        {
            var file = new FileInfo(Path.Combine(folder, name));
            // Size 0 in the list: any size is fine, some copies have other versions of these.
            if (!file.Exists) broken.Add(new(name, size, -1));
            else if (size > 0 && file.Length != size) broken.Add(new(name, size, file.Length));
        }
        return broken;
    }
}
