// SPDX-License-Identifier: MPL-2.0
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Worksheet.Core;
using Worksheet.Desktop.ViewModels;
using Worksheet.Desktop.Views;
using Worksheet.Mcp;
using Worksheet.Storage;

namespace Worksheet.Desktop;

/// <summary>Composition only: the parts are built here and nothing else lives here.</summary>
public sealed class App : Application
{
    private const string InstanceName = "Worksheet.SingleInstance";

    /// <summary>
    /// The name macOS knows this program by. Avalonia passes <see cref="Application.Name"/> to
    /// <c>NSProcessInfo.processName</c> and to the name LaunchServices shows, and starts from
    /// "Avalonia Application" — the toolkit's name, not the program's, which is what Activity
    /// Monitor and the application menu would otherwise say. The bundle says the same in
    /// <c>packaging/macos/Info.plist.in</c>.
    /// </summary>
    public App() => Name = "Worksheet.net";

    private LocalLedger? _local;
    private MainWindow? _window;
    private AuditWindow? _audit;
    private SingleInstance? _instance;
    private McpHttpHost? _mcp;
    private SettingsResolver? _resolver;
    private ResolvedSettings? _resolved;
    private WeeklyBackups? _backups;
    private DispatcherTimer? _backupPoll;
    private TrayHost? _tray;
    private string? _mcpProblem;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (TryBecomeTheOnlyInstance())
            {
                Start(desktop);
            }
            else
            {
                // The store is single-writer, so a second copy would fail on the lock anyway; it
                // asks the copy that is running for its window instead, and leaves.
                SingleInstance.Summon(InstanceName);
                desktop.Shutdown();
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private bool TryBecomeTheOnlyInstance()
    {
        _instance = SingleInstance.TryAcquire(InstanceName);

        if (_instance is null)
        {
            return false;
        }

        // Raised on a pool thread, so the window is raised where windows live.
        _instance.Summoned += (_, _) => Dispatcher.UIThread.Post(ShowWindow);

        return true;
    }

    private void Start(IClassicDesktopStyleApplicationLifetime desktop)
    {
        // Closing the window must not end the process: only the tray decides that.
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        desktop.Exit += (_, _) => Release();

        _resolver = new SettingsResolver(
            LocalLedger.DefaultDirectory,
            Environment.GetEnvironmentVariable,
            new AppSettings(McpSettings.DefaultPort, LocalLedger.SnapshotEveryChanges));
        _resolved = _resolver.Resolve();

        _local = LocalLedger.Open(policy: SnapshotPolicy.EveryChanges(_resolved.Values.SnapshotEvery));
        var day = new DayViewModel(_local);
        day.Screens = new WindowScreens(ShowSettings, ShowManage, ShowConnect, ShowAudit, OpenDataFolder);
        _window = new MainWindow { DataContext = day };

        // Being looked at again is what re-reads the clock: a window left open overnight must not
        // go on saying "Today" about the day it was showing when it was last touched.
        _window.Activated += (_, _) => CurrentDay?.ReviewToday();

        _window.CloseProcedure = new ClosingProcedure(
            () => _resolver?.HasShownCloseNotice ?? true,
            ShowCloseNotice);
        desktop.MainWindow = _window;

        // The same list for both surfaces: the menu-bar icon and the Dock icon of macOS.
        var actions = new MenuActions(
            ShowWindow: ShowWindow,
            Connect: ShowConnect,
            Settings: ShowSettings,
            Manage: ShowManage,
            Audit: ShowAudit,
            OpenDataFolder: OpenDataFolder,
            Quit: () => Quit(desktop));

        _tray = TrayHost.Attach(this, actions);
        DockHost.Attach(this, actions);

        ListenForSummons(_window);
        StartMcp(day, _local);
        StartWeeklyBackups(_local);

        // A binary started from a terminal is not a bundle, so macOS does not bring it forward.
        _window.Show();
        _window.Activate();
    }

    private DayViewModel? CurrentDay => _window?.DataContext as DayViewModel;

    /// <summary>
    /// Answers the platform's own summons — the Dock icon with no window on screen, or the
    /// application brought back to the front — because the menu-bar icon must not be the only way
    /// in. Only the macOS backend has such a lifetime, so every other platform simply has nobody
    /// to listen to.
    /// </summary>
    private void ListenForSummons(Window window)
    {
        if (TryGetFeature(typeof(IActivatableLifetime)) is not IActivatableLifetime lifetime)
        {
            return;
        }

        var summons = new ApplicationSummons(
            window,
            () => CurrentDay?.ReviewToday(),
            () => _tray?.Put());

        // The activation is raised on a native callback, not on the thread windows live on.
        lifetime.Activated += (_, args) => Dispatcher.UIThread.Post(() => summons.Handle(args));
    }

    /// <summary>
    /// Copies the journal once for every week that closed, keeping four. The week is noticed by a poll
    /// rather than a midnight alarm — the application may be running for days, or may not be running
    /// at midnight at all — and the copy is taken on this thread, where the ledger's one writer is.
    /// </summary>
    private void StartWeeklyBackups(LocalLedger local)
    {
        _backups = new WeeklyBackups(local.Folder, local.CopyTo, () => DateTimeOffset.Now);
        _backups.Take();

        _backupPoll = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        _backupPoll.Tick += (_, _) => _backups?.Take();
        _backupPoll.Start();
    }

    /// <summary>
    /// Starts the MCP server on the loopback. Every call is run on the UI thread, because the ledger
    /// has one writer and the windows are reading the same fold. A port someone else holds is said in
    /// the window, and the application keeps working without its server.
    /// </summary>
    private void StartMcp(DayViewModel day, LocalLedger local)
    {
        var settings = CurrentMcpSettings();

        _mcp?.Dispose();
        _mcp = null;
        _mcpProblem = null;

        if (!settings.Enabled)
        {
            return;
        }

        var toolkit = new SerialToolkit(
            new WorksheetTools(local.Ledger),
            work => Dispatcher.UIThread.Invoke(work));

        _mcp = McpHttpHost.TryStart(new McpServer(toolkit), settings.Port, out var problem);

        _mcpProblem = problem;

        if (problem is not null)
        {
            day.Say($"{problem} Choose another port in Settings.", isProblem: true);
        }
    }

    private McpSettings CurrentMcpSettings() => new(_resolved?.Values.McpPort ?? McpSettings.DefaultPort);

    /// <summary>Opens the window that says what to paste into a client, and whether the server is up.</summary>
    private void ShowConnect()
    {
        var settings = CurrentMcpSettings();
        var status = settings.Enabled
            ? _mcpProblem ?? $"Listening on {settings.Url}."
            : "The MCP server is off. Set a port in Settings to turn it on.";

        var window = new ConnectWindow
        {
            DataContext = new ConnectViewModel(settings, status, isProblem: _mcpProblem is not null),
        };

        Dialog.ShowOver(window, _window);
    }

    /// <summary>Opens the knobs: the port the server listens on, and how often the fold is rewritten.</summary>
    private void ShowSettings()
    {
        if (_resolver is null)
        {
            return;
        }

        var window = new SettingsWindow
        {
            DataContext = new SettingsViewModel(_resolver, LocalLedger.DefaultDirectory),
            Applied = ApplySettings,
        };

        Dialog.ShowOver(window, _window);
    }

    /// <summary>Opens the catalogue: what is in use, and the four decisions a person makes about it.</summary>
    private void ShowManage()
    {
        if (_local is null)
        {
            return;
        }

        var model = new ManageViewModel(_local.Ledger);
        var window = new ManageWindow { DataContext = model };

        window.Closed += (_, _) => model.Dispose();

        Dialog.ShowOver(window, _window);
    }

    /// <summary>
    /// Opens the journal as an audit: what the file holds, filterable by any word in it, with one
    /// change opened over the list when it is double clicked.
    /// </summary>
    private void ShowAudit()
    {
        if (_local is null)
        {
            return;
        }

        var model = new AuditViewModel(_local.Blobs, _local.Ledger)
        {
            Open = row => Dialog.ShowOver(new BlobWindow { DataContext = new BlobViewModel(row) }, _audit),
        };

        var window = new AuditWindow { DataContext = model };
        _audit = window;

        window.Closed += (_, _) =>
        {
            model.Dispose();
            _audit = null;
        };

        Dialog.ShowOver(window, _window);
    }

    /// <summary>
    /// Applies what can be applied while the window runs: the MCP port, by starting the server again
    /// on the new one. The snapshot interval is read when the ledger is opened, which is the next start.
    /// </summary>
    private void ApplySettings()
    {
        if (_resolver is null || _resolved is null)
        {
            return;
        }

        var port = _resolved.Values.McpPort;

        _resolved = _resolver.Resolve();

        if (_resolved.Values.McpPort != port && CurrentDay is { } day && _local is { } local)
        {
            StartMcp(day, local);
        }
    }

    private void ShowWindow()
    {
        if (_window is null)
        {
            return;
        }

        // The application may have been running since yesterday, and the window is about to be
        // looked at: today is read from the clock again before the first frame of it is drawn.
        CurrentDay?.ReviewToday();

        _window.Show();
        _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    /// <summary>Shows the journal in the file manager: the folder exists once a ledger was opened.</summary>
    private static void OpenDataFolder()
    {
        var directory = LocalLedger.DefaultDirectory;

        Directory.CreateDirectory(directory);
        Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true });
    }

    private void Quit(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (_window is not null)
        {
            _window.AllowClose = true;
        }

        desktop.Shutdown();
    }

    /// <summary>
    /// The first time the window is put aside: say that the day keeps counting and where the icon
    /// is. Told once, because a notice that repeats itself is one nobody reads. Nothing is offered
    /// here but the answer that keeps the day going — quitting lives in the tray's menu.
    /// </summary>
    private void ShowCloseNotice(Window window)
    {
        var notice = new CloseNoticeWindow { DataContext = new CloseNoticeViewModel() };

        notice.Closed += (_, _) =>
        {
            if (notice.DoNotTellAgain)
            {
                _resolver?.RememberCloseNotice();
            }

            window.Hide();
        };

        Dialog.ShowOver(notice, window);
    }

    private void Release()
    {
        CurrentDay?.Dispose();
        _backupPoll?.Stop();
        _backupPoll = null;
        _backups = null;
        _mcp?.Dispose();
        _mcp = null;
        _local?.Dispose();
        _instance?.Dispose();
    }
}
