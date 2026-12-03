using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FanMaxxxing.Core;

/// <summary>
/// El «vigía»: <c>FanMaxxxing.exe --hotkey-agent</c>. Proceso mínimo, sin WPF, que arranca con Windows
/// y solo espera la combinación de teclas. Al pulsarla abre FanMaxxxing empezando a enfriar
/// (o se lo dice a la ventana si ya está abierta).
///
/// Tiene una ventana oculta (de clase <see cref="HotkeyService.AgentWindowClass"/>) para que la app
/// lo encuentre y lo cierre con WM_CLOSE, y para que el instalador o Windows lo cierren al acabar la sesión.
/// </summary>
public static class HotkeyAgent
{
    private const string MutexName = @"Local\FanMaxxxing.Hotkey.v1";
    private const int HotkeyId = 1;
    private static readonly TimeSpan Debounce = TimeSpan.FromSeconds(2.5);

    private static WndProcDelegate? _wndProc; // referencia viva: si el GC se la lleva, la ventana revienta
    private static DateTime _lastPress = DateTime.MinValue;

    public static int Run()
    {
        using var mutex = new Mutex(false, MutexName);
        try
        {
            // Si la app acaba de cerrar el vigía anterior, le damos un momento para soltar el mutex
            if (!mutex.WaitOne(TimeSpan.FromSeconds(4))) return 0;
        }
        catch (AbandonedMutexException) { /* el anterior murió sin soltarlo: ahora es nuestro */ }

        try
        {
            var settings = SettingsStore.Load();
            if (!settings.HotkeyEnabled) return 0;
            var combo = HotkeyCombo.ParseOrDefault(settings.Hotkey);

            var hInstance = GetModuleHandle(null);
            _wndProc = WndProc;
            var wc = new WNDCLASSEX
            {
                cbSize = Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                hInstance = hInstance,
                lpszClassName = HotkeyService.AgentWindowClass,
            };
            if (RegisterClassEx(ref wc) == 0)
            {
                Log.Warn("Vigía: no se pudo registrar la clase de ventana");
                return 1;
            }
            // Ventana de nivel superior pero invisible (no es "message-only" para que le lleguen WM_QUERYENDSESSION/WM_ENDSESSION)
            var hwnd = CreateWindowEx(WS_EX_TOOLWINDOW, HotkeyService.AgentWindowClass, "FanMaxxxing", WS_POPUP,
                0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);
            if (hwnd == IntPtr.Zero)
            {
                Log.Warn("Vigía: no se pudo crear la ventana");
                return 1;
            }

            if (!HotkeyService.RegisterHotKey(hwnd, HotkeyId, combo.Mods | HotkeyService.MOD_NOREPEAT, combo.Vk))
            {
                Log.Warn($"Vigía: {combo} ya lo usa otra aplicación");
                HotkeyService.WriteStatus(false, combo);
                DestroyWindow(hwnd);
                return 2;
            }
            HotkeyService.WriteStatus(true, combo);
            Log.Info($"Vigía en marcha: {combo}");
            TrimMemory();

            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }

            HotkeyService.UnregisterHotKey(hwnd, HotkeyId);
            Log.Info("Vigía cerrado");
            return 0;
        }
        catch (Exception ex)
        {
            Log.Error("Vigía: error", ex);
            return 1;
        }
        finally
        {
            try { mutex.ReleaseMutex(); } catch { /* ignorar */ }
        }
    }

    private static IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_HOTKEY when wParam == (IntPtr)HotkeyId:
                OnHotkey();
                return IntPtr.Zero;
            case WM_QUERYENDSESSION:
                return (IntPtr)1;
            case WM_ENDSESSION:
                if (wParam != IntPtr.Zero) DestroyWindow(hwnd);
                return IntPtr.Zero;
            case HotkeyService.WM_CLOSE:
                DestroyWindow(hwnd);
                return IntPtr.Zero;
            case WM_DESTROY:
                PostQuitMessage(0);
                return IntPtr.Zero;
        }
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private static void OnHotkey()
    {
        var now = DateTime.UtcNow;
        if (now - _lastPress < Debounce) return; // dos pulsaciones seguidas = una
        _lastPress = now;

        // Quien recibe el atajo puede pasar el primer plano: se lo cedemos a la app (o al UAC) para que salga delante
        AllowSetForegroundWindow(ASFW_ANY);

        var args = new[] { "--start", "--hotkey" };
        Task.Run(() =>
        {
            try
            {
                if (SingleInstance.AnotherInstanceExists() && SingleInstance.SendToExisting(args))
                {
                    Log.Info("Vigía: atajo → ventana abierta");
                    return;
                }
                var psi = new ProcessStartInfo(AppPaths.ExePath) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
                foreach (var a in args) psi.ArgumentList.Add(a);
                Process.Start(psi)?.Dispose();
                Log.Info("Vigía: atajo → abriendo FanMaxxxing");
            }
            catch (Exception ex)
            {
                Log.Error("Vigía: no se pudo abrir FanMaxxxing", ex);
            }
            finally
            {
                TrimMemory();
            }
        });
    }

    /// <summary>
    /// El vigía pasa casi todo el tiempo dormido: le devolvemos a Windows la RAM del arranque
    /// (sobre todo, lo que se descomprime del .exe de un solo fichero). Si hace falta, se vuelve a cargar sola.
    /// </summary>
    private static void TrimMemory()
    {
        try
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1);
        }
        catch { /* ignorar */ }
    }

    // ---------- Win32 ----------

    private const uint WM_DESTROY = 0x0002, WM_QUERYENDSESSION = 0x0011, WM_ENDSESSION = 0x0016, WM_HOTKEY = 0x0312;
    private const uint WS_POPUP = 0x80000000;
    private const uint WS_EX_TOOLWINDOW = 0x00000080;
    private const uint ASFW_ANY = 0xFFFFFFFF;

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public int cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam, lParam;
        public uint time;
        public int ptX, ptY;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, nint min, nint max);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WNDCLASSEX wc);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(uint exStyle, string className, string windowName, uint style,
        int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TranslateMessage(ref MSG msg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG msg);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int exitCode);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint processId);
}
