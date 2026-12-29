namespace SessionHopper.Platform;

/// <summary>
/// The command line where terminals, hooks and editors find it: <c>bin</c> in the state folder. An update moves the whole program folder aside
/// before it fills it again, which takes seconds, and a <c>claude</c> typed or a hook that fires just then must still find its program. So the
/// setup never touches this copy: the app brings it up to date when it starts, also after an update that went back.
/// </summary>
internal static class StandingProgram
{
    internal static string At(string stateDir) => Path.Combine(stateDir, "bin", "sessionhopper.exe");

    /// <summary>
    /// Makes it, and the names the user's terminals or tools use, the same as <paramref name="shipped"/>. What runs from the old one goes on.
    /// False: nothing to do. When it fails, the old one is still in its place.
    /// </summary>
    internal static bool Place(string shipped, string stateDir)
    {
        var program = At(stateDir);
        using var held = Os.Files.Lock(LockFile(stateDir));
        var folder = Path.GetDirectoryName(program)!;
        if (!Directory.Exists(folder)) Os.Files.MakePrivateFolder(folder);
        WindowsShellSetup.Tidy(program);
        var changed = !WindowsShellSetup.IsCurrent(program, shipped);
        // A copy, not a second name of the same file: the next update could not clear away its old folder while a session runs from it.
        if (changed) WindowsShellSetup.Swap(program, next => File.Copy(shipped, next));
        // Only when the user has turned something on that needs them.
        if (IsOwnFolder(Path.GetDirectoryName(WindowsShellSetup.ShimPath(program))!)) changed |= WindowsShellSetup.PlaceShims(program);
        return changed;
    }

    /// <summary>
    /// Takes it away with its names, for the uninstaller; files that are not ours stay. False: a session still runs from it or is told to by its
    /// hooks. Then all of it stays for that session, and the caller has it cleared away later.
    /// </summary>
    internal static bool Remove(StatePaths paths)
    {
        var program = At(paths.Root);
        var folder = Path.GetDirectoryName(program)!;
        if (!Directory.Exists(folder)) return true;
        if (Sessions.Live(paths).Count > 0) return false;
        using var held = Os.Files.Lock(LockFile(paths.Root));
        string shims = Path.GetDirectoryName(WindowsShellSetup.ShimPath(program))!;
        var all = true;
        string[] names = IsOwnFolder(shims) ? [WindowsShellSetup.ShimPath(program), WindowsShellSetup.CommandPath(program), program] : [program];
        foreach (var name in names)
            foreach (var file in WindowsShellSetup.Leftovers(name).Prepend(name).ToList())
                all &= FileIO.Try(() => Os.Files.Remove(file));
        foreach (var dir in new[] { shims, folder })
            if (IsOwnFolder(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
        return all;
    }

    /// <summary>There, and not a link to a folder of somebody else, where <c>claude.exe</c> would be theirs.</summary>
    private static bool IsOwnFolder(string dir) => new DirectoryInfo(dir) is { Exists: true, LinkTarget: null };

    internal static string LockFile(string stateDir) => Path.Combine(stateDir, ".shell-setup.lock");
}
