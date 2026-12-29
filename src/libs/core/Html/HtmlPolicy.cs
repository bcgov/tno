using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using Ganss.Xss;

namespace TNO.Core.Html;

/// <summary>
/// HtmlPolicy static class, the rules for the HTML that content may carry.
/// Rich text keeps the formatting of an article; inline text keeps emphasis and highlighting only.
/// Both return markup that can be placed in an HTML element as it is, and both return the same
/// value when given their own output.
/// </summary>
public static partial class HtmlPolicy
{
    #region Variables
    /// <summary>
    /// The elements rich text keeps. Any other element is removed: its text and its allowed
    /// child elements stay, unless the element is in <see cref="ElementsRemovedWithContent"/>.
    /// </summary>
    private static readonly string[] RichTextElements =
    [
        // Paragraphs, headings and sections.
        "p", "br", "hr", "div", "span", "pre",
        "h1", "h2", "h3", "h4", "h5", "h6",
        "article", "section", "header", "footer", "aside", "main", "address",
        // Emphasis and other text level formatting.
        "b", "strong", "i", "em", "u", "s", "strike", "del", "ins", "mark", "small", "big",
        "sub", "sup", "code", "kbd", "samp", "var", "tt", "abbr", "time", "font", "center", "wbr",
        // Lists.
        "ul", "ol", "li", "dl", "dt", "dd",
        // Quotes.
        "blockquote", "q", "cite",
        // Links and images.
        "a", "img", "figure", "figcaption",
        // Tables.
        "table", "caption", "colgroup", "col", "thead", "tbody", "tfoot", "tr", "th", "td",
    ];

    /// <summary>
    /// The attributes rich text keeps. An attribute that holds an address is also checked against
    /// <see cref="UrlSchemes"/>, and 'style' and 'class' against their own lists.
    /// </summary>
    private static readonly string[] RichTextAttributes =
    [
        "style", "class", "title", "lang", "dir", "align", "valign", "width", "height",
        // Links and images.
        "href", "target", "rel", "src", "alt", "cite", "datetime",
        // Lists.
        "start", "type", "reversed", "value", "data-list",
        // Tables.
        "colspan", "rowspan", "span", "scope", "headers", "border", "cellpadding", "cellspacing", "bgcolor",
        // The font element.
        "color", "face", "size",
    ];

    /// <summary>
    /// The inline style properties rich text keeps: colour, background colour, font, text,
    /// margin, padding, border, width, height and alignment.
    /// </summary>
    private static readonly string[] RichTextStyleProperties =
    [
        "color", "background-color",
        "font", "font-family", "font-size", "font-style", "font-variant", "font-weight", "line-height",
        "text-align", "text-decoration", "text-decoration-color", "text-decoration-line", "text-decoration-style",
        "text-indent", "text-transform", "letter-spacing", "word-spacing", "white-space", "vertical-align",
        "margin", "margin-top", "margin-right", "margin-bottom", "margin-left",
        "padding", "padding-top", "padding-right", "padding-bottom", "padding-left",
        "border", "border-color", "border-style", "border-width", "border-collapse", "border-spacing",
        "border-top", "border-top-color", "border-top-style", "border-top-width",
        "border-right", "border-right-color", "border-right-style", "border-right-width",
        "border-bottom", "border-bottom-color", "border-bottom-style", "border-bottom-width",
        "border-left", "border-left-color", "border-left-style", "border-left-width",
        "width", "min-width", "max-width", "height", "min-height", "max-height",
    ];

    /// <summary>
    /// The class names rich text keeps. They are the ones the application's editor writes for
    /// alignment, indent, size, font, direction and list markers; a list of fixed names, so
    /// content cannot take on the application's own styles.
    /// </summary>
    private static readonly string[] RichTextClasses =
    [
        "ql-align-right", "ql-align-center", "ql-align-justify",
        "ql-indent-1", "ql-indent-2", "ql-indent-3", "ql-indent-4",
        "ql-indent-5", "ql-indent-6", "ql-indent-7", "ql-indent-8",
        "ql-size-small", "ql-size-large", "ql-size-huge",
        "ql-font-serif", "ql-font-monospace",
        "ql-direction-rtl",
        "ql-ui",
    ];

    /// <summary>
    /// The elements inline text keeps. They keep no attributes.
    /// </summary>
    private static readonly string[] InlineTextElements = ["mark", "b", "i", "em", "strong"];

    /// <summary>
    /// The address schemes a link or an image may use. An address without a scheme is relative
    /// and is kept.
    /// </summary>
    private static readonly string[] UrlSchemes = ["http", "https", "mailto", "tel", "sms"];

    /// <summary>
    /// The elements that are removed together with everything inside them: scripting, style
    /// sheets, frames, embedded objects, form controls, media and drawing. Their content is
    /// code, settings or fallback text, not part of the article.
    /// </summary>
    private static readonly HashSet<string> ElementsRemovedWithContent = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "noscript", "template", "style", "title",
        "iframe", "frame", "frameset", "noframes",
        "object", "embed", "applet", "noembed",
        "button", "select", "datalist", "optgroup", "option", "textarea", "output", "meter", "progress",
        "audio", "video", "canvas", "map", "svg", "math",
        "xmp", "listing", "plaintext",
    };

    private static readonly Lazy<HtmlSanitizer> RichText = new(() => Create(
        RichTextElements,
        RichTextAttributes,
        RichTextStyleProperties,
        RichTextClasses,
        allowImageData: true));

    private static readonly Lazy<HtmlSanitizer> InlineText = new(() => Create(
        InlineTextElements,
        [],
        [],
        [],
        allowImageData: false));
    #endregion

    #region Methods
    /// <summary>
    /// Apply the rich text policy to the HTML of an article body or summary.
    /// Keeps paragraphs, headings, emphasis, lists, quotes, links, images, tables, highlighting
    /// and inline styles limited to a list of properties.
    /// Removes scripting elements, event attributes, frames, embedded objects, forms and style
    /// sheets, and addresses that are not 'http', 'https', 'mailto', 'tel', 'sms' or relative.
    /// An image may also carry its own PNG, JPEG, GIF or WebP data.
    /// Text is returned HTML encoded, so text that looks like markup stays text.
    /// </summary>
    /// <param name="html">The HTML to clean.</param>
    /// <returns>The cleaned HTML; null or empty when the value given is.</returns>
    [return: NotNullIfNotNull(nameof(html))]
    public static string? SanitizeRichText(string? html)
    {
        if (String.IsNullOrEmpty(html)) return html;
        return RichText.Value.Sanitize(html);
    }

    /// <summary>
    /// Apply the inline text policy to a single line of text, such as a headline or a byline.
    /// A value without a '&lt;' character holds no markup and is returned as it is.
    /// Otherwise keeps 'mark', 'b', 'i', 'em' and 'strong' without attributes, removes all
    /// other markup and returns the text HTML encoded.
    /// </summary>
    /// <param name="text">The text to clean.</param>
    /// <returns>The cleaned text; null or empty when the value given is.</returns>
    [return: NotNullIfNotNull(nameof(text))]
    public static string? SanitizeInlineText(string? text)
    {
        if (String.IsNullOrEmpty(text) || !text.Contains('<')) return text;
        return InlineText.Value.Sanitize(text);
    }
    #endregion

    #region Helpers
    /// <summary>
    /// Create a sanitizer that keeps only what the lists name.
    /// A sanitizer is configured once and then only read, which is what lets it be shared.
    /// </summary>
    /// <param name="elements">The elements to keep.</param>
    /// <param name="attributes">The attributes to keep.</param>
    /// <param name="styleProperties">The inline style properties to keep.</param>
    /// <param name="classes">The class names to keep.</param>
    /// <param name="allowImageData">Whether an image may carry its own data.</param>
    /// <returns>A new sanitizer.</returns>
    private static HtmlSanitizer Create(
        string[] elements,
        string[] attributes,
        string[] styleProperties,
        string[] classes,
        bool allowImageData)
    {
        var sanitizer = new HtmlSanitizer(new HtmlSanitizerOptions
        {
            AllowedTags = Set(elements),
            AllowedAttributes = Set(attributes),
            AllowedCssProperties = Set(styleProperties),
            AllowedCssClasses = Set(classes),
            AllowedAtRules = new HashSet<AngleSharp.Css.Dom.CssRuleType>(),
            AllowedSchemes = Set(UrlSchemes),
            UriAttributes = Set(HtmlSanitizerDefaults.UriAttributes),
            UriListAttributes = Set(HtmlSanitizerDefaults.UriListAttributes),
            AllowCssCustomProperties = false,
            AllowDataAttributes = false,
        })
        {
            // An element that is not kept leaves its text and its allowed child elements behind.
            KeepChildNodes = true,
        };

        sanitizer.RemovingTag += (_, e) =>
        {
            if (!ElementsRemovedWithContent.Contains(e.Tag.LocalName)) return;

            // Take the element out with its content, in place of leaving the content behind.
            e.Tag.Remove();
            e.Cancel = true;
        };

        if (styleProperties.Length > 0)
        {
            // The style serializer writes every colour as 'rgba()'. A colour without transparency
            // is written as 'rgb()', which mail clients that do not read 'rgba()' also show.
            sanitizer.PostProcessNode += (_, e) =>
            {
                if (e.Node is IElement element
                    && element.GetAttribute("style") is { } style
                    && style.Contains("rgba(", StringComparison.Ordinal))
                    element.SetAttribute("style", OpaqueColour().Replace(style, "rgb($1, $2, $3)"));
            };
        }

        if (allowImageData)
        {
            sanitizer.RemovingAttribute += (_, e) =>
            {
                if (e.Reason == RemoveReason.NotAllowedUrlValue
                    && e.Tag.LocalName.Equals("img", StringComparison.OrdinalIgnoreCase)
                    && e.Attribute.Name.Equals("src", StringComparison.OrdinalIgnoreCase)
                    && ImageData().IsMatch(e.Attribute.Value))
                    e.Cancel = true;
            };
        }

        return sanitizer;
    }

    /// <summary>
    /// Copy the values into a set that ignores case.
    /// </summary>
    /// <param name="values"></param>
    /// <returns></returns>
    private static HashSet<string> Set(IEnumerable<string> values) => new(values, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Image data an image element may carry: base64 PNG, JPEG, GIF or WebP.
    /// </summary>
    [GeneratedRegex(@"^data:image/(?:png|jpeg|gif|webp);base64,[A-Za-z0-9+/]+={0,2}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ImageData();

    /// <summary>
    /// A colour without transparency, as the style serializer writes it.
    /// </summary>
    [GeneratedRegex(@"rgba\((\d{1,3}), (\d{1,3}), (\d{1,3}), 1\)", RegexOptions.CultureInvariant)]
    private static partial Regex OpaqueColour();
    #endregion
}
