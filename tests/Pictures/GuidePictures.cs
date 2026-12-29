using System.Windows;
using PadinaDesign;
using PadinaKit;
using SessionHopper.App;
using static PadinaDesign.PD;

namespace Pictures;

internal static class GuidePictures
{
    internal static IEnumerable<Picture> All => GuidePages.Tour.Select(page =>
        new Picture($"guide-{page.Id}", () => Make(page), 560, Title: "AgentsSessionHopper Guide"));

    // The kit keeps GuideView internal. Match its picture stage and copy at the same width.
    private static FrameworkElement Make(GuidePage page)
    {
        var stage = Box(page.Art(), PDColor.Hero, PDRadius.Group, stroke: PDColor.Stroke);
        stage.Height = 250;
        stage.Margin = new Thickness(0, 0, 0, 14);
        return V(6, stage, Said(page.Title, PDFont.Page, wrap: true).Heading(1),
            Said(page.Text, PDFont.Body, PDColor.SecondaryInk, wrap: true)).Margin(24, 24, 24, 24);
    }
}
