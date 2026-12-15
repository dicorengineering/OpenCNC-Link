using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace OpenCnc.Desktop;

public partial class MainWindow
{
    private NotepadPlusPlusEditor.Session? embeddedSession;
    private NotepadPlusPlusHost? editorHost;
    private Window? editorPopout;
    private bool editorAcceptPending;

    private async Task ShowEditorAsync(NotepadPlusPlusEditor.Session session, bool popout)
    {
        if (embeddedSession == session && editorHost != null)
        {
            session.Parked = false;
            SyncEditorTransferCopy(session);
            if (popout && editorPopout == null) await PlaceEditorAsync(session, popout: true);
            else if (editorPopout != null) ActivateEditorPopout();
            else ShowEditorWorkspace();
            return;
        }

        if (embeddedSession != session) LeaveEmbeddedEditor();
        var window = await NotepadPlusPlusEditor.WaitForWindowAsync(session);
        if (window == 0) throw new InvalidOperationException("The bundled editor did not open a window.");
        if (session.Window == 0)
        {
            NotepadPlusPlusHost.BringForward(window);
            throw new InvalidOperationException("The editor controls could not load. Notepad++ opened in its own window.");
        }

        EditorDocument.Text = $"{System.IO.Path.GetFileName(session.Program.Path)} · {session.Profile.Name}";
        SyncEditorTransferCopy(session);
        if (embeddedSession != session)
        {
            embeddedSession = session;
            session.Process.Exited += EmbeddedEditorExited;
            session.Process.EnableRaisingEvents = true;
        }
        await PlaceEditorAsync(session, popout);
    }

    private void SyncEditorTransferCopy(NotepadPlusPlusEditor.Session session)
    {
        EditorMessage.Text = ReadTransferCopy(session) is not { } text || notepadPlusPlus.UpdateDraftFromTransfer(session, text) ? ""
            : "The transfer copy has newer quick edits.";
    }

    private async Task DockEditorAsync(NotepadPlusPlusEditor.Session session)
    {
        editorHost = new NotepadPlusPlusHost();
        NativeEditorArea.Content = editorHost;
        await Dispatcher.InvokeAsync(EditorWorkspace.UpdateLayout, DispatcherPriority.Loaded);
        if (embeddedSession == session && editorHost?.Dock(session.Window) == true)
        {
            session.Parked = false;
            return;
        }
        LeaveEmbeddedEditor();
        if (session.Process.HasExited) throw new InvalidOperationException("The editor closed before it could open.");
        session.Parked = false;
        NotepadPlusPlusHost.BringForward(session.Window);
        throw new InvalidOperationException("Windows could not embed the editor. Notepad++ opened in its own window.");
    }

    private void EmbeddedEditorExited(object? sender, EventArgs e) => _ = Dispatcher.BeginInvoke(() =>
    {
        if (embeddedSession?.Process == sender) LeaveEmbeddedEditor();
    });

    private void UndockEditor()
    {
        if (editorHost == null) return;
        editorHost.Detach(show: false);
        NativeEditorArea.Content = null;
        editorHost.Dispose();
        editorHost = null;
    }

    private void LeaveEmbeddedEditor()
    {
        if (embeddedSession is { } session)
        {
            session.Process.Exited -= EmbeddedEditorExited;
            session.Parked = true;
        }
        embeddedSession = null;
        editorAcceptPending = false;
        HideEditorWorkspace();
    }

    private void ParkAcceptedEditor(NotepadPlusPlusEditor.Session session)
    {
        session.Parked = true;
        if (embeddedSession == session) HideEditorWorkspace();
        else NotepadPlusPlusHost.Hide(session.Window);
    }

    private void HideEditorWorkspace()
    {
        EditorWorkspace.Visibility = Visibility.Collapsed;
        TransferWorkspace.Visibility = Visibility.Visible;
        if (editorPopout == null && embeddedSession != null) return;
        UndockEditor();
        if (editorPopout is not { } popup) return;

        ((ContentControl)EditorWorkspace.Parent).Content = null;
        WorkspaceRoot.Children.Add(EditorWorkspace);
        editorPopout = null;
        popup.Close();
    }

    private void ShowEditorWorkspace()
    {
        EditorWorkspace.Visibility = Visibility.Visible;
        TransferWorkspace.Visibility = Visibility.Collapsed;
    }

    private async void ToggleEditorPopout(object sender, RoutedEventArgs e)
    {
        if (embeddedSession is not { } session || editorBridgeBusy || editorAcceptPending) return;
        await RunEditorBridgeAsync(() => PlaceEditorAsync(session, popout: editorPopout == null));
    }

    private async Task PlaceEditorAsync(NotepadPlusPlusEditor.Session session, bool popout)
    {
        if (popout)
        {
            UndockEditor();
            var content = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
            var popup = new Window
            {
                Title = "Program editor · OpenCNC Link",
                Icon = Icon,
                FontFamily = FontFamily,
                FontSize = FontSize,
                Width = Math.Min(1180, SystemParameters.WorkArea.Width),
                Height = Math.Min(760, SystemParameters.WorkArea.Height),
                MinWidth = 640, MinHeight = 340,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                Content = content
            };
            popup.SetResourceReference(BackgroundProperty, "Background");
            popup.SetResourceReference(ForegroundProperty, "Text");
            popup.Closing += (_, args) =>
            {
                if (editorPopout != popup) return;
                args.Cancel = true;
                if (!editorBridgeBusy) _ = Dispatcher.BeginInvoke(BackToTransfer);
            };
            NativeWindowFrame.Configure(popup);
            WorkspaceRoot.Children.Remove(EditorWorkspace);
            content.Content = EditorWorkspace;
            editorPopout = popup;
            TransferWorkspace.Visibility = Visibility.Visible;
            EditorWorkspace.Visibility = Visibility.Visible;
            popup.Show();
        }
        else
        {
            if (editorPopout != null) HideEditorWorkspace();
            ShowEditorWorkspace();
        }
        await DockEditorAsync(session);
        if (popout) ActivateEditorPopout();
    }

    private void ActivateEditorPopout()
    {
        if (editorPopout is not { } popup) return;
        if (popup.WindowState == WindowState.Minimized) popup.WindowState = WindowState.Normal;
        popup.Activate();
        // Reparenting the native editor can give focus back to the transfer window.
        Dispatcher.BeginInvoke(() =>
        {
            if (editorPopout == popup && popup.IsVisible) popup.Activate();
        }, DispatcherPriority.Input);
    }

    private void BackFromEditor(object sender, RoutedEventArgs e) => BackToTransfer();

    private void BackToTransfer()
    {
        if (embeddedSession is { } session) session.Parked = true;
        HideEditorWorkspace();
        Activate();
        FocusProgramEditor();
    }

    private void AcceptEditorDraft(object sender, RoutedEventArgs e)
    {
        if (embeddedSession is not { } session || editorAcceptPending) return;
        editorAcceptPending = notepadPlusPlus.RequestAccept(session);
        EditorMessage.Text = editorAcceptPending ? "Accepting draft…" : "The editor is unavailable.";
        RefreshEmbeddedButtons();
    }

    private void OpenEditorMenu(object sender, RoutedEventArgs e)
    {
        if (embeddedSession is not { } session || e.Source is not MenuItem item) return;
        int index = EditorMenus.Items.IndexOf(item);
        if (index >= 0)
            notepadPlusPlus.RequestMenu(session, index, item.PointToScreen(new Point(0, item.ActualHeight)));
    }

    private void OnEditorMenuKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Down || e.Source is not MenuItem) return;
        OpenEditorMenu(sender, e);
        e.Handled = true;
    }

    private void EditorAcceptFailed(NotepadPlusPlusEditor.Session session, string message)
    {
        if (session == embeddedSession)
        {
            editorAcceptPending = false;
            EditorMessage.Text = message;
            RefreshEmbeddedButtons();
        }
        else vm.ShowError(message);
    }

    private void RefreshEmbeddedButtons()
    {
        bool linked = !editorBridgeBusy && embeddedSession != null;
        EditorPopOut.Content = editorPopout == null ? "Pop out" : "Embed editor";
        EditorPopOut.IsEnabled = EditorMenus.IsEnabled = EditorAccept.IsEnabled = linked && !editorAcceptPending;
        EditorBack.IsEnabled = linked;
    }

    private void OnEditorWorkspaceKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.Enter or Key.O) e.Handled = true;
    }
}
