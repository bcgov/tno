namespace TNO.Core.Processes;

/// <summary>
/// ProcessRunOptions record, how ProcessRunner runs one program: how long it may run, what it reads and how much of its output is kept.
/// </summary>
public sealed record ProcessRunOptions
{
    #region Variables
    /// <summary>
    /// How long a program may run when the caller sets no timeout: no limit.
    /// </summary>
    public static readonly TimeSpan DefaultTimeout = System.Threading.Timeout.InfiniteTimeSpan;

    /// <summary>
    /// How many bytes of standard output a program may write when the caller sets no limit (64 MiB).
    /// </summary>
    public const int DefaultMaxStdoutBytes = 64 * 1024 * 1024;

    /// <summary>
    /// How many characters of standard error are kept when the caller sets no limit.
    /// </summary>
    public const int DefaultMaxStderrChars = 64_000;
    #endregion

    #region Properties
    /// <summary>
    /// get/init - How long the program may run before it is stopped. 'Timeout.InfiniteTimeSpan' sets no limit.
    /// </summary>
    public TimeSpan Timeout { get; init; } = DefaultTimeout;

    /// <summary>
    /// get/init - Bytes written to the program's standard input, which is then closed.
    /// When null the program's standard input is not redirected.
    /// </summary>
    public byte[]? Input { get; init; }

    /// <summary>
    /// get/init - The directory the program starts in. When null or empty it starts in the current directory.
    /// </summary>
    public string? WorkingDirectory { get; init; }

    /// <summary>
    /// get/init - How many bytes of standard output the program may write. A program that writes more is stopped.
    /// </summary>
    public int MaxStdoutBytes { get; init; } = DefaultMaxStdoutBytes;

    /// <summary>
    /// get/init - How many characters of standard error are kept. Only the end of a longer error output is returned.
    /// </summary>
    public int MaxStderrChars { get; init; } = DefaultMaxStderrChars;
    #endregion
}
