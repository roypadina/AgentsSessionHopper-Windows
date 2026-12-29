using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using PadinaDesign;
using PadinaKit;
using SessionHopper.App.Screens;
using static PadinaDesign.PD;

namespace SessionHopper.App;

/// <summary>The Windows tour and its pictures, in the order of GuideContent.swift.</summary>
internal static class GuidePages
{
    internal static readonly IReadOnlyList<GuidePage> Tour = GuideText.Tour.Select(page => new GuidePage
    {
        Id = page.Id,
        Introduced = "1.0",
        Title = page.Title,
        Text = page.Text,
        Picture = page.Picture,
        Art = () => Picture(page.Id),
    }).ToArray();

    // What's New starts with the second public Windows version.
    internal static readonly IReadOnlyList<GuidePage> News = [];

    private static FrameworkElement Picture(string id)
    {
        var art = id switch
        {
            "menu-bar" => Tray(),
            "profiles" or "profile-file" => Profiles(),
            "start" => Terminal(),
            "confirm" => Panel(GuideSamples.Make(workOnly: true, ask: true)),
            "alert-styles" => AlertStyles(),
            "full" => ExtraUsage(),
            "sessions" => Sessions(),
            _ => throw new ArgumentOutOfRangeException(nameof(id), id, "Unknown guide page"),
        };
        // Drawn at its real size, then made smaller as a whole: nothing in it is cut.
        var frame = new Viewbox
        {
            Child = art, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(18, 14, 18, 14),
            IsHitTestVisible = false, Focusable = false,
        };
        TextElement.SetFontFamily(frame, PDFont.TextFamily);
        TextElement.SetFontSize(frame, PDFont.Body.Size);
        KeyboardNavigation.SetTabNavigation(frame, KeyboardNavigationMode.None);
        KeyboardNavigation.SetControlTabNavigation(frame, KeyboardNavigationMode.None);
        KeyboardNavigation.SetDirectionalNavigation(frame, KeyboardNavigationMode.None);
        frame.PreviewGotKeyboardFocus += (_, e) => e.Handled = true;
        return frame;
    }

    private static FrameworkElement Tray()
    {
        var app = GuideSamples.Make();
        var icon = new Image { Source = TrayArtwork.Draw(app.Tray.Icon, 48), Width = 32, Height = 32, HorizontalAlignment = HorizontalAlignment.Center };
        // Set the tooltip beside the icon so its words are visible without pointing.
        var tip = Box(Text(app.Tray.Tip.Replace(" · ", "\n", StringComparison.Ordinal), PDFont.Small, wrap: true),
            PDColor.Window, PDRadius.Card, 7, 6, PDColor.Stroke);
        return H(14, Panel(app), new Border
        {
            Width = 134, Child = V(6, icon, tip), VerticalAlignment = VerticalAlignment.Center,
        });
    }

    private static FrameworkElement Panel(HopperApp app)
    {
        var panel = (DockPanel)PanelView.Make(app.Panel);
        // The art has room for every row, so it needs less space around them and no scrolling.
        var scroll = (PDScroll)panel.Children[^1];
        ((FrameworkElement)scroll.Content).Margin = new Thickness(10, 2, 10, 2);
        scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        var face = Box(panel, PDColor.Window, PDRadius.Card, stroke: PDColor.Stroke);
        face.Width = PanelModel.Width;
        return face;
    }

    private static FrameworkElement Profiles()
    {
        var pane = (PDPane)ProfilesView.Make(GuideSamples.Make().Settings.Profiles);
        // The page describes the list here, so leave the Settings caption and outside gutters out of the picture.
        var layout = (PDStack)pane.Content;
        var content = (PDStack)layout.Children[0];
        content.Children[0].Visibility = Visibility.Collapsed;
        layout.Margin = new Thickness(0);
        pane.Width = 486;
        pane.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        return pane;
    }

    private static FrameworkElement Terminal()
    {
        var words = Text("""
            PS C:\Projects\app> sessionhopper
            [sessionhopper] starting on personal (42%)

            PS C:\Projects\api> sessionhopper -P work
            [sessionhopper] starting on work (31%)
            """, PDFont.Body with { Mono = true });
        words.Foreground = new SolidColorBrush(Color.FromRgb(241, 241, 241));
        var terminal = new Border
        {
            Child = words, Background = new SolidColorBrush(Color.FromRgb(28, 28, 28)),
            Padding = new Thickness(16), CornerRadius = new CornerRadius(PDRadius.Card), Width = 466,
        };
        return terminal;
    }

    private static FrameworkElement AlertStyles()
    {
        var app = GuideSamples.Make();
        var snapshot = app.Model.Snapshot;
        var now = snapshot.Now;
        FrameworkElement Row(AlertKind kind, string cases, string title, string detail, string profile = "work", string? to = null)
        {
            var item = Popups.Item(new AlertRecord(Popups.Raw(kind), profile, title, detail, to),
                null, now, snapshot.Config, Popups.UsageOf(snapshot));
            var view = PopupView.Make(new(item.Key, kind.DefaultStyle, item.Content, item.PinnedOpen));
            if (view is Grid room && room.Children[0] is Border card)
            {
                // Without the transparent window around it, which is as high as the open pop-up.
                room.Children.Remove(card);
                card.Margin = new Thickness(0);
                view = card;
            }
            view.HorizontalAlignment = HorizontalAlignment.Left;
            view.VerticalAlignment = VerticalAlignment.Center;
            var words = V(2, Text(cases, PDFont.Title, wrap: true), Text(kind.DefaultStyle.ToString(), PDFont.Meta, PDColor.SecondaryInk));
            words.Width = 170;
            words.VerticalAlignment = VerticalAlignment.Center;
            return H(12, words, view);
        }

        return V(16,
            Row(AlertKind.Switched, "Moves, warnings, limits, no room", "Work → Team", "The session continues on Team.", to: "team"),
            Row(AlertKind.Warmup, "Warm-up", "Warm-up: Personal", "Its 5-hour window started.", profile: "personal"),
            Row(AlertKind.Paid, "Paid usage", "Work → OpenRouter (pay per use)", "The session now runs on OpenRouter, billed per token."));
    }

    private static FrameworkElement ExtraUsage()
    {
        var page = GuideSamples.Make().Settings.ExtraUsage;
        FrameworkElement Group(SettingGroup group, double width)
        {
            // The two groups are side by side and the page copy explains why they matter.
            SettingGroup[] groups = [new(group.Title, (string?)null, group.Lines.ToArray())];
            var view = SettingLines.Groups(page, () => groups, null);
            view.Width = width;
            return view;
        }

        return H(10, Group(page.Groups[0], 288), Group(page.Groups[1], 196));
    }

    private static FrameworkElement Sessions()
    {
        var app = GuideSamples.Make();
        var menu = app.Panel.SessionsMenu("work");
        var panel = Panel(GuideSamples.Make(workOnly: true));
        panel.HorizontalAlignment = HorizontalAlignment.Left;
        // The open menus in the picture are drawn from the real entries without opening another window.
        var submenu = Menu(menu[2].Items!).Margin(0, 26);
        submenu.VerticalAlignment = VerticalAlignment.Top;
        return V(4, panel, H(4, Menu(menu, selected: 2), submenu).Margin(26));
    }

    private static FrameworkElement Menu(IReadOnlyList<MenuEntry> menu, int selected = -1)
    {
        var rows = menu.Select((item, index) => item.IsSeparator
            ? (UIElement)new Border { Height = 1 }.Color(Border.BackgroundProperty, PDColor.Stroke).Margin(4, 2)
            : Box(Fill(Text(item.Title, PDFont.Small), right: item.Items is null ? null : Text("›", PDFont.Small).Margin(12, 0)),
                index == selected ? PDColor.AccentPale : PDColor.Surface, PDRadius.Quote, 8, 3));
        var face = Box(V(0, [.. rows]), PDColor.Surface, PDRadius.Card, 4, 4, PDColor.Stroke);
        face.VerticalAlignment = VerticalAlignment.Top;
        return face;
    }
}
