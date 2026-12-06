using System;
using System.Collections.Generic;

namespace ansekai
{
    public sealed class StoredFile
    {
        // Stays the same for the whole life of the file, even when its bytes are replaced
        public readonly string id;
        public readonly string name;
        public readonly string content_type;
        public readonly long size;

        // SHA-256 of the bytes
        public readonly string etag;

        // "private", "players" or "public"
        public readonly string access;

        // Like avatars/2026, empty is the root
        public readonly string folder;

        // Null for a file of the panel or of a plugin
        public readonly string owner_id;
        public readonly string created_at;
        public readonly string updated_at;

        public StoredFile(JsonValue json)
        {
            id = json["id"].as_string();
            name = json["name"].as_string();
            content_type = json["contentType"].as_string();
            size = json["size"].as_long();
            etag = json["etag"].as_string();
            access = json["access"].as_string();
            folder = json["folder"].as_string("");
            owner_id = json["ownerId"].as_string();
            created_at = json["createdAt"].as_string();
            updated_at = json["updatedAt"].as_string();
        }

        public static StoredFile from_json(JsonValue json)
        {
            return json.kind == JsonKind.Object ? new StoredFile(json) : null;
        }
    }

    public sealed class StoredFolder
    {
        public readonly string name;
        public readonly string path;

        // At any depth inside it
        public readonly long files;
        public readonly long bytes;

        public StoredFolder(JsonValue json)
        {
            name = json["name"].as_string();
            path = json["path"].as_string();
            files = json["files"].as_long();
            bytes = json["bytes"].as_long();
        }
    }

    public sealed class FilePage
    {
        public readonly IReadOnlyList<StoredFile> files;

        // Right under the folder of the list, only on the first page
        public readonly IReadOnlyList<StoredFolder> folders;

        // Pass it as after for the next page, null on the last
        public readonly string next;

        public FilePage(JsonValue json)
        {
            var files = new List<StoredFile>();
            var folders = new List<StoredFolder>();

            foreach (var item in json["files"].items())
            {
                files.Add(new StoredFile(item));
            }

            foreach (var item in json["folders"].items())
            {
                folders.Add(new StoredFolder(item));
            }

            this.files = files;
            this.folders = folders;
            next = json["next"].as_string();
        }
    }

    // What a new file is saved as, a field left out takes the choice of the server
    public sealed class UploadOptions
    {
        // The name of the file, an upload of a file of the disk takes its own name when this is empty
        public string name;
        public string content_type;

        // "private", "players" or "public"
        public string access;

        // Like saves/2026, empty is the root
        public string folder;

        internal JsonValue to_json(string replace_id = null)
        {
            return JsonValue.make_object().set("name", name).set("contentType", content_type).set("access", access).set("folder", folder).set("id", replace_id);
        }
    }

    // Where a file that was written to the disk went
    public sealed class DownloadedFile
    {
        public readonly string path;
        public readonly long size;

        public DownloadedFile(JsonValue json)
        {
            path = json["path"].as_string();
            size = json["size"].as_long();
        }
    }

    // How far a transfer went, in bytes
    public readonly struct TransferProgress
    {
        // False once it ended or when it never was
        public readonly bool running;
        public readonly ulong done;

        // 0 while it isn't known
        public readonly ulong total;

        public TransferProgress(bool running, ulong done, ulong total)
        {
            this.running = running;
            this.done = done;
            this.total = total;
        }

        // 0 to 1, 0 while the total isn't known
        public double fraction => total == 0 ? 0 : Math.Min(1.0, (double)done / total);
    }

    // The files of the signed in player. The bytes follow the connection of the storage module, HTTPS when it asks for none
    public sealed partial class Storage
    {
        readonly IBackend backend_;

        internal Storage(IBackend backend)
        {
            backend_ = backend;
        }

        // Save bytes as a new file, the bytes are copied before it returns. Keep the id of the answer to reach the file again
        public ulong upload(byte[] data, UploadOptions options, Action<Reply<StoredFile>> done)
        {
            check(data, options, done);

            return backend_.upload(data, options.to_json().to_json(), answer => finish(answer, done));
        }

        // Save a file of the disk, it is read a piece at a time and never held whole
        public ulong upload_file(string path, UploadOptions options, Action<Reply<StoredFile>> done)
        {
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            check(path, options ?? new UploadOptions(), done);

            return backend_.upload_file(path, (options ?? new UploadOptions()).to_json().to_json(), answer => finish(answer, done));
        }

        // Put new bytes under the same id, links and saved ids keep working
        public ulong replace(string id, byte[] data, UploadOptions options, Action<Reply<StoredFile>> done)
        {
            check(data, options ?? new UploadOptions(), done);

            return backend_.upload(data, (options ?? new UploadOptions()).to_json(id).to_json(), answer => finish(answer, done));
        }

        // Read the bytes of a file into memory, offset and length read a part of it, a length of 0 reads to the end
        public ulong download(string id, Action<Reply<byte[]>> done, ulong offset = 0, ulong length = 0)
        {
            if (done == null)
            {
                throw new ArgumentNullException(nameof(done));
            }

            return backend_.download(id, offset, length, answer => done(new Reply<byte[]>(answer, answer.ok ? answer.body_bytes ?? new byte[0] : null)));
        }

        // Write a file to a path a piece at a time, a download that broke keeps path.part and the next one to the same path goes on where it stopped
        public ulong download_file(string id, string path, Action<Reply<DownloadedFile>> done)
        {
            if (done == null)
            {
                throw new ArgumentNullException(nameof(done));
            }

            return backend_.download_file(id, path, answer => done(new Reply<DownloadedFile>(answer, answer.ok ? new DownloadedFile(JsonValue.try_parse(answer.body) ?? JsonValue.kNull) : null)));
        }

        // How far an upload or a download went, ask it every frame to draw a bar
        public TransferProgress progress(ulong request)
        {
            bool running = backend_.transfer_progress(request, out ulong done, out ulong total);

            return new TransferProgress(running, done, total);
        }

        // Stop an upload or a download, its callback runs with "aborted"
        public void cancel(ulong request)
        {
            backend_.cancel_transfer(request);
        }

        // Read what is known about a file, not_found says that it isn't there or this player can't see it
        public ulong info(string id, Action<Reply<StoredFile>> done)
        {
            return Calls.send(backend_, "storage.info", JsonValue.make_object().set("id", id), json => StoredFile.from_json(json["file"]), done);
        }

        // Read the files of the signed in player from the newest, folder opens one folder ("" is the root) and without it every folder counts
        // player_id reads another player, only their public files answer
        public ulong list(Action<Reply<FilePage>> done, string folder = null, string player_id = null, string after = null, int limit = 0)
        {
            var parameters = JsonValue.make_object().set("folder", folder).set("playerId", player_id).set("after", after);

            if (limit > 0)
            {
                parameters.set("limit", limit);
            }

            return Calls.send(backend_, "storage.list", parameters, json => new FilePage(json), done);
        }

        // Rename a file, change who reads it or move it to another folder, what is left null stays
        public ulong update(string id, Action<Reply<StoredFile>> done, string name = null, string access = null, string folder = null)
        {
            var parameters = JsonValue.make_object().set("id", id).set("name", name).set("access", access).set("folder", folder);

            return Calls.send(backend_, "storage.update", parameters, json => StoredFile.from_json(json["file"]), done);
        }

        // Move a file to another folder, its id stays
        public ulong move(string id, string folder, Action<Reply<StoredFile>> done)
        {
            return update(id, done, folder: folder ?? "");
        }

        // Delete a file, its id never comes back
        public ulong delete(string id, Action<Reply<bool>> done)
        {
            return Calls.send(backend_, "storage.delete", JsonValue.make_object().set("id", id), json => true, done);
        }

        // A link that works without a key until it expires, for images, audio and players of other kinds; expires_in is in seconds, 0 takes the server's choice
        public ulong url(string id, Action<Reply<string>> done, int expires_in = 0)
        {
            var parameters = JsonValue.make_object().set("id", id);

            if (expires_in > 0)
            {
                parameters.set("expiresIn", expires_in);
            }

            return Calls.send(backend_, "storage.url", parameters, json => json["url"].as_string(), done);
        }

        static void check(object data, UploadOptions options, Delegate done)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            if (done == null)
            {
                throw new ArgumentNullException(nameof(done));
            }
        }

        static void finish(AnsekaiResult answer, Action<Reply<StoredFile>> done)
        {
            done(new Reply<StoredFile>(answer, answer.ok ? StoredFile.from_json(JsonValue.try_parse(answer.body)?["file"] ?? JsonValue.kNull) : null));
        }
    }
}
