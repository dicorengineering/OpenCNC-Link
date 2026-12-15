using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OpenCnc.Infrastructure;

namespace OpenCnc.Desktop;

internal partial class CncDestinationPicker : Window
{
    private readonly INativeProgramBrowser browser;
    private readonly bool allowControlFolder;
    private readonly string folderLabel;
    private string currentFolder;
    private string? parentFolder;
    private CancellationTokenSource? loading;
    private bool closeAfterLoad;
    private bool updatingFolder;
    private readonly Func<string, Task>? saveDefault;

    public string? DestinationFolder { get; private set; }
    public string? SavedDefault { get; private set; }

    public CncDestinationPicker(INativeProgramBrowser browser, string machine, string sourceFile, string initialFolder,
        bool allowControlFolder, string folderLabel = "CNC folder", string? savedDefault = null, Func<string, Task>? saveDefault = null)
    {
        this.browser = browser;
        this.allowControlFolder = allowControlFolder;
        this.folderLabel = folderLabel;
        this.saveDefault = saveDefault;
        SavedDefault = savedDefault;
        currentFolder = initialFolder;
        InitializeComponent();
        Title = $"Send program to {machine}";
        Width = Math.Min(Width, SystemParameters.WorkArea.Width - 24);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 24);
        SourceFile.Text = sourceFile;
        SourceFile.ToolTip = sourceFile;
        FolderPath.Text = initialFolder;
        DefaultButton.Visibility = SavedFolder.Visibility = saveDefault == null ? Visibility.Collapsed : Visibility.Visible;
        CreateFolderButton.Visibility = browser is INativeProgramDirectoryEditor ? Visibility.Visible : Visibility.Collapsed;
        UpdateActions();
        NativeWindowFrame.ConfigureDialog(this);
        Loaded += async (_, _) => await BrowseAsync(initialFolder);
    }

    private async Task BrowseAsync(string folder)
    {
        if (loading != null) return;
        using var request = new CancellationTokenSource();
        loading = request;
        ControlFolderButton.Visibility = Visibility.Collapsed;
        Status.Text = $"Reading {folderLabel}…";
        UpdateActions();
        string? requestedParent = null;
        try
        {
            requestedParent = browser.ParentFolder(folder);
            var entries = await browser.ListDirectoryAsync(folder, request.Token);
            if (request.IsCancellationRequested) return;

            currentFolder = folder;
            parentFolder = requestedParent;
            FolderPath.Text = folder;
            var choices = new List<FolderChoice> { new("Current folder", folder) };
            choices.AddRange(entries.Where(entry => entry.IsDirectory && entry.CanOpen)
                .Select(entry => new FolderChoice(entry.Name, entry.FullPath)));
            Folders.ItemsSource = choices;
            Folders.SelectedIndex = 0;
            Status.Text = choices.Count == 1 ? "No subfolders available." : "";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Status.Text = ex.Message;
            if (Folders.Items.Count > 0) Folders.SelectedIndex = 0;
            else
            {
                // Let the operator navigate out of an unavailable starting folder.
                parentFolder = requestedParent;
                if (allowControlFolder && parentFolder == null) ControlFolderButton.Visibility = Visibility.Visible;
            }
        }
        finally
        {
            loading = null;
            if (closeAfterLoad) _ = Dispatcher.BeginInvoke(new Action(Close));
            else UpdateActions();
        }
    }

    private void UpdateActions()
    {
        var selection = Folders.SelectedItem as FolderChoice;
        bool ready = loading == null && !updatingFolder;
        Folders.IsEnabled = ready;
        RefreshButton.IsEnabled = ready;
        UpButton.IsEnabled = ready && parentFolder != null;
        OpenButton.IsEnabled = ready && selection != null && selection.Path != currentFolder;
        SendButton.IsEnabled = ready && selection != null;
        DefaultButton.IsEnabled = ready && selection != null && selection.Path != SavedDefault;
        CreateFolderButton.IsEnabled = ready && Folders.Items.Count > 0 && browser is INativeProgramDirectoryEditor editor
            && editor.CanCreateFolder(currentFolder);
        ControlFolderButton.IsEnabled = ready;
        SavedFolder.Text = string.IsNullOrWhiteSpace(SavedDefault) ? "Default destination is unset." : $"Saved default: {SavedDefault}";
        DestinationPath.Text = selection?.Path ?? "";
    }

    private void SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateActions();

    private async void Refresh(object sender, RoutedEventArgs e) => await BrowseAsync(currentFolder);

    private async void GoUp(object sender, RoutedEventArgs e)
    {
        if (parentFolder is { } parent) await BrowseAsync(parent);
    }

    private Task OpenSelectionAsync() => OpenButton.IsEnabled && Folders.SelectedItem is FolderChoice choice
        ? BrowseAsync(choice.Path)
        : Task.CompletedTask;

    private async void OpenFolder(object sender, RoutedEventArgs e) => await OpenSelectionAsync();

    private async void OpenFromRow(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(Folders, e.OriginalSource as DependencyObject) is DataGridRow)
            await OpenSelectionAsync();
    }

    private async void OnFolderKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await OpenSelectionAsync();
    }

    private void Confirm(object sender, RoutedEventArgs e)
    {
        if (loading != null || updatingFolder || Folders.SelectedItem is not FolderChoice choice) return;
        DestinationFolder = choice.Path;
        DialogResult = true;
    }

    private async void SaveDefault(object sender, RoutedEventArgs e)
    {
        if (!DefaultButton.IsEnabled || saveDefault == null || Folders.SelectedItem is not FolderChoice choice) return;
        updatingFolder = true;
        UpdateActions();
        try
        {
            // Verify a child folder before making it the starting point for future sessions.
            if (choice.Path != currentFolder) await browser.ListDirectoryAsync(choice.Path, CancellationToken.None);
            await saveDefault(choice.Path);
            SavedDefault = choice.Path;
            Status.Text = "Default saved for this machine.";
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { updatingFolder = false; UpdateActions(); }
    }

    private async void CreateFolder(object sender, RoutedEventArgs e)
    {
        if (!CreateFolderButton.IsEnabled || browser is not INativeProgramDirectoryEditor editor) return;
        string? name = TextPrompt.Ask("New CNC folder", $"Name for a new folder\n\n{currentFolder}", "", "Create folder", owner: this);
        if (name == null) return;

        updatingFolder = true;
        UpdateActions();
        string? created = null;
        try { created = await editor.CreateFolderAsync(currentFolder, name.Trim(), CancellationToken.None); }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { updatingFolder = false; UpdateActions(); }
        if (created != null) await BrowseAsync(created);
    }

    private void UseControlFolder(object sender, RoutedEventArgs e) => DialogResult = true;

    protected override void OnClosing(CancelEventArgs e)
    {
        if (updatingFolder) e.Cancel = true;
        if (loading != null)
        {
            e.Cancel = true;
            closeAfterLoad = true;
            loading.Cancel();
        }
        base.OnClosing(e);
    }

    private sealed record FolderChoice(string Name, string Path);
}
