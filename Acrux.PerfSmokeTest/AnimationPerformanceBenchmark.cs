using System.Diagnostics;
using Acrux.Core.Dom;
using Acrux.Core.Dom.Animations;

internal static class AnimationPerformanceBenchmark
{
    public static int Run()
    {
        var manager = new DocumentManager();
        const string html = "<!doctype html><html><head><style>" +
            "@keyframes pulse { from { opacity: 0.2 } to { opacity: 1 } }" +
            ".paused { animation: pulse 1s paused; }" +
            ".filled { animation: pulse 1s forwards; }" +
            "</style></head><body><div class='paused'>p</div><div class='filled'>f</div></body></html>";
        var loaded = manager.LoadHtmlAsync(html, null).GetAwaiter().GetResult();
        var pausedRoot = loaded.Document.GetElementsByClassName("paused")[0];
        var filledRoot = loaded.Document.GetElementsByClassName("filled")[0];
        var rules = loaded.StyleComputer.CollectKeyframeRules(loaded.Document);
        var animations = new CssAnimationEngine();

        using (AnimationClock.Scope(0))
            animations.Update(pausedRoot, rules);
        using (AnimationClock.Scope(500))
        {
            var paused = animations.Update(pausedRoot, rules, styleRecomputed: false);
            if (paused.NeedsRepaint) return 1;
        }

        var filledAnimations = new CssAnimationEngine();
        using (AnimationClock.Scope(0))
            filledAnimations.Update(filledRoot, rules);
        using (AnimationClock.Scope(1100))
        {
            var filled = filledAnimations.Update(filledRoot, rules, styleRecomputed: false);
            if (!filled.NeedsRepaint) return 1;
        }
        var sw = Stopwatch.StartNew();
        using (AnimationClock.Scope(5000))
        {
            var retained = filledAnimations.Update(filledRoot, rules, styleRecomputed: false);
            if (retained.NeedsRepaint) return 1;
            for (int i = 0; i < 10000; i++)
                animations.Update(pausedRoot, rules, styleRecomputed: false);
        }
        sw.Stop();
        Console.WriteLine($"[animbench] retainedEffects=2 updates=10000 elapsedMs={sw.Elapsed.TotalMilliseconds:F1}");
        return 0;
    }
}
