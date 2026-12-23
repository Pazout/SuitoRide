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
        WriteAttachment(Path.ChangeExtension(fitPath, ".png"), png, overwrite);
    }

    static void WriteAttachment(string target, byte[] bytes, bool overwrite)
    {
        if (!overwrite && File.Exists(target)) return;
        try { WriteAtomic(target, bytes, overwrite); }
        catch (IOException) when (!overwrite && File.Exists(target)) { }
    }

    internal static void SaveMapillaryPhotos(string fitPath, string folder, bool overwrite = false)
    {
        string prefix = Path.Combine(Path.GetDirectoryName(fitPath)!,
            Path.GetFileNameWithoutExtension(fitPath) + "-mapillary");
        string creditsPath = Path.Combine(folder, "CC-BY-SA.txt");
        string? credits = File.Exists(creditsPath) ? File.ReadAllText(creditsPath) : null;
        bool hasPhotos = false;
        foreach (var (localName, phase) in new[] { ("01-start", "start"), ("02-finish", "finish") })
        {
            string source = Path.Combine(folder, localName + ".png");
            if (!File.Exists(source)) source = Path.ChangeExtension(source, ".jpg");
            if (!File.Exists(source)) continue;

            string target = prefix + "-" + phase + Path.GetExtension(source);
            WriteAttachment(target, File.ReadAllBytes(source), overwrite);
            hasPhotos = true;
            credits = credits?.Replace(Path.GetFileName(source) + " | ", Path.GetFileName(target) + " | ", StringComparison.Ordinal);
        }
        if (hasPhotos && credits != null)
            WriteAttachment(prefix + "-CC-BY-SA.txt", Encoding.UTF8.GetBytes(credits), overwrite);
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
