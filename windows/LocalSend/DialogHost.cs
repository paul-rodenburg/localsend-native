using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LocalSend;

/// <summary>Shows dialogs, of which only one can be open at a time. A dialog on top of another one hides that until it is closed.</summary>
internal sealed class DialogHost(FrameworkElement root)
{
    private sealed class Entry(ContentDialog dialog)
    {
        public ContentDialog Dialog { get; } = dialog;
        public bool Suspended { get; set; }
        public TaskCompletionSource<ContentDialogResult> Result { get; } = new();
    }

    private readonly List<Entry> entries = [];
    private Entry? visible;

    public bool IsOpen => visible != null;

    public Task<ContentDialogResult> Show(ContentDialog dialog)
    {
        var entry = new Entry(dialog);
        entries.Add(entry);
        Update();
        return entry.Result.Task;
    }

    /// <summary>Closes a dialog that is no longer needed, also while another one hides it.</summary>
    public void Close(ContentDialog dialog)
    {
        if (entries.Find(e => e.Dialog == dialog) is not { } entry) return;
        entries.Remove(entry);
        entry.Result.TrySetResult(ContentDialogResult.None);
        Update();
    }

    private void Update()
    {
        var wanted = entries.LastOrDefault();
        if (wanted == visible) return;
        if (visible != null)
        {
            // Continues when it is closed.
            visible.Suspended = true;
            visible.Dialog.Hide();
        }
        else if (root.XamlRoot == null)
        {
            // The window was not visible yet.
            void OnLoaded(object sender, RoutedEventArgs e)
            {
                root.Loaded -= OnLoaded;
                Update();
            }
            root.Loaded += OnLoaded;
        }
        else Open(wanted!).Forget();
    }

    private async Task Open(Entry entry)
    {
        visible = entry;
        entry.Suspended = false;
        entry.Dialog.XamlRoot = root.XamlRoot;
        entry.Dialog.RequestedTheme = root.ActualTheme;
        entry.Dialog.FlowDirection = root.FlowDirection;
        var result = await entry.Dialog.ShowAsync();
        visible = null;
        if (!entry.Suspended)
        {
            entries.Remove(entry);
            entry.Result.TrySetResult(result);
        }
        Update();
    }
}
