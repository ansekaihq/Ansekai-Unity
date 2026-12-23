using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

// A server of a test on this machine: the answer of a path is JSON, a path without one is a 404
public sealed class FakeServer : IDisposable
{
    readonly HttpListener listener_ = new HttpListener();
    readonly Func<string, string> answer_;

    public readonly string url;

    // The paths that were asked, in order
    public readonly ConcurrentQueue<string> asked = new ConcurrentQueue<string>();

    public FakeServer(Func<string, string> answer)
    {
        var free = new TcpListener(IPAddress.Loopback, 0);

        free.Start();
        url = "http://127.0.0.1:" + ((IPEndPoint)free.LocalEndpoint).Port;
        free.Stop();

        answer_ = answer;
        listener_.Prefixes.Add(url + "/");
        listener_.Start();
        _ = run();
    }

    async Task run()
    {
        while (listener_.IsListening)
        {
            HttpListenerContext context;

            try
            {
                context = await listener_.GetContextAsync();
            }
            catch (Exception error) when (error is HttpListenerException || error is ObjectDisposedException)
            {
                return;
            }

            string path = context.Request.Url.AbsolutePath;
            string text = answer_(path);
            byte[] body = Encoding.UTF8.GetBytes(text ?? "{\"error\":\"not_found\"}");

            asked.Enqueue(path);
            await context.Request.InputStream.CopyToAsync(System.IO.Stream.Null);
            context.Response.StatusCode = text == null ? 404 : 200;
            context.Response.ContentType = "application/json";
            context.Response.ContentLength64 = body.Length;
            await context.Response.OutputStream.WriteAsync(body);
            context.Response.Close();
        }
    }

    public void Dispose()
    {
        listener_.Close();
    }
}
