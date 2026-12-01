using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Acrux.Core.Dom;

internal static class NetworkLoadBenchmark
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
            var html = new StringBuilder("<!doctype html><html><head>");
            for (int i = 0; i < 4; i++)
                html.Append($"<link rel='stylesheet' href='/s{i}.css'>");
            html.Append("</head><body><div class='row'>content</div></body></html>");

            var manager = new DocumentManager();
            string url = $"http://127.0.0.1:{port}/index.html";
            var samples = new List<double>();
            for (int i = 0; i < 3; i++)
            {
                var sw = Stopwatch.StartNew();
                var loaded = manager.LoadHtmlAsync(html.ToString(), url).GetAwaiter().GetResult();
                sw.Stop();
                if (loaded.Document.DocumentElement == null || loaded.StyleComputer.AuthorSheets.Count < 12) return 1;
                samples.Add(sw.Elapsed.TotalMilliseconds);
            }
            samples.Sort();
            Console.WriteLine($"[networkbench] links=4 importsPerLink=2 linkDelayMs=250 importDelayMs=150 " +
                $"medianMs={samples[1]:F1} minMs={samples[0]:F1} maxMs={samples[2]:F1}");
            return 0;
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

            string path = context.Request.Url!.AbsolutePath;
            int delay = path.StartsWith("/s", StringComparison.Ordinal) ? 250 : 150;
            Thread.Sleep(delay);
            string css;
            if (path.StartsWith("/s", StringComparison.Ordinal))
            {
                int index = path[2] - '0';
                css = $"@import url('/i{index}-0.css'); @import url('/i{index}-1.css'); .row{{color:rgb({index},0,0)}}";
            }
            else
            {
                css = ".row { padding: 2px }";
            }
            byte[] body = Encoding.UTF8.GetBytes(css);
            context.Response.ContentType = "text/css";
            context.Response.ContentLength64 = body.Length;
            context.Response.OutputStream.Write(body, 0, body.Length);
            context.Response.Close();
        }
    }
}
