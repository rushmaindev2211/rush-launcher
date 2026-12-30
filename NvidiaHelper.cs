using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Rush;

// The game loads this NVIDIA file only to describe graphics card crashes to Epic, and works
// without it. In shared builds it's often swapped for another server's program, which crashes
// next to Rush a few minutes after the start. It's renamed while the build is in the library.
public static class NvidiaHelper
{
    private const string Off = ".rush-off";

    private static readonly string[] Places =
    [
        @"Engine\Binaries\ThirdParty\NVIDIA\NVaftermath\Win64\GFSDK_Aftermath_Lib.x64.dll",
        @"FortniteGame\Binaries\Win64\GFSDK_Aftermath_Lib.x64.dll"
    ];

    // Says whether one of them wasn't the real file.
    public static bool TurnOff(string build)
    {
        var swapped = false;
        foreach (var file in Places.Select(place => Path.Combine(build, place)).Where(File.Exists))
        {
            var real = IsSigned(file);
            try
            {
                File.Move(file, file + Off, true);
                swapped |= !real;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (!real) throw new LauncherException($"This build has a changed file that crashes the game, and Windows doesn't let Rush turn it off. Delete it yourself, then press Play again: {file}");
            }
        }
        return swapped;
    }

    // The build leaves the library: everything as it was.
    public static void Restore(string build)
    {
        foreach (var file in Places.Select(place => Path.Combine(build, place)))
        {
            try
            {
                if (File.Exists(file + Off) && !File.Exists(file)) File.Move(file + Off, file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // It stays off. The game works without it.
            }
        }
    }

    // NVIDIA's and Epic's own files carry their maker's signature.
    private static bool IsSigned(string file)
    {
        try
        {
#pragma warning disable SYSLIB0057 // the replacement can't read a program's signature
            using var maker = X509Certificate.CreateFromSignedFile(file);
#pragma warning restore SYSLIB0057
            return maker.Subject.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || maker.Subject.Contains("Epic Games", StringComparison.OrdinalIgnoreCase);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }
}
