using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using PadinaDesign;
using PadinaKit;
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
        var failed = CheckWelcome();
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

    private static int CheckWelcome()
    {
        try
        {
            using var world = Samples.Empty();
            var app = WelcomePictures.AppFor(world);
            var usage = KitParts.CreateUsage(app, KitStore.For(app), () => new(null, false, false), world.Model);
            var now = DateTimeOffset.UtcNow;
            world.App.Start(silent: true);
            usage.Start(now.AddDays(-2));
            var attempt = usage.SendIfDueAsync(now, null);
            if (!usage.AwaitingWelcome || !attempt.IsCompletedSuccessfully || attempt.Result ||
                KitStore.For(app).Node("usage.state")?["Install"] is not null)
                throw new InvalidOperationException("Usage reporting was not held while Welcome was pending.");

            world.App.StartedAgain();
            if (!AppSettings.Load(world.Env.Paths).DidShowWelcome)
                throw new InvalidOperationException("Welcome was not recorded as shown when opened.");
            var window = WelcomeView.Window(world.App.Welcome, usage);
            window.ShowActivated = false;
            window.Show();
            try
            {
                if (!usage.AwaitingWelcome) throw new InvalidOperationException("Usage reporting was released while Welcome was open.");
                var toggle = Elements(window).OfType<CheckBox>().Single(box =>
                    AutomationProperties.GetName(box) == "Share anonymous usage data");
                if (toggle.IsChecked is not true) throw new InvalidOperationException("Welcome did not show usage reporting as on.");
                toggle.IsChecked = false;
                if (usage.Enabled) throw new InvalidOperationException("The Welcome switch did not turn usage reporting off.");
                window.Close();
                if (usage.AwaitingWelcome) throw new InvalidOperationException("Closing Welcome did not release usage reporting.");
                if (KitParts.CreateUsage(app, KitStore.For(app), () => new(null, false, false), world.Model).Enabled)
                    throw new InvalidOperationException("The Welcome usage choice was not saved.");
            }
            finally { if (window.IsVisible) window.Close(); }

            // On every screen the switch and the buttons are in view without scrolling the window.
            foreach (var (screen, room) in Screens)
            {
                PDScreen.MadeUp = room;
                var low = WelcomeView.Window(world.App.Welcome, usage);
                try
                {
                    low.ShowActivated = false;
                    low.Show();
                    for (var i = 0; i < 4; i++) low.UpdateLayout();
                    var outer = (ScrollViewer)low.Content;
                    if (outer.ScrollableHeight > 0.5)
                        throw new InvalidOperationException($"{screen}: the whole Welcome window scrolls by {outer.ScrollableHeight}.");
                    var shown = Elements(low).OfType<FrameworkElement>().Where(part => part is CheckBox or Button &&
                        AutomationProperties.GetName(part) is "Share anonymous usage data" or "Done").ToList();
                    if (shown.Count != 2) throw new InvalidOperationException($"{screen}: the switch or Done was not found.");
                    foreach (var part in shown)
                    {
                        var at = part.TransformToAncestor(outer).TransformBounds(new Rect(part.RenderSize));
                        if (at.Top < 0 || at.Bottom > outer.ActualHeight + 0.5)
                            throw new InvalidOperationException($"{screen}: {AutomationProperties.GetName(part)} at {at} in {outer.ActualHeight}.");
                    }
                }
                finally
                {
                    low.Close();
                    PDScreen.MadeUp = null;
                }
            }

            return 0;
        }
        catch (Exception e)
        {
            Console.WriteLine($"Welcome usage switch: {e}");
            return 1;
        }

        static IEnumerable<DependencyObject> Elements(DependencyObject root) =>
            LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().SelectMany(Elements).Prepend(root);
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
