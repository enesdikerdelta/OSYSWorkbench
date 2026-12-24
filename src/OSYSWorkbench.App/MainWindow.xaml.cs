using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using OSYSWorkbench.App.Features;
using OSYSWorkbench.App.Services;
using OSYSWorkbench.Core.Models;
using OSYSWorkbench.Core.Services;
using Velopack;

namespace OSYSWorkbench.App;

public partial class MainWindow : Window
{
    private readonly SettingsStore settingsStore;
    private readonly CheckpointStore checkpoints;
    private readonly ChangeBuildService builds;
    private readonly FeatureCatalog features = FeatureCatalog.CreateDefault();
    private readonly UpdateChecker updates = new();
    private readonly Brush ivory;
    private readonly Brush dust;
    private readonly Brush lamp;
    private readonly Brush transparent = Brushes.Transparent;
    private readonly DispatcherTimer refreshTimer = new();

    private WorkbenchSettings settings;
    private RepositorySummary? selectedRepository;
    private string configuration = "Release";
    private string? since;
    private UpdateInfo? pendingUpdate;
    private FileSystemWatcher? branchWatcher;
    private IReadOnlyList<string> branches = [];
    private bool building;
    private CancellationTokenSource? buildCancellation;
    private bool updatingBranches;
    private readonly Brush selectedBrush;
    private readonly Brush plateBrush;
    private readonly Brush lineBrush;
    private bool logOpen = true;
    private double logHeight = 180;
    private readonly Dictionary<string, string> lastLogs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Brush success;
    private ProjectRow[] projectRows = [];
    private string projectFilter = "all";
    private readonly HashSet<string> lastFailed = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> lastSkipped = new(StringComparer.OrdinalIgnoreCase);
    private ChangePreview? currentPreview;

    public MainWindow(SettingsStore settingsStore, CheckpointStore checkpoints, ChangeBuildService builds)
    {
        this.settingsStore = settingsStore;
        this.checkpoints = checkpoints;
        this.builds = builds;
        settings = settingsStore.Load();
        configuration = settings.DefaultConfiguration;
        InitializeComponent();

        ivory = (Brush)FindResource("IvoryBrush");
        dust = (Brush)FindResource("DustBrush");
        lamp = (Brush)FindResource("LampBrush");
        selectedBrush = (Brush)FindResource("SelectedBrush");
        plateBrush = (Brush)FindResource("PlateBrush");
        lineBrush = (Brush)FindResource("LineBrush");
        success = (Brush)FindResource("SuccessBrush");

        refreshTimer.Tick += async (_, _) => await RefreshBranchIfChangedAsync();
        Activated += async (_, _) => await RefreshBranchIfChangedAsync();
        Closed += (_, _) =>
        {
            refreshTimer.Stop();
            branchWatcher?.Dispose();
        };

        Loaded += async (_, _) =>
        {
            await RefreshShellAsync();
            await CheckForUpdatesAsync();
        };
    }

    private async Task RefreshShellAsync()
    {
        settings = settingsStore.Load();
        configuration = settings.DefaultConfiguration;
        FillSettingsForm();
        ConfigureWatchers();

        if (string.IsNullOrWhiteSpace(settings.RepositoriesFolder))
        {
            FirstLaunchPanel.Visibility = Visibility.Visible;
            WorkspacePanel.Visibility = Visibility.Collapsed;
            return;
        }

        FirstLaunchPanel.Visibility = Visibility.Collapsed;
        WorkspacePanel.Visibility = Visibility.Visible;
        await LoadRepositoriesAsync();
        if (selectedRepository is not null)
        {
            await LoadPreviewAsync();
        }
    }

    private void FillSettingsForm()
    {
        RepositoriesFolderBox.Text = settings.RepositoriesFolder;
        ClientBinBox.Text = settings.ClientBin;
        ServerBinBox.Text = settings.ServerBin;
        ArtifactFolderBox.Text = settings.ArtifactFolder;
        MsBuildPathBox.Text = settings.MsBuildPath;
        RefreshSecondsBox.Text = settings.RefreshSeconds.ToString();
        WatchBranchBox.IsChecked = settings.WatchBranchChanges;
        OpenArtifactsBox.IsChecked = settings.OpenArtifactsAfterBuild;
        HighlightDefaultConfiguration();
    }

    private void ConfigureWatchers()
    {
        refreshTimer.Stop();
        branchWatcher?.Dispose();
        branchWatcher = null;

        if (!settings.WatchBranchChanges)
        {
            return;
        }

        refreshTimer.Interval = TimeSpan.FromSeconds(Math.Max(1, settings.RefreshSeconds));
        refreshTimer.Start();
        ArmBranchWatcher();
    }

    private void ArmBranchWatcher()
    {
        branchWatcher?.Dispose();
        branchWatcher = null;
        if (selectedRepository is null)
        {
            return;
        }

        string? gitDir = GitService.ResolveGitDirectory(selectedRepository.Path);
        if (gitDir is null || !Directory.Exists(gitDir))
        {
            return;
        }

        branchWatcher = new FileSystemWatcher(gitDir)
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.DirectoryName,
            IncludeSubdirectories = true,
            EnableRaisingEvents = true
        };
        branchWatcher.Changed += OnGitChanged;
        branchWatcher.Created += OnGitChanged;
        branchWatcher.Renamed += OnGitChanged;
    }

    private void OnGitChanged(object sender, FileSystemEventArgs e)
    {
        bool relevant = e.Name is not null &&
            (e.Name.Contains("HEAD", StringComparison.OrdinalIgnoreCase) ||
             e.Name.Contains("refs", StringComparison.OrdinalIgnoreCase));
        if (!relevant)
        {
            return;
        }

        Dispatcher.BeginInvoke(async () => await RefreshBranchIfChangedAsync());
    }

    private async Task RefreshBranchIfChangedAsync()
    {
        if (building || selectedRepository is null || !settings.WatchBranchChanges)
        {
            return;
        }

        try
        {
            string? branch = await builds.GetCurrentBranchAsync(selectedRepository.Path, CancellationToken.None);
            if (string.Equals(branch, selectedRepository.Branch, StringComparison.Ordinal))
            {
                return;
            }

            since = null;
            await LoadRepositoriesAsync();
            await LoadPreviewAsync();
        }
        catch
        {
            // A checkout in progress can briefly make HEAD unreadable.
        }
    }

    private async Task LoadRepositoriesAsync()
    {
        try
        {
            IReadOnlyList<RepositorySummary> repositories = await builds.ListRepositoriesAsync(CancellationToken.None);
            RepositoryList.ItemsSource = repositories
                .Select(repository => new RepositoryRow(
                    repository,
                    selectedRepository is not null &&
                    string.Equals(repository.Path, selectedRepository.Path, StringComparison.OrdinalIgnoreCase),
                    selectedBrush,
                    plateBrush,
                    lamp,
                    lineBrush))
                .ToArray();

            if (selectedRepository is not null)
            {
                selectedRepository = repositories.FirstOrDefault(repository =>
                    string.Equals(repository.Path, selectedRepository.Path, StringComparison.OrdinalIgnoreCase))
                    ?? selectedRepository;
            }
        }
        catch (Exception exception)
        {
            StageMessage.Text = exception.Message;
        }
    }

    private async void Repository_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: RepositoryRow row })
        {
            return;
        }

        selectedRepository = row.Summary;
        since = null;
        ArmBranchWatcher();
        ShowChanges();
        await LoadRepositoriesAsync();
        await LoadPreviewAsync();
    }

    private async Task LoadPreviewAsync()
    {
        if (selectedRepository is null)
        {
            return;
        }

        EmptyStage.Visibility = Visibility.Collapsed;
        ChangeStage.Visibility = Visibility.Visible;
        SettingsStage.Visibility = Visibility.Collapsed;
        RepositoryTitle.Text = selectedRepository.Name;
        HeadText.Text = GitService.ShortCommit(selectedRepository.Head);
        LastBuiltText.Text = selectedRepository.LastBuiltCommit is null
            ? "none"
            : GitService.ShortCommit(selectedRepository.LastBuiltCommit);

        try
        {
            await LoadBranchesAsync();
            ChangePreview current = await builds.PreviewAsync(selectedRepository.Path, since, CancellationToken.None);
            RenderPreview(current);
        }
        catch (Exception exception)
        {
            StageMessage.Text = exception.Message;
            CommitList.ItemsSource = null;
            ProjectList.ItemsSource = null;
        }
    }

    private async Task LoadBranchesAsync()
    {
        if (selectedRepository is null)
        {
            return;
        }

        branches = await builds.ListBranchesAsync(selectedRepository.Path, CancellationToken.None);
        updatingBranches = true;
        BranchCombo.ItemsSource = branches;
        BranchCombo.SelectedItem = branches.FirstOrDefault(branch =>
            string.Equals(branch, selectedRepository.Branch, StringComparison.Ordinal));
        updatingBranches = false;
    }

    private void RenderPreview(ChangePreview current)
    {
        HeadText.Text = GitService.ShortCommit(current.Head);
        LastBuiltText.Text = current.LastBuiltCommit is null
            ? "none"
            : GitService.ShortCommit(current.LastBuiltCommit);
        SincePanel.Visibility = current.NeedsStartDate ? Visibility.Visible : Visibility.Collapsed;
        StageMessage.Text = current.CheckpointWarning
            ?? (current.CaughtUp ? "Caught up." : current.NeedsStartDate
                ? "Choose a start date for the first build on this branch."
                : $"{current.Commits.Count} commit(s) since the last build.");

        int toBuild = current.Projects.Count(project => project.Affected);
        PhaseText.Text = current.CaughtUp ? "READY" : current.NeedsStartDate ? "SETUP" : "SYNC";
        StatusText.Text = current.CaughtUp
            ? "Nothing to build."
            : current.NeedsStartDate
                ? "Choose a start date for the first build on this branch."
                : $"{toBuild} project(s) to build · {current.Commits.Count} commit(s)";

        RepositoryTitle.Text = selectedRepository?.Name ?? current.Repository;
        BuildButton.Style = (Style)FindResource(current.CaughtUp || current.NeedsStartDate ? "QuietButton" : "LampButton");

        CommitList.ItemsSource = current.Commits.Select(commit => new CommitRow(
            commit.CommittedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm"),
            commit.Message,
            commit.ShortSha)).ToArray();

        currentPreview = current;
        projectRows = current.Projects.Select(project =>
        {
            bool failed = lastFailed.Contains(project.Name);
            bool skipped = lastSkipped.Contains(project.Name);
            string reason = failed ? "failed" : skipped ? "skipped" : project.Reason;
            return new ProjectRow(
                project.Name,
                project.Path,
                project.SolutionName ?? "Other",
                reason,
                failed || skipped || project.Affected ? lamp : transparent,
                failed || skipped ? (Brush)FindResource("EmberBrush")
                    : project.Reason.StartsWith("modified", StringComparison.Ordinal) ? lamp
                    : project.Affected ? ivory
                    : success);
        }).ToArray();
        ApplyProjectFilter();
        RenderGraph(current);

        HighlightConfiguration();
        HighlightFilter();
    }

    private void ApplyProjectFilter()
    {
        ProjectList.ItemsSource = projectFilter switch
        {
            "build" => projectRows.Where(row => row.Reason is not "up to date").ToArray(),
            "failed" => projectRows.Where(row => row.Reason is "failed" or "skipped").ToArray(),
            _ => projectRows
        };
    }

    private void RenderGraph(ChangePreview current)
    {
        if (selectedRepository is null)
        {
            GraphList.ItemsSource = null;
            return;
        }

        ProjectGraphSnapshot snapshot = builds.BuildGraph(selectedRepository.Path);
        string[] affected = current.Projects.Where(project => project.Affected).Select(project => project.Path).ToArray();
        if (affected.Length == 0)
        {
            GraphList.ItemsSource = new[] { "No projects to build." };
            return;
        }

        GraphList.ItemsSource = affected.Select(path =>
        {
            string name = Path.GetFileNameWithoutExtension(path);
            string[] dependencies = snapshot.Dependencies.TryGetValue(path, out HashSet<string>? deps)
                ? deps
                    .Where(dependency => affected.Contains(dependency, StringComparer.OrdinalIgnoreCase))
                    .Select(dependency => Path.GetFileNameWithoutExtension(dependency))
                    .OrderBy(dependency => dependency, StringComparer.OrdinalIgnoreCase)
                    .ToArray()
                : [];
            return dependencies.Length == 0
                ? name
                : $"{name}  ←  {string.Join(", ", dependencies)}";
        }).ToArray();
    }

    private void FilterAll_Click(object sender, RoutedEventArgs e)
    {
        projectFilter = "all";
        ApplyProjectFilter();
        HighlightFilter();
    }

    private void FilterBuild_Click(object sender, RoutedEventArgs e)
    {
        projectFilter = "build";
        ApplyProjectFilter();
        HighlightFilter();
    }

    private void FilterFailed_Click(object sender, RoutedEventArgs e)
    {
        projectFilter = "failed";
        ApplyProjectFilter();
        HighlightFilter();
    }

    private void HighlightFilter()
    {
        FilterAllButton.BorderBrush = projectFilter == "all" ? lamp : lineBrush;
        FilterBuildButton.BorderBrush = projectFilter == "build" ? lamp : lineBrush;
        FilterFailedButton.BorderBrush = projectFilter == "failed" ? lamp : lineBrush;
    }

    private void ProjectList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (currentPreview is null || selectedRepository is null || ProjectList.SelectedItem is not ProjectRow row)
        {
            return;
        }

        ProjectGraphSnapshot snapshot = builds.BuildGraph(selectedRepository.Path);
        string[] dependencies = snapshot.Dependencies.TryGetValue(row.Path, out HashSet<string>? deps)
            ? deps.Select(path => Path.GetFileNameWithoutExtension(path)).OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray()
            : [];
        string[] dependents = snapshot.Dependents.TryGetValue(row.Path, out HashSet<string>? users)
            ? users.Select(path => Path.GetFileNameWithoutExtension(path)).OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray()
            : [];
        GraphList.ItemsSource = new[]
        {
            row.Name,
            "depends on: " + (dependencies.Length == 0 ? "none" : string.Join(", ", dependencies)),
            "used by: " + (dependents.Length == 0 ? "none" : string.Join(", ", dependents))
        };
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5)
        {
            Build_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && building)
        {
            Stop_Click(sender, e);
            e.Handled = true;
        }
    }

    private async void BranchCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updatingBranches || building || selectedRepository is null || BranchCombo.SelectedItem is not string branch)
        {
            return;
        }

        if (string.Equals(branch, selectedRepository.Branch, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            await builds.CheckoutAsync(selectedRepository.Path, branch, CancellationToken.None);
            since = null;
            await LoadRepositoriesAsync();
            await LoadPreviewAsync();
        }
        catch (Exception exception)
        {
            StageMessage.Text = exception.Message;
            await LoadBranchesAsync();
        }
    }

    private async void ApplySince_Click(object sender, RoutedEventArgs e)
    {
        since = SinceBox.Text.Trim();
        await LoadPreviewAsync();
    }

    private async void Build_Click(object sender, RoutedEventArgs e)
    {
        if (selectedRepository is null || building)
        {
            return;
        }

        building = true;
        buildCancellation = new CancellationTokenSource();
        BuildButton.IsEnabled = false;
        StopButton.IsEnabled = true;
        OpenLog();
        LogBox.Clear();
        lastLogs.Clear();
        lastFailed.Clear();
        lastSkipped.Clear();
        PhaseText.Text = "BUILD";
        StatusText.Text = "Building…";

        try
        {
            var progress = new Progress<BuildProgress>(item =>
            {
                if (item.Succeeded is null)
                {
                    if (!string.IsNullOrWhiteSpace(item.Message))
                    {
                        StatusText.Text = item.Message;
                    }

                    return;
                }

                if (item.ProjectName is null)
                {
                    return;
                }

                if (!string.IsNullOrWhiteSpace(item.LogLine))
                {
                    lastLogs[item.ProjectName] = item.LogLine;
                }

                string result = item.Message == "SKIPPED" ? "SKIPPED" : item.Succeeded == true ? "SUCCESS" : "FAILED";
                if (result == "FAILED")
                {
                    lastFailed.Add(item.ProjectName);
                }
                else if (result == "SKIPPED")
                {
                    lastSkipped.Add(item.ProjectName);
                }

                LogBox.AppendText($"{item.ProjectName}: {result}{Environment.NewLine}");
                LogBox.ScrollToEnd();
            });

            BuildOutcome outcome = await builds.BuildAsync(
                selectedRepository.Path,
                configuration,
                since,
                progress,
                buildCancellation.Token);

            bool builtAnything = outcome.SuccessfulProjects.Count > 0 || outcome.FailedProjects.Count > 0;
            if (!builtAnything && outcome.Succeeded)
            {
                LogBox.AppendText(outcome.Summary + Environment.NewLine);
                PhaseText.Text = "READY";
                StatusText.Text = "Nothing to build.";
            }
            else
            {
                LogBox.AppendText(outcome.FailedProjects.Count == 0 ? "SUCCESS" : "FAILED");
                LogBox.AppendText(Environment.NewLine);
                PhaseText.Text = outcome.FailedProjects.Count == 0 ? "READY" : "FAILED";
                StatusText.Text = outcome.FailedProjects.Count == 0 ? "Build succeeded." : "Build failed.";
            }

            if (builtAnything &&
                outcome.Succeeded &&
                settings.OpenArtifactsAfterBuild &&
                !string.IsNullOrWhiteSpace(outcome.OutputDirectory) &&
                Directory.Exists(outcome.OutputDirectory))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", outcome.OutputDirectory) { UseShellExecute = true });
            }

            await LoadRepositoriesAsync();
            await LoadPreviewAsync();
        }
        catch (OperationCanceledException)
        {
            LogBox.AppendText("STOPPED" + Environment.NewLine);
            PhaseText.Text = "STOPPED";
            StatusText.Text = "Build stopped.";
        }
        catch (Exception exception)
        {
            LogBox.AppendText(exception.Message + Environment.NewLine);
        }
        finally
        {
            building = false;
            buildCancellation?.Dispose();
            buildCancellation = null;
            BuildButton.IsEnabled = true;
            StopButton.IsEnabled = false;
        }
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        buildCancellation?.Cancel();
        StopButton.IsEnabled = false;
        StatusText.Text = "Stopping…";
    }

    private void ProjectList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ProjectList.SelectedItem is not ProjectRow row)
        {
            return;
        }

        if (!lastLogs.TryGetValue(row.Name, out string? path) || !File.Exists(path))
        {
            StatusText.Text = "No log for this project yet.";
            return;
        }

        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    private void ToggleLog_Click(object sender, RoutedEventArgs e)
    {
        if (logOpen)
        {
            CloseLog();
        }
        else
        {
            OpenLog();
        }
    }

    private void OpenLog()
    {
        logOpen = true;
        LogRow.Height = new GridLength(logHeight);
        LogSplitter.Visibility = Visibility.Visible;
        LogBox.Visibility = Visibility.Visible;
        LogDrawer.Visibility = Visibility.Visible;
    }

    private void MinimizeLog_Click(object sender, RoutedEventArgs e)
    {
        if (LogRow.ActualHeight > 60)
        {
            logHeight = LogRow.ActualHeight;
        }

        logOpen = true;
        LogRow.Height = new GridLength(42);
        LogSplitter.Visibility = Visibility.Collapsed;
        LogBox.Visibility = Visibility.Collapsed;
    }

    private void CloseLog_Click(object sender, RoutedEventArgs e) => CloseLog();

    private void CloseLog()
    {
        if (LogRow.ActualHeight > 60)
        {
            logHeight = LogRow.ActualHeight;
        }

        logOpen = false;
        LogRow.Height = new GridLength(0);
        LogSplitter.Visibility = Visibility.Collapsed;
        LogDrawer.Visibility = Visibility.Collapsed;
    }

    private void LogHeader_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            if (LogRow.ActualHeight <= 60)
            {
                OpenLog();
            }
            else
            {
                MinimizeLog_Click(sender, e);
            }
        }
    }

    private void Debug_Click(object sender, RoutedEventArgs e)
    {
        configuration = "Debug";
        HighlightConfiguration();
    }

    private void Release_Click(object sender, RoutedEventArgs e)
    {
        configuration = "Release";
        HighlightConfiguration();
    }

    private void DefaultRelease_Click(object sender, RoutedEventArgs e)
    {
        configuration = "Release";
        HighlightDefaultConfiguration();
    }

    private void DefaultDebug_Click(object sender, RoutedEventArgs e)
    {
        configuration = "Debug";
        HighlightDefaultConfiguration();
    }

    private void HighlightDefaultConfiguration()
    {
        DefaultReleaseButton.BorderBrush = configuration == "Release" ? lamp : (Brush)FindResource("LineBrush");
        DefaultDebugButton.BorderBrush = configuration == "Debug" ? lamp : (Brush)FindResource("LineBrush");
    }

    private void HighlightConfiguration()
    {
        DebugButton.BorderBrush = configuration == "Debug" ? lamp : (Brush)FindResource("LineBrush");
        ReleaseButton.BorderBrush = configuration == "Release" ? lamp : (Brush)FindResource("LineBrush");
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        await LoadRepositoriesAsync();
        if (selectedRepository is not null)
        {
            await LoadPreviewAsync();
        }
    }

    private async void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        string? folder = PickFolder("Where are your repositories?");
        if (folder is null)
        {
            return;
        }

        settings.RepositoriesFolder = folder;
        RepositoriesFolderBox.Text = folder;
        settingsStore.Save(settings);
        selectedRepository = null;
        ShowChanges();
        await RefreshShellAsync();
    }

    private void BrowseClient_Click(object sender, RoutedEventArgs e) => BrowseInto(ClientBinBox, "Client bin");

    private void BrowseServer_Click(object sender, RoutedEventArgs e) => BrowseInto(ServerBinBox, "Server bin");

    private void BrowseArtifacts_Click(object sender, RoutedEventArgs e) => BrowseInto(ArtifactFolderBox, "Artifact folder");

    private void BrowseMsBuild_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "MSBuild",
            Filter = "MSBuild|MSBuild.exe|Programs|*.exe"
        };
        if (dialog.ShowDialog() == true)
        {
            MsBuildPathBox.Text = dialog.FileName;
        }
    }

    private void BrowseInto(TextBox box, string title)
    {
        string? folder = PickFolder(title);
        if (folder is not null)
        {
            box.Text = folder;
        }
    }

    private static string? PickFolder(string title)
    {
        var dialog = new OpenFolderDialog { Title = title };
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }

    private async void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        settings.RepositoriesFolder = RepositoriesFolderBox.Text.Trim();
        settings.ClientBin = ClientBinBox.Text.Trim();
        settings.ServerBin = ServerBinBox.Text.Trim();
        settings.ArtifactFolder = ArtifactFolderBox.Text.Trim();
        settings.MsBuildPath = MsBuildPathBox.Text.Trim();
        settings.DefaultConfiguration = configuration == "Debug" ? "Debug" : "Release";
        settings.WatchBranchChanges = WatchBranchBox.IsChecked == true;
        settings.OpenArtifactsAfterBuild = OpenArtifactsBox.IsChecked == true;
        settings.RefreshSeconds = int.TryParse(RefreshSecondsBox.Text.Trim(), out int seconds) ? Math.Max(1, seconds) : 3;
        settingsStore.Save(settings);
        await RefreshShellAsync();
        ShowSettings();
    }

    private async void ResetSettings_Click(object sender, RoutedEventArgs e)
    {
        string folder = settings.RepositoriesFolder;
        settings = new WorkbenchSettings { RepositoriesFolder = folder };
        settingsStore.Save(settings);
        await RefreshShellAsync();
        ShowSettings();
    }

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
    {
        string folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OSYSWorkbench");
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo("explorer.exe", folder) { UseShellExecute = true });
    }

    private void ShowChanges_Click(object sender, RoutedEventArgs e) => ShowChanges();

    private void ShowSettings_Click(object sender, RoutedEventArgs e) => ShowSettings();

    private void ShowSettings()
    {
        if (string.IsNullOrWhiteSpace(settings.RepositoriesFolder) && string.IsNullOrWhiteSpace(RepositoriesFolderBox.Text))
        {
            return;
        }

        FirstLaunchPanel.Visibility = Visibility.Collapsed;
        WorkspacePanel.Visibility = Visibility.Visible;
        EmptyStage.Visibility = Visibility.Collapsed;
        ChangeStage.Visibility = Visibility.Collapsed;
        SettingsStage.Visibility = Visibility.Visible;
        FillSettingsForm();
        _ = features.Features;
    }

    private void ShowChanges()
    {
        SettingsStage.Visibility = Visibility.Collapsed;
        if (selectedRepository is null)
        {
            ChangeStage.Visibility = Visibility.Collapsed;
            EmptyStage.Visibility = Visibility.Visible;
        }
        else
        {
            EmptyStage.Visibility = Visibility.Collapsed;
            ChangeStage.Visibility = Visibility.Visible;
        }
    }

    private async Task CheckForUpdatesAsync()
    {
        pendingUpdate = await updates.CheckAsync();
        if (pendingUpdate is null)
        {
            return;
        }

        UpdateButton.Content = "Update to " + pendingUpdate.TargetFullRelease.Version;
        UpdateButton.Visibility = Visibility.Visible;
    }

    private async void UpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (pendingUpdate is null)
        {
            return;
        }

        UpdateButton.IsEnabled = false;
        UpdateButton.Content = "Updating…";
        try
        {
            await updates.ApplyAsync(pendingUpdate);
        }
        catch (Exception exception)
        {
            UpdateButton.IsEnabled = true;
            UpdateButton.Content = exception.Message;
        }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private sealed class RepositoryRow
    {
        public RepositoryRow(
            RepositorySummary summary,
            bool selected,
            Brush selectedBackground,
            Brush idleBackground,
            Brush selectedBorder,
            Brush idleBorder)
        {
            Summary = summary;
            RowBackground = selected ? selectedBackground : idleBackground;
            RowBorder = selected ? selectedBorder : idleBorder;
        }

        public RepositorySummary Summary { get; }
        public Brush RowBackground { get; }
        public Brush RowBorder { get; }
        public string Name => Summary.Name;
        public string Meta
        {
            get
            {
                string branch = Summary.Branch ?? "detached";
                string head = string.IsNullOrWhiteSpace(Summary.Head) ? "--------" : GitService.ShortCommit(Summary.Head);
                return $"{branch}  ·  {head}  ·  {Summary.StatusMessage}";
            }
        }
    }

    private sealed record CommitRow(string When, string Message, string Sha);

    private sealed record ProjectRow(string Name, string Path, string Solution, string Reason, Brush Rail, Brush NameBrush);
}
