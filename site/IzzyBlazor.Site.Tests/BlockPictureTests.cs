using IzzyBlazor.Site.Services;
using Microsoft.Playwright;

namespace IzzyBlazor.Site.Tests;

// Each block's card pictures (wwwroot/img/blocks/{id}.webp, and {id}-dark.webp in the dark scheme) are its first preview
// in a 1280 by 800 viewport, the picture exactly that frame (the page frame izzy's front ends show): nothing scaled.
// The block sits centered on the theme's page background (across too, when it's narrower than the frame); one taller than the frame starts a margin
// below its top and is cut at the bottom, where it fades into the page's background over the last 64 pixels. Taken
// again at twice the pixels ({id}-2x.webp, 2560 by 1600) for high-density displays.
// A free block's Pro layouts get four of their own ({id}-{layout}.webp, such as faq-split-dark-2x.webp), shot as the block
// page's stage shows a live preview (StageShot), from previews only a build with the private catalog has (BlockPreviewTests writes them where git and Docker don't look).
// To retake them after changing a block: set IZZY_UPDATE_PREVIEWS=1 and run BlockPreviewTests, build, then run this test.
public sealed class BlockPictureTests(SiteFixture site) : IClassFixture<SiteFixture>
{
    private const int Width = 1280;
    private const int Height = 800;
    private const int Margin = 40;
    private const int Fade = 64;

    [Fact]
    public async Task Each_block_has_a_picture_taken_from_its_preview()
    {
        var folder = Path.Combine(RegistryTests.SiteFolder(), "wwwroot");
        var blocks = new BlockCatalog(Path.Combine(folder, "..", "..", "..", "catalog")).All;
        Assert.NotEmpty(blocks);

        if (Environment.GetEnvironmentVariable("IZZY_UPDATE_PREVIEWS") != "1")
        {
            var missing = Shots(blocks).SelectMany(s => new[] { s.Block.PictureOf(s.Layout), s.Block.PictureOf(s.Layout, dark: true), s.Block.PictureOf(s.Layout, density: 2), s.Block.PictureOf(s.Layout, dark: true, density: 2) })
                .Where(p => !File.Exists(Path.Combine(folder, p))).ToList();
            Assert.True(missing.Count == 0, $"Blocks with no picture; set IZZY_UPDATE_PREVIEWS=1 and run this test: {string.Join(", ", missing)}");
            return;
        }

        var browser = await TestBrowser.OpenAsync();
        await using var _ = browser;
        // Each block in the light scheme and the dark one: the Blocks pages show the one the site is in.
        foreach (var (scheme, dark, density) in new[] { (Microsoft.Playwright.ColorScheme.Light, false, 1), (Microsoft.Playwright.ColorScheme.Dark, true, 1), (Microsoft.Playwright.ColorScheme.Light, false, 2), (Microsoft.Playwright.ColorScheme.Dark, true, 2) })
        {
        var page = await browser.NewPageAsync(new()
        {
            ViewportSize = new() { Width = Width, Height = Height },
            DeviceScaleFactor = density,
            ColorScheme = scheme,
            ReducedMotion = ReducedMotion.Reduce,
            Locale = "en-US",
        });
        foreach (var (block, layout) in Shots(blocks))
        {
            var address = $"frame/blocks/{block.Id}{(layout is null ? "" : "?layout=" + Block.LayoutSlug(layout))}";
            var response = await page.GotoAsync(new Uri(site.Client.BaseAddress!, address).ToString(), new() { WaitUntil = WaitUntilState.NetworkIdle });
            Assert.True(response?.Ok, $"{address} answered {response?.Status}");
            // A Pro layout's preview is built only where the private catalog is: run BlockPreviewTests with
            // IZZY_UPDATE_PREVIEWS=1 first, then build.
            Assert.True(await page.QuerySelectorAsync(".frame-block") is not null, $"{address} has no preview: generate the Pro layouts' previews (BlockPreviewTests) and build");
            await page.EvaluateAsync("() => document.fonts.ready");
            if (layout is not null)
            {
                await File.WriteAllBytesAsync(Path.Combine(folder, block.PictureOf(layout, dark, density)), await StageShot(page));
                continue;
            }
            // What the block draws, top to bottom: the boxes of its text, pictures, controls and anything framed (a
            // border, a shadow or a fill narrower than the page), together.
            var box = await page.EvaluateAsync<float[]>(
                """
                () => {
                    const root = document.querySelector(".frame-block");
                    const page = root.getBoundingClientRect();
                    let [l, t, r, b] = [Infinity, Infinity, -Infinity, -Infinity];
                    // A band the width of the page (a fill or a rule, as Stats and the footer have) keeps the page's own place across.
                    let band = 0;
                    for (const el of root.querySelectorAll("*")) {
                        if (el.closest("svg") !== null && el.tagName !== "svg") continue;
                        const x = el.getBoundingClientRect();
                        if (x.width === 0 || x.height === 0) continue;
                        const css = getComputedStyle(el);
                        const framed = x.width < page.width * 0.9
                            && (css.borderTopWidth !== "0px" || css.boxShadow !== "none" || css.backgroundColor !== "rgba(0, 0, 0, 0)");
                        const add = (x) => [l, t, r, b] = [Math.min(l, x.left), Math.min(t, x.top + scrollY), Math.max(r, x.right), Math.max(b, x.bottom + scrollY)];
                        if (x.width >= page.width * 0.9 && (css.borderTopWidth !== "0px" || css.backgroundColor !== "rgba(0, 0, 0, 0)")) band = 1;
                        if (framed || el.matches("img, svg, input, button, iframe")) { add(x); continue; }
                        // Text by its lines, not its box: a heading's box runs the width of its column.
                        for (const n of el.childNodes) {
                            if (n.nodeType !== 3 || !n.textContent.trim()) continue;
                            const range = document.createRange();
                            range.selectNodeContents(n);
                            const y = range.getBoundingClientRect();
                            if (y.width > 0 && y.height > 0) add(y);
                        }
                    }
                    return [l, t, r, b, document.documentElement.scrollWidth, document.documentElement.scrollHeight, band];
                }
                """);
            var (left, top, right, bottom, pageWidth, pageHeight) = (box[0], box[1], box[2], box[3], box[4], box[5]);
            // Where the frame starts on the page: the block's middle at the frame's, or, for a block taller than the
            // frame with its margins, a margin above its top. It may start above the page or end below it: the canvas
            // fills what the page hasn't with its background.
            var tall = bottom - top + 2 * Margin > Height;
            var from = tall ? top - Margin : (top + bottom - Height) / 2;
            // Across, the block's middle at the frame's when it fits with its margins (a block that keeps to one side
            // of a wide page, such as a hero, isn't left against the edge); else, or for a band the width of the page, the page as it lays out.
            var fromX = box[6] == 0 && right - left + 2 * Margin <= Width ? (left + right - Width) / 2 : 0;
            var shotLeft = Math.Max(0, fromX);
            var shotWidth = Math.Min(fromX + Width, pageWidth) - shotLeft;
            var shotTop = Math.Max(0, from);
            var shotHeight = Math.Min(from + Height, pageHeight) - shotTop;
            var clip = new Clip { X = shotLeft, Y = shotTop, Width = shotWidth, Height = shotHeight };
            var png = Convert.ToBase64String(await page.ScreenshotAsync(new() { Type = ScreenshotType.Png, Clip = clip, FullPage = true }));

            // Chromium's canvas encodes WebP, so no image library is needed here: the shot on the page's background,
            // at its own size, with the fade at the bottom when the block runs past the frame.
            var webp = await page.EvaluateAsync<string>(
                """
                async ([png, width, height, x, y, fade]) => {
                    const image = new Image();
                    image.src = "data:image/png;base64," + png;
                    await image.decode();
                    const canvas = document.createElement("canvas");
                    [canvas.width, canvas.height] = [width, height];
                    const context = canvas.getContext("2d");
                    const own = getComputedStyle(document.querySelector(".frame-block")).backgroundColor;
                    const fill = own === "rgba(0, 0, 0, 0)" ? getComputedStyle(document.body).backgroundColor : own;
                    context.fillStyle = fill;
                    context.fillRect(0, 0, width, height);
                    context.drawImage(image, Math.round(x), Math.round(y));
                    if (fade > 0) {
                        // From the fill with no alpha to the fill, its channels read off one pixel (it may be oklch).
                        const probe = document.createElement("canvas").getContext("2d");
                        probe.fillStyle = fill;
                        probe.fillRect(0, 0, 1, 1);
                        const [r, g, b] = probe.getImageData(0, 0, 1, 1).data;
                        const gradient = context.createLinearGradient(0, height - fade, 0, height);
                        gradient.addColorStop(0, `rgba(${r}, ${g}, ${b}, 0)`);
                        gradient.addColorStop(1, `rgb(${r}, ${g}, ${b})`);
                        context.fillStyle = gradient;
                        context.fillRect(0, height - fade, width, fade);
                    }
                    return canvas.toDataURL("image/webp", 0.82).split(",")[1];
                }
                """,
                new object[] { png, Width * density, Height * density, (double)(shotLeft - fromX) * density, (double)(shotTop - from) * density, tall ? Fade * density : 0 });
            var file = block.PictureOf(layout, dark, density);
            await File.WriteAllBytesAsync(Path.Combine(folder, file), Convert.FromBase64String(webp));
        }
        await page.CloseAsync();
        }
    }

    // Each block's first preview, then each of its Pro layouts (pictured, as the site can't show their markup).
    private static IEnumerable<(Block Block, string? Layout)> Shots(IEnumerable<Block> blocks) =>
        blocks.SelectMany(b => b.ProLayouts.Select(l => (b, (string?)l)).Prepend((b, null)));

    // The block page's stage at its widest: 1088 wide, its preview's padding 24 at the sides, so a block lays out 1038 wide.
    private const int StageBlockWidth = 1038;

    // A Pro layout as the block page's stage shows a live preview: laid out at the stage's width, the block's own box
    // and nothing else, on the stage's tone (the surface in light, the page in dark). The page shows it in the stage's
    // padding at its width, so it sits where a live preview does, at the same size.
    private static async Task<byte[]> StageShot(IPage page)
    {
        var frame = page.ViewportSize!;
        // The frame page's padding (16 a side) around the block.
        await page.SetViewportSizeAsync(StageBlockWidth + 32, frame.Height);
        var box = await page.EvaluateAsync<float[]>(
            """
            () => {
                const root = document.querySelector(".frame-block");
                const tone = document.createElement("div");
                tone.style.background = "light-dark(var(--ib-color-surface), var(--ib-color-background))";
                root.append(tone);
                const fill = getComputedStyle(tone).backgroundColor;
                tone.remove();
                for (const el of [document.documentElement, document.body, root]) el.style.background = fill;
                const preview = root.querySelector(".ib-example-preview") ?? root;
                let [l, t, r, b] = [Infinity, Infinity, -Infinity, -Infinity];
                for (const el of preview.children) {
                    const x = el.getBoundingClientRect();
                    if (x.width === 0 || x.height === 0) continue;
                    [l, t, r, b] = [Math.min(l, x.left), Math.min(t, x.top + scrollY), Math.max(r, x.right), Math.max(b, x.bottom + scrollY)];
                }
                return [l, t, r - l, b - t];
            }
            """);
        Assert.True(Math.Abs(box[2] - StageBlockWidth) < 1, $"{page.Url} laid out {box[2]} wide, not the stage's {StageBlockWidth}");
        var png = Convert.ToBase64String(await page.ScreenshotAsync(new() { Type = ScreenshotType.Png, FullPage = true, Clip = new Clip { X = box[0], Y = box[1], Width = box[2], Height = box[3] } }));
        var webp = await page.EvaluateAsync<string>(
            """
            async (png) => {
                const image = new Image();
                image.src = "data:image/png;base64," + png;
                await image.decode();
                const canvas = document.createElement("canvas");
                [canvas.width, canvas.height] = [image.naturalWidth, image.naturalHeight];
                canvas.getContext("2d").drawImage(image, 0, 0);
                return canvas.toDataURL("image/webp", 0.82).split(",")[1];
            }
            """, png);
        await page.SetViewportSizeAsync(frame.Width, frame.Height);
        return Convert.FromBase64String(webp);
    }
}
