using System.Windows;
using PadinaDesign;
using SessionHopper.App;
using SessionHopper.App.Screens;
using SessionHopper.App.Tests;

namespace Pictures;

/// <summary>No window is larger than the free part of its screen, and nothing in it is cut off there. Opens real windows.</summary>
internal static class WindowRooms
{
    // Work areas without the taskbar: 1920x1080 at 100, 125, 150 and 200 %, and a small laptop at 100 and 125 %.
    private static readonly (string Name, Rect Room)[] Screens =
    [
        ("100", new(0, 0, 1920, 1032)), ("125", new(0, 0, 1536, 816)), ("150", new(0, 0, 1280, 672)), ("200", new(0, 0, 960, 492)),
        ("laptop", new(0, 0, 1366, 720)), ("laptop-125", new(0, 0, 1092.8, 566.4)),
    ];

    /// <summary>How many windows failed; at 150 % each is drawn too, as large as it came out there.</summary>
    internal static int Check(string folder)
    {
        var failed = 0;
        using var world = Samples.World();
        var settings = world.App.Settings;
        foreach (var page in settings.Pages)
            failed += OnEveryScreen(folder, "settings-" + page.Title.ToLowerInvariant().Replace(' ', '-'), () =>
            {
                settings.Go(page);
                // The place from the same PC at 125 %.
                return new PDWindow(page.Title, SettingsView.Make(settings), SettingsModel.Width, 660)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = 378.4, Top = 78.4, Width = 780, Height = 660,
                };
            });
        return failed + OnEveryScreen(folder, "setup", () => new PDWindow(world.App.Setup.WindowTitle, SetupView.Make(world.App.Setup), 560, 680, resizes: false));
    }

    private static int OnEveryScreen(string folder, string name, Func<Window> make)
    {
        var failed = 0;
        foreach (var (screen, room) in Screens)
        {
            PDScreen.MadeUp = room;
            try
            {
                var window = make();
                window.ShowActivated = false;
                window.Show();
                var problems = PDScreen.Unreachable(window);
                var (width, height, title) = (window.Width, window.Height, window.Title);
                window.Close();
                foreach (var problem in problems) Console.WriteLine($"{name} at {screen}: {problem}");
                if (problems.Count > 0) failed++;
                if (screen != "150" || window.Content is not FrameworkElement page) continue;
                window.Content = null;
                PDPicture.Save(page, Path.Combine(folder, $"room-150-{name}.png"), width, height, 1.5, title, rounded: true);
            }
            catch (Exception e)
            {
                failed++;
                Console.WriteLine($"{name} at {screen}: {e}");
            }
            finally { PDScreen.MadeUp = null; }
        }
        return failed;
    }
}
