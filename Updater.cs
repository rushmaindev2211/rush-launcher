using System.Diagnostics;
using System.IO;
using System.IO.Compression;

namespace Rush;

// Replaces the launcher's own files with the ones from the server's website.
// Builds, settings and the sign-in are stored somewhere else, so they stay.
public static class Updater
{
    public const string StartedByUpdate = "--updated";
    private const string Aside = ".old";
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(30);

    private static readonly string Here = AppContext.BaseDirectory;
    private static readonly string Work = Path.Combine(Storage.Folder, "update");

    // What the last update left behind: the old files were still in use then.
    public static void CleanUp()
    {
        try
        {
            foreach (var file in Directory.GetFiles(Here, "*" + Aside, SearchOption.AllDirectories)) File.Delete(file);
            if (Directory.Exists(Work)) Directory.Delete(Work, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Tried again at the next start.
        }
    }

    public static async Task InstallAsync(Stream download, long size, Action<int> progress)
    {
        try
        {
            if (Directory.Exists(Work)) Directory.Delete(Work, true);
            Directory.CreateDirectory(Work);

            var zip = Path.Combine(Work, "launcher.zip");
            await SaveAsync(download, size, zip, progress);
            var files = Path.Combine(Work, "files");
            await Task.Run(() => ZipFile.ExtractToDirectory(zip, files));

            var exe = Path.GetFileName(Environment.ProcessPath)!;
            var source = Path.GetDirectoryName(Directory.GetFiles(files, exe, SearchOption.AllDirectories).FirstOrDefault())
                ?? throw new LauncherException("The new launcher isn't complete. Try again later.");
            Replace(source);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            throw new LauncherException($"The launcher couldn't update itself. Download it from the website instead. ({e.Message})");
        }
    }

    public static void StartNew() =>
        Process.Start(new ProcessStartInfo(Environment.ProcessPath!, StartedByUpdate) { UseShellExecute = false, WorkingDirectory = Here });

    // A connection that freezes would keep the launcher on "Updating" forever, so after
    // 30 seconds without any data the download counts as failed and is tried again later.
    private static async Task SaveAsync(Stream download, long size, string path, Action<int> progress)
    {
        await using (download)
        await using (var output = File.Create(path))
        {
            var buffer = new byte[1 << 17];
            long done = 0;
            var shown = -1;
            while (true)
            {
                int read;
                using (var frozen = new CancellationTokenSource(Silence))
                {
                    try
                    {
                        read = await download.ReadAsync(buffer, frozen.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        throw new IOException("The download stopped halfway.");
                    }
                }
                if (read == 0) break;

                await output.WriteAsync(buffer.AsMemory(0, read));
                done += read;
                var percent = size > 0 ? (int)(done * 100 / size) : 0;
                if (percent != shown) progress(shown = percent);
            }
            if (size > 0 && done != size) throw new IOException("The download isn't complete.");
        }
    }

    private static bool Same(string a, string b)
    {
        try
        {
            if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
            return File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Windows doesn't let a running program be overwritten, but it can be renamed.
    // If anything goes wrong halfway, every file gets its old name back.
    private static void Replace(string source)
    {
        var moved = new List<string>();
        var added = new List<string>();
        try
        {
            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                var name = Path.GetRelativePath(source, file);
                if (name == "launcher.json") continue; // this launcher already knows its server

                var target = Path.Combine(Here, name);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (File.Exists(target) && Same(file, target)) continue; // unchanged, and maybe still open
                if (File.Exists(target))
                {
                    File.Move(target, target + Aside, true);
                    moved.Add(target);
                }
                added.Add(target);
                File.Copy(file, target);
            }
        }
        catch
        {
            foreach (var target in added) File.Delete(target);
            foreach (var target in moved) File.Move(target + Aside, target, true);
            throw;
        }
    }
}
