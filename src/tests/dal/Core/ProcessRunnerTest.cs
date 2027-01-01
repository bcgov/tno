using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using AwesomeAssertions;
using TNO.Core.Processes;

namespace TNO.Test.DAL.Core;

/// <summary>
/// ProcessRunner: arguments reach the program as given, output is returned within its limits,
/// and a program that is stopped takes the processes it started with it.
/// The programs are small shell scripts, so the tests need a POSIX shell.
/// </summary>
public sealed class ProcessRunnerTest : IDisposable
{
    #region Variables
    private const string Shell = "/bin/sh";

    /// <summary>
    /// How long a test waits for something a busy host may take a while to do: a script reaching the line
    /// that records its process ids, a stopped process leaving the process table. Nothing waits this long when it works.
    /// </summary>
    private static readonly TimeSpan WaitLimit = TimeSpan.FromMinutes(2);

    /// <summary>
    /// The first timeout the timeout test tries. It is doubled until the script has recorded its process ids before it passes.
    /// </summary>
    private static readonly TimeSpan FirstTimeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long the scripts' child sleeps, in seconds: longer than every wait in these tests, so it only ends by being stopped.
    /// </summary>
    private const int ChildSleepSeconds = 900;
    private readonly string _folder;
    private readonly List<int> _processIds = [];
    #endregion

    #region Constructors
    public ProcessRunnerTest()
    {
        Assert.SkipUnless(File.Exists(Shell), $"These tests run scripts with {Shell}.");
        _folder = Directory.CreateTempSubdirectory("tno-process-test-").FullName;
    }

    public void Dispose()
    {
        // A failed test must not leave its script running.
        foreach (var processId in _processIds.Where(IsRunning))
        {
            try
            {
                using var process = Process.GetProcessById(processId);
                process.Kill();
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
            {
                // It exited in the meantime.
            }
        }
        Directory.Delete(_folder, true);
    }
    #endregion

    #region Tests
    [Fact]
    public async Task Arguments_ArePassedUnchanged()
    {
        var script = Script("arguments.sh", """for argument in "$@"; do printf '%s\0' "$argument"; done""");
        var arguments = new[]
        {
            "plain",
            "two words",
            "  padded  ",
            "say \"hello\"",
            "it's",
            "(draft) [final] {copy}",
            "costs $5 and $name",
            "first; second",
            "one & two | three < four > five",
            "star * and ? marks",
            "back\\slash and ~tilde",
            "--option=value with space",
            "line one\nline two",
            "été 日本語 🎧",
            "",
        };

        var output = await ProcessRunner.RunAsync(Shell, [script, .. arguments], cancellationToken: TestContext.Current.CancellationToken);

        var received = Encoding.UTF8.GetString(output).Split('\0');
        received.Should().Equal([.. arguments, ""], "each argument is followed by a NUL");
    }

    [Fact]
    public async Task Run_ReturnsStandardOutput()
    {
        var script = Script("output.sh", "printf 'out'; printf 'err' >&2");

        var output = await ProcessRunner.RunAsync(Shell, [script], cancellationToken: TestContext.Current.CancellationToken);

        Encoding.UTF8.GetString(output).Should().Be("out");
    }

    [Fact]
    public async Task Run_NonZeroExit_Throws()
    {
        var script = Script("fail.sh", "printf 'out'; echo 'no such stream' >&2; exit 3");

        var run = () => ProcessRunner.RunAsync(Shell, [script], cancellationToken: TestContext.Current.CancellationToken);

        (await run.Should().ThrowExactlyAsync<InvalidOperationException>()).WithMessage($"{Shell} exited with 3: no such stream");
    }

    [Fact]
    public async Task Run_WithOptions_ReturnsExitCodeOutputAndError()
    {
        var script = Script("result.sh", "printf 'out'; printf 'err' >&2; exit 3");

        var result = await ProcessRunner.RunAsync(Shell, [script], new ProcessRunOptions(), TestContext.Current.CancellationToken);

        result.ExitCode.Should().Be(3);
        Encoding.UTF8.GetString(result.StandardOutput).Should().Be("out");
        result.StandardError.Should().Be("err");
    }

    [Fact]
    public async Task Run_WithInput_ReturnsWhatTheProgramWritesFromIt()
    {
        // More than a pipe holds, so the input is written while the output is read.
        var input = new byte[1024 * 1024];
        for (var i = 0; i < input.Length; i++) input[i] = (byte)(i % 251);
        var script = Script("copy.sh", "cat");

        var output = await ProcessRunner.RunAsync(Shell, [script], input, TestContext.Current.CancellationToken);

        output.Should().Equal(input);
    }

    [Fact]
    public async Task Run_ProgramExitsWithoutReadingItsInput_ReturnsItsExitCode()
    {
        var script = Script("ignore.sh", "exit 4");

        var result = await ProcessRunner.RunAsync(Shell, [script], new ProcessRunOptions { Input = new byte[1024 * 1024] }, TestContext.Current.CancellationToken);

        result.ExitCode.Should().Be(4);
    }

    [Fact]
    public async Task Run_InWorkingDirectory_StartsThere()
    {
        var directory = Directory.CreateDirectory(Path.Combine(_folder, "work")).FullName;
        File.WriteAllText(Path.Combine(directory, "marker.txt"), "found");
        var script = Script("where.sh", "cat marker.txt");

        var result = await ProcessRunner.RunAsync(Shell, [script], new ProcessRunOptions { WorkingDirectory = directory }, TestContext.Current.CancellationToken);

        result.ExitCode.Should().Be(0);
        Encoding.UTF8.GetString(result.StandardOutput).Should().Be("found");
    }

    [Fact]
    public async Task Run_LongStandardError_KeepsItsEnd()
    {
        var script = Script("errors.sh", """i=0; while [ "$i" -lt 3000 ]; do echo "line $i" >&2; i=$((i + 1)); done""");

        var result = await ProcessRunner.RunAsync(Shell, [script], new ProcessRunOptions { MaxStderrChars = 20 }, TestContext.Current.CancellationToken);

        result.ExitCode.Should().Be(0);
        result.StandardError.Should().Be("line 2998\nline 2999\n");
    }

    [Fact]
    public async Task Run_OverTheStandardOutputLimit_StopsTheProgram()
    {
        // The script records its process id before it writes anything, so the id is there when the limit is reached.
        var pidFile = PidFile("endless");
        var script = Script("endless.sh", $"""
            echo "$$" > '{pidFile}.tmp'; mv '{pidFile}.tmp' '{pidFile}'
            while :; do echo 0123456789; done
            """);

        var run = () => ProcessRunner.RunAsync(Shell, [script], new ProcessRunOptions { MaxStdoutBytes = 4096 }, TestContext.Current.CancellationToken);

        (await run.Should().ThrowExactlyAsync<InvalidOperationException>()).WithMessage("*4096 bytes*");
        var processIds = await ReadProcessIdsAsync(pidFile);
        processIds.Should().HaveCount(1);
        await ShouldHaveStoppedAsync(processIds);
    }

    [Fact]
    public async Task Run_PastItsTimeout_StopsTheProgramAndItsChild()
    {
        // The timeout counts from the start of the program, and how long the script takes to start its child and
        // record the two process ids depends on the host. Every run must end with the timeout; when a run was stopped
        // before the script had recorded its ids, the next one gets twice as long. The run that recorded them is checked.
        int[] processIds = [];
        for (var timeout = FirstTimeout; processIds.Length == 0; timeout *= 2)
        {
            timeout.Should().BeLessThanOrEqualTo(WaitLimit, "the script records its process ids long before the longest timeout tried");
            var pidFile = PidFile($"timeout-{timeout.TotalMilliseconds:0}");
            var script = Script($"sleep-{timeout.TotalMilliseconds:0}.sh", SleepingParentAndChild(pidFile));

            var run = () => ProcessRunner.RunAsync(Shell, [script], new ProcessRunOptions { Timeout = timeout }, TestContext.Current.CancellationToken);

            await run.Should().ThrowExactlyAsync<TimeoutException>();
            if (File.Exists(pidFile)) processIds = await ReadProcessIdsAsync(pidFile);
        }

        processIds.Should().HaveCount(2);
        await ShouldHaveStoppedAsync(processIds);
    }

    [Fact]
    public async Task Run_WhenCancelled_StopsTheProgramAndItsChild()
    {
        var pidFile = PidFile("cancel");
        var script = Script("sleep.sh", SleepingParentAndChild(pidFile));
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // The run has no timeout, so it is cancelled only once the script has started its child and recorded both ids.
        var run = ProcessRunner.RunAsync(Shell, [script], new ProcessRunOptions(), cancel.Token);
        var processIds = await ReadProcessIdsAsync(pidFile);
        processIds.Should().HaveCount(2);
        processIds.Should().OnlyContain(processId => IsRunning(processId));
        cancel.Cancel();

        var wait = () => run;
        (await wait.Should().ThrowAsync<OperationCanceledException>()).Which.CancellationToken.Should().Be(cancel.Token);
        await ShouldHaveStoppedAsync(processIds);
    }

    [Fact]
    public async Task Run_WhenCancelledWithTheFirstOverload_StopsTheProgramAndItsChild()
    {
        var pidFile = PidFile("cancel");
        var script = Script("sleep.sh", SleepingParentAndChild(pidFile));
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        var run = ProcessRunner.RunAsync(Shell, [script], cancellationToken: cancel.Token);
        var processIds = await ReadProcessIdsAsync(pidFile);
        processIds.Should().HaveCount(2);
        processIds.Should().OnlyContain(processId => IsRunning(processId));
        cancel.Cancel();

        var wait = () => run;
        await wait.Should().ThrowAsync<OperationCanceledException>();
        await ShouldHaveStoppedAsync(processIds);
    }

    [Fact]
    public async Task Run_AlreadyCancelled_DoesNotStartTheProgram()
    {
        var marker = Path.Combine(_folder, "started");
        var script = Script("start.sh", $"echo started > '{marker}'");
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        var run = () => ProcessRunner.RunAsync(Shell, [script], new ProcessRunOptions(), cancel.Token);

        await run.Should().ThrowAsync<OperationCanceledException>();
        File.Exists(marker).Should().BeFalse();
    }

    [Fact]
    public async Task Run_ProgramNotFound_Throws()
    {
        var run = () => ProcessRunner.RunAsync(Path.Combine(_folder, "missing-program"), [], new ProcessRunOptions(), TestContext.Current.CancellationToken);

        await run.Should().ThrowAsync<Win32Exception>();
    }

    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(-5, 1, 1)]
    [InlineData(1, -1, 1)]
    [InlineData(1, 1, -1)]
    public async Task Run_LimitOutOfRange_IsRefused(int timeoutSeconds, int maxStdoutBytes, int maxStderrChars)
    {
        var options = new ProcessRunOptions { Timeout = TimeSpan.FromSeconds(timeoutSeconds), MaxStdoutBytes = maxStdoutBytes, MaxStderrChars = maxStderrChars };

        var run = () => ProcessRunner.RunAsync(Shell, [], options, TestContext.Current.CancellationToken);

        await run.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Options_Defaults_AreTheNamedDefaults()
    {
        var options = new ProcessRunOptions();

        options.Timeout.Should().Be(ProcessRunOptions.DefaultTimeout);
        options.MaxStdoutBytes.Should().Be(ProcessRunOptions.DefaultMaxStdoutBytes);
        options.MaxStderrChars.Should().Be(ProcessRunOptions.DefaultMaxStderrChars);
        options.Input.Should().BeNull();
        options.WorkingDirectory.Should().BeNull();
    }
    #endregion

    #region Helpers
    /// <summary>
    /// The file a script records its process ids in. Each run of a script has its own.
    /// </summary>
    private string PidFile(string name) => Path.Combine(_folder, $"{name}.pids");

    /// <summary>
    /// A script that starts a child, records both process ids and waits for the child.
    /// The file appears under its name only when it is complete.
    /// </summary>
    private static string SleepingParentAndChild(string pidFile) => $"""
        sleep {ChildSleepSeconds} &
        echo "$$ $!" > '{pidFile}.tmp'; mv '{pidFile}.tmp' '{pidFile}'
        wait
        """;

    private string Script(string name, string body)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, body.ReplaceLineEndings("\n") + "\n");
        return path;
    }

    /// <summary>
    /// Read the process ids the script recorded, waiting until it has written them.
    /// </summary>
    private async Task<int[]> ReadProcessIdsAsync(string pidFile)
    {
        var watch = Stopwatch.StartNew();
        while (!File.Exists(pidFile))
        {
            if (watch.Elapsed > WaitLimit) Assert.Fail($"The script did not record its process ids within {WaitLimit}.");
            await Task.Delay(25, TestContext.Current.CancellationToken);
        }
        var processIds = File.ReadAllText(pidFile).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(int.Parse).ToArray();
        _processIds.AddRange(processIds);
        return processIds;
    }

    /// <summary>
    /// The program itself has exited when the runner returns; a process it started ends a moment after it is stopped,
    /// and on a busy host that moment can be seconds.
    /// </summary>
    private static async Task ShouldHaveStoppedAsync(int[] processIds)
    {
        var watch = Stopwatch.StartNew();
        while (processIds.Any(IsRunning) && watch.Elapsed < WaitLimit) await Task.Delay(25, TestContext.Current.CancellationToken);
        processIds.Where(IsRunning).Should().BeEmpty("the program and the processes it started are stopped");
    }

    private static bool IsRunning(int processId)
    {
        if (OperatingSystem.IsLinux())
        {
            try
            {
                // The state follows the command name, which is in parentheses. A process that has ended but is not yet collected is not running.
                var stat = File.ReadAllText($"/proc/{processId}/stat");
                var state = stat[stat.LastIndexOf(')') + 2];
                return state is not ('Z' or 'X');
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }
    #endregion
}
