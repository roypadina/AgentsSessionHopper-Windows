using System.Windows;
using System.Windows.Controls;
using PadinaDesign;
using PadinaKit;

namespace SessionHopper.App.Screens;

/// <summary>The About page of the Settings.</summary>
internal static class AboutView
{
    internal static UIElement Make(AboutPage model, Updater? updater)
    {
        var buttons = new PDFlow(8, SettingLines.Button(model.About), SettingLines.Button(model.Welcome), SettingLines.Button(model.Support))
        {
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var disclaimer = PD.Text(model.Disclaimer, PDFont.Caption, PDColor.SecondaryInk, wrap: true);
        disclaimer.TextAlignment = TextAlignment.Center;
        var body = PD.V(10,
            new Image { Source = PDLook.AppIcon, Width = 64, Height = 64 },
            PD.Text(model.Name, PDFont.Sentence).Heading(2),
            Version(model.Version, model.Beta, PDFont.Caption),
            UpdateButton(model.Update, updater),
            buttons.Margin(0, 4, 0, 0),
            new PDFlow(12, SettingLines.Link(model.Guide), SettingLines.Link(model.ReportIssue), SettingLines.Link(model.RequestFeature))
            {
                HorizontalAlignment = HorizontalAlignment.Center,
            },
            disclaimer.Margin(0, 8, 0, 0));
        foreach (var text in body.Children.OfType<TextBlock>()) text.TextAlignment = TextAlignment.Center;
        return new PDPane(new PDGroup("", new PDBlock(body.Margin(0, 16, 0, 16))));
    }

    internal static FrameworkElement Version(string version, string beta, PDFont font)
    {
        var row = PD.H(8, PD.Text(version, font, PDColor.SecondaryInk), PD.Text(beta, font, PDColor.Accent));
        row.HorizontalAlignment = HorizontalAlignment.Center;
        return row;
    }

    internal static FrameworkElement UpdateButton(Press update, Updater? updater)
    {
        var button = SettingLines.Button(update, showProblem: true);
        button.HorizontalAlignment = HorizontalAlignment.Center;
        if (updater is null) return button;
        void Changed(UpdateState _) => update.Tell();
        button.Loaded += (_, _) => updater.Changed += Changed;
        button.Unloaded += (_, _) => updater.Changed -= Changed;
        return button;
    }
}
