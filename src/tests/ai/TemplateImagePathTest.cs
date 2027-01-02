using AwesomeAssertions;
using TNO.Entities;
using TNO.TemplateEngine.Models;
using TNO.TemplateEngine.Models.Notifications;

namespace TNO.Test.AI;

/// <summary>
/// Template images are read from under the upload folder and included as base64. An image path that
/// does not resolve under the upload folder is treated as a missing image.
/// </summary>
public sealed class TemplateImagePathTest : IDisposable
{
    private static readonly byte[] ImageBytes = [1, 2, 3, 4, 5];

    private readonly string _directory = Directory.CreateTempSubdirectory("tno-template-image-test-").FullName;

    /// <summary>
    /// The upload folder, ending with a separator as StorageOptions.GetUploadPath returns it.
    /// </summary>
    private string Root => Path.Combine(_directory, "storage") + Path.DirectorySeparatorChar;

    public TemplateImagePathTest()
    {
        Directory.CreateDirectory(Path.Combine(Root, "Source"));
        File.WriteAllBytes(Path.Combine(Root, "Source", "image.jpg"), ImageBytes);
        File.WriteAllBytes(Path.Combine(_directory, "neighbour.jpg"), ImageBytes);
    }

    public void Dispose() => Directory.Delete(_directory, true);

    private static ContentModel ImageContent(params string[] paths) => new()
    {
        ContentType = ContentType.Image,
        FileReferences = paths.Select(path => new FileReferenceModel { Path = path }).ToArray(),
    };

    [Theory]
    [InlineData("Source/image.jpg")]
    [InlineData("/Source/image.jpg")]
    [InlineData("%2FSource%2Fimage.jpg")]
    public void ImageUnderRoot_IsIncludedAsBase64(string path)
    {
        var model = new NotificationEngineContentModel(ImageContent(path), Root);

        model.Content.ImageContent.Should().Be(Convert.ToBase64String(ImageBytes));
    }

    [Theory]
    [InlineData("../neighbour.jpg")]
    [InlineData("Source/../../neighbour.jpg")]
    [InlineData("..%2Fneighbour.jpg")]
    public void ImageOutsideRoot_IsTreatedAsMissing(string path)
    {
        var model = new NotificationEngineContentModel(ImageContent(path), Root);

        model.Content.ImageContent.Should().BeNull();
    }

    [Fact]
    public void ContentWithoutFileReference_HasNoImage()
    {
        var model = new NotificationEngineContentModel(ImageContent(), Root);

        model.Content.ImageContent.Should().BeNull();
    }

    [Fact]
    public void MissingImageUnderRoot_HasNoImage()
    {
        var model = new NotificationEngineContentModel(ImageContent("Source/other.jpg"), Root);

        model.Content.ImageContent.Should().BeNull();
    }
}
