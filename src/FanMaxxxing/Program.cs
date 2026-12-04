using System.Runtime.CompilerServices;
using FanMaxxxing.Core;

namespace FanMaxxxing;

/// <summary>
/// Punto de entrada propio: permite tareas "sin interfaz" (el vigía del atajo de teclado y las que usa
/// el instalador) sin llegar a crear la aplicación WPF.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        bool Has(string flag) => args.Any(a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));

        // El vigía del atajo: residente y mínimo, por eso no debe cargar WPF (ver RunApp).
        if (Has(HotkeyService.AgentArg)) return HotkeyAgent.Run();

        if (Has("--uninstall-cleanup"))
        {
            // Lo ejecuta el desinstalador (como SYSTEM): quitar las tareas programadas que creó la app.
            try
            {
                WindowsIntegration.RemoveAllTasks();
                return 0;
            }
            catch (Exception ex)
            {
                Log.Error("Limpieza de desinstalación", ex);
                return 1;
            }
        }

        if (Has("--install-driver"))
        {
            // Lo ejecuta el instalador (como SYSTEM): instalar o actualizar el driver PawnIO incluido.
            return PawnIoDriver.Install(force: false, out _) switch
            {
                PawnIoDriver.InstallResult.Installed or PawnIoDriver.InstallResult.AlreadyUpToDate => 0,
                PawnIoDriver.InstallResult.InstalledRebootNeeded or PawnIoDriver.InstallResult.RebootNeeded => 3010,
                _ => 1,
            };
        }

        if (Has("--uninstall-user-cleanup"))
        {
            // Lo ejecuta el desinstalador como el usuario: quitar el vigía del arranque de Windows y cerrarlo.
            try
            {
                HotkeyService.UninstallCleanup();
                return 0;
            }
            catch (Exception ex)
            {
                Log.Error("Limpieza de usuario al desinstalar", ex);
                return 1;
            }
        }

        return RunApp();
    }

    /// <summary>En un método aparte para que el JIT no cargue WPF al compilar Main (el vigía no lo necesita).</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunApp()
    {
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
