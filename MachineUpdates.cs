using System.Diagnostics;
using System.IO;
using System.Text;

namespace SuitoRide;

internal static class MachineUpdates
{
    static string ProgramFiles => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    public static string InstallFolder => Path.Combine(ProgramFiles, "SuitoRide");
    static string Executable => Path.Combine(InstallFolder, "SuitoRide.exe");

    internal static bool IsInstalledExecutable(string? path) =>
        path != null && string.Equals(path, Executable, StringComparison.OrdinalIgnoreCase);

    public static bool IsSharedInstallation => IsInstalledExecutable(Environment.ProcessPath);

    public static Version? InstalledVersion =>
        File.Exists(Executable) && Version.TryParse(FileVersionInfo.GetVersionInfo(Executable).FileVersion, out var version)
            ? new Version(version.Major, version.Minor, Math.Max(0, version.Build)) : null;

    public static void OpenInstalled()
    {
        using var process = Process.Start(new ProcessStartInfo(Executable) { WorkingDirectory = InstallFolder, UseShellExecute = true })
            ?? throw new InvalidOperationException();
    }

    internal static bool IsLegacyPersonalCopy(string? path, string localApplicationData) =>
        string.Equals(path, Path.Combine(localApplicationData, "SuitoRide", "SuitoRide.exe"), StringComparison.OrdinalIgnoreCase);

    public static bool IsLegacyPersonalInstallation => IsLegacyPersonalCopy(
        Environment.ProcessPath, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    public static bool TryOpenInstalledFromLegacyCopy(Version current)
    {
        if (!IsLegacyPersonalInstallation)
            return false;
        try
        {
            if (InstalledVersion is not { } installed || installed < new Version(current.Major, current.Minor, Math.Max(0, current.Build)))
                return false;
            OpenInstalled();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    public static async Task StartAsync(AppUpdates.Update update)
    {
        AppUpdates.EnsureRuntime(update);
        using var script = typeof(MachineUpdates).Assembly.GetManifestResourceStream("SuitoRide.Assets.MachineUpdate.ps1")
            ?? throw new InvalidOperationException();
        using var reader = new StreamReader(script);
        string updateScript = await reader.ReadToEndAsync();

        // The elevated process receives the version and package type. It obtains the ZIP
        // and the expected hash itself and works inside the protected Program Files folder.
        string tag = $"v{update.Version.ToString(3)}";
        int processId = Environment.ProcessId;
        string thin = update.RequiresDesktopRuntime ? "$true" : "$false";
        string arm64 = AppUpdates.IsArm64 ? "$true" : "$false";
        string arguments = Encode($"$tag = '{tag}'; $parentId = {processId}; $thin = {thin}; $arm64 = {arm64};\n" + updateScript);
        string powerShell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        string coordinator = $$"""
            $ErrorActionPreference = 'Stop'
            $parent = [Diagnostics.Process]::GetProcessById({{processId}})
            $null = $parent.Handle
            $powershell = {{Quote(powerShell)}}
            try {
                $worker = Start-Process -FilePath $powershell -WorkingDirectory ([Environment]::SystemDirectory) -ArgumentList @(
                    '-NoProfile', '-NonInteractive', '-EncodedCommand', '{{arguments}}'
                ) -Verb RunAs -WindowStyle Hidden -PassThru
            }
            catch {
                exit 1
            }

            [Console]::WriteLine('ready')
            [Console]::Out.Flush()
            $worker.WaitForExit()
            if (!$parent.HasExited) { exit 1 }

            if ($worker.ExitCode -ne 0) {
                Add-Type -AssemblyName PresentationFramework
                $message = if ($worker.ExitCode -eq 2) {
                    {{Quote(UiText.Get("Zavři Suito Ride i server společné jízdy ve všech účtech a spusť aktualizaci znovu."))}}
                } else {
                    {{Quote(UiText.Get("Společnou instalaci se nepodařilo aktualizovat."))}}
                }
                [System.Windows.MessageBox]::Show($message, 'Suito Ride', 'OK', 'Warning') | Out-Null
            }

            $exe = {{Quote(Executable)}}
            if ([IO.File]::Exists($exe)) {
                Start-Process -FilePath $exe -WorkingDirectory ([IO.Path]::GetDirectoryName($exe)) -WindowStyle Normal
            }
            """;

        await StartCoordinatorAsync(coordinator, UiText.Get("Instalaci pro všechny uživatele se nepodařilo spustit."));
    }

    internal static async Task StartCoordinatorAsync(string coordinator, string failureMessage)
    {
        string powerShell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var start = new ProcessStartInfo(powerShell)
        {
            WorkingDirectory = Environment.SystemDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true
        };
        foreach (string argument in new[] { "-NoProfile", "-NonInteractive", "-Command", "& ([ScriptBlock]::Create([Text.Encoding]::Unicode.GetString([Convert]::FromBase64String([Console]::In.ReadToEnd()))))" })
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start)
            ?? throw new InvalidOperationException(failureMessage);
        await process.StandardInput.WriteAsync(Encode(coordinator));
        process.StandardInput.Close();
        // The helper confirms it can finish the update after this process exits.
        if (await process.StandardOutput.ReadLineAsync() != "ready")
            throw new InvalidOperationException(failureMessage);
    }

    static string Encode(string script) => Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
    internal static string Quote(string text) => "'" + text.Replace("'", "''") + "'";
}
