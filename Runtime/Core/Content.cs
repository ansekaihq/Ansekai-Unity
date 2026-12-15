using System;
using System.Collections.Generic;
using System.Text;

namespace ansekai
{
    // Texts in many languages and remote config that the panel publishes, a game loads them at start
    // The device keeps the last version: a start with nothing new is one small request, a start offline gets the kept one
    public sealed partial class Content
    {
        readonly IBackend backend_;
        JsonValue texts_ = JsonValue.make_object();
        JsonValue config_ = JsonValue.make_object();

        internal Content(IBackend backend)
        {
            backend_ = backend;
        }

        // The language the texts are in, empty before the first load
        public string language { get; private set; } = "";

        // The live version that was loaded, 0 before the first load
        public long version { get; private set; }

        // Get the texts and config in a language like "tr" or "pt-BR", null is the default one of the game
        // The value is false with no_content while the game published nothing, it then shows its own texts
        public ulong load(string language, Action<Reply<bool>> done)
        {
            if (done == null)
            {
                throw new ArgumentNullException(nameof(done));
            }

            return backend_.content(language ?? "", answer =>
            {
                var json = answer.ok ? JsonValue.try_parse(answer.body) : null;

                if (json != null && json.kind == JsonKind.Object)
                {
                    keep(json);
                }
                else if (answer.error == ErrorCodes.kNoContent)
                {
                    keep(JsonValue.make_object());
                }

                done(new Reply<bool>(answer, json != null && json.kind == JsonKind.Object));
            });
        }

        // A text by its key, {name} in it takes the value of name in parameters
        // A key the version doesn't have gives the fallback, or the key itself so it shows on screen
        public string text(string key, IDictionary<string, object> parameters = null, string fallback = null)
        {
            string text = texts_[key].as_string(fallback ?? key);

            if (parameters == null || parameters.Count == 0 || text.IndexOf('{') < 0)
            {
                return text;
            }

            var built = new StringBuilder(text);

            foreach (var pair in parameters)
            {
                built.Replace("{" + pair.Key + "}", Convert.ToString(pair.Value, System.Globalization.CultureInfo.InvariantCulture));
            }

            return built.ToString();
        }

        // Does the version have this text
        public bool has(string key) => texts_.has(key);

        // Values of remote config, the fallback when one is missing or of another type
        public bool get_bool(string key, bool fallback = false) => config_[key].as_bool(fallback);

        public long get_long(string key, long fallback = 0) => config_[key].kind == JsonKind.Number ? config_[key].as_long() : fallback;

        public int get_int(string key, int fallback = 0) => config_[key].kind == JsonKind.Number ? (int)config_[key].as_long() : fallback;

        public double get_double(string key, double fallback = 0) => config_[key].as_number(fallback);

        public float get_float(string key, float fallback = 0) => (float)config_[key].as_number(fallback);

        public string get_string(string key, string fallback = null) => config_[key].as_string(fallback);

        // A value of the type json as it is, the JSON null when it is missing
        public JsonValue get_json(string key) => config_[key];

        void keep(JsonValue json)
        {
            texts_ = json["texts"].kind == JsonKind.Object ? json["texts"] : JsonValue.make_object();
            config_ = json["config"].kind == JsonKind.Object ? json["config"] : JsonValue.make_object();
            language = json["language"].as_string("");
            version = json["version"].as_long();
        }
    }
}
