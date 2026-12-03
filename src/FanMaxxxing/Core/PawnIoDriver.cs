using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32;

namespace FanMaxxxing.Core;

/// <summary>
/// Driver PawnIO: lo que permite a LibreHardwareMonitor leer la temperatura de la CPU y mover los
/// ventiladores de la placa. FanMaxxxing lleva dentro el instalador oficial (firmado por su autor)
/// y lo instala en silencio: desde el MSI o con un clic desde la app.
/// Al desinstalar FanMaxxxing no se quita: lo comparten otros programas (LibreHardwareMonitor, etc.).
/// </summary>
public static class PawnIoDriver
{
    /// <summary>Versión del instalador que va dentro de FanMaxxxing (third_party/PawnIO).</summary>
    public static readonly Version BundledVersion = new(2, 2, 0);

    /// <summary>SHA-256 del PawnIO_setup.exe incrustado: se comprueba antes de ejecutarlo.</summary>
    private const string BundledSha256 = "1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032";

    private const string ResourceName = "FanMaxxxing.PawnIO_setup.exe";
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO";
    private const int ErrorSuccessRebootRequired = 3010;

    public enum InstallResult { Installed, InstalledRebootNeeded, NeedsAdmin, Failed }

    public static bool IsInstalled
    {
        get
        {
            try { return LibreHardwareMonitor.PawnIo.PawnIo.IsInstalled; }
            catch { return InstalledVersion != null; }
        }
    }

    /// <summary>Versión instalada según «Programas y características», o null si no está.</summary>
    public static Version? InstalledVersion
    {
        get
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(UninstallKey);
                return Version.TryParse(key?.GetValue("DisplayVersion") as string, out var v) ? v : null;
            }
            catch { return null; }
        }
    }

    /// <summary>Falta, o la instalada es más antigua que la que llevamos (los módulos de LHM piden la 2.2).</summary>
    public static bool NeedsInstall
    {
        get
        {
            if (!IsInstalled) return true;
            var v = InstalledVersion;
            return v != null && new Version(v.Major, v.Minor, Math.Max(v.Build, 0)) < BundledVersion;
        }
    }

    /// <summary>
    /// Instala (o actualiza) PawnIO en silencio. Necesita ser administrador. Tarda unos segundos:
    /// llamar fuera del hilo de UI.
    /// </summary>
    public static InstallResult Install(out string? error)
    {
        error = null;
        if (!Elevation.IsAdmin)
        {
            error = Loc.T("set.needadmin");
            return InstallResult.NeedsAdmin;
        }

        string? dir = null;
        try
        {
            // Carpeta que solo pueden tocar administradores y SYSTEM: nadie sin permisos puede
            // cambiar el instalador entre que lo escribimos y lo ejecutamos como admin.
            dir = Path.Combine(Path.GetTempPath(), "FanMaxxxing-PawnIO-" + Guid.NewGuid().ToString("N"));
            CreateAdminOnlyDirectory(dir);
            var setup = Path.Combine(dir, "PawnIO_setup.exe");

            using (var res = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
                             ?? throw new InvalidOperationException("PawnIO_setup.exe no está incluido en esta compilación"))
            using (var fs = new FileStream(setup, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                res.CopyTo(fs);
            }

            using (var fs = new FileStream(setup, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var hash = Convert.ToHexString(SHA256.HashData(fs));
                if (!hash.Equals(BundledSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("El instalador de PawnIO no coincide con el esperado");
            }

            var psi = new ProcessStartInfo(setup)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = dir,
            };
            psi.ArgumentList.Add("-install");
            psi.ArgumentList.Add("-silent");
            Log.Info($"PawnIO: instalando {BundledVersion} (había: {InstalledVersion?.ToString() ?? "nada"})");
            using var p = Process.Start(psi) ?? throw new InvalidOperationException("No se pudo lanzar el instalador de PawnIO");
            if (!p.WaitForExit(180_000))
            {
                try { p.Kill(); } catch { /* ignorar */ }
                throw new TimeoutException("El instalador de PawnIO no respondió");
            }

            Log.Info($"PawnIO: el instalador terminó con código {p.ExitCode}");
            if (p.ExitCode == ErrorSuccessRebootRequired) return InstallResult.InstalledRebootNeeded;
            if (p.ExitCode != 0)
            {
                error = $"PawnIO_setup.exe → {p.ExitCode} ({new System.ComponentModel.Win32Exception(p.ExitCode).Message})";
                return InstallResult.Failed;
            }
            return IsInstalled ? InstallResult.Installed : InstallResult.InstalledRebootNeeded;
        }
        catch (Exception ex)
        {
            Log.Error("No se pudo instalar PawnIO", ex);
            error = ex.Message;
            return InstallResult.Failed;
        }
        finally
        {
            try { if (dir != null && Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { /* ignorar */ }
        }
    }

    private static void CreateAdminOnlyDirectory(string dir)
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        foreach (var sid in new[] { WellKnownSidType.BuiltinAdministratorsSid, WellKnownSidType.LocalSystemSid })
        {
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid, null),
                FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        }
        new DirectoryInfo(dir).Create(security);
    }
}
