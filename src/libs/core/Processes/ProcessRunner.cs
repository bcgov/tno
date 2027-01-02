using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace TNO.Core.Processes;

/// <summary>
/// ProcessRunner static class, runs a program directly (no command interpreter) with its arguments passed as a list.
/// </summary>
public static class ProcessRunner
{
    #region Methods
    /// <summary>
    /// Run the program, writing 'input' to its standard input, and return its standard output.
    /// The run has the default limits of 'ProcessRunOptions'.
    /// </summary>
    /// <param name="fileName"></param>
    /// <param name="arguments"></param>
    /// <param name="input"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    /// <exception cref="InvalidOperationException">The program failed.</exception>
    public static async Task<byte[]> RunAsync(string fileName, IEnumerable<string> arguments, byte[]? input = null, CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(fileName, arguments, new ProcessRunOptions { Input = input }, cancellationToken);
        if (result.ExitCode != 0)
            throw new InvalidOperationException($"{fileName} exited with {result.ExitCode}: {result.StandardError.Trim()}");
        return result.StandardOutput;
    }

    /// <summary>
    /// Run the program within the limits of 'options' and return its exit code and output.
    /// A non-zero exit code is returned, not thrown.
    /// When the timeout passes, the caller cancels or the program writes more standard output than allowed,
    /// the program and every process it started are stopped before the exception is thrown.
    /// </summary>
    /// <param name="fileName"></param>
    /// <param name="arguments">Each argument reaches the program as given; nothing is quoted, split or expanded.</param>
    /// <param name="options"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    /// <exception cref="TimeoutException">The program ran longer than 'options.Timeout'.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled the run.</exception>
    /// <exception cref="InvalidOperationException">The program wrote more than 'options.MaxStdoutBytes'.</exception>
    /// <exception cref="Win32Exception">The program could not be started, for example because it was not found.</exception>
    public static async Task<ProcessResult> RunAsync(string fileName, IEnumerable<string> arguments, ProcessRunOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(fileName);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(options);
        if (options.Timeout != Timeout.InfiniteTimeSpan && (options.Timeout <= TimeSpan.Zero || options.Timeout.TotalMilliseconds > int.MaxValue))
            throw new ArgumentOutOfRangeException(nameof(options), options.Timeout, "The timeout must be positive, or infinite.");
        if (options.MaxStdoutBytes < 0)
            throw new ArgumentOutOfRangeException(nameof(options), options.MaxStdoutBytes, "The standard output limit cannot be negative.");
        if (options.MaxStderrChars < 0)
            throw new ArgumentOutOfRangeException(nameof(options), options.MaxStderrChars, "The standard error limit cannot be negative.");
        cancellationToken.ThrowIfCancellationRequested();

        var info = new ProcessStartInfo(fileName)
        {
            RedirectStandardInput = options.Input != null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        if (!String.IsNullOrEmpty(options.WorkingDirectory)) info.WorkingDirectory = options.WorkingDirectory;
        foreach (var argument in arguments) info.ArgumentList.Add(argument);

        // Start throws Win32Exception when the program cannot be started. A null result means no new process was started.
        using var process = Process.Start(info) ?? throw new InvalidOperationException($"Failed to start {fileName}");
        using var timeout = new CancellationTokenSource();
        using var abort = new CancellationTokenSource();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token, abort.Token);
        if (options.Timeout != Timeout.InfiniteTimeSpan) timeout.CancelAfter(options.Timeout);

        // Standard output and standard error are read at the same time as the input is written,
        // so a program that fills one pipe never waits on another.
        var readOutput = ReadOutputAsync(process.StandardOutput.BaseStream, options.MaxStdoutBytes, stop.Token);
        var readError = ReadErrorAsync(process.StandardError, options.MaxStderrChars, stop.Token);
        var writeInput = options.Input == null ? Task.CompletedTask : WriteInputAsync(process.StandardInput, options.Input, stop.Token);
        var exit = process.WaitForExitAsync(stop.Token);
        try
        {
            // The first failure ends the wait; the timeout and a cancellation end it even when a stream ignores the token.
            var pending = new List<Task> { readOutput, readError, writeInput, exit };
            while (pending.Count > 0)
            {
                var completed = await Task.WhenAny(pending).WaitAsync(stop.Token);
                await completed;
                pending.Remove(completed);
            }
        }
        catch (Exception ex)
        {
            var overLimit = ex is OutputLimitException;
            var cancelled = ex is OperationCanceledException && cancellationToken.IsCancellationRequested;
            var timedOut = ex is OperationCanceledException && timeout.IsCancellationRequested;

            abort.Cancel();
            await StopAsync(process);
            await SettleAsync(readOutput, readError, writeInput, exit);

            if (overLimit)
                throw new InvalidOperationException($"{fileName} wrote more than {options.MaxStdoutBytes} bytes to standard output and was stopped.", ex);
            if (cancelled)
                throw new OperationCanceledException($"{fileName} was cancelled and stopped.", ex, cancellationToken);
            if (timedOut)
                throw new TimeoutException($"{fileName} did not finish within {options.Timeout} and was stopped.", ex);
            throw;
        }

        return new ProcessResult(process.ExitCode, await readOutput, await readError);
    }

    /// <summary>
    /// Read standard output to its end.
    /// </summary>
    /// <param name="stream"></param>
    /// <param name="maxBytes"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    /// <exception cref="OutputLimitException">The program wrote more than 'maxBytes'.</exception>
    private static async Task<byte[]> ReadOutputAsync(Stream stream, int maxBytes, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (output.Length + read > maxBytes) throw new OutputLimitException();
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    /// <summary>
    /// Read standard error to its end, keeping only its last 'maxChars' characters.
    /// </summary>
    /// <param name="reader"></param>
    /// <param name="maxChars"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    private static async Task<string> ReadErrorAsync(StreamReader reader, int maxChars, CancellationToken cancellationToken)
    {
        var tail = new StringBuilder();
        var buffer = new char[4096];
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken)) > 0)
        {
            tail.Append(buffer, 0, read);
            // Drop the start once it is twice the size kept, so a long error output is not copied on every read.
            if (tail.Length > 2L * maxChars) tail.Remove(0, tail.Length - maxChars);
        }
        if (tail.Length > maxChars) tail.Remove(0, tail.Length - maxChars);
        // Do not begin with the second half of a character that was cut in two.
        if (tail.Length > 0 && Char.IsLowSurrogate(tail[0])) tail.Remove(0, 1);
        return tail.ToString();
    }

    /// <summary>
    /// Write the input to the program and close its standard input.
    /// </summary>
    /// <param name="writer"></param>
    /// <param name="input"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    private static async Task WriteInputAsync(StreamWriter writer, byte[] input, CancellationToken cancellationToken)
    {
        try
        {
            await writer.BaseStream.WriteAsync(input, cancellationToken);
            await writer.BaseStream.FlushAsync(cancellationToken);
        }
        catch (IOException)
        {
            // The program stopped reading its input. Its exit code and error output say why.
        }
        finally
        {
            try
            {
                writer.Close();
            }
            catch (IOException)
            {
                // The program already closed its end.
            }
        }
    }

    /// <summary>
    /// Stop the program and every process it started, and wait until the program has exited.
    /// </summary>
    /// <param name="process"></param>
    /// <returns></returns>
    private static async Task StopAsync(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or Win32Exception or AggregateException)
        {
            // The program has exited, or one of its processes could not be stopped; there is nothing more to do here.
        }
        await process.WaitForExitAsync(CancellationToken.None);
    }

    /// <summary>
    /// Wait for the stream work of a stopped program to end. Its failures are the result of stopping it.
    /// </summary>
    /// <param name="tasks"></param>
    /// <returns></returns>
    private static async Task SettleAsync(params Task[] tasks)
    {
        try
        {
            await Task.WhenAll(tasks);
        }
        catch (Exception)
        {
            // The caller reports why the program was stopped.
        }
    }
    #endregion

    #region Classes
    /// <summary>
    /// OutputLimitException class, the program wrote more standard output than allowed.
    /// </summary>
    private sealed class OutputLimitException : Exception
    {
    }
    #endregion
}
