using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using LinkSteer.App.Resources;
using LinkSteer.App.Services;
using LinkSteer.Core.Adapters;
using LinkSteer.Core.Ipc;
using LinkSteer.Core.Rules;
using LinkSteer.Core.Storage;
using LinkSteer.Core.Updates;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace LinkSteer.App;

public partial class MainWindow : FluentWindow
{
    private readonly DispatcherTimer _pollTimer;
    private readonly ProfileStore _profileStore = new();
    private readonly ObservableCollection<RuleViewModel> _ruleItems = [];
    private readonly ObservableCollection<AdapterViewModel> _adapterItems = [];
    private readonly ObservableCollection<ActiveAppSuggestion> _activeSuggestions = [];
    private readonly List<AppRule> _rules = [];
    private readonly Dictionary<string, AdapterDataCap> _dataCaps = new(StringComparer.OrdinalIgnoreCase);
    private List<AppPickerItem> _appPickerItems = [];
    private List<AppPickerItem>? _gamePickerItems;
    private string _appFilterMode = "All";
    private IReadOnlyList<NetworkAdapterInfo> _liveAdapters = [];
    private Dictionary<string, AdapterTelemetryDto> _adapterTelemetry = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, AppTrafficDto> _appTraffic = new(StringComparer.OrdinalIgnoreCase);
    private UserSettings _settings = new();
    private UpdateInfo? _availableUpdate;
    private bool _suppressToggleEvents;
    private bool _rulesLoadedFromService;
    private bool _isExiting;
    private int _lastCombinableCount = -1;

    public MainWindow()
    {
        InitializeComponent();
        RulesListView.ItemsSource = _ruleItems;
        AdaptersListView.ItemsSource = _adapterItems;
        ActiveAppsList.ItemsSource = _activeSuggestions;

        _suppressToggleEvents = true;
        StartupCheck.IsChecked = StartupService.IsEnabled();
        _settings = _profileStore.LoadSettings();
        CheckUpdatesCheck.IsChecked = _settings.CheckForUpdates;
        ShowAllAdaptersCheck.IsChecked = _settings.ShowAllAdapters;
        LanguagePicker.SelectedIndex = _settings.Language switch
        {
            "fr" => 1,
            "ar" => 2,
            _ => 0
        };
        FlowDirection = string.Equals(_settings.Language, "ar", StringComparison.OrdinalIgnoreCase)
            ? FlowDirection.RightToLeft
            : FlowDirection.LeftToRight;
        _suppressToggleEvents = false;

        VersionFooter.Text = $"v{UpdateChecker.CurrentVersion.ToString(3)}";

        LoadCaps();
        ApplyThemePalette(ApplicationThemeManager.GetAppTheme());
        ApplyLocalization();
        LoadDiscoveredApps();

        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _pollTimer.Tick += async (_, _) => await RefreshFromServiceAsync();
        Loaded += async (_, _) =>
        {
            await RefreshFromServiceAsync();
            _pollTimer.Start();
            if (_settings.CheckForUpdates)
            {
                await CheckForUpdatesAsync(notifyIfUpToDate: false);
            }
        };
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_isExiting)
        {
            e.Cancel = true;
            _pollTimer.Stop();
            _gamePickerItems = null;
            AppDropdownList.ItemsSource = null;
            _appPickerItems.Clear();
            Hide();
            GC.Collect(1, GCCollectionMode.Optimized, blocking: false);
            return;
        }
        _pollTimer.Stop();
        TrayIcon.Dispose();
        base.OnClosing(e);
    }

    private void LoadDiscoveredApps()
    {
        _appPickerItems = AppDiscoveryService.GetApps()
            .Select(a => new AppPickerItem(a.DisplayName, a.ExePath, a.IsRunning, AppIconService.GetIcon(a.ExePath)))
            .ToList();
        _gamePickerItems = null;
        ApplyAppFilter();
    }

    private void LoadCaps()
    {
        _dataCaps.Clear();
        foreach (AdapterDataCap cap in _profileStore.LoadCaps())
        {
            _dataCaps[cap.InterfaceGuid] = cap;
        }
    }

    private void ApplyAppFilter()
    {
        IEnumerable<AppPickerItem> source = _appFilterMode switch
        {
            "Games" => _gamePickerItems ??= GameDiscoveryService.GetInstalledGames()
                .Select(g => new AppPickerItem(g.DisplayName, g.ExePath, g.IsRunning, AppIconService.GetIcon(g.ExePath)))
                .ToList(),
            "Running" => _appPickerItems.Where(a => a.IsRunning),
            _ => _appPickerItems
        };

        string query = AppSearchBox.Text.Trim();
        AppDropdownList.ItemsSource = string.IsNullOrEmpty(query)
            ? source.ToList()
            : source.Where(a =>
                a.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                a.ExePath.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private async Task RefreshFromServiceAsync()
    {
        try
        {
            IpcResponse statusResp = await PipeIpcClient.SendAsync(new IpcRequest(IpcCommand.GetStatus));
            IpcResponse adaptersResp = await PipeIpcClient.SendAsync(new IpcRequest(IpcCommand.GetAdapters));
            IpcResponse trafficResp = await PipeIpcClient.SendAsync(new IpcRequest(IpcCommand.GetTraffic));

            if (!statusResp.Ok || !adaptersResp.Ok)
            {
                SetServiceDisconnected(statusResp.Error ?? adaptersResp.Error ?? Strings.ServiceDisconnected);
                return;
            }

            if (!_rulesLoadedFromService)
            {
                IpcResponse rulesResp = await PipeIpcClient.SendAsync(new IpcRequest(IpcCommand.GetRules));
                if (rulesResp.Ok && rulesResp.Rules is not null)
                {
                    _rules.Clear();
                    _rules.AddRange(rulesResp.Rules);
                    _rulesLoadedFromService = true;
                }
                if (_dataCaps.Count > 0)
                {
                    _ = await PipeIpcClient.SendAsync(new IpcRequest(IpcCommand.SetDataCaps, DataCaps: _dataCaps.Values.ToList()));
                }
            }

            if (adaptersResp.AdapterTelemetry is not null)
            {
                _adapterTelemetry = adaptersResp.AdapterTelemetry.ToDictionary(t => t.InterfaceGuid, StringComparer.OrdinalIgnoreCase);
            }

            if (trafficResp.Ok && trafficResp.Traffic is not null)
            {
                _appTraffic = trafficResp.Traffic.ToDictionary(t => t.ExePath, StringComparer.OrdinalIgnoreCase);
            }

            SetServiceConnected(statusResp.Status!);
            UpdateAdapters(adaptersResp.Adapters ?? []);
            UpdateLiveRates();
        }
        catch
        {
            _rulesLoadedFromService = false;
            SetServiceDisconnected(Strings.ServiceDisconnected);
        }
    }

    private void SetServiceConnected(ServiceStatusDto status)
    {
        ServiceDot.Fill = new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E));
        ServiceStatusText.Text = Strings.ServiceConnected;
        RetryButton.Visibility = Visibility.Collapsed;

        _suppressToggleEvents = true;
        GlobalToggle.IsChecked = status.GlobalEnabled;
        _suppressToggleEvents = false;

        StatsFooter.Text = !status.GlobalEnabled
            ? Strings.StatusPaused
            : status.EngineRunning
                ? Strings.ActiveRulesFormat.Replace("{0}", status.ActiveRuleCount.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                : Strings.StatusNoRules;
        StatsFooter.ToolTip = $"Out: {status.Stats.RoutedOutPackets} | In: {status.Stats.RoutedInPackets} | DNS steered: {status.Stats.DnsSteeredPackets} | NAT: {status.Stats.ActiveNatEntries}";

        string stateLabel = status.GlobalEnabled ? $"Active ({status.ActiveRuleCount} rules)" : "Paused";
        string latSummary = string.Join(" | ", _adapterItems
            .Where(a => a.IsRoutable && _adapterTelemetry.TryGetValue(a.InterfaceGuid, out var t) && t.LatencyMs >= 0)
            .Select(a => $"{a.Name}: {_adapterTelemetry[a.InterfaceGuid].LatencyMs}ms"));
        string fullTip = string.IsNullOrEmpty(latSummary) ? $"LinkSteer — {stateLabel}" : $"LinkSteer — {stateLabel} | {latSummary}";
        TrayIcon.ToolTipText = fullTip.Length > 120 ? fullTip[..120] : fullTip;
    }

    private void SetServiceDisconnected(string message)
    {
        ServiceDot.Fill = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44));
        ServiceStatusText.Text = message;
        RetryButton.Visibility = Visibility.Visible;
        StatsFooter.Text = Strings.StatusOffline;
    }

    private void UpdateAdapters(IReadOnlyList<NetworkAdapterInfo> adapters)
    {
        if (_liveAdapters.Count > 0 && !AdapterMatcher.Diff(_liveAdapters, adapters).HasChanges)
        {
            return;
        }

        _liveAdapters = adapters;
        RebuildAdapterViewModels();
        RebuildRuleViewModels();
    }

    private void UpdateLiveRates()
    {
        foreach (AdapterViewModel a in _adapterItems)
        {
            _adapterTelemetry.TryGetValue(a.InterfaceGuid, out AdapterTelemetryDto? tel);
            _dataCaps.TryGetValue(a.InterfaceGuid, out AdapterDataCap? cap);
            a.UpdateTelemetry(tel, cap);
        }

        foreach (RuleViewModel r in _ruleItems)
        {
            _appTraffic.TryGetValue(r.ExePath, out AppTrafficDto? traffic);
            r.UpdateTraffic(traffic);
        }

        int currentCombinableCount = GetEffectiveCombinableCount();
        if (currentCombinableCount != _lastCombinableCount &&
            _rules.Any(r => r.Enabled && r.Mode == RoutingMode.CombineLines))
        {
            RebuildRuleViewModels();
        }

        var ruledExes = _rules.Select(r => r.ExePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var active = _appTraffic.Values
            .Where(t => !ruledExes.Contains(t.ExePath) && (t.UploadBytesPerSec + t.DownloadBytesPerSec) > 0)
            .OrderByDescending(t => t.UploadBytesPerSec + t.DownloadBytesPerSec)
            .Take(8)
            .ToList();

        bool sameSet = active.Count == _activeSuggestions.Count &&
                       active.Select(a => a.ExePath).SequenceEqual(_activeSuggestions.Select(s => s.ExePath), StringComparer.OrdinalIgnoreCase);

        if (sameSet)
        {
            for (int i = 0; i < active.Count; i++)
            {
                _activeSuggestions[i].UpdateRate($"{FormatBytes(active[i].UploadBytesPerSec + active[i].DownloadBytesPerSec)}/s");
            }
        }
        else
        {
            _activeSuggestions.Clear();
            foreach (AppTrafficDto t in active)
            {
                _activeSuggestions.Add(new ActiveAppSuggestion(
                    t.AppName,
                    t.ExePath,
                    $"{FormatBytes(t.UploadBytesPerSec + t.DownloadBytesPerSec)}/s",
                    AppIconService.GetIcon(t.ExePath)));
            }
        }
        ActiveSuggestionsPanel.Visibility = _activeSuggestions.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RebuildAdapterViewModels()
    {
        bool showAll = ShowAllAdaptersCheck.IsChecked == true;
        _adapterItems.Clear();
        IEnumerable<NetworkAdapterInfo> sorted = _liveAdapters
            .Where(a => showAll ||
                        a.Kind is AdapterKind.Ethernet or AdapterKind.Wifi or AdapterKind.MobileUsb ||
                        (a.Kind == AdapterKind.Vpn && a.IsRoutable))
            .OrderByDescending(a => a.IsRoutable)
            .ThenByDescending(a => a.Status == AdapterStatus.Up)
            .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase);

        foreach (NetworkAdapterInfo a in sorted)
        {
            _adapterTelemetry.TryGetValue(a.InterfaceGuid, out AdapterTelemetryDto? tel);
            _dataCaps.TryGetValue(a.InterfaceGuid, out AdapterDataCap? cap);
            _adapterItems.Add(new AdapterViewModel(a, tel, cap));
        }
    }

    private int GetEffectiveCombinableCount()
    {
        List<NetworkAdapterInfo> effective = _liveAdapters
            .Select(a =>
            {
                if (_adapterTelemetry.TryGetValue(a.InterfaceGuid, out AdapterTelemetryDto? tel) &&
                    (tel.CapExceeded || !tel.HasInternet) &&
                    a.Status == AdapterStatus.Up)
                {
                    return a with { Status = AdapterStatus.Other };
                }
                return a;
            })
            .ToList();
        return RuleEvaluator.GetCombinableAdapters(effective).Count;
    }

    private void RebuildRuleViewModels()
    {
        _suppressToggleEvents = true;
        try
        {
            List<NetworkAdapterInfo> selectableAdapters = _liveAdapters
                .Where(a => a.Kind is AdapterKind.Ethernet or AdapterKind.Wifi or AdapterKind.MobileUsb ||
                            (a.Kind == AdapterKind.Vpn && a.IsRoutable))
                .OrderByDescending(a => a.IsRoutable)
                .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            int combinableCount = GetEffectiveCombinableCount();
            _lastCombinableCount = combinableCount;

            _ruleItems.Clear();
            foreach (AppRule r in _rules)
            {
                NetworkAdapterInfo? matched = AdapterMatcher.Resolve(r.TargetAdapter, _liveAdapters);
                _appTraffic.TryGetValue(r.ExePath, out AppTrafficDto? traffic);
                _ruleItems.Add(new RuleViewModel(r, matched, selectableAdapters, traffic, combinableCount));
            }
            CombineAllToggle.IsEnabled = _rules.Count > 0;
            CombineAllToggle.IsChecked = _rules.Count > 0 && _rules.All(r => r.Enabled && r.Mode == RoutingMode.CombineLines);
            EmptyRulesHint.Visibility = _ruleItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _suppressToggleEvents = false;
        }
    }

    private async Task PushRulesAsync()
    {
        try
        {
            IpcResponse resp = await PipeIpcClient.SendAsync(new IpcRequest(IpcCommand.SetRules, Rules: _rules));
            if (resp.Ok && resp.Status is not null)
            {
                SetServiceConnected(resp.Status);
            }
            else if (!resp.Ok)
            {
                System.Windows.MessageBox.Show(resp.Error ?? "Failed to update rules.", Strings.AppTitle);
            }
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Could not reach service: {ex.Message}", Strings.AppTitle);
        }
    }

    private async void OnRetryClick(object sender, RoutedEventArgs e) => await RefreshFromServiceAsync();

    private void OnSettingsButtonClick(object sender, RoutedEventArgs e) =>
        SettingsPopup.IsOpen = !SettingsPopup.IsOpen;

    private void OnAddAppButtonClick(object sender, RoutedEventArgs e)
    {
        if (_appPickerItems.Count == 0)
        {
            LoadDiscoveredApps();
        }
        AppPickerPopup.IsOpen = !AppPickerPopup.IsOpen;
        if (AppPickerPopup.IsOpen)
        {
            AppSearchBox.Focus();
            AppSearchBox.SelectAll();
        }
    }

    private void OnAppSearchChanged(object sender, TextChangedEventArgs e) => ApplyAppFilter();

    private void OnRefreshAppsClick(object sender, RoutedEventArgs e) => LoadDiscoveredApps();

    private void OnAppFilterModeClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string mode })
        {
            return;
        }
        _appFilterMode = mode;
        FilterAllBtn.Appearance = mode == "All" ? ControlAppearance.Primary : ControlAppearance.Secondary;
        FilterGamesBtn.Appearance = mode == "Games" ? ControlAppearance.Primary : ControlAppearance.Secondary;
        FilterRunningBtn.Appearance = mode == "Running" ? ControlAppearance.Primary : ControlAppearance.Secondary;
        ApplyAppFilter();
    }

    private async void OnQuickAddActiveAppClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ActiveAppSuggestion s })
        {
            await AddOrSelectAppAsync(s.ExePath);
        }
    }

    private async void OnCheckPublicIpClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: AdapterViewModel vm } || !vm.IsRoutable)
        {
            return;
        }
        vm.SetPublicIpChecking();
        string ip = await PublicIpProbe.CheckAsync(vm.IpSummary);
        vm.SetPublicIpResult(ip);
    }

    private async void OnCycleDataCapClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: AdapterViewModel vm })
        {
            return;
        }

        double[] steps = [0, 5, 10, 25, 50];
        double current = _dataCaps.TryGetValue(vm.InterfaceGuid, out AdapterDataCap? existing) ? existing.LimitGb : 0;
        int nextIdx = Array.FindIndex(steps, s => s > current);
        double nextLimit = nextIdx >= 0 ? steps[nextIdx] : 0;

        if (nextLimit <= 0)
        {
            _dataCaps.Remove(vm.InterfaceGuid);
        }
        else
        {
            long baseline = _adapterTelemetry.TryGetValue(vm.InterfaceGuid, out AdapterTelemetryDto? tel) ? tel.TotalBytes : 0;
            _dataCaps[vm.InterfaceGuid] = new AdapterDataCap(vm.InterfaceGuid, nextLimit, baseline);
        }

        _profileStore.SaveCaps(_dataCaps.Values.ToList());
        UpdateLiveRates();
        try
        {
            await PipeIpcClient.SendAsync(new IpcRequest(IpcCommand.SetDataCaps, DataCaps: _dataCaps.Values.ToList()));
        }
        catch
        {
            // Service offline; caps will sync on reconnect.
        }
    }

    private async void OnAppDropdownSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AppDropdownList.SelectedItem is not AppPickerItem picked)
        {
            return;
        }
        AppDropdownList.SelectedItem = null;
        AppPickerPopup.IsOpen = false;
        await AddOrSelectAppAsync(picked.ExePath);
    }

    private async void OnBrowseExeClick(object sender, RoutedEventArgs e)
    {
        AppPickerPopup.IsOpen = false;
        var dlg = new OpenFileDialog
        {
            Filter = "Applications (*.exe)|*.exe",
            Title = Strings.BrowseExe
        };
        if (dlg.ShowDialog() == true)
        {
            await AddOrSelectAppAsync(dlg.FileName);
        }
    }

    private async Task AddOrSelectAppAsync(string exePath)
    {
        if (_rules.Any(r => string.Equals(r.ExePath, exePath, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        NetworkAdapterInfo? defaultTarget = _liveAdapters.FirstOrDefault(a => a.IsRoutable)
            ?? _liveAdapters.FirstOrDefault(a => a.Kind is not AdapterKind.Loopback);
        if (defaultTarget is null)
        {
            System.Windows.MessageBox.Show("No network adapters detected.", Strings.AppTitle);
            return;
        }

        _rules.Add(new AppRule(
            Guid.NewGuid(),
            exePath,
            defaultTarget.ToRef(),
            IncludeChildProcesses: true,
            FallbackBehavior.UseDefaultRoute,
            Enabled: true));

        RebuildRuleViewModels();
        await PushRulesAsync();
    }

    private async void OnCombineAllToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressToggleEvents || _rules.Count == 0)
        {
            return;
        }

        if (CombineAllToggle.IsChecked == true)
        {
            for (int i = 0; i < _rules.Count; i++)
            {
                _rules[i] = _rules[i] with { Enabled = true, Mode = RoutingMode.CombineLines };
            }
        }
        else
        {
            for (int i = 0; i < _rules.Count; i++)
            {
                if (_rules[i].Mode == RoutingMode.CombineLines)
                {
                    _rules[i] = _rules[i] with { Mode = RoutingMode.SingleAdapter };
                }
            }
        }

        RebuildRuleViewModels();
        await PushRulesAsync();
    }

    private async void OnLanePillClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: LaneOptionViewModel opt })
        {
            return;
        }

        int idx = _rules.FindIndex(r => r.Id == opt.RuleId);
        if (idx < 0)
        {
            return;
        }

        if (opt.IsCombine)
        {
            _rules[idx] = _rules[idx] with { Enabled = true, Mode = RoutingMode.CombineLines };
        }
        else if (opt.Adapter is null)
        {
            _rules[idx] = _rules[idx] with { Enabled = false };
        }
        else
        {
            _rules[idx] = _rules[idx] with { Enabled = true, Mode = RoutingMode.SingleAdapter, TargetAdapter = opt.Adapter.ToRef() };
        }

        RebuildRuleViewModels();
        await PushRulesAsync();
    }

    private async void OnRemoveRuleClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: Guid id })
        {
            _rules.RemoveAll(r => r.Id == id);
            RebuildRuleViewModels();
            await PushRulesAsync();
        }
    }

    private async void OnRuleChildrenToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressToggleEvents)
        {
            return;
        }
        if (sender is FrameworkElement { DataContext: RuleViewModel vm })
        {
            int idx = _rules.FindIndex(r => r.Id == vm.Id);
            if (idx >= 0 && _rules[idx].IncludeChildProcesses != vm.IncludeChildProcesses)
            {
                _rules[idx] = _rules[idx] with { IncludeChildProcesses = vm.IncludeChildProcesses };
                await PushRulesAsync();
            }
        }
    }

    private async void OnRuleBlockToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressToggleEvents)
        {
            return;
        }
        if (sender is FrameworkElement { DataContext: RuleViewModel vm })
        {
            int idx = _rules.FindIndex(r => r.Id == vm.Id);
            FallbackBehavior next = vm.BlockOnDown ? FallbackBehavior.BlockApp : FallbackBehavior.UseDefaultRoute;
            if (idx >= 0 && _rules[idx].Fallback != next)
            {
                _rules[idx] = _rules[idx] with { Fallback = next };
                RebuildRuleViewModels();
                await PushRulesAsync();
            }
        }
    }

    private async void OnGlobalToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressToggleEvents)
        {
            return;
        }

        bool enabled = GlobalToggle.IsChecked == true;
        try
        {
            IpcResponse resp = await PipeIpcClient.SendAsync(new IpcRequest(IpcCommand.SetGlobalEnabled, GlobalEnabled: enabled));
            if (resp.Ok && resp.Status is not null)
            {
                SetServiceConnected(resp.Status);
            }
        }
        catch
        {
            SetServiceDisconnected(Strings.ServiceDisconnected);
        }
    }

    private async void OnPanicResetClick(object sender, RoutedEventArgs e)
    {
        try
        {
            IpcResponse resp = await PipeIpcClient.SendAsync(new IpcRequest(IpcCommand.PanicReset));
            if (resp.Ok && resp.Status is not null)
            {
                SetServiceConnected(resp.Status);
            }
        }
        catch
        {
            SetServiceDisconnected(Strings.ServiceDisconnected);
        }
    }

    private void OnShowAllAdaptersChanged(object sender, RoutedEventArgs e)
    {
        if (!_suppressToggleEvents)
        {
            _settings = _settings with { ShowAllAdapters = ShowAllAdaptersCheck.IsChecked == true };
            _profileStore.SaveSettings(_settings);
        }
        RebuildAdapterViewModels();
    }

    private void OnCheckUpdatesSettingChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressToggleEvents)
        {
            return;
        }
        _settings = _settings with { CheckForUpdates = CheckUpdatesCheck.IsChecked == true };
        _profileStore.SaveSettings(_settings);
    }

    private async void OnCheckUpdatesNowClick(object sender, RoutedEventArgs e)
    {
        CheckUpdatesNowButton.IsEnabled = false;
        try
        {
            await CheckForUpdatesAsync(notifyIfUpToDate: true);
        }
        finally
        {
            CheckUpdatesNowButton.IsEnabled = true;
        }
    }

    private async Task CheckForUpdatesAsync(bool notifyIfUpToDate)
    {
        UpdateInfo? info = await UpdateChecker.CheckAsync();
        if (info is not null)
        {
            _availableUpdate = info;
            UpdateBannerText.Text = $"Update {info.TagName} available";
            UpdateBanner.Visibility = Visibility.Visible;
        }
        else if (notifyIfUpToDate)
        {
            System.Windows.MessageBox.Show(
                $"You're up to date (v{UpdateChecker.CurrentVersion.ToString(3)}).",
                Strings.AppTitle);
        }
    }

    private void OnDownloadUpdateClick(object sender, RoutedEventArgs e)
    {
        if (_availableUpdate is null || string.IsNullOrWhiteSpace(_availableUpdate.DownloadUrl))
        {
            return;
        }
        Process.Start(new ProcessStartInfo(_availableUpdate.DownloadUrl) { UseShellExecute = true });
    }

    private void OnDismissUpdateClick(object sender, RoutedEventArgs e) =>
        UpdateBanner.Visibility = Visibility.Collapsed;

    private void OnToggleThemeClick(object sender, RoutedEventArgs e)
    {
        ApplicationTheme next = ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Dark
            ? ApplicationTheme.Light
            : ApplicationTheme.Dark;
        ApplicationThemeManager.Apply(next);
        _settings = _settings with { Theme = next == ApplicationTheme.Light ? "Light" : "Dark" };
        _profileStore.SaveSettings(_settings);
        ApplyThemePalette(next);
        RebuildRuleViewModels();
        _activeSuggestions.Clear();
        UpdateLiveRates();
    }

    private void ApplyThemePalette(ApplicationTheme theme)
    {
        bool dark = theme == ApplicationTheme.Dark;
        SetBrush("LsWindowBgBrush", dark ? "#1C2128" : "#F3F6FA");
        SetBrush("LsCardBgBrush", dark ? "#252B34" : "#FFFFFF");
        SetBrush("LsCardBorderBrush", dark ? "#343B46" : "#D8E0EA");
        SetBrush("LsRowBgBrush", dark ? "#1D222A" : "#F6F8FC");
        SetBrush("LsRowBorderBrush", dark ? "#2C333E" : "#E2E8F0");
        SetBrush("LsTrackBgBrush", dark ? "#151A21" : "#E9EEF5");
        SetBrush("LsTrackBorderBrush", dark ? "#2F3742" : "#CFD8E3");
        SetBrush("LsPillHoverBgBrush", dark ? "#232A35" : "#DCE3EE");
        SetBrush("LsSecBtnBgBrush", dark ? "#282F3A" : "#EEF2F7");
        SetBrush("LsSecBtnHoverBgBrush", dark ? "#323B48" : "#E2E8F0");
        SetBrush("LsSecBtnBorderBrush", dark ? "#3A424E" : "#CBD5E1");
        SetBrush("LsSecBtnFgBrush", dark ? "#C9D1D9" : "#334155");
        SetBrush("LsMutedBtnFgBrush", dark ? "#9CA3AF" : "#475569");
        SetBrush("LsIconTileBgBrush", dark ? "#262D38" : "#EEF2F7");
        SetBrush("LsTextPrimaryBrush", dark ? "#F0F6FC" : "#0F172A");
        SetBrush("LsTextSecondaryBrush", dark ? "#8B949E" : "#64748B");
        SetBrush("LsFooterBgBrush", dark ? "#21262E" : "#EAEFF6");
        SetBrush("LsFooterBorderBrush", dark ? "#30363D" : "#D8E0EA");
        SetBrush("LsPopupBgBrush", dark ? "#1F242D" : "#FFFFFF");
        SetBrush("LsChildCheckedBgBrush", dark ? "#1E3A5F" : "#DBEAFE");
        SetBrush("LsChildCheckedBorderBrush", "#3B82F6");
        SetBrush("LsChildCheckedFgBrush", dark ? "#93C5FD" : "#1D4ED8");
        SetBrush("LsBlockCheckedBgBrush", dark ? "#3F1D24" : "#FEE2E2");
        SetBrush("LsBlockCheckedBorderBrush", "#EF4444");
        SetBrush("LsBlockCheckedFgBrush", dark ? "#FCA5A5" : "#B91C1C");

        string logoUri = dark
            ? "pack://application:,,,/Assets/linksteer-logo-dark.png"
            : "pack://application:,,,/Assets/linksteer-logo-light.png";
        TitleBarLogo.Source = new BitmapImage(new Uri(logoUri));
    }

    private void SetBrush(string key, string hex) =>
        Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));

    private static SolidColorBrush CreateAppBadgeBrush(string appName, bool hasIcon)
    {
        if (hasIcon)
        {
            bool dark = ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Dark;
            return new SolidColorBrush(dark
                ? Color.FromRgb(0x26, 0x2D, 0x38)
                : Color.FromRgb(0xEE, 0xF2, 0xF7));
        }

        Color[] palette =
        [
            Color.FromRgb(0xEF, 0x44, 0x44),
            Color.FromRgb(0x25, 0x63, 0xEB),
            Color.FromRgb(0xEA, 0x58, 0x0C),
            Color.FromRgb(0x58, 0x65, 0xF2),
            Color.FromRgb(0x16, 0xA3, 0x4A),
            Color.FromRgb(0x08, 0x91, 0xB2)
        ];
        uint hash = 0;
        foreach (char c in appName)
        {
            hash = (hash * 31) + char.ToUpperInvariant(c);
        }
        return new SolidColorBrush(palette[hash % (uint)palette.Length]);
    }

    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressToggleEvents || !IsLoaded)
        {
            return;
        }
        string code = (LanguagePicker.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "en";
        var culture = new CultureInfo(code);
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        _settings = _settings with { Language = code };
        _profileStore.SaveSettings(_settings);
        FlowDirection = code == "ar" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        ApplyLocalization();
        RebuildAdapterViewModels();
        RebuildRuleViewModels();
    }

    private void ApplyLocalization()
    {
        StartupCheck.Content = Strings.StartWithWindows;
        GlobalToggle.Content = Strings.GlobalRouting;
        PanicButton.Content = Strings.PanicReset;
        ThemeButton.Content = Strings.ThemeToggle;
        RetryButton.Content = Strings.Retry;
        BrowseExeButton.Content = Strings.BrowseExe;
        RefreshAppsButton.Content = Strings.RefreshApps;
        ExportRulesButton.Content = Strings.ExportRules;
        ImportRulesButton.Content = Strings.ImportRules;
        ShowAllAdaptersCheck.Content = Strings.ShowAllAdapters;
        AppSearchBox.PlaceholderText = Strings.SearchApps;
        AppsHeaderText.Text = Strings.AppsHeader;
        CombineAllToggle.Content = Strings.CombineAll;
        CombineAllToggle.ToolTip = Strings.LaneCombineTooltip;
        AddAppButton.Content = Strings.AddApp;
        EmptyRulesHint.Text = Strings.EmptyRules;
        ActiveNowHeaderText.Text = Strings.ActiveNow;
        FilterAllBtn.Content = Strings.FilterAll;
        FilterGamesBtn.Content = Strings.FilterGames;
        FilterRunningBtn.Content = Strings.FilterRunning;
        CheckUpdatesCheck.Content = Strings.CheckUpdates;
        CheckUpdatesNowButton.Content = Strings.CheckNow;
        TrayOpenMenuItem.Header = Strings.TrayOpen;
        TrayToggleMenuItem.Header = Strings.TrayToggle;
        TrayPanicMenuItem.Header = Strings.PanicReset;
        TrayExitMenuItem.Header = Strings.TrayExit;
    }

    private void OnExportRulesClick(object sender, RoutedEventArgs e)
    {
        SettingsPopup.IsOpen = false;
        var dlg = new SaveFileDialog
        {
            Filter = "JSON files (*.json)|*.json",
            FileName = "linksteer-rules.json",
            Title = Strings.ExportRules
        };
        if (dlg.ShowDialog() == true)
        {
            File.WriteAllText(dlg.FileName, RuleBackup.ExportJson(_rules));
        }
    }

    private async void OnImportRulesClick(object sender, RoutedEventArgs e)
    {
        SettingsPopup.IsOpen = false;
        var dlg = new OpenFileDialog
        {
            Filter = "JSON files (*.json)|*.json",
            Title = Strings.ImportRules
        };
        if (dlg.ShowDialog() != true)
        {
            return;
        }

        string json = File.ReadAllText(dlg.FileName);
        if (!RuleBackup.TryImportJson(json, out IReadOnlyList<AppRule> imported, out string err))
        {
            System.Windows.MessageBox.Show(err, Strings.AppTitle);
            return;
        }

        foreach (AppRule r in imported)
        {
            int idx = _rules.FindIndex(existing => string.Equals(existing.ExePath, r.ExePath, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                _rules[idx] = r;
            }
            else
            {
                _rules.Add(r);
            }
        }

        RebuildRuleViewModels();
        await PushRulesAsync();
    }

    private void OnStartupChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressToggleEvents)
        {
            return;
        }
        StartupService.SetEnabled(StartupCheck.IsChecked == true);
    }

    public void ShowFromTray() => OnTrayOpenClick(this, new RoutedEventArgs());

    private void OnTrayOpenClick(object sender, RoutedEventArgs e)
    {
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }
        Activate();
        _pollTimer.Start();
        _ = RefreshFromServiceAsync();
    }

    private async void OnTrayToggleRoutingClick(object sender, RoutedEventArgs e)
    {
        bool next = GlobalToggle.IsChecked != true;
        try
        {
            IpcResponse resp = await PipeIpcClient.SendAsync(new IpcRequest(IpcCommand.SetGlobalEnabled, GlobalEnabled: next));
            if (resp.Ok && resp.Status is not null)
            {
                SetServiceConnected(resp.Status);
            }
        }
        catch
        {
            SetServiceDisconnected(Strings.ServiceDisconnected);
        }
    }

    private void OnTrayExitClick(object sender, RoutedEventArgs e)
    {
        _isExiting = true;
        Close();
        Application.Current.Shutdown();
    }

    private static SolidColorBrush AdapterKindBrush(AdapterKind kind) => kind switch
    {
        AdapterKind.Ethernet => new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6)),
        AdapterKind.Wifi => new SolidColorBrush(Color.FromRgb(0x8B, 0x5C, 0xF6)),
        AdapterKind.MobileUsb => new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B)),
        AdapterKind.Vpn => new SolidColorBrush(Color.FromRgb(0x10, 0xB9, 0x81)),
        _ => new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8))
    };

    private static string FormatBytes(long bytes) => bytes switch
    {
        >= 1_073_741_824 => string.Format(CultureInfo.InvariantCulture, "{0:F2} GB", bytes / 1_073_741_824.0),
        >= 1_048_576 => string.Format(CultureInfo.InvariantCulture, "{0:F1} MB", bytes / 1_048_576.0),
        >= 1024 => string.Format(CultureInfo.InvariantCulture, "{0:F0} KB", bytes / 1024.0),
        _ => string.Format(CultureInfo.InvariantCulture, "{0} B", bytes)
    };

    private sealed class ActiveAppSuggestion(string appName, string exePath, string rateText, ImageSource? icon) : INotifyPropertyChanged
    {
        private string _rateText = rateText;
        public event PropertyChangedEventHandler? PropertyChanged;

        public string AppName { get; } = appName;
        public string ExePath { get; } = exePath;
        public ImageSource? Icon { get; } = icon;
        public Visibility IconVisibility => Icon is not null ? Visibility.Visible : Visibility.Collapsed;
        public Visibility MonogramVisibility => Icon is null ? Visibility.Visible : Visibility.Collapsed;
        public string Monogram => string.IsNullOrEmpty(AppName) ? "?" : char.ToUpperInvariant(AppName[0]).ToString();
        public SolidColorBrush BadgeBackground { get; } = CreateAppBadgeBrush(appName, icon is not null);

        public string RateText
        {
            get => _rateText;
            private set
            {
                if (_rateText != value)
                {
                    _rateText = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RateText)));
                }
            }
        }

        public void UpdateRate(string next) => RateText = next;
    }

    private sealed record AppPickerItem(string Name, string ExePath, bool IsRunning, ImageSource? Icon)
    {
        public Visibility RunningBadgeVisibility => IsRunning ? Visibility.Visible : Visibility.Collapsed;
    }

    private sealed class LaneOptionViewModel
    {
        public Guid RuleId { get; }
        public NetworkAdapterInfo? Adapter { get; }
        public bool IsCombine { get; }
        public Visibility CombineIconVisibility => IsCombine ? Visibility.Visible : Visibility.Collapsed;
        public string? Tooltip { get; }
        public string Label { get; }
        public bool IsSelected { get; }
        public SolidColorBrush PillBackground { get; }
        public SolidColorBrush PillBorderBrush { get; }
        public Thickness PillBorderThickness { get; }
        public SolidColorBrush PillForeground { get; }
        public FontWeight PillFontWeight { get; }
        public SolidColorBrush CombineDot1Brush { get; }
        public SolidColorBrush CombineDot2Brush { get; }

        public LaneOptionViewModel(
            Guid ruleId,
            NetworkAdapterInfo? adapter,
            string label,
            bool selected,
            SolidColorBrush? activeBrush,
            bool isCombine = false,
            string? tooltip = null)
        {
            RuleId = ruleId;
            Adapter = adapter;
            IsCombine = isCombine;
            Tooltip = tooltip;
            Label = label;
            IsSelected = selected;
            bool dark = ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Dark;

            if (isCombine)
            {
                PillBorderThickness = new Thickness(1);
                PillFontWeight = FontWeights.SemiBold;
                if (selected)
                {
                    PillBackground = new SolidColorBrush(Color.FromRgb(0x02, 0x84, 0xC7));
                    PillBorderBrush = new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8));
                    PillForeground = new SolidColorBrush(Colors.White);
                    CombineDot1Brush = new SolidColorBrush(Colors.White);
                    CombineDot2Brush = new SolidColorBrush(Color.FromRgb(0xFD, 0xE0, 0x47));
                }
                else
                {
                    PillBackground = new SolidColorBrush(dark
                        ? Color.FromArgb(0x1A, 0x0E, 0xA5, 0xE9)
                        : Color.FromArgb(0x1F, 0x02, 0x84, 0xC7));
                    PillBorderBrush = new SolidColorBrush(dark
                        ? Color.FromArgb(0x55, 0x38, 0xBD, 0xF8)
                        : Color.FromArgb(0x66, 0x02, 0x84, 0xC7));
                    PillForeground = new SolidColorBrush(dark
                        ? Color.FromRgb(0x38, 0xBD, 0xF8)
                        : Color.FromRgb(0x03, 0x69, 0xA1));
                    CombineDot1Brush = new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8));
                    CombineDot2Brush = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
                }
                return;
            }

            SolidColorBrush accent = activeBrush ?? new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB));
            PillBackground = selected ? accent : new SolidColorBrush(Colors.Transparent);
            PillBorderBrush = new SolidColorBrush(Colors.Transparent);
            PillBorderThickness = new Thickness(0);
            PillForeground = selected
                ? new SolidColorBrush(Colors.White)
                : new SolidColorBrush(dark ? Color.FromRgb(0x9C, 0xA3, 0xAF) : Color.FromRgb(0x47, 0x55, 0x69));
            PillFontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
            CombineDot1Brush = new SolidColorBrush(Colors.Transparent);
            CombineDot2Brush = new SolidColorBrush(Colors.Transparent);
        }
    }

    private sealed class RuleViewModel : INotifyPropertyChanged
    {
        private string _liveSpeedText = "0 B/s";
        private string _speedTooltip = "↑ 0 B  ↓ 0 B";

        public event PropertyChangedEventHandler? PropertyChanged;

        public Guid Id { get; }
        public string AppName { get; }
        public string ExePath { get; }
        public ImageSource? Icon { get; }
        public Visibility IconVisibility => Icon is not null ? Visibility.Visible : Visibility.Collapsed;
        public Visibility MonogramVisibility => Icon is null ? Visibility.Visible : Visibility.Collapsed;
        public string Monogram => string.IsNullOrEmpty(AppName) ? "?" : char.ToUpperInvariant(AppName[0]).ToString();
        public SolidColorBrush BadgeBackground { get; }
        public bool IncludeChildProcesses { get; set; }
        public bool BlockOnDown { get; set; }
        public string ChildLabel { get; } = Strings.ChildShort;
        public string BlockLabel { get; } = Strings.BlockShort;
        public Visibility DownStatusVisibility { get; }
        public string DownStatusLabel { get; }
        public SolidColorBrush DownStatusBrush { get; }
        public IReadOnlyList<LaneOptionViewModel> LaneOptions { get; }

        public string LiveSpeedText
        {
            get => _liveSpeedText;
            private set
            {
                if (_liveSpeedText != value)
                {
                    _liveSpeedText = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LiveSpeedText)));
                }
            }
        }

        public string SpeedTooltip
        {
            get => _speedTooltip;
            private set
            {
                if (_speedTooltip != value)
                {
                    _speedTooltip = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SpeedTooltip)));
                }
            }
        }

        public RuleViewModel(
            AppRule rule,
            NetworkAdapterInfo? matched,
            IReadOnlyList<NetworkAdapterInfo> adapters,
            AppTrafficDto? traffic,
            int combinableCount)
        {
            Id = rule.Id;
            AppName = Path.GetFileNameWithoutExtension(rule.ExePath);
            ExePath = rule.ExePath;
            Icon = AppIconService.GetIcon(rule.ExePath);
            BadgeBackground = CreateAppBadgeBrush(AppName, Icon is not null);
            IncludeChildProcesses = rule.IncludeChildProcesses;
            BlockOnDown = rule.Fallback == FallbackBehavior.BlockApp;

            bool dark = ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Dark;
            bool isCombine = rule.Enabled && rule.Mode == RoutingMode.CombineLines;
            if (isCombine)
            {
                DownStatusVisibility = Visibility.Visible;
                if (combinableCount >= 2)
                {
                    DownStatusLabel = Strings.CombineActiveFormat.Replace("{0}", combinableCount.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
                    DownStatusBrush = new SolidColorBrush(dark ? Color.FromRgb(0x38, 0xBD, 0xF8) : Color.FromRgb(0x02, 0x84, 0xC7));
                }
                else if (combinableCount == 1)
                {
                    DownStatusLabel = Strings.CombineSingleLine;
                    DownStatusBrush = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
                }
                else
                {
                    DownStatusLabel = rule.Fallback == FallbackBehavior.BlockApp ? Strings.DownBlocked : Strings.DownUsingDefault;
                    DownStatusBrush = rule.Fallback == FallbackBehavior.BlockApp
                        ? new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44))
                        : new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
                }
            }
            else
            {
                bool down = rule.Enabled && (matched is null || !matched.IsRoutable);
                DownStatusVisibility = down ? Visibility.Visible : Visibility.Collapsed;
                DownStatusLabel = rule.Fallback == FallbackBehavior.BlockApp ? Strings.DownBlocked : Strings.DownUsingDefault;
                DownStatusBrush = rule.Fallback == FallbackBehavior.BlockApp
                    ? new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44))
                    : new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
            }

            var lanes = new List<LaneOptionViewModel>
            {
                new(rule.Id, null, Strings.LaneDefault, !rule.Enabled, new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB))),
                new(rule.Id, null, Strings.LaneCombine, isCombine, new SolidColorBrush(Color.FromRgb(0x0E, 0xA5, 0xE9)), isCombine: true, tooltip: Strings.LaneCombineTooltip)
            };
            foreach (NetworkAdapterInfo a in adapters)
            {
                bool isSel = rule.Enabled && rule.Mode == RoutingMode.SingleAdapter && matched is not null &&
                             string.Equals(a.InterfaceGuid, matched.InterfaceGuid, StringComparison.OrdinalIgnoreCase);
                lanes.Add(new LaneOptionViewModel(rule.Id, a, a.Name, isSel, AdapterKindBrush(a.Kind)));
            }
            LaneOptions = lanes;

            UpdateTraffic(traffic);
        }

        public void UpdateTraffic(AppTrafficDto? traffic)
        {
            if (traffic is null)
            {
                LiveSpeedText = "0 B/s";
                SpeedTooltip = "↑ 0 B  ↓ 0 B";
                return;
            }
            long totalRate = traffic.UploadBytesPerSec + traffic.DownloadBytesPerSec;
            LiveSpeedText = $"{FormatBytes(totalRate)}/s";
            SpeedTooltip = $"↑ {FormatBytes(traffic.UploadBytesPerSec)}/s (Total {FormatBytes(traffic.TotalUploadBytes)})  ↓ {FormatBytes(traffic.DownloadBytesPerSec)}/s (Total {FormatBytes(traffic.TotalDownloadBytes)})";
        }
    }

    private sealed class AdapterViewModel : INotifyPropertyChanged
    {
        private string _liveRate = "0 B/s";
        private string _latencyText = string.Empty;
        private Visibility _latencyVisibility = Visibility.Collapsed;
        private SolidColorBrush _latencyBrush = new(Color.FromRgb(0x22, 0xC5, 0x5E));
        private string _publicIpLabel = Strings.CheckIp;
        private Visibility _capVisibility = Visibility.Collapsed;
        private string _capText = string.Empty;
        private string _capPercentText = string.Empty;
        private double _capPercent;
        private string _capButtonLabel = Strings.CapOff;
        private SolidColorBrush _capBrush = new(Color.FromRgb(0x3B, 0x82, 0xF6));

        public event PropertyChangedEventHandler? PropertyChanged;

        private string _status;
        private SolidColorBrush _statusBrush;
        private readonly string _baseStatus;
        private readonly SolidColorBrush _baseStatusBrush;

        public string InterfaceGuid { get; }
        public string Name { get; }
        public string Description { get; }
        public AdapterKind Kind { get; }
        public bool IsRoutable { get; }
        public SolidColorBrush KindBrush { get; }
        public string IpSummary { get; }
        public string SpeedSummary { get; }

        public string Status
        {
            get => _status;
            private set { if (_status != value) { _status = value; Notify(nameof(Status)); } }
        }

        public SolidColorBrush StatusBrush
        {
            get => _statusBrush;
            private set { if (_statusBrush != value) { _statusBrush = value; Notify(nameof(StatusBrush)); } }
        }

        public string LiveRate
        {
            get => _liveRate;
            private set { if (_liveRate != value) { _liveRate = value; Notify(nameof(LiveRate)); } }
        }

        public string LatencyText
        {
            get => _latencyText;
            private set { if (_latencyText != value) { _latencyText = value; Notify(nameof(LatencyText)); } }
        }

        public Visibility LatencyVisibility
        {
            get => _latencyVisibility;
            private set { if (_latencyVisibility != value) { _latencyVisibility = value; Notify(nameof(LatencyVisibility)); } }
        }

        public SolidColorBrush LatencyBrush
        {
            get => _latencyBrush;
            private set { if (_latencyBrush != value) { _latencyBrush = value; Notify(nameof(LatencyBrush)); } }
        }

        public string PublicIpLabel
        {
            get => _publicIpLabel;
            private set { if (_publicIpLabel != value) { _publicIpLabel = value; Notify(nameof(PublicIpLabel)); } }
        }

        public Visibility CapVisibility
        {
            get => _capVisibility;
            private set { if (_capVisibility != value) { _capVisibility = value; Notify(nameof(CapVisibility)); } }
        }

        public string CapText
        {
            get => _capText;
            private set { if (_capText != value) { _capText = value; Notify(nameof(CapText)); } }
        }

        public string CapPercentText
        {
            get => _capPercentText;
            private set { if (_capPercentText != value) { _capPercentText = value; Notify(nameof(CapPercentText)); } }
        }

        public double CapPercent
        {
            get => _capPercent;
            private set { if (Math.Abs(_capPercent - value) > 0.1) { _capPercent = value; Notify(nameof(CapPercent)); } }
        }

        public string CapButtonLabel
        {
            get => _capButtonLabel;
            private set { if (_capButtonLabel != value) { _capButtonLabel = value; Notify(nameof(CapButtonLabel)); } }
        }

        public SolidColorBrush CapBrush
        {
            get => _capBrush;
            private set { if (_capBrush != value) { _capBrush = value; Notify(nameof(CapBrush)); } }
        }

        public AdapterViewModel(NetworkAdapterInfo a, AdapterTelemetryDto? tel, AdapterDataCap? cap)
        {
            InterfaceGuid = a.InterfaceGuid;
            Name = a.Name;
            string effectiveDns = RuleEvaluator.SelectAdapterDnsIPv4(a);
            Description = string.IsNullOrWhiteSpace(a.Description)
                ? $"DNS: {effectiveDns}"
                : $"{a.Description}\nDNS: {effectiveDns}";
            Kind = a.Kind;
            _baseStatus = a.Status.ToString();
            _status = _baseStatus;
            IsRoutable = a.IsRoutable;
            KindBrush = AdapterKindBrush(a.Kind);
            _baseStatusBrush = a.IsRoutable
                ? new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E))
                : new SolidColorBrush(Color.FromRgb(0x9A, 0xA3, 0xB2));
            _statusBrush = _baseStatusBrush;
            IpSummary = a.IPv4Addresses.Count > 0 ? a.IPv4Addresses[0] : "No IPv4";
            SpeedSummary = a.LinkSpeedBps > 0
                ? string.Format(CultureInfo.InvariantCulture, "{0:F0} Mbps", a.LinkSpeedBps / 1_000_000.0)
                : "-";
            UpdateTelemetry(tel, cap);
        }

        public void SetPublicIpChecking() => PublicIpLabel = "Checking...";
        public void SetPublicIpResult(string ip) => PublicIpLabel = ip;

        public void UpdateTelemetry(AdapterTelemetryDto? tel, AdapterDataCap? cap)
        {
            if (tel is null)
            {
                LiveRate = "0 B/s";
                LatencyVisibility = Visibility.Collapsed;
                Status = _baseStatus;
                StatusBrush = _baseStatusBrush;
            }
            else
            {
                if (tel.CapExceeded)
                {
                    Status = "Cap Hit";
                    StatusBrush = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44));
                }
                else if (IsRoutable && !tel.HasInternet)
                {
                    Status = "No Internet";
                    StatusBrush = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
                }
                else
                {
                    Status = _baseStatus;
                    StatusBrush = _baseStatusBrush;
                }

                LiveRate = $"{FormatBytes(tel.BytesPerSec)}/s";
                if (tel.LatencyMs >= 0)
                {
                    LatencyText = $"{tel.LatencyMs} ms";
                    LatencyBrush = tel.LatencyMs <= 80
                        ? new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E))
                        : new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
                    LatencyVisibility = Visibility.Visible;
                }
                else
                {
                    LatencyVisibility = Visibility.Collapsed;
                }
            }

            if (cap is null || cap.LimitGb <= 0)
            {
                CapVisibility = Visibility.Collapsed;
                CapButtonLabel = Strings.CapOff;
            }
            else
            {
                long usedBytes = tel is null ? 0 : Math.Max(0, tel.TotalBytes - cap.BaselineBytes);
                double usedGb = usedBytes / 1_073_741_824.0;
                double pct = Math.Min(100.0, (usedGb / cap.LimitGb) * 100.0);
                CapText = string.Format(CultureInfo.InvariantCulture, "{0:F2} / {1:F0} GB", usedGb, cap.LimitGb);
                CapPercentText = string.Format(CultureInfo.InvariantCulture, "{0:F0}%", pct);
                CapPercent = pct;
                CapBrush = pct >= 95
                    ? new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44))
                    : pct >= 80
                        ? new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B))
                        : new SolidColorBrush(Color.FromRgb(0x8B, 0x5C, 0xF6));
                CapButtonLabel = string.Format(CultureInfo.InvariantCulture, "Cap: {0:F0} GB", cap.LimitGb);
                CapVisibility = Visibility.Visible;
            }
        }

        private void Notify(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
