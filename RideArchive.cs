using System.IO;
using System.Text;

namespace SuitoRide;

internal sealed class RideArchive
{
    readonly string settingsPath;

    public RideArchive(string? directory = null)
    {
        directory ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SuitoRide");
        // Keep the existing settings filename so upgrades retain the selected folder.
        settingsPath = Path.Combine(directory, "dropbox-ride-folder.txt");
    }

    public string? LoadFolder()
    {
        if (!File.Exists(settingsPath)) return null;
        string folder = File.ReadAllText(settingsPath).Trim();
        return folder.Length == 0 ? null : folder;
    }

    public void SaveFolder(string? folder)
    {
        if (folder == null)
        {
            File.Delete(settingsPath);
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);
        WriteAtomic(settingsPath, Encoding.UTF8.GetBytes(Path.GetFullPath(folder)), overwrite: true);
    }

    public string? Export(RideRecord ride)
    {
        string? folder = LoadFolder();
        if (folder == null) return null;
        string filename = FormattableString.Invariant($"SuitoRide-{ride.StartedAt:yyyy-MM-dd-HHmm}-{ride.Id:N}.fit");
        string target = Path.Combine(folder, filename);
        if (!File.Exists(target))
        {
            try { WriteAtomic(target, FitExporter.Create(ride), overwrite: false); }
            catch (IOException) when (File.Exists(target)) { }
        }
        return target;
    }

    internal static void SaveSnapshot(string fitPath, byte[] png, bool overwrite = false)
    {
        string target = Path.ChangeExtension(fitPath, ".png");
        if (!overwrite && File.Exists(target)) return;
        try { WriteAtomic(target, png, overwrite); }
        catch (IOException) when (!overwrite && File.Exists(target)) { }
    }

    static void WriteAtomic(string target, byte[] bytes, bool overwrite)
    {
        string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, target, overwrite);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
