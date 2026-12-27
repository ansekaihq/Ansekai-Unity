using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

// Every call that takes a callback has a twin that returns a Task: guest_async next to guest, and so on
// The Task completes in poll, on the thread that polls, which is the main thread of Unity, so what comes after an await can touch a scene
// A token cancels the call while it runs, the result then says "aborted". Never block on a Task with Wait or Result, poll has to run for it to complete

namespace ansekai
{
    public sealed partial class AnsekaiClient
    {
        // Any method of a module, like "data.set" with {"key":"level","value":3}
        public Task<AnsekaiResult> call_async(string method, string params_json = null, CancellationToken cancel = default)
        {
            return Calls.wait<AnsekaiResult>(backend_, done => call(method, params_json, done), cancel);
        }
    }

    public sealed partial class Auth
    {
        public Task<AuthResult> register_async(string email, string password, CancellationToken cancel = default) => Calls.wait<AuthResult>(backend_, done => register(email, password, done), cancel);

        public Task<AuthResult> login_async(string email, string password, CancellationToken cancel = default) => Calls.wait<AuthResult>(backend_, done => login(email, password, done), cancel);

        public Task<AuthResult> guest_async(CancellationToken cancel = default) => Calls.wait<AuthResult>(backend_, done => guest(done), cancel);

        public Task<AuthResult> upgrade_async(string email, string password, CancellationToken cancel = default) => Calls.wait<AuthResult>(backend_, done => upgrade(email, password, done), cancel);

        public Task<AuthResult> google_async(string id_token, CancellationToken cancel = default) => Calls.wait<AuthResult>(backend_, done => google(id_token, done), cancel);

        public Task<AuthResult> upgrade_google_async(string id_token, CancellationToken cancel = default) => Calls.wait<AuthResult>(backend_, done => upgrade_google(id_token, done), cancel);

        public Task<Reply<string>> forgot_password_async(string email, string language = null, CancellationToken cancel = default) =>
            Calls.wait<Reply<string>>(backend_, done => forgot_password(email, done, language), cancel);

        public Task<AuthResult> reset_password_async(string ticket, string code, string password, CancellationToken cancel = default) =>
            Calls.wait<AuthResult>(backend_, done => reset_password(ticket, code, password, done), cancel);

        public Task<Reply<string>> verify_email_async(string language = null, CancellationToken cancel = default) =>
            Calls.wait<Reply<string>>(backend_, done => verify_email(done, language), cancel);

        public Task<Reply<EmailChange>> change_email_async(string email, string password, string language = null, CancellationToken cancel = default) =>
            Calls.wait<Reply<EmailChange>>(backend_, done => change_email(email, password, done, language), cancel);

        public Task<AuthResult> confirm_email_async(string ticket, string code, string current_code = null, CancellationToken cancel = default) =>
            Calls.wait<AuthResult>(backend_, done => confirm_email(ticket, code, done, current_code), cancel);

        public Task<AuthResult> logout_async(CancellationToken cancel = default) => Calls.wait<AuthResult>(backend_, done => logout(done), cancel);

        public Task<AuthResult> me_async(CancellationToken cancel = default) => Calls.wait<AuthResult>(backend_, done => me(done), cancel);
    }

    public sealed partial class Data
    {
        public Task<Reply<DataEntry>> get_async(string key, string player_id = null, CancellationToken cancel = default) => Calls.wait<Reply<DataEntry>>(backend_, done => get(key, done, player_id), cancel);

        public Task<Reply<IReadOnlyList<DataEntry>>> list_async(string player_id = null, CancellationToken cancel = default) =>
            Calls.wait<Reply<IReadOnlyList<DataEntry>>>(backend_, done => list(done, player_id), cancel);

        public Task<Reply<DataEntry>> set_async(string key, JsonValue value, long? version = null, CancellationToken cancel = default) =>
            Calls.wait<Reply<DataEntry>>(backend_, done => set(key, value, done, version), cancel);

        public Task<Reply<bool>> delete_async(string key, long? version = null, CancellationToken cancel = default) => Calls.wait<Reply<bool>>(backend_, done => delete(key, done, version), cancel);

        public Task<Reply<DataEntry>> increment_async(string key, double by, CancellationToken cancel = default) => Calls.wait<Reply<DataEntry>>(backend_, done => increment(key, by, done), cancel);
    }

    public sealed partial class Cache
    {
        public Task<Reply<CacheEntry>> get_async(string key, bool shared = false, CancellationToken cancel = default) => Calls.wait<Reply<CacheEntry>>(backend_, done => get(key, done, shared), cancel);

        public Task<Reply<CacheEntry>> set_async(string key, JsonValue value, CacheOptions options = null, CancellationToken cancel = default) =>
            Calls.wait<Reply<CacheEntry>>(backend_, done => set(key, value, done, options), cancel);

        public Task<Reply<CacheEntry>> set_if_absent_async(string key, JsonValue value, CacheOptions options = null, CancellationToken cancel = default) =>
            Calls.wait<Reply<CacheEntry>>(backend_, done => set_if_absent(key, value, done, options), cancel);

        public Task<Reply<bool>> delete_async(string key, CancellationToken cancel = default) => Calls.wait<Reply<bool>>(backend_, done => delete(key, done), cancel);

        public Task<Reply<CacheEntry>> increment_async(string key, double by, CacheOptions options = null, CancellationToken cancel = default) =>
            Calls.wait<Reply<CacheEntry>>(backend_, done => increment(key, by, done, options), cancel);
    }

    public sealed partial class Content
    {
        public Task<Reply<bool>> load_async(string language = null, CancellationToken cancel = default) => Calls.wait<Reply<bool>>(backend_, done => load(language, done), cancel);
    }

    public sealed partial class Plugins
    {
        public Task<Reply<JsonValue>> call_async(string name, JsonValue parameters = null, CancellationToken cancel = default) =>
            Calls.wait<Reply<JsonValue>>(backend_, done => call(name, parameters, done), cancel);
    }

    public sealed partial class Realtime
    {
        public Task<Reply<RealtimeNode>> get_async(string path, CancellationToken cancel = default) => Calls.wait<Reply<RealtimeNode>>(backend_, done => get(path, done), cancel);

        public Task<Reply<RealtimePage>> list_async(string path, string after = null, int limit = 0, CancellationToken cancel = default) =>
            Calls.wait<Reply<RealtimePage>>(backend_, done => list(path, done, after, limit), cancel);

        public Task<Reply<RealtimeNode>> set_async(string path, JsonValue value, long? version = null, CancellationToken cancel = default) =>
            Calls.wait<Reply<RealtimeNode>>(backend_, done => set(path, value, done, version), cancel);

        public Task<Reply<bool>> delete_async(string path, long? version = null, CancellationToken cancel = default) => Calls.wait<Reply<bool>>(backend_, done => delete(path, done, version), cancel);
    }

    public sealed partial class Storage
    {
        public Task<Reply<StoredFile>> upload_async(byte[] data, UploadOptions options, CancellationToken cancel = default) =>
            Calls.wait<Reply<StoredFile>>(backend_, done => upload(data, options, done), cancel);

        public Task<Reply<StoredFile>> upload_file_async(string path, UploadOptions options = null, CancellationToken cancel = default) =>
            Calls.wait<Reply<StoredFile>>(backend_, done => upload_file(path, options, done), cancel);

        public Task<Reply<StoredFile>> replace_async(string id, byte[] data, UploadOptions options = null, CancellationToken cancel = default) =>
            Calls.wait<Reply<StoredFile>>(backend_, done => replace(id, data, options, done), cancel);

        public Task<Reply<byte[]>> download_async(string id, ulong offset = 0, ulong length = 0, CancellationToken cancel = default) =>
            Calls.wait<Reply<byte[]>>(backend_, done => download(id, done, offset, length), cancel);

        public Task<Reply<DownloadedFile>> download_file_async(string id, string path, CancellationToken cancel = default) =>
            Calls.wait<Reply<DownloadedFile>>(backend_, done => download_file(id, path, done), cancel);

        public Task<Reply<StoredFile>> info_async(string id, CancellationToken cancel = default) => Calls.wait<Reply<StoredFile>>(backend_, done => info(id, done), cancel);

        public Task<Reply<FilePage>> list_async(string folder = null, string player_id = null, string after = null, int limit = 0, CancellationToken cancel = default) =>
            Calls.wait<Reply<FilePage>>(backend_, done => list(done, folder, player_id, after, limit), cancel);

        public Task<Reply<StoredFile>> update_async(string id, string name = null, string access = null, string folder = null, CancellationToken cancel = default) =>
            Calls.wait<Reply<StoredFile>>(backend_, done => update(id, done, name, access, folder), cancel);

        public Task<Reply<StoredFile>> move_async(string id, string folder, CancellationToken cancel = default) => Calls.wait<Reply<StoredFile>>(backend_, done => move(id, folder, done), cancel);

        public Task<Reply<bool>> delete_async(string id, CancellationToken cancel = default) => Calls.wait<Reply<bool>>(backend_, done => delete(id, done), cancel);

        public Task<Reply<string>> url_async(string id, int expires_in = 0, CancellationToken cancel = default) => Calls.wait<Reply<string>>(backend_, done => url(id, done, expires_in), cancel);
    }

    public sealed partial class Rooms
    {
        // Waits in line for a room of a template, cancel the token to leave the line
        public Task<Reply<RoomInfo>> match_async(string template, string region = null, CancellationToken cancel = default) =>
            Calls.wait<Reply<RoomInfo>>(backend_, done => match(template, done, region), cancel);

        public Task<Reply<RoomInfo>> current_async(CancellationToken cancel = default) => Calls.wait<Reply<RoomInfo>>(backend_, done => current(done), cancel);

        public Task<Reply<RoomInfo>> create_async(string template, string region = null, JsonValue data = null, CancellationToken cancel = default) =>
            Calls.wait<Reply<RoomInfo>>(backend_, done => create(template, done, region, data), cancel);

        public Task<Reply<IReadOnlyList<RoomInfo>>> list_async(string template = null, string region = null, CancellationToken cancel = default) =>
            Calls.wait<Reply<IReadOnlyList<RoomInfo>>>(backend_, done => list(done, template, region), cancel);

        public Task<Reply<RoomRegions>> regions_async(CancellationToken cancel = default) => Calls.wait<Reply<RoomRegions>>(backend_, done => regions(done), cancel);
    }

    public sealed partial class Room
    {
        // A message the room took: the result of the answer, ok when the code of the room heard it
        public Task<AnsekaiResult> send_async(JsonValue message, CancellationToken cancel = default) => Calls.wait<AnsekaiResult>(backend_, done => send(message, done), cancel);
    }
}
