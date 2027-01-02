using System.Security.Claims;
using AwesomeAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using TNO.Core.Extensions;
using TNO.DAL;
using TNO.DAL.Config;
using TNO.DAL.Services;
using TNO.Entities;
using TNO.Models.Filters;

namespace TNO.Test.DAL.Services;

/// <summary>
/// FileReferenceService: stored file paths are resolved under the storage root before a file is opened, written, copied or deleted.
/// </summary>
public sealed class FileReferencePathTest : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("tno-file-reference-test-").FullName;
    private readonly TNOContext _context = DbContextHelper.Build("file-reference-path-" + Guid.NewGuid());
    private readonly FileReferenceService _service;

    /// <summary>
    /// The storage root, ending with a separator as StorageOptions.GetUploadPath returns it.
    /// </summary>
    private string Root => Path.Combine(_directory, "storage") + Path.DirectorySeparatorChar;

    /// <summary>
    /// A file beside the storage root.
    /// </summary>
    private string Neighbour => Path.Combine(_directory, "neighbour.txt");

    public FileReferencePathTest()
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(Neighbour, "neighbour");
        _service = new FileReferenceService(
            _context,
            new ClaimsPrincipal(),
            new ServiceCollection().BuildServiceProvider(),
            new StorageOptions { UploadPath = Root },
            NullLogger<FileReferenceService>.Instance);
    }

    public void Dispose()
    {
        _context.Dispose();
        Directory.Delete(_directory, true);
    }

    private string WriteStoredFile(string relativePath, string text = "stored")
    {
        var path = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static Content CreateContent(string storedPath)
    {
        var content = new Content("uid", "headline", "Source", ContentType.Image, 1, 1) { Id = 7, OtherSource = "Source" };
        content.FileReferences.Add(new FileReference(content, "image/jpeg", "image.jpg", storedPath));
        return content;
    }

    [Theory]
    [InlineData("Source/image.jpg")]
    [InlineData("/Source/image.jpg")]
    public void Download_PathUnderRoot_OpensTheStoredFile(string storedPath)
    {
        var expected = WriteStoredFile("Source/image.jpg");
        var entity = new FileReference(7, "image/jpeg", "image.jpg", storedPath);

        using var stream = _service.Download(entity, Root);

        stream.Name.Should().Be(expected);
        new StreamReader(stream).ReadToEnd().Should().Be("stored");
    }

    [Theory]
    [InlineData("../neighbour.txt")]
    [InlineData("/Source/../../neighbour.txt")]
    public void Download_OutsideRoot_IsRefused(string storedPath)
    {
        var entity = new FileReference(7, "text/plain", "neighbour.txt", storedPath);

        var download = () => _service.Download(entity, Root);

        download.Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task UploadAsync_OriginalOutsideRoot_IsRefusedBeforeDelete()
    {
        var content = CreateContent("../neighbour.txt");
        var file = new Mock<IFormFile>();
        file.SetupGet(f => f.FileName).Returns("image.jpg");

        var upload = () => _service.UploadAsync(content, file.Object, Root);

        await upload.Should().ThrowAsync<ArgumentException>();
        File.Exists(Neighbour).Should().BeTrue();
        _context.FileReferences.Should().BeEmpty();
    }

    [Fact]
    public void Attach_OriginalOutsideRoot_IsRefusedBeforeDelete()
    {
        var content = CreateContent("../neighbour.txt");
        var source = new FileInfo(Path.Combine(_directory, "incoming.jpg"));
        File.WriteAllText(source.FullName, "incoming");

        var attach = () => _service.Attach(content, source, Root);

        attach.Should().Throw<ArgumentException>();
        File.Exists(Neighbour).Should().BeTrue();
        _context.FileReferences.Should().BeEmpty();
    }

    [Fact]
    public void Attach_PathUnderRoot_ReplacesTheOriginalAndCopiesTheFile()
    {
        var original = WriteStoredFile("Source/original.jpg", "original");
        var content = CreateContent("/Source/original.jpg");
        var source = new FileInfo(Path.Combine(_directory, "incoming.jpg"));
        File.WriteAllText(source.FullName, "incoming");

        var result = _service.Attach(content, source, Root);

        File.Exists(original).Should().BeFalse();
        var copied = Path.Combine(Root, result.Path.MakeRelativePath());
        File.ReadAllText(copied).Should().Be("incoming");
        _context.FileReferences.Should().ContainSingle();
    }

    [Fact]
    public void Attach_RootIsWorkingDirectory_CopiesTheFileUnderTheWorkingDirectory()
    {
        // A uniquely named folder under the working directory holds the original and the copy.
        var folder = "file-reference-" + Guid.NewGuid().ToString("N");
        var folderPath = Path.Combine(Directory.GetCurrentDirectory(), folder);
        try
        {
            Directory.CreateDirectory(folderPath);
            var original = Path.Combine(folderPath, "original.jpg");
            File.WriteAllText(original, "original");
            var content = CreateContent($"{folder}/original.jpg");
            content.OtherSource = folder;
            var source = new FileInfo(Path.Combine(_directory, "incoming.jpg"));
            File.WriteAllText(source.FullName, "incoming");

            var result = _service.Attach(content, source, ".");

            File.Exists(original).Should().BeFalse();
            var copied = Path.Combine(Directory.GetCurrentDirectory(), result.Path.MakeRelativePath());
            Path.GetDirectoryName(copied).Should().Be(folderPath);
            File.ReadAllText(copied).Should().Be("incoming");
            _context.FileReferences.Should().ContainSingle();
        }
        finally
        {
            if (Directory.Exists(folderPath)) Directory.Delete(folderPath, true);
        }
    }

    [Fact]
    public void DeleteAndSave_OutsideRoot_IsRefusedBeforeDelete()
    {
        var entity = new FileReference(7, "text/plain", "neighbour.txt", "../neighbour.txt");
        _context.FileReferences.Add(entity);
        _context.SaveChanges();

        var delete = () => _service.DeleteAndSave(entity);

        delete.Should().Throw<ArgumentException>();
        File.Exists(Neighbour).Should().BeTrue();
        _context.FileReferences.Should().ContainSingle();
    }

    [Fact]
    public void DeleteAndSave_PathUnderRoot_DeletesTheFileAndTheReference()
    {
        var stored = WriteStoredFile("Source/image.jpg");
        var entity = new FileReference(7, "image/jpeg", "image.jpg", "/Source/image.jpg");
        _context.FileReferences.Add(entity);
        _context.SaveChanges();

        _service.DeleteAndSave(entity);

        File.Exists(stored).Should().BeFalse();
        _context.FileReferences.Should().BeEmpty();
    }
}
