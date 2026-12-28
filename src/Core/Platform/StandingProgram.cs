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
        using var held = Os.Files.Lock(Path.Combine(stateDir, ".shell-setup.lock"));
        var folder = Path.GetDirectoryName(program)!;
        if (!Directory.Exists(folder)) Os.Files.MakePrivateFolder(folder);
        WindowsShellSetup.RemoveOld(folder);
        var changed = !WindowsShellSetup.IsCurrent(program, shipped);
        // A copy, not a second name of the same file: the next update could not clear away its old folder while a session runs from it.
        if (changed) WindowsShellSetup.Swap(program, next => File.Copy(shipped, next));
        // Only when the user has turned something on that needs them.
        if (Directory.Exists(Path.GetDirectoryName(WindowsShellSetup.ShimPath(program)))) changed |= WindowsShellSetup.PlaceShims(program);
        return changed;
    }

    /// <summary>
    /// Takes the folder away, for the uninstaller. A file that a session still runs from cannot be deleted, only renamed: it goes to
    /// <paramref name="room"/>, the program folder, which the uninstaller clears at the next sign-in.
    /// </summary>
    internal static void Remove(string stateDir, string room)
    {
        var folder = Path.GetDirectoryName(At(stateDir))!;
        if (!Directory.Exists(folder)) return;
        foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
        {
            try { Os.Files.Remove(file); }
            catch (Exception e) when (FileIO.IsFileError(e)) { Os.Files.Take(file, Path.Combine(room, $"{Path.GetFileName(file)}.old-{Guid.NewGuid():N}")); }
        }
        Directory.Delete(folder, recursive: true);
    }
}
