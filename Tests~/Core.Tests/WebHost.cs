using System;
using System.Diagnostics;
using System.IO;
using ansekai;

// The WebGL road of the package in node: the bridge of WebGL~ runs as a process, C# gives it commands and polls it like a build does
// The tests that use it are skipped when node, or what npm install of WebGL~ puts in place, isn't there
public sealed class HostBridge : IWebBridge, IDisposable
{
    readonly Process process_;
    readonly object lock_ = new object();

    HostBridge(Process process)
    {
        process_ = process;
    }

    public static string folder
    {
        get
        {
            string here = AppContext.BaseDirectory;

            // The tests run from Tests~/Core.Tests/bin/Debug/<framework>, the bridge is next to the tests folder of the package
            for (var directory = new DirectoryInfo(here); directory != null; directory = directory.Parent)
            {
                string candidate = Path.Combine(directory.FullName, "WebGL~");

                if (Directory.Exists(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }
    }

    public static bool available
    {
        get
        {
            string root = folder;

            return root != null && Directory.Exists(Path.Combine(root, "node_modules", "@ansekai")) && node() != null;
        }
    }

    static string node()
    {
        string given = Environment.GetEnvironmentVariable("ANSEKAI_NODE");

        if (!string.IsNullOrEmpty(given))
        {
            return File.Exists(given) ? given : null;
        }

        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            string candidate = Path.Combine(directory, "node");

            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    public static HostBridge start(string storage_file = null)
    {
        var info = new ProcessStartInfo(node(), Path.Combine(folder, "test", "host.mjs"))
        {
            WorkingDirectory = folder,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };

        if (storage_file != null)
        {
            info.Environment["ANSEKAI_STORAGE_FILE"] = storage_file;
        }

        return new HostBridge(Process.Start(info));
    }

    JsonValue send(JsonValue request)
    {
        lock (lock_)
        {
            process_.StandardInput.WriteLine(request.to_json());
            process_.StandardInput.Flush();

            string line = process_.StandardOutput.ReadLine();

            if (line == null)
            {
                throw new InvalidOperationException("the bridge process ended");
            }

            var answer = JsonValue.parse(line);

            if (answer.has("error"))
            {
                throw new InvalidOperationException(answer["error"].as_string());
            }

            return answer;
        }
    }

    public string command(string name, string args_json)
    {
        var answer = send(JsonValue.make_object().set("op", "command").set("name", name).set("args", JsonValue.parse(args_json ?? "{}")));

        return answer["result"].is_null ? null : answer["result"].to_json();
    }

    public void put(int token, byte[] data)
    {
        send(JsonValue.make_object().set("op", "put").set("token", token).set("b64", Convert.ToBase64String(data)));
    }

    public int take_size(int token)
    {
        return (int)send(JsonValue.make_object().set("op", "take_size").set("token", token))["result"].as_long();
    }

    public byte[] take(int token)
    {
        string text = send(JsonValue.make_object().set("op", "take").set("token", token))["b64"].as_string();

        return text == null ? null : Convert.FromBase64String(text);
    }

    public void Dispose()
    {
        try
        {
            process_.StandardInput.Close();

            if (!process_.WaitForExit(3000))
            {
                process_.Kill();
            }
        }
        catch (InvalidOperationException)
        {
        }

        process_.Dispose();
    }
}
