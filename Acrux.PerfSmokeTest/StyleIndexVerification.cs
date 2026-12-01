using Acrux.Core.Dom;
using SkiaSharp;

internal static class StyleIndexVerification
{
    public static int Run()
    {
        const string html = """
            <!doctype html><html><head>
            <style>
              div { color: red }
              .first { color: red }
              .x { color: blue }
              #target.missing { color: green }
              .important { color: red !important }
              @media (min-width: 500px) { .media { width: 123px } }
              @media (max-width: 1px) { .media { width: 999px } }
              #target::before { content: 'before' }
            </style>
            <style>
              * { background-color: yellow; color: green }
              .late { color: purple }
              .important { color: blue }
              .a.b { height: 45px }
            </style>
            </head><body>
            <div id='target' class='x a b'>target</div>
            <div class='first'>first</div>
            <div class='important'>important</div>
            <div class='media'>media</div>
            </body></html>
            """;
        var manager = new DocumentManager();
        var loaded = manager.LoadHtmlAsync(html, null, 800, 600).GetAwaiter().GetResult();
        var target = loaded.Document.GetElementById("target")!;
        var first = loaded.Document.GetElementsByClassName("first")[0];
        var important = loaded.Document.GetElementsByClassName("important")[0];
        var media = loaded.Document.GetElementsByClassName("media")[0];
        int failed = 0;
        Check(target.ComputedStyle?.Color == SKColors.Blue, "class beats later universal and failed id candidate");
        Check(first.ComputedStyle?.Color == SKColors.Red, "earlier specific rule beats later universal across buckets");
        Check(target.ComputedStyle?.BackgroundColor == SKColors.Yellow, "universal rule still participates");
        Check(target.ComputedStyle?.Height is PixelLength height && height.Value == 45, "all matching class buckets participate");
        Check(important.ComputedStyle?.Color == SKColors.Red, "important outranks later source order");
        Check(media.ComputedStyle?.Width is PixelLength width && width.Value == 123, "active media rule survives indexing");
        Check((target.BeforeStyles?.GetValueOrDefault("content") ?? "").Trim('\'', '"') == "before", "pseudo rule survives indexing");
        Check(target.ComputedStyle?.Display == DisplayType.Block, "UA tag fallback survives indexing");
        Console.WriteLine($"[stylecheck] failures={failed}");
        return failed == 0 ? 0 : 1;

        void Check(bool condition, string name)
        {
            if (condition) return;
            failed++;
            Console.WriteLine($"  FAIL {name}");
        }
    }
}
