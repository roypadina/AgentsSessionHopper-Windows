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

    /// <summary>A power cut between the two renames leaves no program under the name. The next start brings it back before it does anything else.</summary>
    [Fact]
    public void AnInterruptedSwapIsRepaired()
    {
        StandingProgram.Place(Shipped("one"), State);
        var old = Path.Combine(Bin, $"sessionhopper.old-{Guid.NewGuid():N}");
        File.Move(Program, old);
        File.WriteAllText(Path.Combine(Bin, $"sessionhopper.new-{Guid.NewGuid():N}"), "half");
        WindowsShellSetup.Tidy(Program);
        Assert.Equal(["sessionhopper.exe"], Files());
        Assert.Equal("one", File.ReadAllText(Program));
    }

    [Fact]
    public void RemovedWithAllItsNamesAndNothingElse()
    {
        Assert.True(StandingProgram.Remove(new StatePaths(State)));  // never there
        StandingProgram.Place(Shipped("one"), State);
        WindowsShellSetup.PlaceShims(Program);
        File.WriteAllText(Path.Combine(Bin, "sessionhopper.old-notes.txt"), "somebody's");
        Assert.True(StandingProgram.Remove(new StatePaths(State)));
        Assert.Equal(["sessionhopper.old-notes.txt"], Files());
        File.Delete(Path.Combine(Bin, "sessionhopper.old-notes.txt"));
        StandingProgram.Place(Shipped("one"), State);
        Assert.True(StandingProgram.Remove(new StatePaths(State)));
        Assert.False(Directory.Exists(Bin));
    }

    /// <summary>Somebody made our folder a link to their tools: the <c>claude.exe</c> there is theirs.</summary>
    [Fact]
    public void AFolderThatIsALinkIsLeftAlone()
    {
        StandingProgram.Place(Shipped("one"), State);
        var tools = Directory.CreateDirectory(Path.Combine(root, "tools")).FullName;
        File.WriteAllText(Path.Combine(tools, "claude.exe"), "theirs");
        try { Directory.CreateSymbolicLink(Path.Combine(Bin, "shim"), tools); }
        catch (Exception e) when (OperatingSystem.IsWindows() && e is IOException or UnauthorizedAccessException) { Assert.Skip("links need a right here"); }
        StandingProgram.Place(Shipped("second"), State);
        StandingProgram.Remove(new StatePaths(State));
        Assert.Equal("theirs", File.ReadAllText(Path.Combine(tools, "claude.exe")));
        Assert.Equal(["claude.exe"], Directory.GetFiles(tools).Select(Path.GetFileName));
    }

    /// <summary>Its hooks start the program at every turn, so for an open session all of it stays.</summary>
    [Fact]
    public void AnOpenSessionKeepsIt()
    {
        StandingProgram.Place(Shipped("one"), State);
        var paths = new StatePaths(State);
        FileIO.Encode(new SessionRecord("a", "a", Environment.ProcessId, Environment.ProcessId, "work", root, "a"), paths.Session("a").Record);
        Assert.False(StandingProgram.Remove(paths));
        Assert.Equal(["sessionhopper.exe"], Files());
    }

    [Fact]
    public void UninstallTakesTheCommandOffPathEvenWhenAnOpenSessionKeepsIt()
    {
        RawValue? path = null;
        var places = new ShellPlaces
        {
            Program = Program, StateDir = State, MachinePath = "", PathExt = ".EXE",
            PowerShells = [], BashHome = null, ReadPath = () => path, WritePath = next => path = next,
        };
        StandingProgram.Place(Shipped("one"), State, places);
        Assert.Equal(Bin, path!.String);
        var paths = new StatePaths(State);
        FileIO.Encode(new SessionRecord("a", "a", Environment.ProcessId, Environment.ProcessId, "work", root, "a"), paths.Session("a").Record);
        WindowsShellSetup.RemoveCommandPath(places);
        Assert.False(StandingProgram.Remove(paths));
        Assert.Null(path);
        Assert.False(File.Exists(places.CommandRecord));
        Assert.Equal(["sessionhopper.exe"], Files());

        StandingProgram.Place(Shipped("one"), State, places);
        Assert.Equal(Bin, path!.String);
    }

    [Fact]
    public void AForeignProgramOrLinkedBinIsNotRegistered()
    {
        StandingProgram.Place(Shipped("one"), State);
        var foreign = Path.Combine(Bin, "other.exe");
        File.WriteAllText(foreign, "theirs");
        Assert.False(StandingProgram.CanRegister(Program, State));
        File.Delete(foreign);
        Assert.True(StandingProgram.CanRegister(Program, State));

        var tools = Path.Combine(root, "tools");
        Directory.Move(Bin, tools);
        Os.Files.LinkFolder(Bin, tools);
        Assert.False(StandingProgram.CanRegister(Program, State));
    }

    [Fact]
    public void RedirectedStateIsIneligibleEvenWithTheUsualHome()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var usual = HopperEnvironment.DefaultStateDir();
        Assert.True(StandingProgram.UsesDefaultState(new HopperEnvironment(home, usual, Program)));
        Assert.False(StandingProgram.UsesDefaultState(new HopperEnvironment(home, State, Program)));
        Assert.False(StandingProgram.UsesDefaultState(new HopperEnvironment(home, usual, Program,
            vars: new Dictionary<string, string> { ["SESSIONHOPPER_STATE_DIR"] = usual })));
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
