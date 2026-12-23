using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ansekai
{
    public enum JsonKind
    {
        Null,
        Bool,
        Number,
        String,
        Array,
        Object
    }

    // A JSON value of an answer or of the parameters of a call, small on purpose: the package needs no other package for it
    public sealed class JsonValue
    {
        public static readonly JsonValue kNull = new JsonValue(JsonKind.Null);

        readonly string text_;
        readonly double number_;
        readonly bool flag_;
        readonly List<JsonValue> items_;
        readonly List<KeyValuePair<string, JsonValue>> fields_;

        JsonValue(JsonKind kind)
        {
            this.kind = kind;
        }

        JsonValue(string text) : this(JsonKind.String)
        {
            text_ = text;
        }

        JsonValue(double number) : this(JsonKind.Number)
        {
            number_ = number;
        }

        JsonValue(bool flag) : this(JsonKind.Bool)
        {
            flag_ = flag;
        }

        JsonValue(List<JsonValue> items) : this(JsonKind.Array)
        {
            items_ = items;
        }

        JsonValue(List<KeyValuePair<string, JsonValue>> fields) : this(JsonKind.Object)
        {
            fields_ = fields;
        }

        public JsonKind kind { get; }

        public bool is_null => kind == JsonKind.Null;

        public static JsonValue of(string text) => text == null ? kNull : new JsonValue(text);

        public static JsonValue of(double number) => new JsonValue(number);

        public static JsonValue of(bool flag) => new JsonValue(flag);

        // A vector as the server reads it: {"$v": [x, y, z]}
        public static JsonValue of(Vec3 vector) => make_object().set("$v", make_array().add(of(vector.x)).add(of(vector.y)).add(of(vector.z)));

        public static JsonValue make_array() => new JsonValue(new List<JsonValue>());

        public static JsonValue make_object() => new JsonValue(new List<KeyValuePair<string, JsonValue>>());

        // Add a field to an object, an old one of that name is replaced, it returns the object so a call can be chained
        public JsonValue set(string key, JsonValue value)
        {
            if (kind != JsonKind.Object)
            {
                throw new InvalidOperationException("only an object has fields");
            }

            int index = fields_.FindIndex(field => field.Key == key);
            var entry = new KeyValuePair<string, JsonValue>(key, value ?? kNull);

            if (index >= 0)
            {
                fields_[index] = entry;
            }
            else
            {
                fields_.Add(entry);
            }

            return this;
        }

        // A null text leaves the field out, for the options of a call that were not given; set(key, JsonValue.kNull) writes a null
        public JsonValue set(string key, string text) => text == null ? this : set(key, of(text));

        public JsonValue set(string key, double number) => set(key, of(number));

        public JsonValue set(string key, bool flag) => set(key, of(flag));

        public JsonValue add(JsonValue value)
        {
            if (kind != JsonKind.Array)
            {
                throw new InvalidOperationException("only an array has items");
            }

            items_.Add(value ?? kNull);

            return this;
        }

        // The field of an object, null JSON when there is none, so a path of fields never throws
        public JsonValue get(string key)
        {
            if (kind == JsonKind.Object)
            {
                foreach (var field in fields_)
                {
                    if (field.Key == key)
                    {
                        return field.Value;
                    }
                }
            }

            return kNull;
        }

        public JsonValue get(int index) => kind == JsonKind.Array && index >= 0 && index < items_.Count ? items_[index] : kNull;

        public JsonValue this[string key] => get(key);

        public JsonValue this[int index] => get(index);

        public bool has(string key) => kind == JsonKind.Object && fields_.Exists(field => field.Key == key);

        public int count => kind == JsonKind.Array ? items_.Count : kind == JsonKind.Object ? fields_.Count : 0;

        public IEnumerable<string> keys()
        {
            if (kind == JsonKind.Object)
            {
                foreach (var field in fields_)
                {
                    yield return field.Key;
                }
            }
        }

        public IEnumerable<JsonValue> items()
        {
            if (kind == JsonKind.Array)
            {
                foreach (var item in items_)
                {
                    yield return item;
                }
            }
        }

        // A value of another kind gives the fallback, not an exception
        public string as_string(string fallback = null) => kind == JsonKind.String ? text_ : fallback;

        public double as_number(double fallback = 0) => kind == JsonKind.Number ? number_ : fallback;

        public long as_long(long fallback = 0) => kind == JsonKind.Number ? (long)number_ : fallback;

        public bool as_bool(bool fallback = false) => kind == JsonKind.Bool ? flag_ : fallback;

        // The vector in this value, in the form {"$v": [x, y, z]} or {"x", "y", "z"} as a message of a room brings it, false when it holds none
        public bool try_vec3(out Vec3 vector)
        {
            vector = default;

            if (kind != JsonKind.Object)
            {
                return false;
            }

            var list = get("$v");

            if (list.kind == JsonKind.Array && list.count == 3)
            {
                vector = new Vec3((float)list[0].as_number(), (float)list[1].as_number(), (float)list[2].as_number());

                return true;
            }

            if (get("x").kind == JsonKind.Number && get("y").kind == JsonKind.Number && get("z").kind == JsonKind.Number)
            {
                vector = new Vec3((float)get("x").as_number(), (float)get("y").as_number(), (float)get("z").as_number());

                return true;
            }

            return false;
        }

        public static JsonValue parse(string json)
        {
            if (json == null)
            {
                throw new ArgumentNullException(nameof(json));
            }

            var reader = new Reader(json);
            JsonValue value = reader.read_value();

            reader.skip_space();

            if (!reader.at_end)
            {
                throw reader.fail("text after the value");
            }

            return value;
        }

        // Null instead of an exception for text that isn't JSON
        public static JsonValue try_parse(string json)
        {
            try
            {
                return json == null ? null : parse(json);
            }
            catch (FormatException)
            {
                return null;
            }
        }

        public string to_json()
        {
            var builder = new StringBuilder();

            write(builder);

            return builder.ToString();
        }

        public override string ToString() => to_json();

        void write(StringBuilder builder)
        {
            switch (kind)
            {
                case JsonKind.Null:
                    builder.Append("null");
                    break;
                case JsonKind.Bool:
                    builder.Append(flag_ ? "true" : "false");
                    break;
                case JsonKind.Number:
                    // JSON has no text for what is no number, a browser writes null too
                    if (double.IsNaN(number_) || double.IsInfinity(number_))
                    {
                        builder.Append("null");
                        break;
                    }

                    builder.Append(number_ == Math.Floor(number_) && Math.Abs(number_) < 1e15 ? ((long)number_).ToString(CultureInfo.InvariantCulture)
                                                                                                 : number_.ToString("R", CultureInfo.InvariantCulture));
                    break;
                case JsonKind.String:
                    write_text(builder, text_);
                    break;
                case JsonKind.Array:
                    builder.Append('[');

                    for (int index = 0; index < items_.Count; index++)
                    {
                        if (index > 0)
                        {
                            builder.Append(',');
                        }

                        items_[index].write(builder);
                    }

                    builder.Append(']');
                    break;
                case JsonKind.Object:
                    builder.Append('{');

                    for (int index = 0; index < fields_.Count; index++)
                    {
                        if (index > 0)
                        {
                            builder.Append(',');
                        }

                        write_text(builder, fields_[index].Key);
                        builder.Append(':');
                        fields_[index].Value.write(builder);
                    }

                    builder.Append('}');
                    break;
            }
        }

        static void write_text(StringBuilder builder, string text)
        {
            builder.Append('"');

            foreach (char letter in text)
            {
                switch (letter)
                {
                    case '"': builder.Append("\\\""); break;
                    case '\\': builder.Append("\\\\"); break;
                    case '\n': builder.Append("\\n"); break;
                    case '\r': builder.Append("\\r"); break;
                    case '\t': builder.Append("\\t"); break;
                    default:
                        if (letter < 0x20)
                        {
                            builder.Append("\\u").Append(((int)letter).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            builder.Append(letter);
                        }

                        break;
                }
            }

            builder.Append('"');
        }

        sealed class Reader
        {
            const int kMaxDepth = 300; // The server reads 256 levels at most, its answers put a few around them; reading takes a call for each

            readonly string text_;
            int at_;
            int depth_;

            public Reader(string text)
            {
                text_ = text;
            }

            public bool at_end => at_ >= text_.Length;

            public FormatException fail(string why) => new FormatException("bad JSON at " + at_ + ": " + why);

            public void skip_space()
            {
                while (at_ < text_.Length && (text_[at_] == ' ' || text_[at_] == '\n' || text_[at_] == '\r' || text_[at_] == '\t'))
                {
                    at_++;
                }
            }

            public JsonValue read_value()
            {
                skip_space();

                if (at_end)
                {
                    throw fail("nothing to read");
                }

                switch (text_[at_])
                {
                    case '{': return nested(read_object);
                    case '[': return nested(read_array);
                    case '"': return new JsonValue(read_text());
                    case 't': expect("true"); return new JsonValue(true);
                    case 'f': expect("false"); return new JsonValue(false);
                    case 'n': expect("null"); return kNull;
                    default: return read_number();
                }
            }

            JsonValue nested(Func<JsonValue> read)
            {
                if (++depth_ > kMaxDepth)
                {
                    throw fail("it nests too deep");
                }

                JsonValue value = read();

                depth_--;

                return value;
            }

            void expect(string word)
            {
                if (string.CompareOrdinal(text_, at_, word, 0, word.Length) != 0)
                {
                    throw fail("expected " + word);
                }

                at_ += word.Length;
            }

            JsonValue read_object()
            {
                var fields = new List<KeyValuePair<string, JsonValue>>();

                at_++;
                skip_space();

                if (at_ < text_.Length && text_[at_] == '}')
                {
                    at_++;
                    return new JsonValue(fields);
                }

                while (true)
                {
                    skip_space();

                    if (at_end || text_[at_] != '"')
                    {
                        throw fail("a field name is expected");
                    }

                    string key = read_text();

                    skip_space();

                    if (at_end || text_[at_++] != ':')
                    {
                        throw fail("a colon is expected");
                    }

                    fields.Add(new KeyValuePair<string, JsonValue>(key, read_value()));
                    skip_space();

                    if (at_end)
                    {
                        throw fail("the object isn't closed");
                    }

                    char next = text_[at_++];

                    if (next == '}')
                    {
                        return new JsonValue(fields);
                    }

                    if (next != ',')
                    {
                        throw fail("a comma or a closing brace is expected");
                    }
                }
            }

            JsonValue read_array()
            {
                var items = new List<JsonValue>();

                at_++;
                skip_space();

                if (at_ < text_.Length && text_[at_] == ']')
                {
                    at_++;
                    return new JsonValue(items);
                }

                while (true)
                {
                    items.Add(read_value());
                    skip_space();

                    if (at_end)
                    {
                        throw fail("the array isn't closed");
                    }

                    char next = text_[at_++];

                    if (next == ']')
                    {
                        return new JsonValue(items);
                    }

                    if (next != ',')
                    {
                        throw fail("a comma or a closing bracket is expected");
                    }
                }
            }

            string read_text()
            {
                var builder = new StringBuilder();

                at_++;

                while (true)
                {
                    if (at_end)
                    {
                        throw fail("the text isn't closed");
                    }

                    char letter = text_[at_++];

                    if (letter == '"')
                    {
                        return builder.ToString();
                    }

                    if (letter != '\\')
                    {
                        builder.Append(letter);
                        continue;
                    }

                    if (at_end)
                    {
                        throw fail("a backslash ends the text");
                    }

                    char escaped = text_[at_++];

                    switch (escaped)
                    {
                        case '"': builder.Append('"'); break;
                        case '\\': builder.Append('\\'); break;
                        case '/': builder.Append('/'); break;
                        case 'b': builder.Append('\b'); break;
                        case 'f': builder.Append('\f'); break;
                        case 'n': builder.Append('\n'); break;
                        case 'r': builder.Append('\r'); break;
                        case 't': builder.Append('\t'); break;
                        case 'u':
                            if (at_ + 4 > text_.Length || !int.TryParse(text_.Substring(at_, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code))
                            {
                                throw fail("a \\u needs four hex digits");
                            }

                            builder.Append((char)code);
                            at_ += 4;
                            break;
                        default:
                            throw fail("unknown escape");
                    }
                }
            }

            JsonValue read_number()
            {
                int start = at_;

                while (at_ < text_.Length && "+-0123456789.eE".IndexOf(text_[at_]) >= 0)
                {
                    at_++;
                }

                if (at_ == start || !double.TryParse(text_.Substring(start, at_ - start), NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
                {
                    throw fail("a value is expected");
                }

                return new JsonValue(number);
            }
        }
    }
}
