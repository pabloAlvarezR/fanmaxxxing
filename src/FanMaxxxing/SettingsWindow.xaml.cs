using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FanMaxxxing.Core;
using Microsoft.Win32;

namespace FanMaxxxing;

public partial class SettingsWindow : Window
{
    private readonly App _app;
    private readonly AppSettings _edit;
    private readonly List<(string Id, CheckBox Box)> _fanChecks = new();
    private bool _loading = true;
    private bool _noUacTaskOriginal;
    private bool _tasksKnown;
    private CancellationTokenSource? _testCts;
    private Task? _testTask;
    private HotkeyCombo _hotkey;
    private bool _recording;

    /// <summary>Se paró el vigía para grabar una combinación: hay que volver a arrancarlo al cerrar.</summary>
    public bool HotkeyPaused { get; private set; }

    public AppSettings? Result { get; private set; }

    /// <summary>Se ha encontrado una actualización con «Buscar ahora»: la ventana principal mostrará el aviso.</summary>
    public bool CheckUpdatesNow { get; private set; }

    public SettingsWindow(App app)
    {
        _app = app;
        _edit = app.Settings.Clone();
        InitializeComponent();
        Loaded += OnLoaded;
        Closing += OnClosing;
        PreviewKeyDown += Window_PreviewKeyDown;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        var s = _edit;

        // Idioma: "Automático" + los disponibles
        AddLanguagePill(null, Loc.T("set.language.auto"));
        foreach (var (code, name) in Loc.Languages) AddLanguagePill(code, name);
        UpdatesCheck.IsChecked = s.CheckUpdates;

        _hotkey = HotkeyCombo.ParseOrDefault(s.Hotkey);
        HotkeyCheck.IsChecked = s.HotkeyEnabled;
        HotkeyRecordText.Text = Pretty(_hotkey);
        RefreshHotkeyUi();

        if (s.Backend == BackendKind.Simulation || _app.ForceSimulation) BkSim.IsChecked = true;
        else BkHardware.IsChecked = true;
        if (_app.ForceSimulation) BkHardware.IsEnabled = false;

        DurationSlider.Value = s.DurationMinutes;
        SmartStopCheck.IsChecked = s.SmartStop;
        CpuTargetSlider.Value = s.SmartStopCpuTemp;
        GpuTargetSlider.Value = s.SmartStopGpuTemp;
        MinSecondsSlider.Value = s.SmartStopMinSeconds;
        DisplayOffCheck.IsChecked = s.TurnOffDisplay;
        CountdownSlider.Minimum = AppSettings.MinPowerCountdown;
        CountdownSlider.Maximum = AppSettings.MaxPowerCountdown;
        CountdownSlider.Value = s.PowerCountdownSeconds;
        ForceCloseCheck.IsChecked = s.ForceCloseApps;
        SoundCheck.IsChecked = s.SoundEnabled;
        ReducedCheck.IsChecked = s.ReducedAnimations;

        var st = s.Stats;
        var (rank, next) = Memes.RankFor(st.TotalCooldowns);
        StatsText.Text = Loc.F("set.stats.text", rank, next, st.TotalCooldowns, st.TotalDegreesDropped.ToString("0"),
            st.BestDrop.ToString("0"), st.NightsSaved, TimeSpan.FromSeconds(st.TotalCoolingSeconds).ToString(@"hh\:mm\:ss"));

        VersionText.Text = $"FanMaxxxing v{UpdateChecker.CurrentVersion.ToString(3)} · {(Elevation.IsAdmin ? Loc.T("set.admin.yes") : Loc.T("set.admin.no"))} · {AppPaths.DataDir}";

        UpdateSliderLabels();
        RefreshDriverUi();
        RefreshFanList();
        UpdateBackendPanels();
        _loading = false;

        // Si los sensores aún están detectando, refrescar la lista en cuanto terminen
        if (_app.Sensors is HardwareService detecting && !detecting.WaitOpenedAsync().IsCompleted)
        {
            try { await detecting.WaitOpenedAsync().WaitAsync(TimeSpan.FromSeconds(30)); } catch { /* ignorar */ }
            if (IsLoaded && ReferenceEquals(_app.Sensors, detecting))
            {
                RefreshFanList();
                UpdateBackendPanels();
            }
        }

        // Consultar la tarea programada tarda un poco: en segundo plano.
        NoUacCheck.IsEnabled = false;
        _noUacTaskOriginal = await Task.Run(() => WindowsIntegration.TaskExists(WindowsIntegration.ElevatedTask));
        NoUacCheck.IsChecked = _noUacTaskOriginal;
        _tasksKnown = true;
        NoUacCheck.IsEnabled = Elevation.IsAdmin;
        if (!Elevation.IsAdmin) NoUacCheck.ToolTip = Loc.T("set.needadmin");
    }

    private void AddLanguagePill(string? code, string name)
    {
        LanguagePanel.Children.Add(new RadioButton
        {
            Style = (Style)FindResource("Pill"),
            GroupName = "lang",
            Content = name,
            Tag = code,
            IsChecked = _edit.Language == code,
        });
    }

    private string? SelectedLanguage =>
        LanguagePanel.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true)?.Tag as string;

    // ---------------------------------------------------------------------
    //  Actualizaciones
    // ---------------------------------------------------------------------

    private async void CheckNow_Click(object sender, RoutedEventArgs e)
    {
        CheckNowButton.IsEnabled = false;
        UpdateResult.Text = Loc.T("set.updates.checking");
        var info = await UpdateChecker.CheckAsync();
        CheckNowButton.IsEnabled = true;
        if (info == null)
        {
            UpdateResult.Text = Loc.F("update.none.text", UpdateChecker.CurrentVersion.ToString(3));
            return;
        }
        UpdateResult.Text = Loc.F("set.updates.found", info.Version.ToString(3));
        CheckUpdatesNow = true;
    }

    // ---------------------------------------------------------------------
    //  Atajo de teclado
    // ---------------------------------------------------------------------

    private static string Pretty(HotkeyCombo c) => c.ToString().Replace("+", " + ");

    private void HotkeyCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (HotkeyCheck.IsChecked != true) StopRecording();
        RefreshHotkeyUi();
    }

    /// <summary>Estado: el real si no se ha tocado nada; si no, «se aplicará al guardar».</summary>
    private void RefreshHotkeyUi()
    {
        bool on = HotkeyCheck.IsChecked == true;
        HotkeyPanel.IsEnabled = on;
        HotkeyPanel.Opacity = on ? 1 : 0.5;
        bool changed = on != _app.Settings.HotkeyEnabled || _hotkey.ToString() != _app.Settings.Hotkey;
        string combo = _hotkey.ToString();
        var (brush, text) =
            changed ? ("TextFaint", Loc.T("set.hotkey.pending")) :
            HotkeyService.GetStatus(_app.Settings) switch // en vivo: es rápido (FindWindow + un fichero)
            {
                HotkeyStatus.Active => ("Lime", Loc.F("set.hotkey.active", combo)),
                HotkeyStatus.Busy => ("Yellow", Loc.F("set.hotkey.busy", combo)),
                HotkeyStatus.NotRunning => ("Danger", Loc.T("set.hotkey.notrunning")),
                _ => ("TextFaint", Loc.T("set.hotkey.disabled")),
            };
        HotkeyDot.Fill = (Brush)FindResource(brush);
        HotkeyStatusText.Text = text;
    }

    private async void HotkeyRecord_Click(object sender, RoutedEventArgs e)
    {
        if (_recording)
        {
            StopRecording();
            return;
        }
        _recording = true;
        HotkeyRecordText.Text = "…";
        SetHotkeyHint(Loc.T("set.hotkey.recording"), error: false);
        // El vigía tiene registrada la combinación actual: si sigue vivo, se tragaría la tecla (¡y enfriaría!)
        if (HotkeyService.IsAgentRunning())
        {
            HotkeyRecordButton.IsEnabled = false;
            await _app.PauseHotkeyAsync();
            HotkeyPaused = true;
            HotkeyRecordButton.IsEnabled = true;
        }
        if (!_recording) return;
        HotkeyRecordText.Text = Loc.T("set.hotkey.press");
        HotkeyRecordButton.Focus();
    }

    private void StopRecording()
    {
        if (!_recording) return;
        _recording = false;
        HotkeyRecordText.Text = Pretty(_hotkey);
        SetHotkeyHint(Loc.T("set.hotkey.change"), error: false);
    }

    private void SetHotkeyHint(string text, bool error)
    {
        HotkeyHint.Text = text;
        HotkeyHint.Foreground = (Brush)FindResource(error ? "Danger" : "TextFaint");
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_recording || HotkeyRecordText.Text == "…") return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            StopRecording();
            return;
        }

        uint mods = 0;
        var km = Keyboard.Modifiers;
        if (km.HasFlag(ModifierKeys.Control)) mods |= HotkeyCombo.ModCtrl;
        if (km.HasFlag(ModifierKeys.Alt)) mods |= HotkeyCombo.ModAlt;
        if (km.HasFlag(ModifierKeys.Shift)) mods |= HotkeyCombo.ModShift;
        if (km.HasFlag(ModifierKeys.Windows)) mods |= HotkeyCombo.ModWin;

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            // Solo modificadores por ahora: enseñar lo que lleva pulsado
            var partial = new HotkeyCombo(mods, 0).ToString().Replace("+?", "").Replace("?", "");
            HotkeyRecordText.Text = (partial.Length > 0 ? partial.Replace("+", " + ") + " + " : "") + "…";
            return;
        }

        var combo = new HotkeyCombo(mods, (uint)KeyInterop.VirtualKeyFromKey(key));
        string? error =
            HotkeyCombo.KeyName(combo.Vk) == null ? Loc.T("set.hotkey.err.key") :
            combo.ModifierCount < 2 ? Loc.T("set.hotkey.err.mods") :
            HotkeyService.AltGrCharacter(combo) is string ch ? Loc.F("set.hotkey.err.altgr", combo, ch) :
            !HotkeyService.IsAvailable(combo) ? Loc.F("set.hotkey.err.busy", combo) :
            null;
        if (error != null)
        {
            HotkeyRecordText.Text = Loc.T("set.hotkey.press");
            SetHotkeyHint(error, error: true);
            return;
        }

        _hotkey = combo;
        _recording = false;
        HotkeyRecordText.Text = Pretty(_hotkey);
        SetHotkeyHint(Loc.T("set.hotkey.change"), error: false);
        RefreshHotkeyUi();
    }

    private void HotkeyReset_Click(object sender, RoutedEventArgs e)
    {
        _recording = false;
        _hotkey = HotkeyCombo.Default;
        HotkeyRecordText.Text = Pretty(_hotkey);
        SetHotkeyHint(Loc.T("set.hotkey.change"), error: false);
        RefreshHotkeyUi();
    }

    // ---------------------------------------------------------------------
    //  Motor
    // ---------------------------------------------------------------------

    private BackendKind SelectedBackend => BkSim.IsChecked == true ? BackendKind.Simulation : BackendKind.Hardware;

    private void Backend_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        UpdateBackendPanels();
    }

    private void UpdateBackendPanels()
    {
        var temp = Collect();
        var kind = BackendFactory.Resolve(temp, _app.ForceSimulation);
        HardwarePanel.Visibility = kind == BackendKind.Hardware ? Visibility.Visible : Visibility.Collapsed;

        BackendStatus st = kind == BackendKind.Simulation
            ? new BackendStatus(true, Loc.T("be.sim.title"), Loc.T("be.sim.text"))
            : _app.Sensors is HardwareService hw
                ? new HardwareBackend(hw, temp).GetStatus()
                : new BackendStatus(true, Loc.T("be.hw.name"), Loc.T("set.hw.onsave"));
        BkStatus.Text = $"{st.Title}. {st.Detail}";
        BkDot.Fill = st.Ready ? (Brush)FindResource("Lime") : (Brush)FindResource("Danger");
    }

    // ---------------------------------------------------------------------
    //  Driver PawnIO
    // ---------------------------------------------------------------------

    private void RefreshDriverUi()
    {
        var installed = PawnIoDriver.IsInstalled ? PawnIoDriver.InstalledVersion : null;
        string bundled = PawnIoDriver.BundledVersion.ToString(3);
        if (!PawnIoDriver.IsInstalled)
        {
            DriverStatus.Text = Loc.T("set.driver.missing");
            DriverDot.Fill = (Brush)FindResource("Danger");
            DriverButtonText.Text = Loc.T("set.driver.install");
        }
        else if (PawnIoDriver.NeedsInstall)
        {
            DriverStatus.Text = Loc.F("set.driver.old", installed?.ToString(3) ?? "?", bundled);
            DriverDot.Fill = (Brush)FindResource("Yellow");
            DriverButtonText.Text = Loc.T("set.driver.update");
        }
        else
        {
            DriverStatus.Text = Loc.F("set.driver.ok", installed?.ToString(3) ?? bundled);
            DriverDot.Fill = (Brush)FindResource("Lime");
            DriverButtonText.Text = Loc.T("set.driver.reinstall");
        }
        // Siempre a mano: con el driver al día sirve para reinstalarlo si se ha quedado a medias
        DriverButton.Visibility = Visibility.Visible;
        DriverButton.IsEnabled = Elevation.IsAdmin;
        DriverButton.ToolTip = Elevation.IsAdmin ? null : Loc.T("set.needadmin");
    }

    private async void Driver_Click(object sender, RoutedEventArgs e)
    {
        DriverButton.IsEnabled = SaveButton.IsEnabled = CancelButton.IsEnabled = TestButton.IsEnabled = false;
        bool reinstall = !PawnIoDriver.NeedsInstall;
        DriverButtonText.Text = Loc.T("set.driver.installing");
        try
        {
            var (result, detail) = await _app.InstallDriverAsync(force: reinstall);
            RefreshDriverUi();
            switch (result)
            {
                case PawnIoDriver.InstallResult.Installed:
                case PawnIoDriver.InstallResult.AlreadyUpToDate:
                    DriverStatus.Text = Loc.T("set.driver.done");
                    break;
                case PawnIoDriver.InstallResult.InstalledRebootNeeded:
                    DriverStatus.Text = Loc.T("set.driver.reboot");
                    DriverDot.Fill = (Brush)FindResource("Yellow");
                    break;
                case PawnIoDriver.InstallResult.RebootNeeded:
                    DriverStatus.Text = Loc.T("toast.driver.rebootfirst.text");
                    DriverDot.Fill = (Brush)FindResource("Yellow");
                    break;
                case PawnIoDriver.InstallResult.DriverInUse:
                    DriverStatus.Text = Loc.F("toast.driver.inuse.text", detail);
                    DriverDot.Fill = (Brush)FindResource("Danger");
                    break;
                default:
                    DriverStatus.Text = Loc.T("set.driver.fail") + " " + detail;
                    DriverDot.Fill = (Brush)FindResource("Danger");
                    break;
            }
            // Los sensores se han vuelto a abrir con el driver: esperar a que detecten los ventiladores
            if (_app.Sensors is HardwareService hw)
            {
                FansPanel.Children.Clear();
                FansPanel.Children.Add(Hint(Loc.T("be.hw.detecting.text")));
                await hw.WaitOpenedAsync().WaitAsync(TimeSpan.FromSeconds(30));
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Instalación del driver: " + ex.Message);
        }
        finally
        {
            SaveButton.IsEnabled = CancelButton.IsEnabled = TestButton.IsEnabled = true;
            DriverButton.IsEnabled = Elevation.IsAdmin;
            RefreshFanList();
            UpdateBackendPanels();
        }
    }

    // ---------------------------------------------------------------------
    //  Ventiladores detectados (se pueden excluir, p. ej. una bomba)
    // ---------------------------------------------------------------------

    private void RefreshFanList()
    {
        CaptureExclusions();
        FansPanel.Children.Clear();
        _fanChecks.Clear();
        if (_app.Sensors is not HardwareService hw)
        {
            FansPanel.Children.Add(Hint(Loc.T("set.hw.onsave")));
            return;
        }
        if (!hw.WaitOpenedAsync().IsCompleted)
        {
            FansPanel.Children.Add(Hint(Loc.T("be.hw.detecting.text")));
            return;
        }
        var list = hw.ControlList;
        if (list.Count == 0)
        {
            FansPanel.Children.Add(Hint(PawnIoDriver.NeedsInstall ? Loc.T("be.hw.nodriver.text") : Loc.T("set.hw.none")));
            return;
        }
        foreach (var (id, name) in list)
        {
            var cb = new CheckBox
            {
                Style = (Style)FindResource("Switch"),
                IsChecked = !_edit.ExcludedControlIds.Contains(id),
                Content = name,
                ToolTip = id,
            };
            cb.Checked += (_, _) => { if (!_loading) UpdateBackendPanels(); };
            cb.Unchecked += (_, _) => { if (!_loading) UpdateBackendPanels(); };
            _fanChecks.Add((id, cb));
            FansPanel.Children.Add(cb);
        }
    }

    private TextBlock Hint(string text) => new() { Text = text, Style = (Style)FindResource("Hint"), Margin = new Thickness(0, 4, 0, 4) };

    private void CaptureExclusions()
    {
        foreach (var (id, box) in _fanChecks)
        {
            _edit.ExcludedControlIds.Remove(id);
            if (box.IsChecked != true) _edit.ExcludedControlIds.Add(id);
        }
    }

    // ---------------------------------------------------------------------
    //  Sliders
    // ---------------------------------------------------------------------

    private void Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        // Los sliders disparan ValueChanged durante InitializeComponent, antes de que existan las etiquetas.
        if (IsLoaded) UpdateSliderLabels();
    }

    private void UpdateSliderLabels()
    {
        if (DurationValue == null || CpuTargetValue == null || GpuTargetValue == null || MinSecondsValue == null || CountdownValue == null) return;
        DurationValue.Text = $"{DurationSlider.Value:0} min";
        CpuTargetValue.Text = $"{CpuTargetSlider.Value:0} °C";
        GpuTargetValue.Text = $"{GpuTargetSlider.Value:0} °C";
        MinSecondsValue.Text = $"{MinSecondsSlider.Value:0} s";
        CountdownValue.Text = $"{CountdownSlider.Value:0} s";
    }

    // ---------------------------------------------------------------------
    //  Recoger ajustes
    // ---------------------------------------------------------------------

    private AppSettings Collect()
    {
        CaptureExclusions();
        var s = _edit.Clone();
        s.Language = SelectedLanguage;
        s.CheckUpdates = UpdatesCheck.IsChecked == true;
        s.HotkeyEnabled = HotkeyCheck.IsChecked == true;
        s.Hotkey = _hotkey.ToString();
        s.Backend = SelectedBackend;
        s.DurationMinutes = (int)DurationSlider.Value;
        s.SmartStop = SmartStopCheck.IsChecked == true;
        s.SmartStopCpuTemp = CpuTargetSlider.Value;
        s.SmartStopGpuTemp = GpuTargetSlider.Value;
        s.SmartStopMinSeconds = (int)MinSecondsSlider.Value;
        s.TurnOffDisplay = DisplayOffCheck.IsChecked == true;
        s.PowerCountdownSeconds = (int)CountdownSlider.Value;
        s.ForceCloseApps = ForceCloseCheck.IsChecked == true;
        s.SoundEnabled = SoundCheck.IsChecked == true;
        s.ReducedAnimations = ReducedCheck.IsChecked == true;
        s.Sanitize();
        return s;
    }

    // ---------------------------------------------------------------------
    //  Prueba de 10 s
    // ---------------------------------------------------------------------

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        if (_testCts != null)
        {
            _testCts.Cancel();
            return;
        }

        var temp = Collect();
        var kind = BackendFactory.Resolve(temp, _app.ForceSimulation);
        if (kind == BackendKind.Simulation)
        {
            TestResult.Text = Loc.T("set.test.sim");
            return;
        }
        if (_app.Sensors is not HardwareService hw)
        {
            TestResult.Text = Loc.T("set.test.savefirst");
            return;
        }
        IFanBackend backend = new HardwareBackend(hw, temp);

        var st = backend.GetStatus();
        if (!st.Ready)
        {
            TestResult.Text = "✖ " + st.Detail;
            return;
        }

        _testCts = new CancellationTokenSource();
        SaveButton.IsEnabled = CancelButton.IsEnabled = false;
        TestButtonText.Text = Loc.T("set.test.stop");
        TestResult.Text = Loc.T("set.test.starting");
        _testTask = RunTestAsync(backend, _testCts.Token);
        await _testTask;
        _testCts.Dispose();
        _testCts = null;
        _testTask = null;
        SaveButton.IsEnabled = CancelButton.IsEnabled = true;
        TestButtonText.Text = Loc.T("set.test");
    }

    private async Task RunTestAsync(IFanBackend backend, CancellationToken ct)
    {
        bool failed = false;
        try
        {
            await backend.BoostAsync(ct);
            for (int i = 10; i > 0; i--)
            {
                TestResult.Text = Loc.F("set.test.running", i);
                await Task.Delay(1000, ct);
            }
            TestResult.Text = Loc.T("set.test.restoring");
        }
        catch (OperationCanceledException)
        {
            TestResult.Text = Loc.T("set.test.cancelled");
        }
        catch (Exception ex)
        {
            failed = true;
            TestResult.Text = "✖ " + ex.Message;
            Log.Warn("Prueba fallida: " + ex.Message);
        }
        finally
        {
            try
            {
                await backend.RestoreAsync();
                if (!failed) TestResult.Text = Loc.T("set.test.ok");
            }
            catch (Exception ex)
            {
                TestResult.Text = "✖ " + Loc.T("set.test.restorefail") + " " + ex.Message;
            }
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_testTask != null)
        {
            // No dejamos cerrar a mitad de prueba: primero se restaura
            e.Cancel = true;
            _testCts?.Cancel();
        }
    }

    // ---------------------------------------------------------------------
    //  Extras
    // ---------------------------------------------------------------------

    private void ShortcutShutdown_Click(object sender, RoutedEventArgs e) =>
        MakeShortcut(Loc.T("shortcut.cooloff.name"), "--start --then shutdown", Loc.T("shortcut.cooloff.desc"));

    private void ShortcutCool_Click(object sender, RoutedEventArgs e) =>
        MakeShortcut(Loc.T("shortcut.cool.name"), "--start --then nothing", Loc.T("shortcut.cool.desc"));

    private void MakeShortcut(string name, string args, string description)
    {
        var err = WindowsIntegration.CreateDesktopShortcut(name, args, description);
        ExtrasResult.Text = err == null
            ? Loc.F("set.shortcut.created", name) + (NoUacCheck.IsChecked == true ? "" : " " + Loc.T("set.shortcut.tip"))
            : "✖ " + err;
    }

    private void OpenData_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.DataDir}\"") { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            ExtrasResult.Text = "✖ " + ex.Message;
        }
    }

    // ---------------------------------------------------------------------
    //  Guardar / cancelar
    // ---------------------------------------------------------------------

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        Result = Collect();

        if (_tasksKnown && Elevation.IsAdmin)
        {
            bool wantNoUac = NoUacCheck.IsChecked == true;
            if (wantNoUac != _noUacTaskOriginal)
            {
                var err = wantNoUac
                    ? WindowsIntegration.CreateTask(WindowsIntegration.ElevatedTask, "--from-task", atLogon: false)
                    : WindowsIntegration.DeleteTask(WindowsIntegration.ElevatedTask);
                if (err != null)
                    MessageBox.Show(this, Loc.T("set.nouac") + ": " + err, "FanMaxxxing", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_testTask != null)
        {
            _testCts?.Cancel();
            return;
        }
        DialogResult = false;
    }
}
