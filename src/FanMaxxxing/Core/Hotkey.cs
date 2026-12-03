using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace FanMaxxxing.Core;

/// <summary>Una combinación de teclas global (modificadores de RegisterHotKey + tecla virtual).</summary>
public readonly record struct HotkeyCombo(uint Mods, uint Vk)
{
    public const uint ModAlt = 0x1, ModCtrl = 0x2, ModShift = 0x4, ModWin = 0x8;

    public static readonly HotkeyCombo Default = new(ModCtrl | ModAlt, 'F');

    public int ModifierCount =>
        ((Mods & ModCtrl) != 0 ? 1 : 0) + ((Mods & ModAlt) != 0 ? 1 : 0) +
        ((Mods & ModShift) != 0 ? 1 : 0) + ((Mods & ModWin) != 0 ? 1 : 0);

    public bool IsValid => KeyName(Vk) != null && ModifierCount >= 2;

    public override string ToString()
    {
        var parts = new List<string>();
        if ((Mods & ModCtrl) != 0) parts.Add("Ctrl");
        if ((Mods & ModAlt) != 0) parts.Add("Alt");
        if ((Mods & ModShift) != 0) parts.Add("Shift");
        if ((Mods & ModWin) != 0) parts.Add("Win");
        parts.Add(KeyName(Vk) ?? "?");
        return string.Join("+", parts);
    }

    /// <summary>Teclas admitidas: letras, números, F1-F24 y unas pocas de navegación.</summary>
    public static string? KeyName(uint vk) => vk switch
    {
        >= 'A' and <= 'Z' => ((char)vk).ToString(),
        >= '0' and <= '9' => ((char)vk).ToString(),
        >= 0x70 and <= 0x87 => "F" + (vk - 0x70 + 1),
        >= 0x60 and <= 0x69 => "Num" + (vk - 0x60),
        0x13 => "Pause",
        0x20 => "Space",
        0x21 => "PageUp",
        0x22 => "PageDown",
        0x23 => "End",
        0x24 => "Home",
        0x2D => "Insert",
        0x2E => "Delete",
        _ => null,
    };

    private static uint? KeyFromName(string name)
    {
        for (uint vk = 1; vk < 0xFF; vk++)
            if (string.Equals(KeyName(vk), name, StringComparison.OrdinalIgnoreCase)) return vk;
        return null;
    }

    public static bool TryParse(string? text, out HotkeyCombo combo)
    {
        combo = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        uint mods = 0;
        uint? vk = null;
        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl": case "control": mods |= ModCtrl; break;
                case "alt": mods |= ModAlt; break;
                case "shift": mods |= ModShift; break;
                case "win": case "windows": mods |= ModWin; break;
                default:
                    if (vk != null) return false;
                    vk = KeyFromName(raw);
                    if (vk == null) return false;
                    break;
            }
        }
        if (vk == null) return false;
        combo = new HotkeyCombo(mods, vk.Value);
        return combo.IsValid;
    }

    public static HotkeyCombo ParseOrDefault(string? text) => TryParse(text, out var c) ? c : Default;
}

public enum HotkeyStatus
{
    /// <summary>El usuario lo ha desactivado.</summary>
    Disabled,
    /// <summary>El vigía está en marcha y la combinación es suya.</summary>
    Active,
    /// <summary>Otra aplicación ya usa esa combinación.</summary>
    Busy,
    /// <summary>Debería estar en marcha, pero no lo está.</summary>
    NotRunning,
}

/// <summary>
/// Atajo global para enfriar con la app cerrada. Lo escucha un proceso mínimo («vigía»,
/// <c>FanMaxxxing.exe --hotkey-agent</c>, ver <see cref="HotkeyAgent"/>) que arranca con Windows
/// desde HKCU\…\Run. Esta clase lo registra, lo arranca, lo para y sabe en qué estado está.
/// </summary>
public static class HotkeyService
{
    public const string AgentArg = "--hotkey-agent";
    public const string AgentWindowClass = "FanMaxxxing.HotkeyAgent";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "FanMaxxxing";

    public static string StatusFile => Path.Combine(AppPaths.DataDir, "atajo.txt");

    private static string AgentCommandLine => $"\"{AppPaths.ExePath}\" {AgentArg}";

    // ---------- Estado ----------

    public static bool IsAgentRunning() => FindWindow(AgentWindowClass, null) != IntPtr.Zero;

    public static HotkeyStatus GetStatus(AppSettings s)
    {
        if (!s.HotkeyEnabled) return HotkeyStatus.Disabled;
        var combo = HotkeyCombo.ParseOrDefault(s.Hotkey);
        if (IsAgentRunning())
            return ReadStatus() is ("ok", var c) && c == combo ? HotkeyStatus.Active : HotkeyStatus.NotRunning;
        return ReadStatus() is ("busy", var b) && b == combo ? HotkeyStatus.Busy : HotkeyStatus.NotRunning;
    }

    /// <summary>Lo escribe el vigía al arrancar: «ok Ctrl+Alt+F» o «busy Ctrl+Alt+F».</summary>
    internal static void WriteStatus(bool ok, HotkeyCombo combo)
    {
        try { AppPaths.WriteAllTextAtomic(StatusFile, (ok ? "ok " : "busy ") + combo); }
        catch (Exception ex) { Log.Warn("No se pudo guardar el estado del atajo: " + ex.Message); }
    }

    private static (string State, HotkeyCombo Combo)? ReadStatus()
    {
        try
        {
            if (!File.Exists(StatusFile)) return null;
            var parts = File.ReadAllText(StatusFile).Trim().Split(' ', 2);
            if (parts.Length == 2 && HotkeyCombo.TryParse(parts[1], out var c)) return (parts[0], c);
        }
        catch { /* ignorar */ }
        return null;
    }

    // ---------- Aplicar ajustes ----------

    /// <summary>
    /// Deja todo como dicen los ajustes: arranque con Windows y vigía en marcha con la combinación correcta
    /// (o todo quitado si está desactivado). <paramref name="restart"/> fuerza relanzar el vigía.
    /// Tarda hasta ~3 s: llamar fuera del hilo de UI.
    /// </summary>
    public static HotkeyStatus Apply(AppSettings s, bool restart)
    {
        try
        {
            if (!s.HotkeyEnabled)
            {
                SetRunAtLogon(false);
                StopAgent();
                return HotkeyStatus.Disabled;
            }

            SetRunAtLogon(true);
            var combo = HotkeyCombo.ParseOrDefault(s.Hotkey);
            bool running = IsAgentRunning();
            if (running && !restart && ReadStatus() is ("ok", var c) && c == combo) return HotkeyStatus.Active;
            if (running) StopAgent();

            // Sin estado viejo: si no, un «busy» de la vez anterior se tomaría por la respuesta del vigía nuevo
            try { File.Delete(StatusFile); } catch { /* ignorar */ }
            StartAgent();
            // Esperar a que el vigía diga si ha podido quedarse con la combinación
            var deadline = DateTime.UtcNow.AddSeconds(4);
            while (DateTime.UtcNow < deadline)
            {
                Thread.Sleep(150);
                var st = GetStatus(s);
                if (st != HotkeyStatus.NotRunning) return st;
            }
            return GetStatus(s);
        }
        catch (Exception ex)
        {
            Log.Error("No se pudo aplicar el atajo de teclado", ex);
            return HotkeyStatus.NotRunning;
        }
    }

    public static void SetRunAtLogon(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (enabled)
            {
                if (key.GetValue(RunValueName) as string != AgentCommandLine)
                {
                    key.SetValue(RunValueName, AgentCommandLine, RegistryValueKind.String);
                    Log.Info("Atajo: arranque con Windows activado");
                }
            }
            else if (key.GetValue(RunValueName) != null)
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
                Log.Info("Atajo: arranque con Windows quitado");
            }
        }
        catch (Exception ex)
        {
            Log.Warn("No se pudo cambiar el arranque con Windows del atajo: " + ex.Message);
        }
    }

    /// <summary>Cierra el vigía si está en marcha y espera (poco) a que desaparezca.</summary>
    public static void StopAgent()
    {
        var hwnd = FindWindow(AgentWindowClass, null);
        if (hwnd == IntPtr.Zero) return;
        PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline && FindWindow(AgentWindowClass, null) != IntPtr.Zero) Thread.Sleep(50);
        Log.Info("Atajo: vigía detenido");
    }

    /// <summary>
    /// Arranca el vigía. Si somos administrador, lo lanzamos con los permisos normales del usuario
    /// (con el token de Explorer): un proceso residente no necesita ser admin.
    /// </summary>
    public static void StartAgent()
    {
        if (Elevation.IsAdmin && TryStartUnelevated(AppPaths.ExePath, AgentArg)) return;
        var psi = new ProcessStartInfo(AppPaths.ExePath) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
        psi.ArgumentList.Add(AgentArg);
        Process.Start(psi)?.Dispose();
        Log.Info("Atajo: vigía lanzado");
    }

    /// <summary>Lo usa el desinstalador (como el usuario): quitar el arranque con Windows y cerrar el vigía.</summary>
    public static void UninstallCleanup()
    {
        SetRunAtLogon(false);
        StopAgent();
        try { File.Delete(StatusFile); } catch { /* ignorar */ }
    }

    // ---------- Comprobaciones para elegir combinación ----------

    /// <summary>
    /// Combinación de serie para este PC: Ctrl+Alt+F, salvo que con este teclado escriba algo con AltGr
    /// o ya la use otra app; entonces la primera alternativa que sirva.
    /// </summary>
    public static HotkeyCombo SuggestDefault()
    {
        var candidates = new[]
        {
            HotkeyCombo.Default,
            new HotkeyCombo(HotkeyCombo.ModCtrl | HotkeyCombo.ModAlt | HotkeyCombo.ModShift, 'F'),
            new HotkeyCombo(HotkeyCombo.ModCtrl | HotkeyCombo.ModAlt, 0x78 /* F9 */),
        };
        foreach (var c in candidates)
            if (AltGrCharacter(c) == null && (IsAgentRunning() || IsAvailable(c))) return c;
        return HotkeyCombo.Default;
    }

    /// <summary>¿Está libre la combinación? (prueba a registrarla un instante; parar antes el vigía si es la suya).</summary>
    public static bool IsAvailable(HotkeyCombo combo)
    {
        const int probeId = 0x7F12;
        if (!RegisterHotKey(IntPtr.Zero, probeId, combo.Mods | MOD_NOREPEAT, combo.Vk)) return false;
        UnregisterHotKey(IntPtr.Zero, probeId);
        return true;
    }

    /// <summary>
    /// Ctrl+Alt equivale a AltGr en muchos teclados: si la combinación escribe un carácter
    /// (p. ej. Ctrl+Alt+E = € en español), registrarla impediría escribirlo. Devuelve ese carácter.
    /// </summary>
    public static string? AltGrCharacter(HotkeyCombo combo)
    {
        const uint need = HotkeyCombo.ModCtrl | HotkeyCombo.ModAlt;
        if ((combo.Mods & need) != need || (combo.Mods & HotkeyCombo.ModWin) != 0) return null;
        try
        {
            var state = new byte[256];
            state[0x11] = state[0x12] = 0x80; // VK_CONTROL, VK_MENU
            state[0xA2] = state[0xA5] = 0x80; // VK_LCONTROL, VK_RMENU (AltGr)
            if ((combo.Mods & HotkeyCombo.ModShift) != 0) state[0x10] = 0x80;
            var layout = GetKeyboardLayout(0);
            var sb = new StringBuilder(8);
            uint scan = MapVirtualKeyEx(combo.Vk, 0, layout);
            // flag 0x4: no cambiar el estado de teclas muertas del teclado
            int n = ToUnicodeEx(combo.Vk, scan, state, sb, sb.Capacity, 0x4, layout);
            if (n > 0)
            {
                var s = sb.ToString(0, n);
                if (s.Any(ch => !char.IsControl(ch))) return s;
            }
        }
        catch (Exception ex) { Log.Warn("No se pudo comprobar AltGr: " + ex.Message); }
        return null;
    }

    // ---------- Lanzar sin elevación desde un proceso elevado ----------

    private static bool TryStartUnelevated(string exe, string args)
    {
        IntPtr shellProc = IntPtr.Zero, shellToken = IntPtr.Zero, token = IntPtr.Zero;
        try
        {
            var shell = GetShellWindow();
            if (shell == IntPtr.Zero) return false;
            GetWindowThreadProcessId(shell, out uint pid);
            shellProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (shellProc == IntPtr.Zero) return false;
            if (!OpenProcessToken(shellProc, TOKEN_DUPLICATE, out shellToken)) return false;
            const uint access = TOKEN_QUERY | TOKEN_ASSIGN_PRIMARY | TOKEN_DUPLICATE | TOKEN_ADJUST_DEFAULT | TOKEN_ADJUST_SESSIONID;
            if (!DuplicateTokenEx(shellToken, access, IntPtr.Zero, 2 /*SecurityImpersonation*/, 1 /*TokenPrimary*/, out token)) return false;

            var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>() };
            var cmd = new StringBuilder($"\"{exe}\" {args}");
            if (!CreateProcessWithTokenW(token, 0, null, cmd, 0, IntPtr.Zero, AppContext.BaseDirectory, ref si, out var pi))
            {
                Log.Warn("Atajo: no se pudo lanzar sin elevación: " + new Win32Exception(Marshal.GetLastWin32Error()).Message);
                return false;
            }
            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
            Log.Info("Atajo: vigía lanzado (sin elevación)");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("Atajo: no se pudo lanzar sin elevación: " + ex.Message);
            return false;
        }
        finally
        {
            if (token != IntPtr.Zero) CloseHandle(token);
            if (shellToken != IntPtr.Zero) CloseHandle(shellToken);
            if (shellProc != IntPtr.Zero) CloseHandle(shellProc);
        }
    }

    // ---------- Win32 ----------

    internal const uint MOD_NOREPEAT = 0x4000;
    internal const int WM_CLOSE = 0x0010;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const uint TOKEN_ASSIGN_PRIMARY = 0x0001, TOKEN_DUPLICATE = 0x0002, TOKEN_QUERY = 0x0008,
        TOKEN_ADJUST_DEFAULT = 0x0080, TOKEN_ADJUST_SESSIONID = 0x0100;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern IntPtr FindWindow(string lpClassName, string? lpWindowName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    private static extern IntPtr GetKeyboardLayout(uint idThread);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKeyEx(uint uCode, uint uMapType, IntPtr dwhkl);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ToUnicodeEx(uint wVirtKey, uint wScanCode, byte[] lpKeyState, StringBuilder pwszBuff, int cchBuff, uint wFlags, IntPtr dwhkl);

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DuplicateTokenEx(IntPtr token, uint access, IntPtr attributes, int impersonationLevel, int tokenType, out IntPtr newToken);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessWithTokenW(IntPtr token, uint logonFlags, string? applicationName, StringBuilder commandLine,
        uint creationFlags, IntPtr environment, string? currentDirectory, ref STARTUPINFO startupInfo, out PROCESS_INFORMATION processInfo);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
