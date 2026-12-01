using System.Diagnostics;
using System.Text;
using Acrux.Core.Dom;
using Acrux.Core.Layout;

internal static class LoadPerformanceBenchmark
{
    public static int Run(int ruleCount = 240)
    {
        int failures = 0;
        foreach (int elementCount in new[] { 250, 1000, 4000 })
        {
            string html = MakePage(elementCount, ruleCount);
            var manager = new DocumentManager();
            var warm = manager.LoadHtmlAsync(html, null, 1280, 800).GetAwaiter().GetResult();
            MeasureLayout(warm.Document, 1280, 800, out _);

            var samples = new List<double>();
            var loadSamples = new List<double>();
            var layoutSamples = new List<double>();
            long allocated = 0;
            for (int i = 0; i < 3; i++)
            {
                long before = GC.GetTotalAllocatedBytes(true);
                var sw = Stopwatch.StartNew();
                var loaded = manager.LoadHtmlAsync(html, null, 1280, 800).GetAwaiter().GetResult();
                double loadMs = sw.Elapsed.TotalMilliseconds;
                MeasureLayout(loaded.Document, 1280, 800, out double layoutMs);
                sw.Stop();
                allocated += GC.GetTotalAllocatedBytes(true) - before;
                samples.Add(sw.Elapsed.TotalMilliseconds);
                loadSamples.Add(loadMs);
                layoutSamples.Add(layoutMs);
                if (layoutMs <= 0) failures++;
            }

            samples.Sort();
            loadSamples.Sort();
            layoutSamples.Sort();
            Console.WriteLine($"[loadbench] elements={elementCount} rules={ruleCount} " +
                $"medianMs={samples[1]:F1} minMs={samples[0]:F1} maxMs={samples[2]:F1} " +
                $"loadMs={loadSamples[1]:F1} layoutMs={layoutSamples[1]:F1} " +
                $"allocMB={allocated / 3 / 1048576.0:F1}");
        }
        return failures == 0 ? 0 : 1;
    }

    private static void MeasureLayout(Document document, float width, float height, out double elapsedMs)
    {
        var engine = new LayoutEngine();
        var sw = Stopwatch.StartNew();
        engine.Layout(document, width, height, 1f);
        elapsedMs = sw.Elapsed.TotalMilliseconds;
    }

    private static string MakePage(int count, int ruleCount)
    {
        var sb = new StringBuilder(count * 100);
        sb.Append("<!doctype html><html><head><style>");
        for (int i = 0; i < ruleCount; i++)
            sb.Append($".unused-{i} {{ color: rgb({i % 256}, 2, 3); padding: {i % 7}px }} ");
        sb.Append(".row { display: flex; gap: 4px; padding: 2px 6px; } ");
        sb.Append(".row > span { flex: 1; color: #345; } .last { font-weight: 700; } ");
        sb.Append("</style></head><body>");
        for (int i = 0; i < count; i++)
            sb.Append($"<div class='row'><span>{i}</span><span>item</span><span class='last'>value</span></div>");
        sb.Append("</body></html>");
        return sb.ToString();
    }
}
