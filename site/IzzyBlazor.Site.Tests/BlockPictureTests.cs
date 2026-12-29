using IzzyBlazor.Site.Services;
using Microsoft.Playwright;

namespace IzzyBlazor.Site.Tests;

// Each block's card pictures (wwwroot/img/blocks/{id}.webp, and {id}-dark.webp in the dark scheme) are its first preview
// in a 1280 by 800 viewport, the picture exactly that frame (the page frame izzy's front ends show): nothing scaled.
// The block sits centered on the theme's page background (across too, when it's narrower than the frame); one taller than the frame starts a margin
// below its top and is cut at the bottom, where it fades into the page's background over the last 64 pixels. Taken
// again at twice the pixels ({id}-2x.webp, 2560 by 1600) for high-density displays.
// A free block's page shows its screens as a page template does (TemplateScreens, Block.Screens): each layout, its Pro
// ones too, taken the same way in that frame and in a phone's (375 by 812, from the top, as a page), at twice the pixels, with a thumbnail
// (1008 by 630; a phone's 375 by 812) and, for a desktop one, at 1280 by 800 (-1x, izzy's x-pictures), in img/blocks/{id}/ (split.webp, phone-split-dark-thumb.webp).
// A Pro layout's preview is built only where the private catalog is (BlockPreviewTests writes it where git and Docker don't look).
// To retake them after changing a block: set IZZY_UPDATE_PREVIEWS=1 and run BlockPreviewTests, build, then run this test.
// IZZY_UPDATE_PREVIEWS=missing takes only the pictures that aren't there yet, such as a new screen's.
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
        var catalog = new BlockCatalog(Path.Combine(folder, "..", "..", "..", "catalog"));
        var blocks = catalog.All.Concat(catalog.Layouts.Where(l => !l.IsBlank)).ToList();
        Assert.NotEmpty(blocks);

        var mode = Environment.GetEnvironmentVariable("IZZY_UPDATE_PREVIEWS");
        if (mode is not ("1" or "missing"))
        {
            var missing = blocks.SelectMany(Pictures).Where(p => !File.Exists(Path.Combine(folder, p))).ToList();
            Assert.True(missing.Count == 0, $"Blocks with no picture; set IZZY_UPDATE_PREVIEWS=1 and run this test: {string.Join(", ", missing)}");
            // Two layouts with the same picture: one was taken from the other's preview.
            var same = blocks.SelectMany(b => b.Screens.Select(s => Path.Combine(folder, b.ScreenFolder, s.File + ".webp"))).Where(File.Exists)
                .GroupBy(p => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(p)))).Where(g => g.Count() > 1)
                .Select(g => string.Join(" = ", g.Select(p => Path.GetRelativePath(folder, p)))).ToList();
            Assert.True(same.Count == 0, $"Layouts with the same picture; delete them and retake with IZZY_UPDATE_PREVIEWS=missing: {string.Join(", ", same)}");
            return;
        }

        var browser = await TestBrowser.OpenAsync();
        await using var _ = browser;
        // Each in the light scheme and the dark one: the site shows the one it's in.
        foreach (var (scheme, dark) in new[] { (Microsoft.Playwright.ColorScheme.Light, false), (Microsoft.Playwright.ColorScheme.Dark, true) })
        {
            // The cards at their own pixels; the cards again and the desktop screens at twice them; the phone screens.
            foreach (var (width, height, density, phone) in new[] { (Width, Height, 1, false), (Width, Height, 2, false), (PhoneWidth, PhoneHeight, 2, true) })
            {
                var page = await browser.NewPageAsync(new()
                {
                    ViewportSize = new() { Width = width, Height = height },
                    DeviceScaleFactor = density,
                    ColorScheme = scheme,
                    ReducedMotion = ReducedMotion.Reduce,
                    Locale = "en-US",
                });
                foreach (var block in blocks)
                {
                    // The card's pass takes the first preview only; a Pro block has no screens.
                    var layouts = density == 1 ? block.ScreenLayouts.Take(1) : block.Free ? block.ScreenLayouts : block.ScreenLayouts.Take(1);
                    foreach (var (layout, slug, pro, isPage) in layouts)
                    {
                        var dk = dark ? "-dark" : "";
                        var name = Path.Combine(folder, block.ScreenFolder, $"{(phone ? "phone-" : "")}{slug}{dk}");
                        var card = Path.Combine(folder, density == 1 ? (dark ? block.PictureDark : block.Picture) : (dark ? block.PictureDark2x : block.Picture2x));
                        // The card is the first preview's, at twice the pixels too, where every layout is taken.
                        var takesCard = !phone && !pro && !isPage && slug == block.ScreenLayouts[0].Slug;
                        var takesScreen = density == 2 && block.Free;
                        if (mode == "missing" && (!takesCard || File.Exists(card)) && (!takesScreen || File.Exists(name + ".webp") && File.Exists(name + "-thumb.webp") && (phone || File.Exists(name + "-1x.webp"))))
                        {
                            continue;
                        }
                        var address = block.FrameAddress(slug, pro, isPage);
                        var response = await page.GotoAsync(new Uri(site.Client.BaseAddress!, address).ToString(), new() { WaitUntil = WaitUntilState.NetworkIdle });
                        Assert.True(response?.Ok, $"{address} answered {response?.Status}");
                        Assert.True(await page.QuerySelectorAsync(".frame-block") is not null, $"{address} has no preview: generate the Pro layouts' previews (BlockPreviewTests) and build");
                        await page.EvaluateAsync("() => document.fonts.ready");
                        // The thumbnail: a desktop screen at 1008 by 630, a phone's at its own pixels.
                        var (picture, thumb, half) = await Take(page, width, height, density, phone ? (PhoneWidth, PhoneHeight) : (1008, 630), top: phone || block.IsLayout, wholePage: block.IsLayout);
                        if (takesCard && (mode != "missing" || !File.Exists(card)))
                        {
                            await File.WriteAllBytesAsync(card, picture);
                        }
                        if (takesScreen && (mode != "missing" || !File.Exists(name + ".webp")))
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(name)!);
                            await File.WriteAllBytesAsync(name + ".webp", picture);
                            await File.WriteAllBytesAsync(name + "-thumb.webp", thumb);
                        }
                        if (takesScreen && !phone && (mode != "missing" || !File.Exists(name + "-1x.webp")))
                        {
                            await File.WriteAllBytesAsync(name + "-1x.webp", half);
                        }
                    }
                }
                await page.CloseAsync();
            }
        }
    }

    // A block's pictures: its card's, and a free block's screens.
    private static IEnumerable<string> Pictures(Block block) =>
        new[] { block.Picture, block.PictureDark, block.Picture2x, block.PictureDark2x }.Concat(block.Free
            ? block.Screens.SelectMany(screen => new[] { "", "-dark" }.SelectMany(dark => new[] { $"{block.ScreenFolder}/{screen.File}{dark}.webp", $"{block.ScreenFolder}/{screen.File}{dark}-thumb.webp" }
                .Concat(screen.Phone ? [] : new[] { $"{block.ScreenFolder}/{screen.File}{dark}-1x.webp" })))
            : []);

    private const int PhoneWidth = 375;
    private const int PhoneHeight = 812;

    // A block's picture in a frame of the viewport's size, and the same picture at a thumbnail's size. With top, the
    // block starts a margin below the frame's top, as a page does on a phone (the carousel's thumbnail shows that top).
    private static async Task<(byte[] Picture, byte[] Thumb, byte[] Half)> Take(IPage page, int frameWidth, int frameHeight, int density, (int Width, int Height) thumb, bool top = false, bool wholePage = false)
    {
        // What the block draws, top to bottom: the boxes of its text, pictures, controls and anything framed (a
        // border, a shadow or a fill narrower than the page), together.
        var box = await page.EvaluateAsync<float[]>(
            """
            () => {
                const root = document.querySelector(".frame-block");
                const page = root.getBoundingClientRect();
                let [l, t, r, b] = [Infinity, Infinity, -Infinity, -Infinity];
                // A band the width of the page (a fill or a rule, as Stats and the footer have) keeps the page's own place across.
                let band = 0, bandTop = Infinity;
                for (const el of root.querySelectorAll("*")) {
                    if (el.closest("svg") !== null && el.tagName !== "svg") continue;
                    const x = el.getBoundingClientRect();
                    if (x.width === 0 || x.height === 0) continue;
                    const css = getComputedStyle(el);
                    const framed = x.width < page.width * 0.9
                        && (css.borderTopWidth !== "0px" || css.boxShadow !== "none" || css.backgroundColor !== "rgba(0, 0, 0, 0)");
                    const add = (x) => [l, t, r, b] = [Math.min(l, x.left), Math.min(t, x.top + scrollY), Math.max(r, x.right), Math.max(b, x.bottom + scrollY)];
                    if (x.width >= page.width * 0.9 && (css.borderTopWidth !== "0px" || css.backgroundColor !== "rgba(0, 0, 0, 0)")) { band = 1; bandTop = Math.min(bandTop, x.top + scrollY); }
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
                // The top of the first thing to see (a line, a picture, a card or a band; not a section's padding), and
                // whether the block is pinned to the screen.
                const preview = root.querySelector(".ib-example-preview") ?? root;
                let outer = Math.min(t, bandTop), pinned = 0;
                for (const el of preview.querySelectorAll("*")) if (getComputedStyle(el).position === "fixed") { pinned = 1; break; }
                return [l, t, r, b, document.documentElement.scrollWidth, document.documentElement.scrollHeight, band, outer, pinned];
            }
            """);
        var (left, first, right, bottom, pageWidth, pageHeight) = (box[0], box[1], box[2], box[3], box[4], box[5]);
        // Where the frame starts on the page: the block's middle at the frame's, or, for a block taller than the
        // frame with its margins, a margin above its top. It may start above the page or end below it: the canvas
        // fills what the page hasn't with its background.
        // From the top (a phone's screen), a margin above the first thing to see, so a band or a card keeps its edge and
        // every block starts the same way down, whatever its section's padding; a block pinned to the screen (a cookie
        // notice) as the screen shows it.
        var tall = bottom - first + 2 * Margin > frameHeight;
        // A page layout is a page: from its top, and cut where the page runs past the frame.
        if (wholePage) tall = pageHeight - (box[7] - Margin) > frameHeight;
        var from = top ? (box[8] == 1 ? 0 : box[7] - Margin) : tall ? first - Margin : (first + bottom - frameHeight) / 2;
        // Across, the block's middle at the frame's when it fits with its margins (a block that keeps to one side
        // of a wide page, such as a hero, isn't left against the edge); else, or for a band the width of the page, the page as it lays out.
        // A page layout is a page across too.
        var fromX = !wholePage && box[6] == 0 && right - left + 2 * Margin <= frameWidth ? (left + right - frameWidth) / 2 : 0;
        var shotLeft = Math.Max(0, fromX);
        var shotWidth = Math.Min(fromX + frameWidth, pageWidth) - shotLeft;
        var shotTop = Math.Max(0, from);
        var shotHeight = Math.Min(from + frameHeight, pageHeight) - shotTop;
        var clip = new Clip { X = shotLeft, Y = shotTop, Width = shotWidth, Height = shotHeight };
        var png = Convert.ToBase64String(await page.ScreenshotAsync(new() { Type = ScreenshotType.Png, Clip = clip, FullPage = true }));

        // Chromium's canvas encodes WebP, so no image library is needed here: the shot on the page's background,
        // at its own size, with the fade at the bottom when the block runs past the frame; then that, scaled to the thumbnail.
        var webp = await page.EvaluateAsync<string[]>(
            """
            async ([png, width, height, x, y, fade, thumbWidth, thumbHeight]) => {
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
                const scaled = (toWidth, toHeight) => {
                    const small = document.createElement("canvas");
                    [small.width, small.height] = [toWidth, toHeight];
                    const smallContext = small.getContext("2d");
                    smallContext.imageSmoothingQuality = "high";
                    smallContext.drawImage(canvas, 0, 0, toWidth, toHeight);
                    return small.toDataURL("image/webp", 0.82).split(",")[1];
                };
                return [canvas.toDataURL("image/webp", 0.82).split(",")[1], scaled(thumbWidth, thumbHeight), scaled(width / 2, height / 2)];
            }
            """,
            new object[] { png, frameWidth * density, frameHeight * density, (double)(shotLeft - fromX) * density, (double)(shotTop - from) * density, tall ? Fade * density : 0, thumb.Width, thumb.Height });
        return (Convert.FromBase64String(webp[0]), Convert.FromBase64String(webp[1]), Convert.FromBase64String(webp[2]));
    }
}
