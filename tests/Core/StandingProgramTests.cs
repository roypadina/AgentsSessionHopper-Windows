using SessionHopper.Platform;

namespace SessionHopper.Tests;

/// <summary>The program for terminals, hooks and editors, which an update of the app does not touch.</summary>
public sealed class StandingProgramTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("ash-standing-").FullName;
    private string State => Path.Combine(root, "state");
    private string Room => Path.Combine(root, "app");
    private string Program => StandingProgram.At(State);
    private string Bin => Path.GetDirectoryName(Program)!;

    public StandingProgramTests() => Directory.CreateDirectory(State);
    public void Dispose() => TestFolders.Remove(root);

    private string Shipped(string version)
    {
        var file = Path.Combine(Directory.CreateDirectory(Room).FullName, "sessionhopper.exe");
        File.WriteAllText(file, version);
        File.SetLastWriteTimeUtc(file, new DateTime(2026, 1, 1, 0, 0, version.Length, DateTimeKind.Utc));
        return file;
    }

    private string[] Files() => [.. Directory.GetFiles(Bin, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Bin, f).Replace('\\', '/')).Order(StringComparer.Ordinal)];

    [Fact]
    public void OnlyTheProgramUntilTheUserWantsMore()
    {
        Assert.True(StandingProgram.Place(Shipped("one"), State));
        Assert.Equal(["sessionhopper.exe"], Files());
        Assert.False(StandingProgram.Place(Shipped("one"), State));
    }

    [Fact]
    public void ANewVersionReachesEveryNameAndAnOldOneComesBack()
    {
        StandingProgram.Place(Shipped("one"), State);
        WindowsShellSetup.PlaceShims(Program);
        foreach (var version in new[] { "second", "one" })
        {
            Assert.True(StandingProgram.Place(Shipped(version), State));
            Assert.Equal(["sessionhopper.exe", "shim/claude.exe", "shim/sessionhopper.exe"], Files());
            Assert.All(Files(), f => Assert.Equal(version, File.ReadAllText(Path.Combine(Bin, f))));
        }
    }

    [Fact]
    public void WhenItFailsTheOldOneIsStillThere()
    {
        StandingProgram.Place(Shipped("one"), State);
        Assert.ThrowsAny<IOException>(() => StandingProgram.Place(Path.Combine(Room, "gone.exe"), State));
        Assert.Throws<IOException>(() => WindowsShellSetup.Swap(Program, _ => { }));  // no new file appeared
        Assert.Equal(["sessionhopper.exe"], Files());
        Assert.Equal("one", File.ReadAllText(Program));
    }

    [Fact]
    public void RemovedWithAllItsNames()
    {
        StandingProgram.Remove(State, Room);  // never there
        StandingProgram.Place(Shipped("one"), State);
        WindowsShellSetup.PlaceShims(Program);
        StandingProgram.Remove(State, Room);
        Assert.False(Directory.Exists(Bin));
        Assert.True(Directory.Exists(State));
        Assert.Equal(["sessionhopper.exe"], Directory.GetFiles(Room).Select(Path.GetFileName));
    }

    /// <summary>Taken for the user's own <c>claude</c> it would start itself without end, also when the caller is the copy in the program folder.</summary>
    [Fact]
    public void ItIsNeverTheUsersOwnClaude()
    {
        var shipped = Shipped("one");
        StandingProgram.Place(shipped, State);
        WindowsShellSetup.PlaceShims(Program);
        var env = new HopperEnvironment(root, State, shipped);
        Assert.All(Files(), f => Assert.True(Claude.IsOurs(Path.Combine(Bin, f), env)));
    }
}
