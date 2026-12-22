using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;

namespace SiteBlock.Integration.Tests.Release;

// `windows/Install SiteBlock.cmd`. Expected values come from 06-windows.md § Install, Package and Release (the **Install SiteBlock.cmd** paragraphs) and § Testing (InstallerLauncherTests):
// the file works from a folder whose name holds spaces, round brackets, an ampersand or an apostrophe; cmd.exe reads a `)` in unquoted text as the end of a bracketed block and stops
// the whole file with "was unexpected at this time", so the file uses its own path (%~dp0, %~f0, %CD%) only inside quotation marks and never inside a bracketed block; the "cannot open
// its own folder" message is printed from a label that the pushd check jumps to; a stand-in install script that exits 1 gives exit code 1 and "The install failed"; the file uses
// CR LF line endings (cmd.exe misreads labels in a file with LF only).
//
// Part 1 reads the file and runs everywhere. Part 2 runs the file with cmd.exe the way a double-click does, on Windows only, and only when the test process is elevated (without
// administrator rights the file asks Windows for them, a prompt nobody can answer). Not reachable honestly: the "cannot open its own folder" message itself (pushd would have to fail
// on a folder cmd.exe just started in) and the real elevation request (it needs a person to answer the prompt); both are covered by reading the file only.
public sealed class InstallerLauncherTests
{
    private static readonly string CmdFile = Repo.InWindows("Install SiteBlock.cmd");

    // Every way the file can name its own path: %~dp0, %~f0 and the other %~...0 forms, %CD%, and the two variables that hold the path.
    private static readonly Regex PathUse = new(@"%~[a-z]*0|%CD%|%SB_DIR%|%SB_SELF%", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string[] Lines(string text) => text.Split('\n').Select(line => line.TrimEnd('\r')).ToArray();

    private static bool IsRem(string line) => Regex.IsMatch(line.TrimStart(), @"^(rem(\s|$)|::)", RegexOptions.IgnoreCase);

    // The line numbers (1-based) of every line that sits inside a bracketed block and names the file's own path. A block opens on a line that ends with "(" and closes on a line
    // that starts with ")"; a line like ") else (" closes one block and opens the next, and blocks nest. The opening line and the closing line are not inside. A rem line inside a block
    // is counted: cmd.exe expands %...% on a rem line before it ignores the line, and a "(" or ")" in a comment inside a block is a known way to end the block early, so a comment with
    // the path in it inside a block is not safe either. A rem line outside every block is ignored, because it is never run.
    internal static List<int> PathUsesInsideBlocks(string text, out int blocksSeen)
    {
        var found = new List<int>();
        int depth = 0;
        blocksSeen = 0;
        string[] lines = Lines(text);
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            bool closes = line.StartsWith(')');
            if (closes && depth > 0) depth--;
            if (depth > 0 && !closes && PathUse.IsMatch(line)) found.Add(i + 1);
            else if (depth > 0 && closes && PathUse.IsMatch(line.TrimStart(')', ' '))) found.Add(i + 1);
            if (!IsRem(line) && line.EndsWith('('))
            {
                depth++;
                blocksSeen++;
            }
        }
        return found;
    }

    // The line numbers (1-based) of every non-rem line that names the file's own path with an even number of quotation marks before it, meaning outside quotation marks. With
    // onlyEcho, only echo lines are looked at. Rem lines are never run, so they are skipped.
    internal static List<int> UnquotedPathUses(string text, bool onlyEcho)
    {
        var found = new List<int>();
        string[] lines = Lines(text);
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (IsRem(line)) continue;
            if (onlyEcho && !Regex.IsMatch(line, @"^@?echo(\s|$)", RegexOptions.IgnoreCase)) continue;
            foreach (Match match in PathUse.Matches(line))
            {
                int quotesBefore = line.Take(match.Index).Count(c => c == '"');
                if (quotesBefore % 2 == 0)
                {
                    found.Add(i + 1);
                    break;
                }
            }
        }
        return found;
    }

    // --- the detectors themselves: a known-bad sample is flagged and a known-good one passes, so the checks on the real file cannot pass by failing to read it ---

    [Fact]
    public void Detector_PathInsideABlock_IsFlaggedWithItsLineNumber()
    {
        const string bad = "@echo off\r\npushd \"%~dp0\"\r\nif errorlevel 1 (\r\n    echo cannot open: %~dp0\r\n    exit /b 1\r\n)\r\n";
        var lines = PathUsesInsideBlocks(bad, out int blocks);
        Assert.Equal([4], lines);
        Assert.Equal(1, blocks);
    }

    [Fact]
    public void Detector_QuotedPathOutsideAnyBlockAndPathLessBlock_IsNotFlagged()
    {
        const string good = "@echo off\r\npushd \"%~dp0\"\r\nif errorlevel 1 goto :fail\r\nif exist \"%~dp0x\" (\r\n    echo hello\r\n)\r\necho \"%~dp0\"\r\n:fail\r\n";
        var lines = PathUsesInsideBlocks(good, out int blocks);
        Assert.Empty(lines);
        Assert.Equal(1, blocks);
        Assert.Empty(UnquotedPathUses(good, onlyEcho: true));
    }

    [Fact]
    public void Detector_ElseBranchAndNestedBlock_AreBothInside()
    {
        const string sample = "if a (\r\n    echo one\r\n) else (\r\n    echo %CD%\r\n    if b (\r\n        echo %SB_DIR%\r\n    )\r\n    echo %SB_SELF%\r\n)\r\necho %~f0\r\n";
        // Lines 4, 6 and 8 are inside (6 is nested); line 10 is after every block.
        Assert.Equal([4, 6, 8], PathUsesInsideBlocks(sample, out int blocks));
        Assert.Equal(3, blocks);
    }

    [Fact]
    public void Detector_RemLineInsideABlockIsFlaggedAndRemLineOutsideIsNot()
    {
        const string sample = "rem the path is %~dp0 here\r\nif a (\r\n    rem the path is %~dp0 here\r\n    echo x\r\n)\r\n";
        // Decision: a rem line inside a block counts (cmd.exe expands the percent text first and a bracket in a comment inside a block can end it), a rem line outside does not.
        Assert.Equal([3], PathUsesInsideBlocks(sample, out _));
        Assert.Empty(UnquotedPathUses(sample, onlyEcho: false));
    }

    [Fact]
    public void Detector_UnquotedEchoOfThePathIsFlaggedAndQuotedOrEmbeddedQuoteIsJudgedByPosition()
    {
        const string sample = "echo folder: %~dp0\r\necho folder: \"%~dp0\"\r\necho \"a\" %~f0\r\necho \"a %CD%\"\r\nset \"SB_DIR=%CD%\"\r\n";
        // Line 1 is bare, line 3 has a closed quotation before the path (so the path itself is bare), lines 2 and 4 are inside quotation marks; line 5 is not an echo line.
        Assert.Equal([1, 3], UnquotedPathUses(sample, onlyEcho: true));
        Assert.Equal([1, 3], UnquotedPathUses(sample, onlyEcho: false));
    }

    [Fact]
    public void Detector_RealFile_IsReadAndHasPathUsesSoTheChecksBelowAreNotVacuous()
    {
        string text = File.ReadAllText(CmdFile);
        // The design does not require the file to hold a bracketed block (it only says the path is never used inside one), so a block is not required here. The checks are proven
        // non-vacuous by the inline samples above and by this guard: the real file is read, has many lines, and the detector finds the path uses on them.
        Assert.True(Lines(text).Length > 20, "the real file was read as fewer than 20 lines");
        Assert.True(UnquotedPathUses("echo %~dp0", onlyEcho: true).Count == 1, "the detector no longer flags a bare path");
        Assert.True(Lines(text).Count(line => PathUse.IsMatch(line)) >= 5, "the detector finds fewer than five uses of the file's own path in the real file");
    }

    // --- the real file ---

    [Fact]
    public void File_UsesCarriageReturnLineFeedLineEndings()
    {
        byte[] bytes = File.ReadAllBytes(CmdFile);
        int lineFeeds = bytes.Count(b => b == (byte)'\n');
        int pairs = 0;
        for (int i = 1; i < bytes.Length; i++) if (bytes[i] == (byte)'\n' && bytes[i - 1] == (byte)'\r') pairs++;
        Assert.True(lineFeeds > 20, "the file has too few lines to be the installer");
        Assert.True(lineFeeds == pairs, $"{lineFeeds - pairs} of {lineFeeds} line endings are a bare LF; cmd.exe misreads labels in a file with LF only");
    }

    [Fact]
    public void File_NoLineInsideABracketedBlockNamesItsOwnPath()
    {
        var offenders = PathUsesInsideBlocks(File.ReadAllText(CmdFile), out _);
        string[] lines = Lines(File.ReadAllText(CmdFile));
        Assert.True(offenders.Count == 0, "inside a bracketed block, a path with ')' ends the block: " + string.Join(" | ", offenders.Select(n => $"line {n}: {lines[n - 1].Trim()}")));
    }

    [Fact]
    public void File_EveryEchoLineThatPrintsThePathPrintsItInsideQuotationMarks()
    {
        var offenders = UnquotedPathUses(File.ReadAllText(CmdFile), onlyEcho: true);
        string[] lines = Lines(File.ReadAllText(CmdFile));
        Assert.True(offenders.Count == 0, "an echoed path outside quotation marks: " + string.Join(" | ", offenders.Select(n => $"line {n}: {lines[n - 1].Trim()}")));
    }

    [Fact]
    public void File_EveryUseOfThePathOnAnyRunLineIsInsideQuotationMarks()
    {
        // 06-windows.md: "The file therefore uses its own path ... only inside quotation marks", not only on echo lines.
        var offenders = UnquotedPathUses(File.ReadAllText(CmdFile), onlyEcho: false);
        string[] lines = Lines(File.ReadAllText(CmdFile));
        Assert.True(offenders.Count == 0, "a use of the path outside quotation marks: " + string.Join(" | ", offenders.Select(n => $"line {n}: {lines[n - 1].Trim()}")));
    }

    [Fact]
    public void File_PowershellCommandTextNeverHoldsThePathItself()
    {
        // The path reaches PowerShell's -Command text through an environment variable, so an apostrophe or ampersand in the folder name cannot break the command.
        string[] lines = Lines(File.ReadAllText(CmdFile));
        var commandLines = lines.Select((text, i) => (text, n: i + 1)).Where(x => !IsRem(x.text) && x.text.Contains("-Command", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.True(commandLines.Count >= 2, "expected the file to run PowerShell -Command at least twice (unblock and elevate)");
        Assert.True(commandLines.All(x => !PathUse.IsMatch(x.text.Replace("$env:SB_DIR", "").Replace("$env:SB_SELF", ""))), "a -Command line holds the path itself: " + string.Join(" | ", commandLines.Where(x => PathUse.IsMatch(x.text.Replace("$env:SB_DIR", "").Replace("$env:SB_SELF", ""))).Select(x => $"line {x.n}")));
    }

    [Fact]
    public void File_PushdCheckJumpsToALabelThatPrintsTheMessageAndExitsWithOne()
    {
        string[] lines = Lines(File.ReadAllText(CmdFile));
        int pushd = Array.FindIndex(lines, l => Regex.IsMatch(l.Trim(), @"^pushd\s", RegexOptions.IgnoreCase));
        Assert.True(pushd >= 0, "the file has no pushd line");
        string check = lines.Skip(pushd + 1).First(l => l.Trim().Length > 0 && !IsRem(l)).Trim();
        var jump = Regex.Match(check, @"^if\s+errorlevel\s+1\s+goto\s+:?(\w+)\s*$", RegexOptions.IgnoreCase);
        Assert.True(jump.Success, $"the line after pushd must jump to a label when pushd fails (06-windows.md: the message 'is printed from a label that the pushd check jumps to'), but it is: {check}");
        int label = Array.FindIndex(lines, l => l.Trim().Equals(":" + jump.Groups[1].Value, StringComparison.OrdinalIgnoreCase));
        Assert.True(label >= 0, "the label the pushd check jumps to does not exist");
        var body = lines.Skip(label + 1).TakeWhile(l => !l.TrimStart().StartsWith(':')).Where(l => !IsRem(l)).ToList();
        Assert.Contains(body, l => l.Contains("cannot open its own folder", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(body, l => Regex.IsMatch(l.Trim(), @"^(exit\s+/b\s+1|goto\s+:?\w+)$", RegexOptions.IgnoreCase));
    }

    // --- Windows only: the file run the way a double-click runs it ---

    private const string StandInOk = "Add-Content -LiteralPath (Join-Path (Split-Path -Parent $PSScriptRoot) 'marker.txt') -Value ('{0} ' + $PSScriptRoot)\nexit {1}\n";

    public static TheoryData<string> FolderNames => new() { "SiteBlock", "Site Block copy", "SiteBlock-Windows (1)", "Tom & Jerry", "Sam's copy", "SiteBlock-Windows (1) & Sam's copy" };

    public static TheoryData<string> FailureFolderNames => new() { "SiteBlock", "SiteBlock-Windows (1)" };

    // True when this process runs with the Administrators group enabled; false on every other system.
    internal static bool IsElevated()
    {
        if (!OperatingSystem.IsWindows()) return false;
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    // The tree for one run: <temp>\<unique>\<name>\SiteBlock\ with the real file and the two stand-in scripts. `root` is deleted by the caller.
    private static string MakePackage(TempFolder root, string folderName, int installExit, int verifyExit)
    {
        string package = root.File(folderName + "/SiteBlock");
        Directory.CreateDirectory(Path.Combine(package, "scripts"));
        File.Copy(CmdFile, Path.Combine(package, "Install SiteBlock.cmd"));
        File.WriteAllText(Path.Combine(package, "scripts", "install.ps1"), string.Format(StandInOk, "install", installExit));
        File.WriteAllText(Path.Combine(package, "scripts", "verify-install.ps1"), string.Format(StandInOk, "verify", verifyExit));
        // Guard: a SiteBlock.sln here would make the file build from source instead of installing.
        Assert.False(File.Exists(Path.Combine(root.Path, "SiteBlock.sln")) || File.Exists(Path.Combine(package, "SiteBlock.sln")));
        return package;
    }

    // Runs the file as `cmd.exe /d /c ""<path>""` with input closed (so the closing pause ends) and returns exit code and everything printed. Kills the tree and fails after the limit.
    private static (int Exit, string Output) RunLikeDoubleClick(string package, string folderName, string extraArguments = "", double seconds = 120)
    {
        string file = Path.Combine(package, "Install SiteBlock.cmd");
        var info = new ProcessStartInfo("cmd.exe")
        {
            Arguments = extraArguments.Length == 0 ? $"/d /c \"\"{file}\"\"" : $"/d /c \"\"{file}\" {extraArguments}\"",
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, WorkingDirectory = package,
        };
        var text = new StringBuilder();
        object gate = new();
        using var process = new Process { StartInfo = info };
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (gate) text.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (gate) text.AppendLine(e.Data); };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        process.StandardInput.Close();
        if (!process.WaitForExit(TimeSpan.FromSeconds(seconds)))
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw new Xunit.Sdk.XunitException($"[folder '{folderName}'] the file did not finish within {seconds} s and was stopped. Last lines: {Tail(text.ToString())}");
        }
        process.WaitForExit();
        lock (gate) return (process.ExitCode, text.ToString());
    }

    // The last lines of the output, short enough for a GitHub annotation (which is cut at 1,500 characters).
    private static string Tail(string output)
    {
        string[] lines = output.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).TakeLast(8).ToArray();
        string joined = string.Join(" / ", lines);
        return joined.Length > 700 ? "..." + joined[^700..] : joined;
    }

    private static string[] MarkerLines(string package)
    {
        string marker = Path.Combine(package, "marker.txt");
        return File.Exists(marker) ? File.ReadAllLines(marker).Where(l => l.Length > 0).ToArray() : [];
    }

    private static void Require(bool condition, string folderName, string what, int exit, string output)
    {
        if (!condition) throw new Xunit.Sdk.XunitException($"[folder '{folderName}'] {what}. Exit code {exit}. Last lines: {Tail(output)}");
    }

    private static void RequireElevatedOrSkipped()
    {
        if (!IsElevated()) throw new Xunit.Sdk.XunitException("GITHUB_ACTIONS is true but the test process is not elevated, so Install SiteBlock.cmd would ask Windows for administrator rights instead of installing. The runner must run the tests as an administrator.");
    }

    [ElevatedTheory]
    [MemberData(nameof(FolderNames))]
    public void Run_FromFolderNamedLike_InstallsAndRunsBothStandInScriptsFromThatFolder(string folderName)
    {
        RequireElevatedOrSkipped();
        using var root = new TempFolder();
        string package = MakePackage(root, folderName, installExit: 0, verifyExit: 0);
        var (exit, output) = RunLikeDoubleClick(package, folderName);

        Require(!output.Contains("was unexpected at this time", StringComparison.OrdinalIgnoreCase), folderName, "cmd.exe stopped the file: 'was unexpected at this time'", exit, output);
        Require(exit == 0, folderName, "the file did not exit with 0", exit, output);
        foreach (string step in new[] { "=== Step 1 of 3", "=== Step 2 of 3", "=== Step 3 of 3", "SiteBlock is installed and running" }) Require(output.Contains(step), folderName, $"the output lacks '{step}'", exit, output);

        string[] marker = MarkerLines(package);
        string scripts = Path.Combine(package, "scripts");
        Require(marker.Length == 2, folderName, $"the marker file holds {marker.Length} lines instead of 2 (one per stand-in script)", exit, output);
        Require(marker.Length == 2 && marker[0].Equals("install " + scripts, StringComparison.OrdinalIgnoreCase), folderName, $"install.ps1 did not run from '{scripts}' (marker: {string.Join(" | ", marker)})", exit, output);
        Require(marker.Length == 2 && marker[1].Equals("verify " + scripts, StringComparison.OrdinalIgnoreCase), folderName, $"verify-install.ps1 did not run second from '{scripts}' (marker: {string.Join(" | ", marker)})", exit, output);
    }

    [ElevatedTheory]
    [MemberData(nameof(FailureFolderNames))]
    public void Run_InstallScriptExitsWithOne_GivesExitOneAndTheInstallFailedLineAndNeverRunsTheCheck(string folderName)
    {
        RequireElevatedOrSkipped();
        using var root = new TempFolder();
        string package = MakePackage(root, folderName, installExit: 1, verifyExit: 0);
        var (exit, output) = RunLikeDoubleClick(package, folderName);

        Require(!output.Contains("was unexpected at this time", StringComparison.OrdinalIgnoreCase), folderName, "cmd.exe stopped the file: 'was unexpected at this time'", exit, output);
        Require(exit == 1, folderName, "the file did not exit with 1 after a failed install", exit, output);
        Require(output.Contains("The install failed"), folderName, "the output lacks 'The install failed'", exit, output);
        Require(output.Contains("=== Step 2 of 3"), folderName, "the install step did not start", exit, output);
        Require(!output.Contains("=== Step 3 of 3") && !output.Contains("SiteBlock is installed and running"), folderName, "the file went on to the check or claimed success after a failed install", exit, output);
        string[] marker = MarkerLines(package);
        Require(marker.Length == 1 && marker[0].StartsWith("install "), folderName, $"verify-install.ps1 ran after a failed install, or install.ps1 did not run (marker: {string.Join(" | ", marker)})", exit, output);
    }

    [ElevatedTheory]
    [MemberData(nameof(FailureFolderNames))]
    public void Run_CheckScriptExitsWithOne_GivesExitOneAndTheCheckFailedLineAndNoSuccessLine(string folderName)
    {
        RequireElevatedOrSkipped();
        using var root = new TempFolder();
        string package = MakePackage(root, folderName, installExit: 0, verifyExit: 1);
        var (exit, output) = RunLikeDoubleClick(package, folderName);

        Require(!output.Contains("was unexpected at this time", StringComparison.OrdinalIgnoreCase), folderName, "cmd.exe stopped the file: 'was unexpected at this time'", exit, output);
        Require(exit == 1, folderName, "the file did not exit with 1 after a failed check", exit, output);
        Require(output.Contains("at least one check failed"), folderName, "the output lacks the line that says a check failed", exit, output);
        Require(!output.Contains("SiteBlock is installed and running"), folderName, "the file claimed success after a failed check", exit, output);
        Require(!output.Contains("The install failed"), folderName, "the file said the install failed when only the check failed", exit, output);
        Require(MarkerLines(package).Length == 2, folderName, "both stand-in scripts should have run", exit, output);
    }

    // A copy that was already started again and still has no rights must stop with the "needs administrator rights" message and must not ask Windows a second time. Reachable only
    // when the test process is NOT elevated (an elevated process takes the install path), so it runs on a developer's PC and is skipped on GitHub's elevated machine.
    [NonElevatedTheory]
    [MemberData(nameof(FailureFolderNames))]
    public void Run_StartedAgainWithoutRights_StopsWithTheRightsMessageAndInstallsNothing(string folderName)
    {
        using var root = new TempFolder();
        string package = MakePackage(root, folderName, installExit: 0, verifyExit: 0);
        var (exit, output) = RunLikeDoubleClick(package, folderName, "--elevated", seconds: 60);

        Require(exit == 1, folderName, "the file did not exit with 1 when it has no rights after the second start", exit, output);
        Require(output.Contains("needs administrator rights to install"), folderName, "the output lacks the 'needs administrator rights' line", exit, output);
        Require(!output.Contains("Asking Windows for administrator rights"), folderName, "the file asked Windows for rights a second time", exit, output);
        Require(MarkerLines(package).Length == 0, folderName, "a stand-in script ran without administrator rights", exit, output);
    }
}

// A theory that runs on Windows when the test process is elevated. On GitHub's Windows machine (GITHUB_ACTIONS=true) a missing elevation is not skipped: the test body fails with a clear
// message, so a non-elevated runner cannot hide these tests. Everywhere else it is skipped with a plain reason.
public sealed class ElevatedTheoryAttribute : TheoryAttribute
{
    public ElevatedTheoryAttribute()
    {
        bool onGitHub = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";
        if (!OperatingSystem.IsWindows()) Skip = "runs Install SiteBlock.cmd with cmd.exe, which exists only on Windows";
        else if (!onGitHub && !InstallerLauncherTests.IsElevated()) Skip = "needs an elevated process: without administrator rights Install SiteBlock.cmd asks Windows for them, a prompt nobody can answer";
    }
}

// A theory that runs on Windows only when the test process is NOT elevated (the file's "no rights" path).
public sealed class NonElevatedTheoryAttribute : TheoryAttribute
{
    public NonElevatedTheoryAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "runs Install SiteBlock.cmd with cmd.exe, which exists only on Windows";
        else if (InstallerLauncherTests.IsElevated()) Skip = "the file's no-rights path can only be reached by a process without administrator rights";
    }
}
