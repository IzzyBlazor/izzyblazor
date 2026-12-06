using IzzyBlazor.Site.Services;
using Microsoft.Playwright;

namespace IzzyBlazor.Site.Tests;

// Each block's card pictures (wwwroot/img/blocks/{id}.webp, and {id}-dark.webp in the dark scheme) are its first preview
// in a 1280 by 800 viewport, the picture exactly that frame (the page frame izzy's front ends show): nothing scaled.
// The block sits centered on the theme's page background (across too, when it's narrower than the frame); one taller than the frame starts a margin
// below its top and is cut at the bottom, where it fades into the page's background over the last 64 pixels. Taken
// again at twice the pixels ({id}-2x.webp, 2560 by 1600) for high-density displays.
// To retake them after changing a block: set IZZY_UPDATE_PREVIEWS=1 and run this test.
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
            var missing = blocks.SelectMany(b => new[] { b.Picture, b.PictureDark, b.Picture2x, b.PictureDark2x }).Where(p => !File.Exists(Path.Combine(folder, p))).ToList();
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
        foreach (var block in blocks)
        {
            var response = await page.GotoAsync(new Uri(site.Client.BaseAddress!, $"frame/blocks/{block.Id}").ToString(), new() { WaitUntil = WaitUntilState.NetworkIdle });
            Assert.True(response?.Ok, $"frame/blocks/{block.Id} answered {response?.Status}");
            await page.EvaluateAsync("() => document.fonts.ready");
            // What the block draws, top to bottom: the boxes of its text, pictures, controls and anything framed (a
            // border, a shadow or a fill narrower than the page), together.
            var box = await page.EvaluateAsync<float[]>(
                """
                () => {
                    const root = document.querySelector(".frame-block");
                    const page = root.getBoundingClientRect();
                    let [l, t, r, b] = [Infinity, Infinity, -Infinity, -Infinity];
                    for (const el of root.querySelectorAll("*")) {
                        if (el.closest("svg") !== null && el.tagName !== "svg") continue;
                        const x = el.getBoundingClientRect();
                        if (x.width === 0 || x.height === 0) continue;
                        const css = getComputedStyle(el);
                        const framed = x.width < page.width * 0.9
                            && (css.borderTopWidth !== "0px" || css.boxShadow !== "none" || css.backgroundColor !== "rgba(0, 0, 0, 0)");
                        const add = (x) => [l, t, r, b] = [Math.min(l, x.left), Math.min(t, x.top + scrollY), Math.max(r, x.right), Math.max(b, x.bottom + scrollY)];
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
                    return [l, t, r, b, document.documentElement.scrollWidth, document.documentElement.scrollHeight];
                }
                """);
            var (left, top, right, bottom, pageWidth, pageHeight) = (box[0], box[1], box[2], box[3], box[4], box[5]);
            // Where the frame starts on the page: the block's middle at the frame's, or, for a block taller than the
            // frame with its margins, a margin above its top. It may start above the page or end below it: the canvas
            // fills what the page hasn't with its background.
            var tall = bottom - top + 2 * Margin > Height;
            var from = tall ? top - Margin : (top + bottom - Height) / 2;
            // Across, the block's middle at the frame's when it fits with its margins (a block that keeps to one side
            // of a wide page, such as a hero, isn't left against the edge); else the page as it lays out.
            var fromX = right - left + 2 * Margin <= Width ? (left + right - Width) / 2 : 0;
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
            var file = (dark, density) switch { (false, 1) => block.Picture, (true, 1) => block.PictureDark, (false, _) => block.Picture2x, _ => block.PictureDark2x };
            await File.WriteAllBytesAsync(Path.Combine(folder, file), Convert.FromBase64String(webp));
        }
        await page.CloseAsync();
        }
    }
}
