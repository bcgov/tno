using System.Text.Json;
using AwesomeAssertions;
using TNO.Core.Live;

namespace TNO.Test.DAL.Live;

/// <summary>
/// LiveKeywordMatcher: whole words and phrases, case- and accent-insensitive, punctuation ignored.
/// The vectors are shared with the subscriber app's findKeywordMatches.
/// </summary>
public class LiveKeywordMatcherTest
{
    private record Vector(string Text, string[] Keywords, string? Match);

    public static TheoryData<int> VectorIndexes()
    {
        var data = new TheoryData<int>();
        for (var i = 0; i < LoadVectors().Length; i++) data.Add(i);
        return data;
    }

    private static Vector[] LoadVectors()
    {
        var path = Path.Combine(FindRepositoryRoot(), "src", "libs", "core", "Live", "keyword-match-vectors.json");
        return JsonSerializer.Deserialize<Vector[]>(File.ReadAllText(path), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "src", "libs", "core", "Live")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found");
    }

    [Theory]
    [MemberData(nameof(VectorIndexes))]
    public void FindFirst_MatchesSharedVectors(int index)
    {
        var vector = LoadVectors()[index];

        LiveKeywordMatcher.FindFirst(vector.Text, vector.Keywords).Should().Be(vector.Match, vector.Text);
    }

    [Fact]
    public void Match_ReturnsEachMatchingGroupOnce()
    {
        var groups = new (int, IEnumerable<string>)[]
        {
            (1, new[] { "housing", "rent" }),
            (2, new[] { "carbon tax" }),
            (3, new[] { "health" }),
        };

        var result = LiveKeywordMatcher.Match("Housing costs and rent, and the carbon tax.", groups).ToArray();

        result.Should().BeEquivalentTo(new[] { new LiveKeywordMatch(1, "housing"), new LiveKeywordMatch(2, "carbon tax") });
    }

    [Fact]
    public void Excerpt_ShortTextIsUnchanged()
    {
        LiveKeywordMatcher.Excerpt("The carbon tax rises.", "carbon tax").Should().Be("The carbon tax rises.");
    }

    [Fact]
    public void Excerpt_LongTextIsCutAroundTheKeyword()
    {
        var before = String.Join(" ", Enumerable.Repeat("before", 100));
        var after = String.Join(" ", Enumerable.Repeat("after", 100));

        var result = LiveKeywordMatcher.Excerpt($"{before} the carbon tax {after}", "carbon tax", 200);

        result.Should().Contain("carbon tax");
        result.Should().StartWith("… ").And.EndWith(" …");
        result.Length.Should().BeLessThanOrEqualTo(204);
    }
}
