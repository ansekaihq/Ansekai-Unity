using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using ansekai;
using Xunit;

// Files against a server whose game lets players upload
public class StorageTests
{
    static AnsekaiClient signed_in(int threads = 3)
    {
        string url = Environment.GetEnvironmentVariable("ANSEKAI_URL");
        string key = Environment.GetEnvironmentVariable("ANSEKAI_KEY");

        Skip.IfNot(TestLibrary.available && !string.IsNullOrEmpty(url) && !string.IsNullOrEmpty(key), "ANSEKAI_LIB, ANSEKAI_URL and ANSEKAI_KEY name no server");

        var client = new AnsekaiClient(new AnsekaiOptions { url = url, game_key = key, insecure_tls = true, threads = threads });
        bool done = false;

        client.auth.guest(result =>
        {
            Assert.True(result.ok, result.error);
            done = true;
        });
        until(client, () => done);

        return client;
    }

    static void until(AnsekaiClient client, Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();

        while (!condition())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(60), "it didn't happen");
            client.poll();
            Thread.Sleep(5);
        }
    }

    static Reply<T> finish<T>(AnsekaiClient client, Func<Action<Reply<T>>, ulong> start)
    {
        Reply<T> answer = null;

        Assert.NotEqual(0UL, start(reply => answer = reply));
        until(client, () => answer != null);

        return answer;
    }

    // Bytes with zeros and every value in them, a text could not carry them
    static byte[] bytes(int count)
    {
        var data = new byte[count];

        for (int index = 0; index < count; index++)
        {
            data[index] = (byte)(index * 7 % 256);
        }

        return data;
    }

    [SkippableFact]
    public void bytes_go_up_and_come_back_whole()
    {
        using var client = signed_in();
        var data = bytes(5000);
        var saved = finish<StoredFile>(client, done => client.storage.upload(data, new UploadOptions { name = "save.bin", content_type = "application/octet-stream", folder = "saves" }, done));

        Assert.True(saved.ok, saved.error);
        Assert.Equal("save.bin", saved.value.name);
        Assert.Equal(5000, saved.value.size);
        Assert.Equal("saves", saved.value.folder);
        Assert.Equal("private", saved.value.access);

        string id = saved.value.id;
        var read = finish<byte[]>(client, done => client.storage.download(id, done));

        Assert.True(read.ok, read.error);
        Assert.Equal(data, read.value);

        // A part of it
        var part = finish<byte[]>(client, done => client.storage.download(id, done, offset: 100, length: 50));

        Assert.Equal(data.Skip(100).Take(50).ToArray(), part.value);

        // New bytes under the same id
        var other = bytes(300).Reverse().ToArray();
        var replaced = finish<StoredFile>(client, done => client.storage.replace(id, other, null, done));

        Assert.True(replaced.ok, replaced.error);
        Assert.Equal(id, replaced.value.id);
        Assert.Equal(300, replaced.value.size);
        Assert.Equal(other, finish<byte[]>(client, done => client.storage.download(id, done)).value);

        // What the server knows, and a list with the folder it opens
        Assert.Equal(300, finish<StoredFile>(client, done => client.storage.info(id, done)).value.size);

        var page = finish<FilePage>(client, done => client.storage.list(done, folder: "saves"));

        Assert.True(page.ok, page.error);
        Assert.Contains(page.value.files, file => file.id == id);

        var moved = finish<StoredFile>(client, done => client.storage.update(id, done, name: "renamed.bin", folder: "other"));

        Assert.Equal("renamed.bin", moved.value.name);
        Assert.Equal("other", moved.value.folder);

        var link = finish<string>(client, done => client.storage.url(id, done, expires_in: 120));

        Assert.True(link.ok, link.error);
        Assert.Contains("/api/storage/file", link.value);

        Assert.True(finish<bool>(client, done => client.storage.delete(id, done)).ok);
        Assert.True(finish<StoredFile>(client, done => client.storage.info(id, done)).not_found);
        Assert.True(finish<byte[]>(client, done => client.storage.download(id, done)).error != null);
    }

    [SkippableFact]
    public void files_of_the_disk_go_up_and_down_a_piece_at_a_time()
    {
        using var client = signed_in();
        string folder = Path.Combine(Path.GetTempPath(), "ansekai-unity-" + Guid.NewGuid().ToString("N"));
        var data = bytes(3_000_000);

        Directory.CreateDirectory(folder);

        try
        {
            string source = Path.Combine(folder, "big.bin");
            string target = Path.Combine(folder, "copy.bin");

            File.WriteAllBytes(source, data);

            // Without a name in the options the file keeps its own
            var saved = finish<StoredFile>(client, done => client.storage.upload_file(source, null, done));

            Assert.True(saved.ok, saved.error);
            Assert.Equal("big.bin", saved.value.name);
            Assert.Equal(3_000_000, saved.value.size);

            var written = finish<DownloadedFile>(client, done => client.storage.download_file(saved.value.id, target, done));

            Assert.True(written.ok, written.error);
            Assert.Equal(target, written.value.path);
            Assert.Equal(3_000_000, written.value.size);
            Assert.Equal(data, File.ReadAllBytes(target));
            Assert.False(File.Exists(target + ".part"));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [SkippableFact]
    public void a_transfer_shows_its_progress_and_a_waiting_one_can_be_cancelled()
    {
        // One thread: the second upload waits in line behind the first and stops for real
        using var client = signed_in(threads: 1);
        var big = bytes(40_000_000);
        Reply<StoredFile> first = null;
        Reply<StoredFile> second = null;

        ulong first_request = client.storage.upload(big, new UploadOptions { name = "first.bin" }, reply => first = reply);
        ulong second_request = client.storage.upload(big, new UploadOptions { name = "second.bin" }, reply => second = reply);

        Assert.NotEqual(0UL, first_request);
        Assert.NotEqual(0UL, second_request);

        client.storage.cancel(second_request);

        // The first goes on to the end, the bar of it only moves forward. It is looked at from the start: on a quick machine it may be over before
        // the answer of the second is here
        ulong last = 0;
        bool seen_running = false;

        until(client, () =>
        {
            var progress = client.storage.progress(first_request);

            // Once it ended the numbers are zero, only a running transfer has a bar
            if (progress.running)
            {
                seen_running = true;
                Assert.True(progress.done >= last, "the bar went back");
                last = progress.done;
            }

            return first != null && second != null;
        });

        Assert.Equal(ErrorCodes.kAborted, second.error);
        Assert.True(first.ok, first.error);
        Assert.True(seen_running, "the upload was never seen running");
        Assert.False(client.storage.progress(first_request).running);
    }

    [SkippableFact]
    public void a_download_that_was_stopped_goes_on_where_it_stopped()
    {
        using var client = signed_in();
        string folder = Path.Combine(Path.GetTempPath(), "ansekai-unity-" + Guid.NewGuid().ToString("N"));
        var data = bytes(40_000_000);

        Directory.CreateDirectory(folder);

        try
        {
            string target = Path.Combine(folder, "resume.bin");
            var saved = finish<StoredFile>(client, done => client.storage.upload(data, new UploadOptions { name = "resume.bin" }, done));

            Assert.True(saved.ok, saved.error);

            // Stop it once some bytes are on the disk, the game stopped the download
            Reply<DownloadedFile> stopped = null;
            ulong request = client.storage.download_file(saved.value.id, target, reply => stopped = reply);

            until(client, () =>
            {
                var progress = client.storage.progress(request);

                return stopped != null || (progress.running && progress.done > 1_000_000);
            });

            if (stopped == null)
            {
                client.storage.cancel(request);
                until(client, () => stopped != null);
            }

            Assert.Equal(ErrorCodes.kAborted, stopped.error);
            Assert.False(File.Exists(target), "the file appears only when every byte is there");
            Assert.True(File.Exists(target + ".part"), "what came is kept");
            Assert.True(File.Exists(target + ".part.etag"), "with the etag of the file it belongs to");

            long kept = new FileInfo(target + ".part").Length;

            Assert.InRange(kept, 1, data.Length - 1);

            // The same file to the same path goes on from the bytes it has
            Reply<DownloadedFile> finished = null;
            ulong again = client.storage.download_file(saved.value.id, target, reply => finished = reply);
            ulong first_seen = 0;

            until(client, () =>
            {
                var progress = client.storage.progress(again);

                if (progress.running)
                {
                    // The count is the bytes of the whole file, it is 0 for a moment before the first piece comes
                    if (first_seen == 0 && progress.done > 0)
                    {
                        first_seen = progress.done;
                    }
                }

                return finished != null;
            });

            Assert.True(finished.ok, finished.error);
            Assert.Equal(data.Length, finished.value.size);
            Assert.Equal(data, File.ReadAllBytes(target));
            Assert.False(File.Exists(target + ".part"));
            Assert.False(File.Exists(target + ".part.etag"));

            // It didn't start from zero: its first count already holds the bytes that were kept
            Assert.True(first_seen >= (ulong)kept, $"it started again from {first_seen} and not from {kept}");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [SkippableFact]
    public void a_file_that_is_not_there_is_not_found()
    {
        using var client = signed_in();

        Assert.True(finish<StoredFile>(client, done => client.storage.info("00000000-0000-0000-0000-000000000000", done)).not_found);
        Assert.False(finish<bool>(client, done => client.storage.delete("00000000-0000-0000-0000-000000000000", done)).ok);
    }
}
