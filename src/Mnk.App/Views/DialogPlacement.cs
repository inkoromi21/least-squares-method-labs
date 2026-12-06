using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Mnk.App.Views;

internal static class DialogPlacement
{
    private const uint NearestMonitor = 2;
    private const uint KeepWindowSizeOrderAndActivation = 0x0001 | 0x0004 | 0x0010;

    public static void KeepOnOwnerMonitor(Window dialog)
    {
        dialog.SourceInitialized += (_, _) =>
        {
            if (dialog.Owner is not { } owner)
            {
                return;
            }

            nint ownerHandle = new WindowInteropHelper(owner).Handle;
            nint monitor = MonitorFromWindow(ownerHandle, NearestMonitor);
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (monitor == 0 || !GetMonitorInfo(monitor, ref info)
                || PresentationSource.FromVisual(owner)?.CompositionTarget is not { } target)
            {
                return;
            }

            NativeRect workArea = info.WorkArea;
            Vector workSize = target.TransformFromDevice.Transform(
                new Vector(workArea.Right - workArea.Left, workArea.Bottom - workArea.Top));

            dialog.MaxWidth = Math.Min(dialog.MaxWidth, workSize.X);
            dialog.MaxHeight = Math.Min(dialog.MaxHeight, workSize.Y);

            nint dialogHandle = new WindowInteropHelper(dialog).Handle;
            dialog.Loaded += (_, _) => ConstrainPosition(dialogHandle, workArea);
            dialog.SizeChanged += (_, _) =>
            {
                if (dialog.IsLoaded)
                {
                    ConstrainPosition(dialogHandle, workArea);
                }
            };
        };
    }

    private static void ConstrainPosition(nint window, NativeRect workArea)
    {
        if (!GetWindowRect(window, out NativeRect bounds))
        {
            return;
        }

        int lastLeft = Math.Max(workArea.Left, workArea.Right - (bounds.Right - bounds.Left));
        int lastTop = Math.Max(workArea.Top, workArea.Bottom - (bounds.Bottom - bounds.Top));
        int left = Math.Clamp(bounds.Left, workArea.Left, lastLeft);
        int top = Math.Clamp(bounds.Top, workArea.Top, lastTop);
        if (left != bounds.Left || top != bounds.Top)
        {
            _ = SetWindowPos(window, 0, left, top, 0, 0, KeepWindowSizeOrderAndActivation);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect MonitorArea;
        public NativeRect WorkArea;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", ExactSpelling = true)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out NativeRect bounds);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
}
