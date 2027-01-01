using System.Text.RegularExpressions;
using TNO.Core.Extensions;
using TNO.Core.Storage;

namespace TNO.Core.Processes;

/// <summary>
/// MediaFilePlan static class, works out where a media tool reads its source and writes its output.
/// Sources are resolved under the storage root; outputs sit beside their source.
/// </summary>
public static partial class MediaFilePlan
{
    #region Methods
    /// <summary>
    /// Resolve a stored file reference path under the storage root.
    /// </summary>
    /// <param name="root">The trusted storage directory from server configuration.</param>
    /// <param name="storedPath">The path stored on the file reference, relative to the root.</param>
    /// <returns>The absolute path of the file under the root.</returns>
    /// <exception cref="ArgumentException">The path is empty, names the root itself, or does not stay under the root.</exception>
    public static string Resolve(string root, string? storedPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(storedPath);
        var path = StoragePath.Resolve(root, storedPath.MakeRelativePath());
        var resolvedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (path.Equals(resolvedRoot, PathComparison))
            throw new ArgumentException("The path must name a file under the storage directory.", nameof(storedPath));
        return path;
    }

    /// <summary>
    /// The path of the output written beside 'input' with the extension 'extension'.
    /// Only the last extension of 'input' is replaced.
    /// </summary>
    /// <param name="input">Absolute path to the source file.</param>
    /// <param name="extension">The output extension: a '.' followed by 1 to 10 ASCII letters or digits.</param>
    /// <returns>The absolute path of the output.</returns>
    /// <exception cref="ArgumentException">The input is not absolute, the extension is not accepted, or the output would be the input.</exception>
    public static string OutputFor(string input, string extension)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(input);
        if (!Path.IsPathFullyQualified(input))
            throw new ArgumentException("The path must be absolute.", nameof(input));
        ArgumentNullException.ThrowIfNull(extension);
        if (!ExtensionPattern().IsMatch(extension))
            throw new ArgumentException("The extension must be a '.' followed by 1 to 10 letters or digits.", nameof(extension));

        var output = Path.ChangeExtension(input, extension);
        if (output.Equals(input, PathComparison))
            throw new ArgumentException("The output must not be the input.", nameof(extension));
        return output;
    }

    /// <summary>
    /// Paths are compared without case on Windows, with case elsewhere.
    /// </summary>
    private static StringComparison PathComparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>
    /// A '.' followed by 1 to 10 ASCII letters or digits, and nothing after them.
    /// </summary>
    /// <returns></returns>
    [GeneratedRegex(@"\A\.[A-Za-z0-9]{1,10}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ExtensionPattern();
    #endregion
}
