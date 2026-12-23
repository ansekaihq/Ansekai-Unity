using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ansekai.editor
{
    // A world the server refused, error is its reason like invalid_world or too_many_worlds
    public sealed class WorldUploadException : Exception
    {
        public readonly int status;
        public readonly string error;

        public WorldUploadException(int status, string error, string message) : base(error + (string.IsNullOrEmpty(message) ? "" : ": " + message))
        {
            this.status = status;
            this.error = error;
        }
    }

    // Sends the file of a world like an exporter of Ansekai: a ticket from the main with a deploy key that writes, then the file to the home of the game
    // A world with that name gets the file as its next version, a new locked world is made when there is none
    public static class WorldUpload
    {
        static readonly HttpClient http_ = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };

        // The answer of the server: {"version", "world": {"id", "name", "bodies", "triangles", "size", ...}}
        public static async Task<JsonValue> send(string url, string game_id, string deploy_key, string name, byte[] file, CancellationToken cancel = default)
        {
            url = url.TrimEnd('/');

            if (server_of(url, url) == null)
            {
                throw new WorldUploadException(0, "invalid_url", "the address of the server starts with https:// or http://");
            }

            var asking = new HttpRequestMessage(HttpMethod.Post, url + "/api/worlds/ticket")
            {
                Content = new StringContent(JsonValue.make_object().set("gameId", game_id).to_json(), Encoding.UTF8, "application/json"),
            };

            asking.Headers.Authorization = new AuthenticationHeaderValue("Bearer", deploy_key);

            var ticket = await answer(asking, cancel);
            string named = ticket["url"].as_string("");
            string home = named.Length > 0 ? server_of(url, named) : url;

            if (home == null)
            {
                throw new WorldUploadException(0, "invalid_url", "the server named an address the world isn't sent to: " + named);
            }

            var sending = new HttpRequestMessage(HttpMethod.Post, home + "/api/worlds/upload?name=" + Uri.EscapeDataString(name) + "&engine=unity")
            {
                Content = new ByteArrayContent(file),
            };

            sending.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            sending.Headers.Add("X-Ansekai-Ticket", ticket["ticket"].as_string(""));

            return await answer(sending, cancel);
        }

        // An address the server names, null for one that doesn't count: only http and https without a user in it, and a world that goes to an https address
        // never leaves over plain http
        internal static string server_of(string url, string named)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var given) || !Uri.TryCreate(named, UriKind.Absolute, out var address))
            {
                return null;
            }

            bool secure = address.Scheme == Uri.UriSchemeHttps;

            if (address.UserInfo.Length > 0 || (!secure && (address.Scheme != Uri.UriSchemeHttp || given.Scheme == Uri.UriSchemeHttps)))
            {
                return null;
            }

            return address.GetLeftPart(UriPartial.Path).TrimEnd('/');
        }

        static async Task<JsonValue> answer(HttpRequestMessage request, CancellationToken cancel)
        {
            using (request)
            using (var response = await http_.SendAsync(request, cancel))
            {
                string text = await response.Content.ReadAsStringAsync();
                var json = JsonValue.try_parse(text) ?? JsonValue.make_object();

                if (!response.IsSuccessStatusCode)
                {
                    throw new WorldUploadException((int)response.StatusCode, json["error"].as_string("http_" + (int)response.StatusCode), json["message"].as_string());
                }

                return json;
            }
        }
    }
}
