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
///
/// Ojo: <c>LibreHardwareMonitor.PawnIo.PawnIo.IsInstalled</c> lee el registro una sola vez por proceso
/// (constructor estático), así que tras instalar seguiría diciendo «no instalado». Aquí se lee siempre en fresco.
/// </summary>
public static class PawnIoDriver
{
    /// <summary>Versión del instalador que va dentro de FanMaxxxing (third_party/PawnIO).</summary>
    public static readonly Version BundledVersion = new(2, 2, 0);

    /// <summary>
    /// Desde esta versión el instalador nuevo actualiza encima. Las 2.0.x (las que instalaba FanControl)
    /// se instalaban de otra forma: hay que desinstalarlas antes o el instalador responde «ya existe».
    /// </summary>
    private static readonly Version InPlaceUpgradeMinimum = new(2, 1, 0);

    /// <summary>SHA-256 del PawnIO_setup.exe incrustado: se comprueba antes de ejecutarlo.</summary>
    private const string BundledSha256 = "1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032";

    private const string ResourceName = "FanMaxxxing.PawnIO_setup.exe";
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO";

    private const int ErrorAlreadyExists = 183;
    private const int ErrorServiceMarkedForDelete = 1072;
    private const int ErrorSuccessRebootRequired = 3010;

    /// <summary>Programas que suelen tener abierto el driver: con ellos abiertos no se puede reinstalar.</summary>
    private static readonly (string Process, string Name)[] DriverUsers =
    {
        ("FanControl", "FanControl"),
        ("LibreHardwareMonitor", "LibreHardwareMonitor"),
        ("OpenRGB", "OpenRGB"),
        ("LiteMonitor", "LiteMonitor"),
    };

    public enum InstallResult
    {
        /// <summary>Instalado o actualizado, listo para usar.</summary>
        Installed,
        /// <summary>Ya estaba instalada esta versión (o una más nueva): nada que hacer.</summary>
        AlreadyUpToDate,
        /// <summary>Instalado, pero Windows pide reiniciar para que funcione.</summary>
        InstalledRebootNeeded,
        /// <summary>Windows aún conserva el driver anterior: hay que reiniciar y volver a intentarlo.</summary>
        RebootNeeded,
        /// <summary>Otro programa tiene abierto el driver (el detalle dice cuál).</summary>
        DriverInUse,
        NeedsAdmin,
        Failed,
    }

    private sealed record Installation(bool Installed, Version? Version, string? UninstallCommand);

    private static Installation Read()
    {
        try
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var key = root.OpenSubKey(UninstallKey);
                if (key == null) continue;
                Version.TryParse((key.GetValue("DisplayVersion") as string)?.Trim(), out var v);
                var cmd = key.GetValue("QuietUninstallString") as string ?? key.GetValue("UninstallString") as string;
                return new Installation(true, v, cmd);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("PawnIO: no se pudo leer el registro: " + ex.Message);
        }
        return new Installation(false, null, null);
    }

    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    public static bool IsInstalled => Read().Installed;

    /// <summary>Versión instalada según «Programas y características», o null si no está (o no se sabe).</summary>
    public static Version? InstalledVersion => Read().Version;

    /// <summary>Falta, o la instalada es más antigua que la que llevamos (los módulos de LHM piden la 2.2).</summary>
    public static bool NeedsInstall
    {
        get
        {
            var i = Read();
            return !i.Installed || (i.Version != null && Normalize(i.Version) < BundledVersion);
        }
    }

    /// <summary>Nombre del primer programa abierto que suele usar el driver, o null.</summary>
    public static string? FindAppUsingDriver()
    {
        foreach (var (process, name) in DriverUsers)
        {
            var procs = Process.GetProcessesByName(process);
            bool running = procs.Length > 0;
            foreach (var p in procs) p.Dispose();
            if (running) return name;
        }
        return null;
    }

    /// <summary>
    /// Instala, actualiza o (con <paramref name="force"/>) reinstala PawnIO en silencio.
    /// Necesita ser administrador, y que nadie tenga abierto el driver: quien llame debe haber cerrado
    /// antes sus propios sensores. Tarda unos segundos: llamar fuera del hilo de UI.
    /// </summary>
    public static InstallResult Install(bool force, out string? detail)
    {
        detail = null;
        if (!Elevation.IsAdmin)
        {
            detail = Loc.T("set.needadmin");
            return InstallResult.NeedsAdmin;
        }
        if (!force && !NeedsInstall) return InstallResult.AlreadyUpToDate;
        if (FindAppUsingDriver() is string app)
        {
            detail = app;
            Log.Warn($"PawnIO: no se instala porque {app} está abierto");
            return InstallResult.DriverInUse;
        }

        string? dir = null;
        try
        {
            dir = Path.Combine(Path.GetTempPath(), "FanMaxxxing-PawnIO-" + Guid.NewGuid().ToString("N"));
            var setup = ExtractVerifiedSetup(dir);

            var before = Read();
            Log.Info($"PawnIO: {(force ? "reinstalando" : "instalando")} {BundledVersion} (había: {(before.Installed ? before.Version?.ToString() ?? "versión desconocida" : "nada")})");

            // Las 2.0.x no se pueden actualizar encima; en una reinstalación también se quita lo que haya.
            bool removed = false;
            if (before.Installed && (force || (before.Version != null && before.Version < InPlaceUpgradeMinimum)))
            {
                var r = Uninstall(before, setup, dir, out detail);
                if (r != null) return r.Value;
                removed = true;
            }

            int code = RunSetup(setup, dir, "-install");
            if (code == ErrorAlreadyExists && !removed && Read().Installed && NeedsInstall)
            {
                // Hay una instalación que el instalador nuevo no sabe sustituir: quitarla y volver a intentarlo una vez
                Log.Info("PawnIO: «ya existe» con una versión antigua; se desinstala y se reintenta");
                var r = Uninstall(Read(), setup, dir, out detail);
                if (r != null) return r.Value;
                removed = true;
                code = RunSetup(setup, dir, "-install");
            }

            switch (code)
            {
                case 0:
                    return Verify(out detail);
                case ErrorSuccessRebootRequired:
                    return InstallResult.InstalledRebootNeeded;
                case ErrorServiceMarkedForDelete:
                    return InstallResult.RebootNeeded;
                case ErrorAlreadyExists:
                    // Puede ser que ya estuviera bien instalado (el caso de pulsar «Instalar» dos veces)
                    if (!NeedsInstall) return InstallResult.AlreadyUpToDate;
                    return InstallResult.RebootNeeded; // Windows aún conserva el driver anterior
                default:
                    detail = Describe(code);
                    return InstallResult.Failed;
            }
        }
        catch (Exception ex)
        {
            Log.Error("No se pudo instalar PawnIO", ex);
            detail = ex.Message;
            return InstallResult.Failed;
        }
        finally
        {
            try { if (dir != null && Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { /* ignorar */ }
        }
    }

    /// <summary>Desinstala la versión instalada. Devuelve null si ha ido bien; si no, el resultado con el que parar.</summary>
    private static InstallResult? Uninstall(Installation installed, string bundledSetup, string workDir, out string? detail)
    {
        detail = null;
        int code;
        if (TrySplitCommand(installed.UninstallCommand, out var exe, out var args) && File.Exists(exe))
        {
            // El desinstalador que registró esa versión (p. ej. "C:\Program Files\PawnIO\uninstall.exe" -uninstall -silent)
            if (!args.Contains("-silent", StringComparison.OrdinalIgnoreCase)) args = (args + " -silent").Trim();
            code = Run(exe, args, Path.GetDirectoryName(exe) ?? workDir);
        }
        else
        {
            code = RunSetup(bundledSetup, workDir, "-uninstall");
        }
        Log.Info($"PawnIO: desinstalación de la versión anterior → {code}");

        switch (code)
        {
            case 0:
                Thread.Sleep(1500); // que Windows termine de quitar el servicio antes de instalar
                return null;
            case ErrorSuccessRebootRequired:
            case ErrorServiceMarkedForDelete:
                return InstallResult.RebootNeeded;
            default:
                detail = Describe(code);
                return InstallResult.Failed;
        }
    }

    /// <summary>El instalador dice que bien: comprobar en el registro que de verdad está la versión nueva.</summary>
    private static InstallResult Verify(out string? detail)
    {
        detail = null;
        for (int i = 0; i < 10; i++)
        {
            if (!NeedsInstall) return InstallResult.Installed;
            Thread.Sleep(300);
        }
        if (IsInstalled) return InstallResult.InstalledRebootNeeded;
        detail = "PawnIO_setup.exe → 0, pero el driver no aparece instalado";
        return InstallResult.Failed;
    }

    private static string Describe(int code) =>
        $"PawnIO_setup.exe → {code} ({new System.ComponentModel.Win32Exception(code).Message})";

    private static int RunSetup(string setup, string dir, string action) => Run(setup, action + " -silent", dir);

    private static int Run(string exe, string args, string workDir)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = workDir,
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("No se pudo lanzar " + Path.GetFileName(exe));
        if (!p.WaitForExit(180_000))
        {
            try { p.Kill(); } catch { /* ignorar */ }
            throw new TimeoutException(Path.GetFileName(exe) + " no respondió");
        }
        Log.Info($"PawnIO: {Path.GetFileName(exe)} {args} → {p.ExitCode}");
        return p.ExitCode;
    }

    /// <summary>
    /// Saca el instalador incrustado a una carpeta que solo pueden tocar administradores y SYSTEM (nadie sin
    /// permisos puede cambiarlo entre que lo escribimos y lo ejecutamos como admin) y comprueba su huella.
    /// </summary>
    private static string ExtractVerifiedSetup(string dir)
    {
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
        return setup;
    }

    private static bool TrySplitCommand(string? command, out string exe, out string args)
    {
        exe = args = "";
        command = command?.Trim();
        if (string.IsNullOrEmpty(command)) return false;
        if (command[0] == '"')
        {
            int end = command.IndexOf('"', 1);
            if (end <= 1) return false;
            exe = command[1..end];
            args = command[(end + 1)..].Trim();
        }
        else
        {
            int space = command.IndexOf(' ');
            exe = space < 0 ? command : command[..space];
            args = space < 0 ? "" : command[(space + 1)..].Trim();
        }
        return exe.Length > 0;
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
