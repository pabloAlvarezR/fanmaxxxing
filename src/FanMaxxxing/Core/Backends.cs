using System.Diagnostics;

namespace FanMaxxxing.Core;

/// <summary>Error "esperable" con un mensaje para humanos (se muestra tal cual en la UI).</summary>
public sealed class FriendlyException : Exception
{
    public FriendlyException(string message) : base(message) { }
}

public sealed record BackendStatus(bool Ready, string Title, string Detail);

public interface IFanBackend
{
    BackendKind Kind { get; }
    string Name { get; }
    BackendStatus GetStatus();
    Task BoostAsync(CancellationToken ct);
    /// <summary>Idempotente: se puede llamar aunque el boost no haya llegado a aplicarse.</summary>
    Task RestoreAsync();
    /// <summary>Versión síncrona para emergencias (cierre de sesión, excepción fatal).</summary>
    void RestoreBlocking(TimeSpan timeout);
}

// =====================================================================================
//  Ventiladores reales: LibreHardwareMonitor + driver PawnIO (incluido en FanMaxxxing)
// =====================================================================================
public sealed class HardwareBackend : IFanBackend
{
    private readonly HardwareService _hw;
    private readonly AppSettings _settings;
    private volatile bool _boostAttempted;

    public HardwareBackend(HardwareService hw, AppSettings settings)
    {
        _hw = hw;
        _settings = settings;
    }

    public BackendKind Kind => BackendKind.Hardware;
    public string Name => Loc.T("be.hw.name");

    public BackendStatus GetStatus()
    {
        if (ConflictingApps.FindRunning() is string other)
            return new(false, Loc.F("be.hw.conflict.title", other), Loc.F("be.hw.conflict.text", other));
        if (!Elevation.IsAdmin)
            return new(false, Loc.T("be.hw.admin.title"), Loc.T("be.hw.admin.text"));
        if (!_hw.WaitOpenedAsync().IsCompleted)
            return new(true, Loc.T("be.hw.detecting.title"), Loc.T("be.hw.detecting.text"));
        // El driver solo importa si no aparece ningún ventilador: uno antiguo que funciona no debe bloquear
        int n = _hw.ControlList.Count;
        if (n == 0)
            return PawnIoDriver.NeedsInstall
                ? new(false, Loc.T("be.hw.nodriver.title"), Loc.T("be.hw.nodriver.text"))
                : new(false, Loc.T("be.hw.nofans.title"), Loc.T("be.hw.nofans.text"));
        int active = _hw.ControlList.Count(c => !_settings.ExcludedControlIds.Contains(c.Id));
        if (active == 0)
            return new(false, Loc.T("be.hw.allexcluded.title"), Loc.T("be.hw.allexcluded.text"));
        return new(true, Loc.T("be.hw.ok.title"), Loc.F("be.hw.ok.text", active));
    }

    public async Task BoostAsync(CancellationToken ct)
    {
        var st = GetStatus();
        if (!st.Ready) throw new FriendlyException(st.Detail);
        _hw.SetExcludedControls(_settings.ExcludedControlIds);
        RecoveryMarker.Write(new RecoveryMarker { Backend = BackendKind.Hardware });
        _boostAttempted = true;
        int n = await _hw.SetBoostAsync(true).WaitAsync(ct).ConfigureAwait(true);
        if (n == 0) throw new FriendlyException(Loc.T("be.hw.none"));
        Log.Info($"Ventiladores al 100 %: {n}");
    }

    public async Task RestoreAsync()
    {
        if (!_boostAttempted) return;
        await _hw.SetBoostAsync(false).ConfigureAwait(true);
        _boostAttempted = false;
        RecoveryMarker.Delete();
    }

    public void RestoreBlocking(TimeSpan timeout)
    {
        if (!_boostAttempted) return;
        if (_hw.SetBoostAsync(false).Wait(timeout))
        {
            _boostAttempted = false;
            RecoveryMarker.Delete();
        }
    }
}

// =====================================================================================
//  Simulación
// =====================================================================================
public sealed class SimulationBackend : IFanBackend
{
    private readonly SimulatedSensors _sim;

    public SimulationBackend(SimulatedSensors sim) => _sim = sim;

    public BackendKind Kind => BackendKind.Simulation;
    public string Name => Loc.T("be.sim.name");

    public BackendStatus GetStatus() => new(true, Loc.T("be.sim.title"), Loc.T("be.sim.text"));

    public async Task BoostAsync(CancellationToken ct)
    {
        await Task.Delay(700, ct).ConfigureAwait(true);
        _sim.Boosting = true;
    }

    public Task RestoreAsync()
    {
        _sim.Boosting = false;
        return Task.CompletedTask;
    }

    public void RestoreBlocking(TimeSpan timeout) => _sim.Boosting = false;
}

public static class BackendFactory
{
    /// <summary>Qué motor se usará realmente con estos ajustes.</summary>
    public static BackendKind Resolve(AppSettings s, bool forceSimulation) =>
        forceSimulation || s.Backend == BackendKind.Simulation ? BackendKind.Simulation : BackendKind.Hardware;
}

/// <summary>
/// Otros programas que también mueven los ventiladores: si están abiertos, cada uno pisaría al otro
/// (el chip de la placa obedece al último que escribe). Solo se miran nombres de proceso.
/// </summary>
public static class ConflictingApps
{
    private static readonly (string Process, string Name)[] Known =
    {
        ("FanControl", "FanControl"),
        ("SpeedFan", "SpeedFan"),
        ("ArgusMonitor", "Argus Monitor"),
    };

    public static string? FindRunning()
    {
        foreach (var (process, name) in Known)
        {
            var procs = Process.GetProcessesByName(process);
            bool running = procs.Length > 0;
            foreach (var p in procs) p.Dispose();
            if (running) return name;
        }
        return null;
    }
}
