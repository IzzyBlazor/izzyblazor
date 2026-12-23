using System.ComponentModel;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;

namespace IzzyBlazor;

/// <summary>
/// What <see cref="RichText"/> and <see cref="Markdown"/> share: sanitizing, highlighting code
/// blocks and moving headings down, then styling the result as <see cref="Prose"/>. Not a
/// component of its own.
/// </summary>
/// <remarks>
/// In an <see cref="AppMain"/> on a page with an <see cref="IzzyBlazor.OnThisPage"/>, the text's headings get
/// ids from their words and are listed there, as a <see cref="Heading"/> is.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract partial class RichContentBase : Prose, IDisposable
{
    private protected RichContentBase()
    {
    }

    [Inject] private IServiceProvider Services { get; set; } = default!;

    [GeneratedRegex("<pre><code class=\"language-([a-z0-9+#-]+)\">([^<]*)</code></pre>")]
    private static partial Regex CodeBlock();

    // A sanitized heading's start tag, which has no id of its own: the sanitizer drops them.
    [GeneratedRegex("<h([1-6])(?=[ >])")]
    private static partial Regex HeadingStart();

    /// <summary>The highest heading level shown, 1 to 6: higher headings move down to it. Defaults to 1.</summary>
    [Parameter] public int TopHeading { get; set; } = 1;

    /// <summary>Keep images whose source is a <c>data:</c> URL of a PNG, JPEG, GIF, WebP or AVIF image.</summary>
    [Parameter] public bool AllowDataImages { get; set; }

    /// <summary>
    /// Lists the text's headings in the page's <see cref="IzzyBlazor.OnThisPage"/>, and gives them ids to link to.
    /// Defaults to true; set it to false for text that isn't part of the page's own outline, such as a comment.
    /// </summary>
    [Parameter] public bool OnThisPage { get; set; } = true;

    [CascadingParameter(Name = PageOutline.MainCascade)] private PageOutline? Outline { get; set; }

    // The text's headings in the page's outline, in order; none without one.
    private readonly List<OutlineEntry> _headings = [];
    private PageOutline? _subscribed;
    private string _html = "";

    // The HTML to sanitize and show.
    private protected abstract string? Source { get; }

    private protected virtual IReadOnlyList<string>? AllowedFonts => null;

    private protected virtual IReadOnlyList<string>? AllowedFontSizes => null;

    private protected virtual bool AllowCustomColors => false;

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        base.OnParametersSet();
        _html = RichTextSanitizer.Sanitize(Source, labelTasks: true, TopHeading, AllowedFonts, AllowedFontSizes, AllowDataImages, AllowCustomColors);
        ListHeadings(OnThisPage ? Outline : null);
    }

    // Puts the text's headings in the page's outline, in their place among the page's own.
    private void ListHeadings(PageOutline? outline)
    {
        if (_subscribed != outline)
        {
            Unregister();
            if (outline is not null)
            {
                outline.ReadersChanged += OnReadersChanged;
                _subscribed = outline;
            }
        }

        if (outline is null) return;
        var count = 0;
        foreach (Match match in HeadingStart().Matches(_html))
        {
            var level = match.Groups[1].ValueSpan[0] - '0';
            var start = _html.IndexOf('>', match.Index) + 1;
            var end = _html.IndexOf($"</h{level}>", start, StringComparison.Ordinal);
            var text = PageOutline.TextOf(_html[start..(end < 0 ? _html.Length : end)]);
            if (count < _headings.Count) outline.Update(_headings[count], level, text, null);
            else _headings.Add(outline.Add(level, text, null, OnReadersChanged));
            count++;
        }

        while (_headings.Count > count)
        {
            outline.Remove(_headings[^1]);
            _headings.RemoveAt(_headings.Count - 1);
        }
    }

    // The headings with their ids, once an OnThisPage reads the outline.
    private string WithIds(string html)
    {
        if (_headings.Count == 0 || _subscribed is not { Active: true }) return html;
        var n = 0;
        return HeadingStart().Replace(html, match => $"{match.Value} id=\"{WebUtility.HtmlEncode(_headings[n++].Id)}\"");
    }

    private void OnReadersChanged() => _ = InvokeAsync(StateHasChanged);

    private void Unregister()
    {
        if (_subscribed is null) return;
        _subscribed.ReadersChanged -= OnReadersChanged;
        foreach (var heading in _headings) _subscribed.Remove(heading);
        _headings.Clear();
        _subscribed = null;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Unregister();
        GC.SuppressFinalize(this);
    }

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        var html = Highlight(WithIds(_html));
        // A code block scrolls sideways: it takes focus so the keyboard can scroll it, as Code's block does.
        if (html.Contains("<pre>", StringComparison.Ordinal))
        {
            html = html.Replace("<pre>", $"<pre tabindex=\"0\" role=\"group\" aria-label=\"{WebUtility.HtmlEncode(TextDefaults.CodeBlock)}\">", StringComparison.Ordinal);
        }

        // The editor's content classes (alignment, color, size) and task lists have a sheet of their own.
        if (html.Contains("class=\"ib-", StringComparison.Ordinal) || html.Contains("ib-size-", StringComparison.Ordinal) || html.Contains("<input", StringComparison.Ordinal))
        {
            builder.OpenElement(5, "link");
            builder.AddAttribute(6, "rel", "stylesheet");
            builder.AddAttribute(7, "href", Assets["_content/IzzyBlazor.Core/rich-content.css"]);
            builder.CloseElement();
        }

        var (cssClass, style) = BuildRootAttributes();
        builder.OpenElement(0, ValidateTag(As));
        builder.AddMultipleAttributes(1, AdditionalAttributes);
        builder.AddAttribute(2, "class", cssClass);
        builder.AddAttribute(3, "style", style);
        builder.AddContent(4, new MarkupString(html));
        builder.CloseElement();
    }

    // Code blocks with a language the highlighter knows, as tokens in ib-tok-* spans. The code
    // is the sanitized text, decoded and encoded again, so nothing in it becomes markup.
    private string Highlight(string html)
    {
        if (!html.Contains("<pre><code class=\"language-", StringComparison.Ordinal)) return html;
        var highlighter = Services.GetService<ICodeHighlighter>() ?? IzzyCodeHighlighter.Instance;
        return CodeBlock().Replace(html, match =>
        {
            var code = WebUtility.HtmlDecode(match.Groups[2].Value);
            if (!highlighter.TryHighlight(code, match.Groups[1].Value, out var tokens)) return match.Value;
            var output = new StringBuilder($"<pre><code class=\"language-{match.Groups[1].Value}\">");
            foreach (var token in tokens)
            {
                var text = WebUtility.HtmlEncode(token.Text);
                output.Append(token.Kind == CodeTokenKind.Text ? text : $"<span class=\"{Code.ClassOf(token.Kind)}\">{text}</span>");
            }

            return output.Append("</code></pre>").ToString();
        });
    }
}
