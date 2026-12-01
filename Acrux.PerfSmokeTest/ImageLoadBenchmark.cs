using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Acrux.PageHost;
using Acrux.Rendering;

internal static class ImageLoadBenchmark
{
    public static int Run()
    {
        var portProbe = new TcpListener(IPAddress.Loopback, 0);
        portProbe.Start();
        int port = ((IPEndPoint)portProbe.LocalEndpoint).Port;
        portProbe.Stop();

        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        var workers = Enumerable.Range(0, 4).Select(_ => Task.Run(() => Serve(listener))).ToArray();
        try
        {
            var html = new StringBuilder("<!doctype html><html><body>");
            for (int i = 0; i < 8; i++)
                html.Append($"<img width='40' height='30' src='http://127.0.0.1:{port}/i{i}.png'>");
            html.Append("</body></html>");

            using var engine = new PageEngine(96, 1f, 1f, new CountingSink());
            string url = $"http://127.0.0.1:{port}/index.html";
            engine.LoadHtml("<!doctype html><html><body>warmup</body></html>", url);
            engine.UpdatePipeline();
            var sw = Stopwatch.StartNew();
            engine.LoadHtml(html.ToString(), url);
            engine.UpdatePipeline();
            double firstFrameMs = sw.Elapsed.TotalMilliseconds;

            int imageOps = 0;
            sw.Restart();
            while (sw.ElapsedMilliseconds < 5000)
            {
                engine.UpdatePipeline();
                imageOps = engine.DisplayList?.EnumerateOps().Count(op => op is DrawImageOp) ?? 0;
                if (imageOps == 8) break;
                Thread.Sleep(16);
            }
            double imagesReadyMs = sw.Elapsed.TotalMilliseconds;
            Console.WriteLine($"[imagebench] images=8 delayMs=400 firstFrameMs={firstFrameMs:F1} " +
                $"imagesReadyMs={imagesReadyMs:F1} imageOps={imageOps}");
            return firstFrameMs < 1500 && imageOps == 8 ? 0 : 1;
        }
        finally
        {
            listener.Close();
            Task.WaitAll(workers);
        }
    }

    private static void Serve(HttpListener listener)
    {
        while (listener.IsListening)
        {
            HttpListenerContext context;
            try { context = listener.GetContext(); }
            catch (HttpListenerException) { return; }
            catch (ObjectDisposedException) { return; }
            Thread.Sleep(400);
            using var bitmap = new SkiaSharp.SKBitmap(2, 2);
            using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            byte[] body = data.ToArray();
            context.Response.ContentType = "image/png";
            context.Response.ContentLength64 = body.Length;
            context.Response.OutputStream.Write(body, 0, body.Length);
            context.Response.Close();
        }
    }

    private sealed class CountingSink : IPageEngineSink
    {
        public int Frames;
        public void RequestNavigate(string url) { }
        public void RequestLoadHtml(string html, string baseUrl) { }
        public void ReportTitle(string title) { }
        public void ReportUrl(string url) { }
        public void ReportLoading(bool loading) { }
        public string? RequestDialog(string message, string type) => null;
        public void ReportScrollChanged(float x, float y) { }
        public void ReportWheelConsumed(bool consumed) { }
        public void RequestFrame() => Frames++;
        public void ReportLoadProgress() { }
        public void InvalidateFrameBaseline() { }
        public void ReportDirtyTrace(string trace) { }
    }
}
