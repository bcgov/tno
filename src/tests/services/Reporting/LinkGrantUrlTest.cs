using TNO.Services.Reporting;

namespace TNO.Test.Services.Reporting;

/// <summary>
/// An emailed report's links to its own instance carry the link grant; nothing else in the body changes.
/// </summary>
public class LinkGrantUrlTest
{
    const string Token = "dGVzdC10b2tlbi12YWx1ZQ";
    const long InstanceId = 42;

    /// <summary>
    /// The footer link the stored report template builds.
    /// </summary>
    static string Footer(string url) => $"<a style=\"text-transform:uppercase; color:#fff;\" href=\"{url}\" target=\"_blank\">View this report as a web page</a>";

    [Theory]
    [InlineData("https://mmi.gov.bc.ca/")]
    [InlineData("https://mmi.gov.bc.ca")]
    public void Apply_InstanceLink_GainsTheFragment(string subscriberAppUrl)
    {
        var body = Footer("https://mmi.gov.bc.ca/report/instances/42/view");

        var result = LinkGrantUrl.Apply(body, subscriberAppUrl, InstanceId, Token);

        Assert.Equal(Footer($"https://mmi.gov.bc.ca/report/instances/42/view#g={Token}"), result);
    }

    [Fact]
    public void Apply_EveryInstanceLink_GainsTheFragment()
    {
        var body = $"{Footer("https://mmi.gov.bc.ca/report/instances/42/view")}<p>text</p>{Footer("https://mmi.gov.bc.ca/report/instances/42/view")}";

        var result = LinkGrantUrl.Apply(body, "https://mmi.gov.bc.ca/", InstanceId, Token);

        var link = $"https://mmi.gov.bc.ca/report/instances/42/view#g={Token}";
        Assert.Equal($"{Footer(link)}<p>text</p>{Footer(link)}", result);
    }

    [Theory]
    [InlineData("https://mmi.gov.bc.ca/report/instances/42/view?a=1", "https://mmi.gov.bc.ca/report/instances/42/view?a=1#g=")]
    [InlineData("https://mmi.gov.bc.ca/report/instances/42/view?a=1&amp;b=2", "https://mmi.gov.bc.ca/report/instances/42/view?a=1&amp;b=2#g=")]
    public void Apply_LinkWithQuery_KeepsTheQueryAndGainsTheFragmentAfterIt(string url, string expected)
    {
        var result = LinkGrantUrl.Apply(Footer(url), "https://mmi.gov.bc.ca/", InstanceId, Token);

        Assert.Equal(Footer($"{expected}{Token}"), result);
    }

    [Fact]
    public void Apply_SingleQuotedAttributeAndPlainText_GainTheFragment()
    {
        var body = "<a href='https://mmi.gov.bc.ca/report/instances/42/view'>View</a>\nhttps://mmi.gov.bc.ca/report/instances/42/view\n";

        var result = LinkGrantUrl.Apply(body, "https://mmi.gov.bc.ca/", InstanceId, Token);

        Assert.Equal($"<a href='https://mmi.gov.bc.ca/report/instances/42/view#g={Token}'>View</a>\nhttps://mmi.gov.bc.ca/report/instances/42/view#g={Token}\n", result);
    }

    [Theory]
    // Another instance.
    [InlineData("https://mmi.gov.bc.ca/report/instances/43/view")]
    [InlineData("https://mmi.gov.bc.ca/report/instances/420/view")]
    [InlineData("https://mmi.gov.bc.ca/report/instances/142/view")]
    // The report rather than its instance.
    [InlineData("https://mmi.gov.bc.ca/reports/42/view")]
    // Another host or path.
    [InlineData("https://other.example.com/report/instances/42/view")]
    [InlineData("https://mmi.gov.bc.ca.other.example.com/report/instances/42/view")]
    [InlineData("https://mmi.gov.bc.ca/app/report/instances/42/view")]
    [InlineData("https://mmi.gov.bc.ca/report/instances/42/view/extra")]
    [InlineData("https://mmi.gov.bc.ca/report/instances/42/viewer")]
    // A link that already has a fragment.
    [InlineData("https://mmi.gov.bc.ca/report/instances/42/view#top")]
    // The instance link inside another URL.
    [InlineData("https://other.example.com/?next=https://mmi.gov.bc.ca/report/instances/42/view")]
    public void Apply_OtherLink_IsUnchanged(string url)
    {
        var body = Footer(url);

        var result = LinkGrantUrl.Apply(body, "https://mmi.gov.bc.ca/", InstanceId, Token);

        Assert.Equal(body, result);
    }

    [Fact]
    public void Apply_UnrelatedText_IsUnchanged()
    {
        var body = "<p>report/instances/42/view</p><img src=\"https://mmi.gov.bc.ca/assets/reports/MMI_logo_white.png\" width=\"600\">";

        var result = LinkGrantUrl.Apply(body, "https://mmi.gov.bc.ca/", InstanceId, Token);

        Assert.Equal(body, result);
    }

    [Theory]
    [InlineData(null, InstanceId, Token)]
    [InlineData(" ", InstanceId, Token)]
    [InlineData("https://mmi.gov.bc.ca/", 0, Token)]
    [InlineData("https://mmi.gov.bc.ca/", InstanceId, null)]
    [InlineData("https://mmi.gov.bc.ca/", InstanceId, "")]
    public void Apply_MissingValue_ReturnsTheBodyUnchanged(string? subscriberAppUrl, long instanceId, string? token)
    {
        var body = Footer("https://mmi.gov.bc.ca/report/instances/42/view");

        var result = LinkGrantUrl.Apply(body, subscriberAppUrl, instanceId, token);

        Assert.Equal(body, result);
    }
}
