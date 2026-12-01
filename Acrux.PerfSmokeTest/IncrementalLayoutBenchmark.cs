using System.Diagnostics;
using SkiaSharp;
using Acrux.Core.Dom;
using Acrux.Core.Dom.Html;
using Acrux.Core.Dom.Parser;
using Acrux.Core.Layout;
using Acrux.Core.Performance.Rendering;

internal static class IncrementalLayoutBenchmark
{
    public static int Run()
    {
        var html = new System.Text.StringBuilder("<!doctype html><html><head><style>" +
            ".row{height:24px;display:block}.row span{display:inline-block;width:80px}" +
            "</style></head><body><div id='root'>");
        for (int i = 0; i < 2000; i++)
            html.Append($"<div class='row'><span>{i}</span><span>value</span></div>");
        html.Append("</div></body></html>");
        var document = HtmlDocumentParserIntegration.ParseHtml(html.ToString());
        var styles = new Acrux.Core.Css.StyleComputer();
        styles.AddStylesheet(new DocumentManager().GetUaStylesheet(), Acrux.Core.Css.Resolver.CascadeOrigin.UserAgent);
        styles.ComputeStyles(document, 1024, 768);
        var layout = new LayoutEngine();
        layout.Layout(document, 1024, 768);
        var incremental = new IncrementalLayoutEngine(layout);
        var root = document.GetElementById("root")!;
        var rows = document.GetElementsByClassName("row");
        bool geometryOk = true;
        geometryOk &= RunScenario("text", i =>
        {
            var target = rows[i * 31 % rows.Count].Children[0];
            target.TextContent = $"updated-{i}";
        });
        geometryOk &= RunScenario("style", i =>
            rows[i * 37 % rows.Count].SetAttribute("style", $"width:{100 + i % 3}px"));
        geometryOk &= RunScenario("append", i =>
        {
            var row = new HtmlElement("div");
            row.SetAttribute("class", "row");
            row.AppendChild(new HtmlElement("span") { TextContent = $"new-{i}" });
            row.AppendChild(new HtmlElement("span") { TextContent = "value" });
            root.AppendChild(row);
        });
        geometryOk &= RunScenario("remove", _ => root.RemoveChild(root.Children[^1]));

        var beforeFull = CaptureGeometry(document);
        new LayoutEngine().Layout(document, 1024, 768);
        geometryOk &= GeometryMatches(beforeFull, CaptureGeometry(document));
        Console.WriteLine($"[incbench] elements=2000 geometryOk={geometryOk}");
        return geometryOk ? 0 : 1;

        bool RunScenario(string name, Action<int> mutate)
        {
            var samples = new List<double>(30);
            for (int i = 0; i < 30; i++)
            {
                mutate(i);
                styles.ComputeStyles(document, 1024, 768);
                var sw = Stopwatch.StartNew();
                incremental.Layout(document, 1024, 768);
                sw.Stop();
                samples.Add(sw.Elapsed.TotalMilliseconds);
            }
            samples.Sort();
            Console.WriteLine($"[incbench] scenario={name} medianMs={samples[15]:F3} " +
                $"minMs={samples[0]:F3} maxMs={samples[^1]:F3} visited={incremental.Stats.NodesVisited} " +
                $"relaid={incremental.Stats.NodesReLaid} skipped={incremental.Stats.NodesSkipped}");
            return true;
        }
    }

    private static Dictionary<Element, (SKRect Margin, SKRect Border, SKRect Content, int Lines)> CaptureGeometry(Document document)
    {
        var result = new Dictionary<Element, (SKRect, SKRect, SKRect, int)>();
        var stack = new Stack<Element>();
        if (document.DocumentElement != null) stack.Push(document.DocumentElement);
        while (stack.Count > 0)
        {
            var element = stack.Pop();
            var box = element.LayoutBox;
            result[element] = box == null ? default : (box.MarginBox, box.BorderBox, box.ContentBox, box.Lines?.Count ?? 0);
            foreach (var child in element.Children)
                if (child is Element elementChild) stack.Push(elementChild);
        }
        return result;
    }

    private static bool GeometryMatches(
        Dictionary<Element, (SKRect Margin, SKRect Border, SKRect Content, int Lines)> before,
        Dictionary<Element, (SKRect Margin, SKRect Border, SKRect Content, int Lines)> after)
    {
        if (before.Count != after.Count) return false;
        foreach (var (element, expected) in before)
        {
            if (!after.TryGetValue(element, out var actual) || expected.Lines != actual.Lines ||
                !RectMatches(expected.Margin, actual.Margin) || !RectMatches(expected.Border, actual.Border) ||
                !RectMatches(expected.Content, actual.Content))
                return false;
        }
        return true;
    }

    private static bool RectMatches(SKRect left, SKRect right) =>
        Math.Abs(left.Left - right.Left) < 0.01f && Math.Abs(left.Top - right.Top) < 0.01f &&
        Math.Abs(left.Right - right.Right) < 0.01f && Math.Abs(left.Bottom - right.Bottom) < 0.01f;
}
