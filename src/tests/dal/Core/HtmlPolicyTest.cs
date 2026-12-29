using AwesomeAssertions;
using TNO.Core.Html;

namespace TNO.Test.DAL.Core;

/// <summary>
/// Tests the HTML that content may carry: what rich text and inline text keep, what they remove,
/// that text stays text, and that applying a policy to its own output changes nothing.
/// </summary>
public class HtmlPolicyTest
{
    #region Variables
    /// <summary>
    /// An article as the policy writes it: headings, styled paragraphs, emphasis, a quote and lists.
    /// </summary>
    private const string StyledArticle =
        "<h1>Council approves budget</h1>\n" +
        "<h2 style=\"text-align: center\">The vote was unanimous</h2>\n" +
        "<p style=\"color: rgb(51, 51, 51); font-family: Georgia, serif; font-size: 14px; margin: 0 0 12px\">" +
        "The <strong>city council</strong> met on <em>Tuesday</em> and <u>approved</u> the <mark>budget</mark>.</p>\n" +
        "<blockquote style=\"padding-left: 16px\">\"It was a long night,\" the mayor said.</blockquote>\n" +
        "<ul><li>Roads</li><li>Parks</li></ul>\n" +
        "<ol start=\"3\"><li>Third reading</li><li>Fourth reading</li></ol>";

    /// <summary>
    /// A table as the policy writes it.
    /// </summary>
    private const string Table =
        "<table border=\"1\" style=\"border-collapse: collapse; width: 100%\">" +
        "<caption>Spending by area</caption>" +
        "<thead><tr><th scope=\"col\">Area</th><th scope=\"col\" colspan=\"2\">Amount</th></tr></thead>" +
        "<tbody><tr><td>Roads</td><td align=\"right\" style=\"background-color: rgb(238, 238, 238)\">12</td><td>million</td></tr></tbody>" +
        "</table>";

    /// <summary>
    /// A small image carried as data.
    /// </summary>
    private const string ImageData = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGNgYGBgAAAABQABh6FO1AAAAABJRU5ErkJggg==";

    /// <summary>
    /// Rich text of every kind the tests use, to show a second pass returns the first.
    /// </summary>
    public static TheoryData<string> RichTextSamples => new()
    {
        StyledArticle,
        Table,
        $"<p><img src=\"data:image/png;base64,{ImageData}\" alt=\"Chart\"></p>",
        "<p style=\"color:red;background:yellow;font:italic bold 12px/30px Georgia,serif;border:1px solid #ccc\">Styled</p>",
        "<p style=\"position: absolute; color: #00f\">Positioned</p>",
        "<p style=\"color: rgba(0, 0, 0, 0.5)\">Half transparent</p>",
        "<P CLASS=\"ql-align-center other\" ID=\"intro\" onclick=\"go()\">Text</P>",
        "<ol><li data-list=\"bullet\"><span class=\"ql-ui\" contenteditable=\"false\"></span>One</li></ol>",
        "<a href=\"https://example.com/a?b=1&c=2\" target=\"_blank\" rel=\"noopener noreferrer\" title='a \"b\" <c>'>link</a>",
        "<a href=\"tel:+12505550100\">Call</a> <a href=\"sms:+12505550100\">Text</a>",
        "<a href=\"ftp://example.com/file\">file</a><img src=\"data:image/svg+xml;base64,AAAA\" alt=\"drawing\">",
        "<script>var a = 1;</script><p>kept</p><style>p { color: red }</style><iframe src=\"https://example.com\">inner</iframe>",
        "<form action=\"/save\"><label>Name <input name=\"n\"></label><button>Go</button><p>para</p></form>",
        "<section><custom-tag>Custom <b>bold</b></custom-tag></section><!-- note -->",
        "<p>Use &lt;script&gt; to add code; growth was <2% &amp; fell. AT&T &nbsp; &copy; &eacute; \"quoted\" 1 > 0</p>",
        "Plain text with AT&T and a <2% change\nsecond line",
        "<html><head><title>Title</title></head><body><p>Document</p></body></html>",
        "<p>unclosed <b>bold <i>italic</p><p>next</p>",
        "<pre><code>&lt;div class=\"a\"&gt;\n  text\n&lt;/div&gt;</code></pre>",
    };

    /// <summary>
    /// Inline text of every kind the tests use, to show a second pass returns the first.
    /// </summary>
    public static TheoryData<string> InlineTextSamples => new()
    {
        "Council approves budget",
        "AT&T & others respond",
        "Growth <2% this year & beyond",
        "A <mark class=\"hit\">highlighted</mark> <b>bold</b> <u>underlined</u> headline",
        "<p>Paragraph</p><a href=\"https://example.com\">link</a><br>line<script>var a = 1;</script>",
        "<span style=\"color: red\">styled</span> &amp; &lt;b&gt; encoded",
        "a < b and c > d",
    };
    #endregion

    #region Rich text keeps
    [Fact]
    public void RichText_StyledArticle_IsKept()
    {
        HtmlPolicy.SanitizeRichText(StyledArticle).Should().Be(StyledArticle);
    }

    [Fact]
    public void RichText_Table_IsKept()
    {
        HtmlPolicy.SanitizeRichText(Table).Should().Be(Table);
    }

    [Theory]
    [InlineData("<img src=\"https://example.com/photo.jpg\" alt=\"The council\" width=\"640\" height=\"480\">")]
    [InlineData("<img src=\"/api/subscriber/contents/1/image\" alt=\"Front page\">")]
    [InlineData("<figure><img src=\"photo.webp\" alt=\"The mayor\"><figcaption>The mayor</figcaption></figure>")]
    public void RichText_Image_IsKept(string html)
    {
        HtmlPolicy.SanitizeRichText(html).Should().Be(html);
    }

    [Theory]
    [InlineData("png")]
    [InlineData("jpeg")]
    [InlineData("gif")]
    [InlineData("webp")]
    public void RichText_ImageData_IsKept(string type)
    {
        var html = $"<img src=\"data:image/{type};base64,{ImageData}\" alt=\"Chart\">";

        HtmlPolicy.SanitizeRichText(html).Should().Be(html);
    }

    [Fact]
    public void RichText_LargeImageData_IsKept()
    {
        var html = $"<p><img src=\"data:image/jpeg;base64,{new string('A', 4 * 1024 * 1024)}\" alt=\"Photo\"></p>";

        HtmlPolicy.SanitizeRichText(html).Should().Be(html);
    }

    [Theory]
    [InlineData("<a href=\"https://example.com/story\" target=\"_blank\" rel=\"noopener noreferrer\" title=\"Read more\">Read more</a>")]
    [InlineData("<a href=\"http://example.com/story?page=2&amp;sort=date\">Next page</a>")]
    [InlineData("<a href=\"mailto:newsroom@example.com\">Email the newsroom</a>")]
    [InlineData("<a href=\"tel:+12505550100\">Call the newsroom</a>")]
    [InlineData("<a href=\"sms:+12505550100\">Text the newsroom</a>")]
    [InlineData("<a href=\"/view/12\">Relative</a>")]
    [InlineData("<a href=\"#summary\">Summary</a>")]
    public void RichText_Link_IsKept(string html)
    {
        HtmlPolicy.SanitizeRichText(html).Should().Be(html);
    }

    [Theory]
    [InlineData("<p class=\"ql-align-center\">Centred</p>")]
    [InlineData("<p class=\"ql-indent-2 ql-align-justify\">Indented</p>")]
    [InlineData("<p><span class=\"ql-size-large ql-font-serif\">Large</span></p>")]
    [InlineData("<ol><li data-list=\"bullet\"><span class=\"ql-ui\"></span>Bullet</li><li data-list=\"ordered\"><span class=\"ql-ui\"></span>Numbered</li></ol>")]
    public void RichText_EditorFormatting_IsKept(string html)
    {
        HtmlPolicy.SanitizeRichText(html).Should().Be(html);
    }

    [Fact]
    public void RichText_StyleShorthand_IsKeptAsItsAllowedProperties()
    {
        var html = "<p style=\"color:red;background:yellow;font:italic bold 12px/30px Georgia,serif;border:1px solid #ccc\">Styled</p>";

        HtmlPolicy.SanitizeRichText(html).Should().Be(
            "<p style=\"color: rgb(255, 0, 0); background-color: rgb(255, 255, 0); font-family: Georgia, serif; font-size: 12px; " +
            "font-weight: bold; font-style: italic; line-height: 30px; border: 1px solid rgb(204, 204, 204)\">Styled</p>");
    }

    [Fact]
    public void RichText_TransparentColour_IsKept()
    {
        var html = "<p style=\"color: rgba(0, 0, 0, 0.5)\">Half transparent</p>";

        HtmlPolicy.SanitizeRichText(html).Should().Be(html);
    }
    #endregion

    #region Rich text removes
    [Theory]
    [InlineData("<script>var a = 1;</script>")]
    [InlineData("<noscript><p>Scripting is off</p></noscript>")]
    [InlineData("<template><p>Template</p></template>")]
    [InlineData("<style>p { color: red }</style>")]
    [InlineData("<iframe src=\"https://example.com\">Frame</iframe>")]
    [InlineData("<object data=\"movie.swf\"><p>Fallback</p></object>")]
    [InlineData("<embed src=\"movie.swf\">")]
    [InlineData("<button type=\"button\">Go</button>")]
    [InlineData("<input name=\"email\" value=\"a\">")]
    [InlineData("<select><option>One</option></select>")]
    [InlineData("<textarea>Notes</textarea>")]
    [InlineData("<video src=\"clip.mp4\">No video</video>")]
    [InlineData("<audio src=\"clip.mp3\">No audio</audio>")]
    [InlineData("<svg><circle r=\"1\"></circle><text>Drawing</text></svg>")]
    [InlineData("<!-- a comment -->")]
    public void RichText_UnsupportedMarkup_IsRemoved(string markup)
    {
        HtmlPolicy.SanitizeRichText($"<p>Before</p>{markup}<p>After</p>").Should().Be("<p>Before</p><p>After</p>");
    }

    [Fact]
    public void RichText_UnsupportedMarkupInsideUnsupportedMarkup_IsRemoved()
    {
        var html = "<p>Before</p><object><script>var a = 1;</script><iframe>Frame</iframe></object><select><script>var b = 2;</script></select><p>After</p>";

        HtmlPolicy.SanitizeRichText(html).Should().Be("<p>Before</p><p>After</p>");
    }

    [Fact]
    public void RichText_Form_IsRemovedAndItsTextIsKept()
    {
        var html = "<form action=\"/save\" method=\"post\"><label>Name <input name=\"name\"></label><button>Save</button><p>Thank you.</p></form>";

        HtmlPolicy.SanitizeRichText(html).Should().Be("Name <p>Thank you.</p>");
    }

    [Fact]
    public void RichText_UnknownElement_IsRemovedAndItsContentIsKept()
    {
        var html = "<section><custom-tag>Custom <b>bold</b></custom-tag></section>";

        HtmlPolicy.SanitizeRichText(html).Should().Be("<section>Custom <b>bold</b></section>");
    }

    [Theory]
    [InlineData("<p onclick=\"go()\">Text</p>", "<p>Text</p>")]
    [InlineData("<a href=\"https://example.com\" onmouseover=\"go()\">Text</a>", "<a href=\"https://example.com\">Text</a>")]
    [InlineData("<img src=\"photo.jpg\" onload=\"go()\" onerror=\"go()\">", "<img src=\"photo.jpg\">")]
    [InlineData("<div onfocus=\"go()\" tabindex=\"0\">Text</div>", "<div>Text</div>")]
    public void RichText_EventAttribute_IsRemoved(string html, string expected)
    {
        HtmlPolicy.SanitizeRichText(html).Should().Be(expected);
    }

    [Theory]
    [InlineData("<p id=\"intro\" name=\"intro\">Text</p>", "<p>Text</p>")]
    [InlineData("<p contenteditable=\"true\" draggable=\"true\">Text</p>", "<p>Text</p>")]
    [InlineData("<p data-list=\"bullet\" data-id=\"7\">Text</p>", "<p data-list=\"bullet\">Text</p>")]
    [InlineData("<img src=\"photo.jpg\" srcset=\"photo-2x.jpg 2x\">", "<img src=\"photo.jpg\">")]
    [InlineData("<p class=\"modal ql-align-right header\">Text</p>", "<p class=\"ql-align-right\">Text</p>")]
    [InlineData("<p class=\"modal\">Text</p>", "<p>Text</p>")]
    public void RichText_UnsupportedAttribute_IsRemoved(string html, string expected)
    {
        HtmlPolicy.SanitizeRichText(html).Should().Be(expected);
    }

    [Theory]
    [InlineData("ftp://example.com/file.txt")]
    [InlineData("file:///home/file.txt")]
    [InlineData("javascript:void(0)")]
    [InlineData("data:text/html;base64,AAAA")]
    [InlineData("data:image/png;base64,AAAA")]
    public void RichText_LinkWithUnsupportedScheme_LosesItsAddress(string address)
    {
        HtmlPolicy.SanitizeRichText($"<a href=\"{address}\">Text</a>").Should().Be("<a>Text</a>");
    }

    [Theory]
    [InlineData("ftp://example.com/photo.png")]
    [InlineData("data:image/svg+xml;base64,AAAA")]
    [InlineData("data:text/html;base64,AAAA")]
    [InlineData("data:image/png,AAAA")]
    public void RichText_ImageWithUnsupportedSource_LosesItsSource(string source)
    {
        HtmlPolicy.SanitizeRichText($"<img src=\"{source}\" alt=\"Chart\">").Should().Be("<img alt=\"Chart\">");
    }

    [Theory]
    [InlineData("<p style=\"position: absolute; top: 0; z-index: 10; color: #00f\">Text</p>", "<p style=\"color: rgb(0, 0, 255)\">Text</p>")]
    [InlineData("<p style=\"display: none; float: right; width: 50%\">Text</p>", "<p style=\"width: 50%\">Text</p>")]
    [InlineData("<p style=\"background-image: url(https://example.com/a.png); padding: 4px\">Text</p>", "<p style=\"padding: 4px\">Text</p>")]
    [InlineData("<p style=\"position: fixed\">Text</p>", "<p>Text</p>")]
    public void RichText_UnsupportedStyleProperty_IsRemoved(string html, string expected)
    {
        HtmlPolicy.SanitizeRichText(html).Should().Be(expected);
    }

    [Fact]
    public void RichText_Document_ReturnsItsBody()
    {
        var html = "<!DOCTYPE html><html><head><title>Title</title><style>p { color: red }</style></head><body onload=\"go()\"><p>Document</p></body></html>";

        HtmlPolicy.SanitizeRichText(html).Should().Be("<p>Document</p>");
    }

    [Fact]
    public void RichText_UnclosedElements_AreClosed()
    {
        var html = "<p>unclosed <b>bold <i>italic</p><p>next</p>";

        HtmlPolicy.SanitizeRichText(html).Should().Be("<p>unclosed <b>bold <i>italic</i></b></p><p><b><i>next</i></b></p>");
    }
    #endregion

    #region Rich text and text
    [Theory]
    [InlineData("<p>Add a &lt;script&gt; element to the page.</p>")]
    [InlineData("<pre><code>&lt;div class=\"a\"&gt;\n  text\n&lt;/div&gt;</code></pre>")]
    [InlineData("<p>Tom &amp; Jerry, 1 &lt; 2 and 2 &gt; 1, non&nbsp;breaking.</p>")]
    public void RichText_CodeShownAsText_IsKeptAsText(string html)
    {
        HtmlPolicy.SanitizeRichText(html).Should().Be(html);
    }

    [Fact]
    public void RichText_LessThanBeforeANumber_IsKeptAsText()
    {
        HtmlPolicy.SanitizeRichText("<p>Growth was <2% this year.</p>").Should().Be("<p>Growth was &lt;2% this year.</p>");
    }

    [Fact]
    public void RichText_PlainText_IsEncodedOnce()
    {
        var once = HtmlPolicy.SanitizeRichText("AT&T said growth was <2%\nand 1 > 0.");

        once.Should().Be("AT&amp;T said growth was &lt;2%\nand 1 &gt; 0.");
        HtmlPolicy.SanitizeRichText(once).Should().Be(once);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \n")]
    public void RichText_NoContent_IsReturnedUnchanged(string? html)
    {
        HtmlPolicy.SanitizeRichText(html).Should().Be(html);
    }

    [Theory]
    [MemberData(nameof(RichTextSamples))]
    public void RichText_SecondPass_ChangesNothing(string html)
    {
        var once = HtmlPolicy.SanitizeRichText(html);

        HtmlPolicy.SanitizeRichText(once).Should().Be(once);
    }

    [Fact]
    public void RichText_CalledFromManyThreads_ReturnsTheSameResult()
    {
        var samples = RichTextSamples.Select(row => row.Data).ToArray();
        var expected = samples.Select(HtmlPolicy.SanitizeRichText).ToArray();
        var results = new string?[samples.Length * 20];

        Parallel.For(0, results.Length, i => results[i] = HtmlPolicy.SanitizeRichText(samples[i % samples.Length]));

        results.Should().Equal(Enumerable.Range(0, results.Length).Select(i => expected[i % samples.Length]));
    }
    #endregion

    #region Inline text
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Council approves budget")]
    [InlineData("AT&T & others respond")]
    [InlineData("Tom &amp; Jerry &nbsp; 5 > 3 \"quoted\" 'single'")]
    [InlineData("  Spaces kept  ")]
    public void InlineText_WithoutMarkup_IsReturnedUnchanged(string? text)
    {
        HtmlPolicy.SanitizeInlineText(text).Should().BeSameAs(text);
    }

    [Fact]
    public void InlineText_EmphasisAndHighlighting_AreKept()
    {
        var text = "A <mark>highlighted</mark> <b>bold</b> <i>italic</i> <em>emphasised</em> <strong>strong</strong> headline";

        HtmlPolicy.SanitizeInlineText(text).Should().Be(text);
    }

    [Theory]
    [InlineData("A <mark class=\"hit\" style=\"color: red\" onclick=\"go()\">highlighted</mark> headline", "A <mark>highlighted</mark> headline")]
    [InlineData("<p>Paragraph</p><br>line", "Paragraphline")]
    [InlineData("<a href=\"https://example.com\">A link</a> and <u>underlined</u> <span style=\"color: red\">styled</span> text", "A link and underlined styled text")]
    [InlineData("<h1>Heading</h1><img src=\"photo.jpg\" alt=\"Photo\">", "Heading")]
    [InlineData("Headline<!-- a comment -->", "Headline")]
    public void InlineText_OtherMarkup_IsRemovedAndItsTextIsKept(string text, string expected)
    {
        HtmlPolicy.SanitizeInlineText(text).Should().Be(expected);
    }

    [Theory]
    [InlineData("<script>var a = 1;</script>")]
    [InlineData("<style>p { color: red }</style>")]
    [InlineData("<iframe src=\"https://example.com\">Frame</iframe>")]
    [InlineData("<object data=\"movie.swf\">Fallback</object>")]
    [InlineData("<button>Go</button>")]
    public void InlineText_UnsupportedMarkup_IsRemoved(string markup)
    {
        HtmlPolicy.SanitizeInlineText($"Before {markup}after").Should().Be("Before after");
    }

    [Theory]
    [InlineData("Growth <2% this year", "Growth &lt;2% this year")]
    [InlineData("a < b and c > d", "a &lt; b and c &gt; d")]
    [InlineData("<b>R&amp;D</b> &lt;script&gt; explained", "<b>R&amp;D</b> &lt;script&gt; explained")]
    public void InlineText_TextThatLooksLikeMarkup_IsKeptAsText(string text, string expected)
    {
        HtmlPolicy.SanitizeInlineText(text).Should().Be(expected);
    }

    [Theory]
    [MemberData(nameof(InlineTextSamples))]
    public void InlineText_SecondPass_ChangesNothing(string text)
    {
        var once = HtmlPolicy.SanitizeInlineText(text);

        HtmlPolicy.SanitizeInlineText(once).Should().Be(once);
    }
    #endregion
}
