namespace TNO.Core.Processes;

/// <summary>
/// ProcessResult record, what a program that ran to its end returned.
/// </summary>
/// <param name="ExitCode">The program's exit code.</param>
/// <param name="StandardOutput">Every byte the program wrote to standard output.</param>
/// <param name="StandardError">The end of what the program wrote to standard error, up to 'ProcessRunOptions.MaxStderrChars' characters.</param>
public sealed record ProcessResult(int ExitCode, byte[] StandardOutput, string StandardError);
