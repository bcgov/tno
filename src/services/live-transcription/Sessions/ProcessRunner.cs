using System.Diagnostics;

namespace TNO.Services.LiveTranscription.Sessions;

/// <summary>
/// ProcessRunner static class, runs ffmpeg.
/// </summary>
public static class ProcessRunner
{
    /// <summary>
    /// Run the program, writing 'input' to its standard input, and return its standard output.
    /// </summary>
    /// <param name="fileName"></param>
    /// <param name="arguments"></param>
    /// <param name="input"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    /// <exception cref="InvalidOperationException">The program failed.</exception>
    public static async Task<byte[]> RunAsync(string fileName, IEnumerable<string> arguments, byte[]? input = null, CancellationToken cancellationToken = default)
    {
        var info = new ProcessStartInfo(fileName)
        {
            RedirectStandardInput = input != null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);

        using var process = Process.Start(info) ?? throw new InvalidOperationException($"Failed to start {fileName}");
        var output = new MemoryStream();
        var readOutput = process.StandardOutput.BaseStream.CopyToAsync(output, cancellationToken);
        var readError = process.StandardError.ReadToEndAsync(cancellationToken);
        if (input != null)
        {
            await process.StandardInput.BaseStream.WriteAsync(input, cancellationToken);
            process.StandardInput.Close();
        }
        await Task.WhenAll(readOutput, readError);
        await process.WaitForExitAsync(cancellationToken);
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{fileName} exited with {process.ExitCode}: {readError.Result.Trim()}");
        return output.ToArray();
    }
}
