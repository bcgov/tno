using Microsoft.AspNetCore.Http;
using TNO.Entities;
using TNO.Models.Filters;

namespace TNO.Test.DAL.Models;

public class ContentFileReferenceTest
{
    [Fact]
    public void Constructor1()
    {
        // Arrange
        var now = DateTime.UtcNow;
        var text = "Hello World from a Fake File";
        var fileName = "test.pdf";
        var stream = new MemoryStream();
        var writer = new StreamWriter(stream);
        writer.Write(text);
        writer.Flush();
        stream.Position = 0;

        var content = new Content("uid", "headline", "source", 0, 0, 0)
        {
            Id = 1
        };
        var file = new FormFile(stream, 0, stream.Length, "id_from_form", fileName)
        {
            Headers = new HeaderDictionary(),
            ContentType = "plain/text"
        };

        // Act
        var item = new ContentFileReference(content, file);

        // Assert
        Assert.Equal(0, item.Id);
        Assert.Equal(content.Id, item.ContentId);
        Assert.Equal(content.Version, item.Version);
        Assert.Equal(content, item.Content);
        Assert.Equal(file, item.File);
        Assert.Equal($"source{Path.DirectorySeparatorChar}source-1.pdf", item.Path);
        Assert.Equal(file.FileName, item.FileName);
        Assert.Equal("plain/text", item.ContentType);
        Assert.Equal(file.Length, item.Size);
        Assert.Equal(0, item.RunningTime);

        Assert.Equal(content.CreatedBy, item.CreatedBy);
        Assert.True(item.CreatedOn >= now);
        Assert.Equal(content.UpdatedBy, item.UpdatedBy);
        Assert.True(item.UpdatedOn >= now);
    }

    private static Content CreateContent(string source, long id = 5)
    {
        return new Content("uid", "headline", source, 0, 0, 0) { Id = id };
    }

    private static readonly char[] Separators = ['/', '\\'];

    [Fact]
    public void GenerateFilePath_SourceWithSpace_UsesUnderscore()
    {
        var path = ContentFileReference.GenerateFilePath(CreateContent("Vancouver Sun"), "clip.mp4");

        Assert.Equal(Path.Combine("Vancouver_Sun", "Vancouver_Sun-5.mp4"), path);
    }

    [Fact]
    public void GenerateFilePath_SourceWithSeparators_HasOneDirectoryLevel()
    {
        var path = ContentFileReference.GenerateFilePath(CreateContent("one/two\\three"), "clip.mp4");

        Assert.Equal(1, path.Count(c => Separators.Contains(c)));
        Assert.Equal(Path.Combine("one_two_three", "one_two_three-5.mp4"), path);
    }

    [Fact]
    public void GenerateFileName_SourceWithOtherCharacters_KeepsAllowedCharacters()
    {
        var name = ContentFileReference.GenerateFileName(CreateContent("O'Brien $News; (Montréal)"), "clip.mp4");

        Assert.Equal("O_Brien_News_Montr_al_-5.mp4", name);
        Assert.Matches("^[A-Za-z0-9._-]+$", name);
    }

    [Fact]
    public void GenerateFileName_RepeatedUnderscores_Collapse()
    {
        var name = ContentFileReference.GenerateFileName(CreateContent("a___b  c"), "clip.mp4");

        Assert.Equal("a_b_c-5.mp4", name);
    }

    [Fact]
    public void GenerateFileName_LeadingDots_AreRemoved()
    {
        var name = ContentFileReference.GenerateFileName(CreateContent("..source"), "clip.mp4");

        Assert.Equal("source-5.mp4", name);
    }

    [Fact]
    public void GenerateFileName_LongSource_IsCappedAt100()
    {
        var name = ContentFileReference.GenerateFileName(CreateContent(new string('a', 300)), "clip.mp4");

        Assert.Equal($"{new string('a', 100)}-5.mp4", name);
    }

    [Theory]
    [InlineData("clip.mp-4")]
    [InlineData("clip.abcdefghijk")]
    [InlineData("clip.m p4")]
    public void GenerateFileName_UnsupportedExtension_IsDropped(string file)
    {
        var name = ContentFileReference.GenerateFileName(CreateContent("source"), file);

        Assert.Equal("source-5", name);
    }

    [Fact]
    public void GenerateFileName_UpperCaseExtension_IsKept()
    {
        var name = ContentFileReference.GenerateFileName(CreateContent("source"), "clip.MP4");

        Assert.Equal("source-5.MP4", name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t")]
    [InlineData("...")]
    public void GenerateFilePath_EmptySource_Throws(string source)
    {
        Assert.Throws<ArgumentException>(() => ContentFileReference.GenerateFilePath(CreateContent(source), "clip.mp4"));
    }
}
