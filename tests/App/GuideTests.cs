using System.Text.RegularExpressions;

namespace SessionHopper.App.Tests;

public sealed class GuideTests
{
    [Fact]
    public void TourMatchesSwiftOrder()
    {
        var swift = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "swift", "GuideContent.swift"));
        var ids = Regex.Matches(swift, """GuidePage\(tour: "([^"]+)"(?=,)""").Select(match => match.Groups[1].Value);
        Assert.Equal(7, GuideText.Tour.Count);
        Assert.Equal(ids, GuideText.Tour.Select(page => page.Id));
    }

    [Fact]
    public void TourUsesWindowsWords()
    {
        foreach (var page in GuideText.Tour)
        {
            foreach (var copy in new[] { page.Title, page.Text, page.Picture })
            {
                Assert.False(string.IsNullOrWhiteSpace(copy));
                Assert.DoesNotMatch(new Regex(@"menu[ -]bar|\b(Dock|Finder|Mac|macOS)\b|⌘", RegexOptions.IgnoreCase), copy);
            }
        }
    }
}
