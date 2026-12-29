using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PadinaDesign;
using SessionHopper.App;
using SessionHopper.App.Screens;
using SessionHopper.App.Tests;

namespace Pictures;

/// <summary>
/// After a click on a page in the Settings sidebar nothing holds the mouse, and a screen reader can close the window. Opens a real window and
/// moves the real pointer, so it runs only where nobody works: in CI, or with SETTINGS_CLICKS=1.
/// </summary>
internal static class SidebarClicks
{
    internal static bool Wanted => Environment.GetEnvironmentVariable("CI") == "true" || Environment.GetEnvironmentVariable("SETTINGS_CLICKS") == "1";

    /// <summary>How many pages failed.</summary>
    internal static int Check()
    {
        var failed = 0;
        using var world = Samples.World();
        var settings = world.App.Settings;
        foreach (var from in settings.Pages)
            foreach (var to in settings.Pages.Where(page => page != from))
            {
                settings.Go(from);
                var window = new PDWindow(from.Title, SettingsView.Make(settings), SettingsModel.Width, 660) { Topmost = true };
                window.Show();
                window.Activate();
                Pump(150);
                var problem = Problem(window, to.Title);
                if (problem is not null)
                {
                    failed++;
                    Console.WriteLine($"sidebar click {from.Title} to {to.Title}: {problem}");
                }
                if (window.IsVisible) window.Close();
                Pump(30);
            }
        Console.WriteLine($"sidebar clicks: {failed} failed");
        return failed;
    }

    private static string? Problem(PDWindow window, string title)
    {
        var row = Under<ListBoxItem>(window).FirstOrDefault(x => AutomationProperties.GetName(x) is var name && (name == title || name.StartsWith(title + ", ", StringComparison.Ordinal)));
        if (row is null) return "no such row";
        var point = row.PointToScreen(new Point(row.ActualWidth / 2, row.ActualHeight / 2));
        SetCursorPos((int)point.X, (int)point.Y);
        Pump(40);
        Button(Down);
        Button(Up);
        Pump(400);
        if (window.Title != title) return $"the page is {window.Title}";
        var held = Mouse.Captured is { } by ? by.GetType().Name + " " + AutomationProperties.GetName((DependencyObject)by) : null;
        var native = GetCapture();
        // As a screen reader does it: from outside the window's own thread.
        var handle = new WindowInteropHelper(window).Handle;
        var close = Task.Run(() => ((WindowPattern)AutomationElement.FromHandle(handle).GetCurrentPattern(WindowPattern.Pattern)).Close());
        for (var i = 0; i < 30 && window.IsVisible; i++) Pump(50);
        var closed = !window.IsVisible;
        return held is null && native == 0 && closed ? null
            : $"held by {held ?? "nobody"}, window with the mouse {native:x} of {handle:x}, closed from outside: {closed}{(close.IsFaulted ? ", " + close.Exception!.InnerException!.Message : "")}";
    }

    private static IEnumerable<T> Under<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var deeper in Under<T>(child)) yield return deeper;
        }
    }

    private static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(milliseconds), DispatcherPriority.Background, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }

    private const uint Down = 0x2, Up = 0x4;

    private static void Button(uint what)
    {
        var input = new Input { Type = 0, Mouse = new MouseInput { Flags = what } };
        if (SendInput(1, ref input, Marshal.SizeOf<Input>()) != 1) throw new InvalidOperationException("Windows took no click");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input { public uint Type; public MouseInput Mouse; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput { public int X, Y; public uint Data, Flags, Time; public nint Extra; }

    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, ref Input input, int size);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern nint GetCapture();
}
