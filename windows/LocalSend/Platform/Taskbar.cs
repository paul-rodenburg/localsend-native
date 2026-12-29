using System.Runtime.InteropServices;

namespace LocalSend;

/// <summary>Shows progress in the taskbar button of the window.</summary>
internal sealed class Taskbar(nint window)
{
    private readonly ITaskbarList3? taskbar = Create();

    public void Clear() => taskbar?.SetProgressState(window, State.None);

    public void ShowProgress(double progress)
    {
        taskbar?.SetProgressState(window, State.Normal);
        taskbar?.SetProgressValue(window, (ulong)(progress * 1000), 1000);
    }

    private static ITaskbarList3? Create()
    {
        try
        {
            var taskbar = (ITaskbarList3)new TaskbarList();
            taskbar.HrInit();
            return taskbar;
        }
        catch (COMException e)
        {
            // There is no taskbar, for example with another shell.
            Log.Warning("The taskbar is not available", e);
            return null;
        }
    }

    private enum State { None = 0, Indeterminate = 1, Normal = 2, Error = 4 }

    [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
    private class TaskbarList;

    [ComImport, Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3
    {
        void HrInit();
        void AddTab(nint window);
        void DeleteTab(nint window);
        void ActivateTab(nint window);
        void SetActiveAlt(nint window);
        void MarkFullscreenWindow(nint window, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
        void SetProgressValue(nint window, ulong completed, ulong total);
        void SetProgressState(nint window, State state);
    }
}
