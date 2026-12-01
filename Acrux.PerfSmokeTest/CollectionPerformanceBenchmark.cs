using System.Diagnostics;
using Acrux.Core.Dom.Parser;
using Acrux.Core.JavaScript;

internal static class CollectionPerformanceBenchmark
{
    public static int Run()
    {
        var html = new System.Text.StringBuilder("<!doctype html><html><body><div id='root'>");
        for (int i = 0; i < 1000; i++)
            html.Append($"<span>{i}</span>");
        html.Append("</div></body></html>");
        var document = HtmlDocumentParserIntegration.ParseHtml(html.ToString());
        var root = document.GetElementById("root")!;
        var collection = new JsHtmlCollection(root, tagName: "span");
        long checksum = 0;
        var sw = Stopwatch.StartNew();
        for (int pass = 0; pass < 50; pass++)
        {
            int length = collection.length;
            for (int i = 0; i < length; i++)
                checksum += collection[i] == null ? 0 : 1;
        }
        sw.Stop();
        bool live = collection.length == 1000;
        root.AppendChild(document.CreateElement("span"));
        live &= collection.length == 1001;
        Console.WriteLine($"[collectionbench] elements=1000 passes=50 elapsedMs={sw.Elapsed.TotalMilliseconds:F1} " +
            $"checksum={checksum} live={live}");
        return live && checksum == 50000 ? 0 : 1;
    }
}
