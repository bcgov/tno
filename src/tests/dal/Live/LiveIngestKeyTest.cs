using AwesomeAssertions;
using TNO.Core.Live;

namespace TNO.Test.DAL.Live;

/// <summary>
/// LiveIngestKey: random keys, stored only as a hash, verified in constant time.
/// </summary>
public class LiveIngestKeyTest
{
    [Fact]
    public void Generate_ReturnsDistinctUrlSafeKeys()
    {
        var a = LiveIngestKey.Generate();
        var b = LiveIngestKey.Generate();

        a.Should().NotBe(b);
        a.Should().MatchRegex("^[A-Za-z0-9_-]{43}$");
    }

    [Fact]
    public void Verify_AcceptsTheKeyOfTheHash()
    {
        var key = LiveIngestKey.Generate();

        LiveIngestKey.Verify(key, LiveIngestKey.Hash(key)).Should().BeTrue();
    }

    [Fact]
    public void Verify_RejectsAnotherKeyOrNoKey()
    {
        var hash = LiveIngestKey.Hash(LiveIngestKey.Generate());

        LiveIngestKey.Verify(LiveIngestKey.Generate(), hash).Should().BeFalse();
        LiveIngestKey.Verify("", hash).Should().BeFalse();
        LiveIngestKey.Verify(null, hash).Should().BeFalse();
    }

    [Fact]
    public void Hash_DoesNotContainTheKey()
    {
        var key = LiveIngestKey.Generate();

        LiveIngestKey.Hash(key).Should().NotContain(key);
    }
}
