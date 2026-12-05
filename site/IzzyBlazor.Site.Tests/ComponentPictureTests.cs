using IzzyBlazor.Site.Scenes;
using Microsoft.Playwright;

namespace IzzyBlazor.Site.Tests;

// Each component's pictures, for izzy's list and show --json and the editors that show them: its picture scene
// (Scenes/<Name>Picture.razor, on /frame/picture/{id}) in one 640 by 320 frame for every component
// (wwwroot/img/components/{id}.webp, {id}-dark.webp in the dark scheme, and {id}-2x.webp, {id}-dark-2x.webp at twice
// the pixels). A scene draws the component at its real size inside the frame's 576 by 256 safe area: nothing is
// scaled or cut, and a scene that runs past it fails here.
// To retake them after changing a scene: set IZZY_UPDATE_PREVIEWS=1 and run this test. To retake only some, also set
// IZZY_PREVIEW_ONLY to their ids (button,app-shell).
public sealed class ComponentPictureTests(SiteFixture site) : IClassFixture<SiteFixture>
{
    private const int FrameWidth = 640, FrameHeight = 320;
    private const int SafeWidth = 576, SafeHeight = 256;

    public static string File(string id, bool dark, int density = 1) => $"img/components/{id}{(dark ? "-dark" : "")}{(density == 2 ? "-2x" : "")}.webp";

    private static string[] Files(string id) => [File(id, false), File(id, true), File(id, false, 2), File(id, true, 2)];

    [Fact]
    public void Each_component_has_a_picture_scene()
    {
        var ids = site.Registry.AllComponents.Where(c => c.Examples.Count > 0).Select(c => c.Id).ToList();
        var missing = ids.Where(id => PictureScenes.TypeOf(id) is null).ToList();
        Assert.True(missing.Count == 0, $"Components with no picture scene (Scenes/<Name>Picture.razor): {string.Join(", ", missing)}");
        var stray = PictureScenes.Ids.Except(ids).ToList();
        Assert.True(stray.Count == 0, $"Picture scenes for no component: {string.Join(", ", stray)}");
    }

    [Fact]
    public async Task Each_component_has_a_picture_of_its_scene()
    {
        var folder = Path.Combine(RegistryTests.SiteFolder(), "wwwroot");
        var ids = site.Registry.AllComponents.Where(c => c.Examples.Count > 0).Select(c => c.Id).ToList();
        Assert.NotEmpty(ids);

        if (Environment.GetEnvironmentVariable("IZZY_UPDATE_PREVIEWS") != "1")
        {
            var missing = ids.SelectMany(Files).Where(p => !System.IO.File.Exists(Path.Combine(folder, p))).ToList();
            Assert.True(missing.Count == 0, $"Components with no picture; set IZZY_UPDATE_PREVIEWS=1 and run this test: {string.Join(", ", missing.Take(20))}{(missing.Count > 20 ? $" and {missing.Count - 20} more" : "")}");
            return;
        }

        Directory.CreateDirectory(Path.Combine(folder, "img", "components"));
        var only = Environment.GetEnvironmentVariable("IZZY_PREVIEW_ONLY")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (only is { Length: > 0 }) ids = ids.Where(only.Contains).ToList();
        else
        {
            // A picture no component has any more goes.
            var kept = ids.SelectMany(Files).Select(Path.GetFileName).ToHashSet();
            foreach (var old in Directory.EnumerateFiles(Path.Combine(folder, "img", "components"), "*.webp").Where(p => !kept.Contains(Path.GetFileName(p))))
                System.IO.File.Delete(old);
        }

        var browser = await TestBrowser.OpenAsync();
        await using var _ = browser;
        var overflow = new List<string>();
        foreach (var (scheme, dark, density) in new[] { (Microsoft.Playwright.ColorScheme.Light, false, 1), (Microsoft.Playwright.ColorScheme.Dark, true, 1), (Microsoft.Playwright.ColorScheme.Light, false, 2), (Microsoft.Playwright.ColorScheme.Dark, true, 2) })
        {
            var page = await browser.NewPageAsync(new()
            {
                ViewportSize = new() { Width = 800, Height = 480 },
                DeviceScaleFactor = density,
                ColorScheme = scheme,
                ReducedMotion = ReducedMotion.Reduce,
                Locale = "en-US",
                TimezoneId = "America/New_York",
            });
            foreach (var id in ids)
            {
                var response = await page.GotoAsync(new Uri(site.Client.BaseAddress!, $"frame/picture/{id}").ToString(), new() { WaitUntil = WaitUntilState.Load });
                Assert.True(response?.Ok, $"/frame/picture/{id} answered {response?.Status}");
                var type = PictureScenes.TypeOf(id);
                // A viewport scene's page is in an iframe: wait for it as for the page.
                if (typeof(IViewportPicture).IsAssignableFrom(type))
                    await page.WaitForFunctionAsync("() => document.querySelector('iframe.pic-window')?.contentDocument?.readyState === 'complete'", null, new() { PollingInterval = 100, Timeout = 30_000 });
                var frame = typeof(IViewportPicture).IsAssignableFrom(type) ? page.Frames.First(f => f.Url.Contains("viewport=1")) : page.MainFrame;
                await frame.EvaluateAsync("() => document.fonts.ready");
                if (typeof(IInteractivePicture).IsAssignableFrom(type))
                    await frame.WaitForSelectorAsync("[data-ib-live]", new() { State = WaitForSelectorState.Attached, Timeout = 30_000 });
                try { await page.WaitForLoadStateAsync(LoadState.NetworkIdle, new() { Timeout = 5_000 }); } catch (TimeoutException) { }
                // Settled: a chart's script, a carousel's first slide.
                await frame.EvaluateAsync("() => new Promise((done) => setTimeout(() => requestAnimationFrame(() => requestAnimationFrame(done)), 400))");
                // What the picture shows open: a menu, a popover, a drawer. data-pic-click="selector" clicks that
                // element inside it (a component's own button); data-pic-context right-clicks; data-pic-hover hovers.
                foreach (var (attribute, act) in new (string, Func<ILocator, Task>)[]
                {
                    ("data-pic-click", l => l.ClickAsync()),
                    ("data-pic-context", l => l.ClickAsync(new() { Button = MouseButton.Right })),
                    ("data-pic-hover", l => l.HoverAsync()),
                })
                {
                    var marked = frame.Locator($"[{attribute}]");
                    for (var i = 0; i < await marked.CountAsync(); i++)
                    {
                        var target = marked.Nth(i);
                        if (await target.GetAttributeAsync(attribute) is { Length: > 0 } inside) target = target.Locator(inside).First;
                        await act(target);
                        await frame.EvaluateAsync("() => new Promise((done) => setTimeout(() => requestAnimationFrame(() => requestAnimationFrame(done)), 700))");
                    }
                }
                // data-pic-type="text" types at the end of the field inside it (a mention's @ opens its list).
                var typed = frame.Locator("[data-pic-type]");
                for (var i = 0; i < await typed.CountAsync(); i++)
                {
                    var field = typed.Nth(i).Locator("input, textarea, [contenteditable=true]").First;
                    await field.ClickAsync();
                    await field.PressAsync("Control+End");
                    await field.PressSequentiallyAsync(await typed.Nth(i).GetAttributeAsync("data-pic-type") ?? "", new() { Delay = 60 });
                    await frame.EvaluateAsync("() => new Promise((done) => setTimeout(() => requestAnimationFrame(() => requestAnimationFrame(done)), 700))");
                }

                var box = await Drawn(page);
                // A scene that can't fit the safe area (IFullFramePicture) may use the frame's margins.
                var margin = typeof(IFullFramePicture).IsAssignableFrom(type) ? (FrameHeight - SafeHeight) / 2 : 0;
                if (box[0] < -0.5 - margin || box[1] < -0.5 - margin || box[2] > SafeWidth + 0.5 + margin || box[3] > SafeHeight + 0.5 + margin)
                    overflow.Add($"{id}: {box[2] - box[0]:0} by {box[3] - box[1]:0} from ({box[0]:0}, {box[1]:0})");

                var png = Convert.ToBase64String(await page.Locator(".pic-frame").ScreenshotAsync(new() { Type = ScreenshotType.Png }));
                // Chromium's canvas encodes WebP, so no image library is needed here.
                var webp = await page.EvaluateAsync<string>(
                    """
                    async (png) => {
                        const image = new Image();
                        image.src = "data:image/png;base64," + png;
                        await image.decode();
                        const canvas = document.createElement("canvas");
                        [canvas.width, canvas.height] = [image.width, image.height];
                        canvas.getContext("2d").drawImage(image, 0, 0);
                        return canvas.toDataURL("image/webp", 0.82).split(",")[1];
                    }
                    """, png);
                var bytes = Convert.FromBase64String(webp);
                Assert.True(bytes.Length > 0, $"{id} drew nothing");
                await System.IO.File.WriteAllBytesAsync(Path.Combine(folder, File(id, dark, density)), bytes);
            }
            await page.CloseAsync();
        }
        Assert.True(overflow.Count == 0, $"Scenes past the frame's {SafeWidth} by {SafeHeight} safe area (make them smaller, never scaled): {string.Join("; ", overflow.Distinct())}");
    }

    // What the scene draws, [left, top, right, bottom] in the safe area's coordinates: every element and text in it
    // that shows (an overlay's panel too), so one running past the safe area is found.
    private static Task<float[]> Drawn(IPage page) => page.EvaluateAsync<float[]>(
        """
        () => {
            const safe = document.querySelector(".pic-safe");
            const s = safe.getBoundingClientRect();
            // What's wholly outside the frame isn't in the picture (an app shell's skip link above it).
            const f = document.querySelector(".pic-frame").getBoundingClientRect();
            let [l, t, r, b] = [Infinity, Infinity, -Infinity, -Infinity];
            for (const el of safe.querySelectorAll("*")) {
                if (el.closest("svg") !== null && el.tagName.toLowerCase() !== "svg") continue;
                if (el.closest("[hidden], template, .ib-visually-hidden, [data-ib-live]")) continue;
                const css = getComputedStyle(el);
                if (css.display === "none" || css.visibility === "hidden" || css.opacity === "0") continue;
                // Inside a scroller or a clip (a zoomed chart's plot), only what shows within it.
                let x = el.getBoundingClientRect();
                if (x.width <= 1 || x.height <= 1) continue;
                for (let p = el.parentElement; p && p !== safe; p = p.parentElement) {
                    const pc = getComputedStyle(p);
                    if (pc.overflowX !== "visible" || pc.overflowY !== "visible" || pc.clipPath !== "none") {
                        const q = p.getBoundingClientRect();
                        x = { left: Math.max(x.left, q.left), top: Math.max(x.top, q.top), right: Math.min(x.right, q.right), bottom: Math.min(x.bottom, q.bottom) };
                    }
                }
                if (x.right <= x.left || x.bottom <= x.top) continue;
                if (x.right <= f.left || x.left >= f.right || x.bottom <= f.top || x.top >= f.bottom) continue;
                [l, t, r, b] = [Math.min(l, x.left), Math.min(t, x.top), Math.max(r, x.right), Math.max(b, x.bottom)];
            }
            if (l === Infinity) return [0, 0, 0, 0];
            return [l - s.left, t - s.top, r - s.left, b - s.top];
        }
        """);
}
