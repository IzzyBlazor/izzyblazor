using IzzyBlazor.Site.Services;
using Microsoft.Playwright;

namespace IzzyBlazor.Site.Tests;

// Each component's pictures, for izzy's list and show --json and the editors that show them: its first example's
// preview as its docs page draws it, in one 640 by 320 frame for every component (wwwroot/img/components/{id}.webp,
// {id}-dark.webp in the dark scheme, and {id}-2x.webp, {id}-dark-2x.webp at twice the pixels). What the example
// draws is centered at its real size; one wider or taller than the frame's 576 by 256 safe area is laid out again at
// 576 wide, and one still too big is scaled down to fit, never cut. Those are listed in component-pictures.txt in the
// temp folder: a picture of their own would show them better.
// To retake them after changing a component's first example: set IZZY_UPDATE_PREVIEWS=1 and run this test. To retake
// only some, also set IZZY_PREVIEW_ONLY to their ids (app-title,theme-scope).
public sealed class ComponentPictureTests(SiteFixture site) : IClassFixture<SiteFixture>
{
    private const int Width = 720;
    private const int FrameWidth = 640, FrameHeight = 320;
    private const int SafeWidth = 576, SafeHeight = 256;
    // Around what the example draws, for its shadows and focus rings; the preview's own padding on each side.
    private const int Margin = 12, Padding = 24;
    private const float MinScale = 0.5f;

    public static string File(string id, bool dark, int density = 1) => $"img/components/{id}{(dark ? "-dark" : "")}{(density == 2 ? "-2x" : "")}.webp";

    private static string[] Files(string id) => [File(id, false), File(id, true), File(id, false, 2), File(id, true, 2)];

    [Fact]
    public async Task Each_component_has_a_picture_of_its_first_example()
    {
        var folder = Path.Combine(RegistryTests.SiteFolder(), "wwwroot");
        var examples = site.Registry.AllComponents.Where(c => c.Examples.Count > 0).Select(c => (Component: c, Example: c.Examples[0])).ToList();
        Assert.NotEmpty(examples);

        if (Environment.GetEnvironmentVariable("IZZY_UPDATE_PREVIEWS") != "1")
        {
            var missing = examples.SelectMany(e => Files(e.Component.Id))
                .Where(p => !System.IO.File.Exists(Path.Combine(folder, p))).ToList();
            Assert.True(missing.Count == 0, $"Components with no picture; set IZZY_UPDATE_PREVIEWS=1 and run this test: {string.Join(", ", missing.Take(20))}{(missing.Count > 20 ? $" and {missing.Count - 20} more" : "")}");
            return;
        }

        Directory.CreateDirectory(Path.Combine(folder, "img", "components"));
        var only = Environment.GetEnvironmentVariable("IZZY_PREVIEW_ONLY")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (only is { Length: > 0 }) examples = examples.Where(e => only.Contains(e.Component.Id)).ToList();
        // A picture no component has any more goes.
        var kept = examples.SelectMany(e => Files(e.Component.Id)).Select(p => Path.GetFileName(p)).ToHashSet();
        foreach (var old in Directory.EnumerateFiles(Path.Combine(folder, "img", "components"), "*.webp").Where(p => only is not { Length: > 0 } && !kept.Contains(Path.GetFileName(p))))
            System.IO.File.Delete(old);

        var browser = await TestBrowser.OpenAsync();
        await using var _ = browser;
        // Most are on their component's page; a few only on an article (button-state-in-address).
        var shown = ShownOn(Path.Combine(folder, "..", "Docs"));
        var pages = examples.GroupBy(e => Registry.ExamplePageHref(e.Component, e.Example) is var home
            && shown.TryGetValue(e.Example.Id, out var on) && !on.Contains(home) ? on[0] : home).ToList();
        var scaled = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (scheme, dark, density) in new[] { (Microsoft.Playwright.ColorScheme.Light, false, 1), (Microsoft.Playwright.ColorScheme.Dark, true, 1), (Microsoft.Playwright.ColorScheme.Light, false, 2), (Microsoft.Playwright.ColorScheme.Dark, true, 2) })
        {
            var page = await browser.NewPageAsync(new()
            {
                ViewportSize = new() { Width = 1440, Height = 900 },
                DeviceScaleFactor = density,
                ColorScheme = scheme,
                ReducedMotion = ReducedMotion.Reduce,
                Locale = "en-US",
            });
            foreach (var group in pages)
            {
                var response = await page.GotoAsync(new Uri(site.Client.BaseAddress!, group.Key).ToString(), new() { WaitUntil = WaitUntilState.Load });
                Assert.True(response?.Ok, $"{group.Key} answered {response?.Status}");
                // Every preview at the one width, whatever the docs column is; a page example's window too.
                await page.AddStyleTagAsync(new() { Content = $"[data-ex] .ex-stage {{ width: {Width}px !important; max-width: none !important; }}" });
                await page.EvaluateAsync("() => document.fonts.ready");
                // An interactive example's island, once its circuit has drawn it; a page example's window, once loaded.
                var live = group.Where(e => !e.Example.Page && !e.Example.Modes.Contains("static")).Select(e => e.Example.Id).ToArray();
                await page.WaitForFunctionAsync(
                    """
                    (live) => live.every(id => document.querySelector(`section[data-ex='${id}'] [data-ib-live]`))
                      && [...document.querySelectorAll('[data-ex] iframe.ex-frame')].every(f => f.contentDocument?.readyState === 'complete')
                    """, live, new() { PollingInterval = 100, Timeout = 30_000 });
                try { await page.WaitForLoadStateAsync(LoadState.NetworkIdle, new() { Timeout = 5_000 }); } catch (TimeoutException) { }
                // The site's header stays at the top as the page scrolls: it would be over a tall example's picture.
                await page.EvaluateAsync(
                    """
                    () => { for (const el of document.body.querySelectorAll("*"))
                        if (!el.closest("[data-ex]") && ["sticky", "fixed"].includes(getComputedStyle(el).position)) el.style.setProperty("position", "static", "important"); }
                    """);

                foreach (var (component, example) in group)
                {
                    var stage = page.Locator($"section[data-ex='{example.Id}'] .ex-stage").First;
                    Assert.True(await stage.CountAsync() > 0, $"{group.Key} has no preview for {example.Id}");
                    await stage.ScrollIntoViewIfNeededAsync();
                    // Too big for the safe area: laid out again at its width, as a narrower window would.
                    var drawn = await Drawn(page, example.Id);
                    if (drawn[2] > SafeWidth || drawn[3] > SafeHeight)
                    {
                        await page.EvaluateAsync(
                            """
                            async ([id, width]) => {
                                document.querySelector(`section[data-ex='${id}'] .ex-stage`).style.setProperty("width", `${width}px`, "important");
                                await new Promise((done) => setTimeout(done, 400));
                                await new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done)));
                            }
                            """, new object[] { example.Id, SafeWidth + 2 * Padding });
                        drawn = await Drawn(page, example.Id);
                        // Narrower, it would scroll sideways (a wide grid): the wider layout, scaled, shows more of it.
                        if (drawn[4] > 0)
                        {
                            await page.EvaluateAsync(
                                """
                                async (id) => {
                                    document.querySelector(`section[data-ex='${id}'] .ex-stage`).style.removeProperty("width");
                                    await new Promise((done) => setTimeout(done, 400));
                                    await new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done)));
                                }
                                """, example.Id);
                            drawn = await Drawn(page, example.Id);
                        }
                    }
                    var scale = Math.Min(1f, Math.Min(SafeWidth / drawn[2], SafeHeight / drawn[3]));
                    // Smaller than half its size, nothing in it would read: half size, and the top of it.
                    var height = drawn[3];
                    if (scale < MinScale)
                    {
                        scale = Math.Min(MinScale, SafeWidth / drawn[2]);
                        height = Math.Min(drawn[3], SafeHeight / scale - 2 * Margin);
                        scaled[component.Id] = $"{drawn[2]:0} by {drawn[3]:0}, its top {height:0} drawn at {scale:0.00}";
                    }
                    else if (scale < 1) scaled[component.Id] = $"{drawn[2]:0} by {drawn[3]:0}, drawn at {scale:0.00}";
                    var (left, top, right, bottom) = (Math.Clamp(drawn[5], 0, Margin), Math.Clamp(drawn[6], 0, Margin), Math.Clamp(drawn[7], 0, Margin), Math.Clamp(drawn[8], 0, Margin));
                    if (height < drawn[3]) bottom = Margin;
                    var clip = new Clip { X = drawn[0] - left, Y = drawn[1] - top, Width = drawn[2] + left + right, Height = height + top + bottom };
                    var png = Convert.ToBase64String(await page.ScreenshotAsync(new() { Type = ScreenshotType.Png, Clip = clip, FullPage = true }));
                    // Chromium's canvas encodes WebP, so no image library is needed here: the shot centered in the
                    // frame on the stage's background, at its real size or scaled down to the safe area.
                    var webp = await page.EvaluateAsync<string>(
                        """
                        async ([png, id, width, height, scale]) => {
                            const image = new Image();
                            image.src = "data:image/png;base64," + png;
                            await image.decode();
                            const canvas = document.createElement("canvas");
                            [canvas.width, canvas.height] = [width, height];
                            const context = canvas.getContext("2d");
                            let fill = getComputedStyle(document.querySelector(`section[data-ex='${id}'] .ex-stage`)).backgroundColor;
                            if (fill === "rgba(0, 0, 0, 0)") fill = getComputedStyle(document.body).backgroundColor;
                            context.fillStyle = fill;
                            context.fillRect(0, 0, width, height);
                            context.imageSmoothingQuality = "high";
                            const [w, h] = [image.width * scale, image.height * scale];
                            context.drawImage(image, Math.round((width - w) / 2), Math.round((height - h) / 2), w, h);
                            return canvas.toDataURL("image/webp", 0.82).split(",")[1];
                        }
                        """, new object[] { png, example.Id, FrameWidth * density, FrameHeight * density, (double)scale });
                    await System.IO.File.WriteAllBytesAsync(Path.Combine(folder, File(component.Id, dark, density)), Convert.FromBase64String(webp));
                }
            }
            await page.CloseAsync();
        }
        await System.IO.File.WriteAllLinesAsync(Path.Combine(Path.GetTempPath(), "component-pictures.txt"), scaled.Select(kv => $"{kv.Key}: {kv.Value}"));
    }

    // The box, in page coordinates, of what an example's preview draws, [x, y, width, height, overflows]: its text,
    // pictures and controls and anything framed (a border, a shadow or a fill unlike the stage's), together, inside the
    // preview; overflows is 1 when something in it scrolls sideways.
    private static Task<float[]> Drawn(IPage page, string id) => page.EvaluateAsync<float[]>(
        """
        (id) => {
            const stage = document.querySelector(`section[data-ex='${id}'] .ex-stage`);
            const preview = stage.querySelector(".ib-example-preview") ?? stage;
            const ground = getComputedStyle(stage).backgroundColor;
            const p = preview.getBoundingClientRect();
            let [l, t, r, b] = [Infinity, Infinity, -Infinity, -Infinity];
            let overflows = 0;
            for (const el of preview.querySelectorAll("*")) {
                if (el.scrollWidth > el.clientWidth + 1 && ["auto", "scroll"].includes(getComputedStyle(el).overflowX)) overflows = 1;
                if (el.closest("svg") !== null && el.tagName.toLowerCase() !== "svg") continue;
                const x = el.getBoundingClientRect();
                if (x.width <= 1 || x.height <= 1) continue;
                const css = getComputedStyle(el);
                if (css.visibility === "hidden" || css.opacity === "0") continue;
                const framed = css.borderTopWidth !== "0px" || css.borderBottomWidth !== "0px" || css.boxShadow !== "none"
                    || (css.backgroundColor !== "rgba(0, 0, 0, 0)" && css.backgroundColor !== ground);
                const leaf = el.matches("img, svg, input, button, a, iframe, canvas, textarea, select, video, hr")
                    || [...el.childNodes].some((n) => n.nodeType === 3 && n.textContent.trim());
                if (!framed && !leaf) continue;
                // Only what shows inside the preview: text a scroller hides past its edge doesn't count.
                [l, t, r, b] = [Math.min(l, Math.max(x.left, p.left)), Math.min(t, Math.max(x.top, p.top)), Math.max(r, Math.min(x.right, p.right)), Math.max(b, Math.min(x.bottom, p.bottom))];
            }
            if (l === Infinity || r <= l || b <= t) [l, t, r, b] = [p.left, p.top, p.right, p.bottom];
            // The room around it for the margin, inside the stage, so the example box's border isn't in the picture.
            const s = stage.getBoundingClientRect();
            return [l + scrollX, t + scrollY, r - l, b - t, overflows, l - s.left - 1, t - s.top - 1, s.right - r - 1, s.bottom - b - 1];
        }
        """, id);

    // The hand-written pages (each with an @page of its own) that show an example, by the example's id:
    // those an Overview (no @page: its component's page) shows aren't listed.
    private static Dictionary<string, List<string>> ShownOn(string docs)
    {
        var onOverview = new HashSet<string>(StringComparer.Ordinal);
        var shown = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var path in Directory.EnumerateFiles(docs, "*.razor", SearchOption.AllDirectories))
        {
            var text = System.IO.File.ReadAllText(path);
            var ids = System.Text.RegularExpressions.Regex.Matches(text, "<ExampleViewer Example=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();
            if (ids.Count == 0) continue;
            var route = System.Text.RegularExpressions.Regex.Match(text, "@page \"/([^\"{]+)\"");
            if (!text.Contains("@page", StringComparison.Ordinal)) { onOverview.UnionWith(ids); continue; }
            if (!route.Success) continue;
            foreach (var id in ids)
            {
                if (!shown.TryGetValue(id, out var on)) shown[id] = on = [];
                on.Add(route.Groups[1].Value);
            }
        }
        foreach (var id in onOverview) shown.Remove(id);
        return shown;
    }
}
