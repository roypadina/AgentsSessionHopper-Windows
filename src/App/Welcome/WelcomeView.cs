using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PadinaDesign;
using PadinaKit;
using static PadinaDesign.PD;

namespace SessionHopper.App.Screens;

/// <summary>What the welcome window shows.</summary>
internal static class WelcomeView
{
    internal const double Width = 480;

    internal static PDWindow Window(WelcomeModel model, UsageData usage)
    {
        var sheet = Make(model, usage);
        var window = new PDWindow(model.WindowTitle, sheet, Width);
        // The window scrolls as a whole when the screen is too low: the part above the switch and buttons gives up that height instead.
        var outer = (ScrollViewer)window.Content;
        var body = (ScrollViewer)((Border)((PDSetupSheet)sheet).Children[^1]).Child;
        outer.ScrollChanged += (_, _) =>
        {
            if (outer.ScrollableHeight > 0.5) body.MaxHeight = Math.Max(0, body.ActualHeight - outer.ScrollableHeight);
        };
        model.Finished += window.Close;
        window.Activated += (_, _) => model.WindowActivated();
        window.Closed += (_, _) =>
        {
            model.Finished -= window.Close;
            usage.AwaitingWelcome = false;
        };
        return window;
    }

    internal static FrameworkElement Make(WelcomeModel model, UsageData usage)
    {
        var support = Box(Fill(V(2,
            Text(model.SupportTitle, PDFont.Title, wrap: true),
            Text(model.SupportText, PDFont.Small, PDColor.SecondaryInk, wrap: true)),
            right: new Border { Child = SettingLines.Button(model.Support), VerticalAlignment = VerticalAlignment.Center }.Margin(12, 0, 0, 0)),
            PDColor.Surface, PDRadius.Card, 12, 12, PDColor.Stroke);
        var icon = new Image { Source = PDLook.AppIcon, Width = 56, Height = 56, VerticalAlignment = VerticalAlignment.Top };
        var heading = Fill(V(4, Text(model.Title, PDFont.Sentence with { Size = 18 }, wrap: true).Heading(1),
            Text(model.Text, PDFont.Body, PDColor.SecondaryInk, wrap: true)), left: icon.Margin(0, 0, 12, 0));
        var words = V(16, heading, V(16, [.. model.Rows.Select(Row)]), support,
            SettingLines.Line(model.OpenAtSignIn, checkBox: true)).Margin(24, 24, 24, 0);
        var body = new ScrollViewer { Content = words, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        var setup = new PDFlow(8, SettingLines.Button(model.SetUp));
        var done = SettingLines.Button(model.Close);
        KeyboardNavigation.SetTabIndex(setup, 0);
        KeyboardNavigation.SetTabIndex(done, 1);
        KeyboardNavigation.SetTabNavigation(setup, KeyboardNavigationMode.Local);
        KeyboardNavigation.SetTabNavigation(done, KeyboardNavigationMode.Local);

        var sheet = new PDSetupSheet("", "", body, [done], leading: setup);
        sheet.Children[0].Visibility = Visibility.Collapsed;
        ((Border)sheet.Children[1]).Padding = new Thickness(24, 16, 24, 24);
        ((Border)sheet.Children[^1]).Padding = new Thickness(0);
        // The usage switch stays with the buttons, under what scrolls: whoever can press one has had it on screen.
        Border? pinned = null;
        if (UsageSettings.WelcomeGroup(usage, "Settings › General › Usage Data") is { } share)
        {
            pinned = new Border { Child = share, Padding = new Thickness(24, 16, 24, 0) };
            DockPanel.SetDock(pinned, Dock.Bottom);
            sheet.Children.Insert(sheet.Children.Count - 1, pinned);
        }
        SheetKeys(sheet, model.Close);
        if (pinned is not null)
        {
            // The keyboard goes through what is read first, then the switch, then the buttons.
            KeyboardNavigation.SetTabNavigation(pinned, KeyboardNavigationMode.Local);
            KeyboardNavigation.SetTabIndex(pinned, 1);
            KeyboardNavigation.SetTabIndex(sheet.Children[1], 2);
        }
        return sheet;
    }

    private static FrameworkElement Row(WelcomeRow row) => Fill(
        V(2, Text(row.Title, PDFont.Title, wrap: true), Marked(row.Text, PDFont.Body, PDColor.SecondaryInk, wrap: true)),
        left: new PDSign(Look.Colour(Role.News), Look.Glyph(row.Symbol), 28).Margin(0, 0, 12, 0));

    internal static void SheetKeys(PDSetupSheet sheet, Press close)
    {
        // The sheet lays out its footer before its body, so set their keyboard order explicitly.
        KeyboardNavigation.SetTabNavigation(sheet.Children[^1], KeyboardNavigationMode.Local);
        KeyboardNavigation.SetTabIndex(sheet.Children[^1], 0);
        KeyboardNavigation.SetTabNavigation(sheet.Children[1], KeyboardNavigationMode.Local);
        KeyboardNavigation.SetTabIndex(sheet.Children[1], 1);
        sheet.KeyDown += (_, e) =>
        {
            if (!close.Enabled || e.Key is not (Key.Enter or Key.Escape) || Keyboard.Modifiers != ModifierKeys.None) return;
            e.Handled = true;
            _ = close.Run();
        };
    }
}
