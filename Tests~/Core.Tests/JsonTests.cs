using System;
using ansekai;
using Xunit;

public class JsonTests
{
    [Fact]
    public void reads_every_kind_of_value()
    {
        var json = JsonValue.parse("{\"a\":1,\"b\":-2.5,\"c\":\"text\",\"d\":true,\"e\":null,\"f\":[1,2,3],\"g\":{\"h\":false},\"i\":1e3}");

        Assert.Equal(1, json["a"].as_long());
        Assert.Equal(-2.5, json["b"].as_number());
        Assert.Equal("text", json["c"].as_string());
        Assert.True(json["d"].as_bool());
        Assert.True(json["e"].is_null);
        Assert.Equal(3, json["f"].count);
        Assert.Equal(2, json["f"][1].as_long());
        Assert.False(json["g"]["h"].as_bool(true));
        Assert.Equal(1000, json["i"].as_number());
    }

    [Fact]
    public void a_missing_path_is_null_and_never_throws()
    {
        var json = JsonValue.parse("{\"a\":{\"b\":1}}");

        Assert.True(json["x"]["y"][3].is_null);
        Assert.Equal("none", json["a"]["b"].as_string("none"));
        Assert.False(json.has("x"));
        Assert.True(json.has("a"));
    }

    [Fact]
    public void reads_escapes_and_unicode()
    {
        var json = JsonValue.parse("\"line\\nbreak \\\"quoted\\\" \\\\ \\u00e7\\u011f \\ud83d\\ude00 \\/\"");

        Assert.Equal("line\nbreak \"quoted\" \\ çğ \U0001F600 /", json.as_string());
    }

    [Fact]
    public void writes_what_it_reads()
    {
        const string text = "{\"a\":[1,2.5,\"x\\ny\",true,null],\"b\":{\"c\":\"\\\"\"}}";

        Assert.Equal(text, JsonValue.parse(text).to_json());
    }

    [Fact]
    public void escapes_what_a_game_puts_in_a_call()
    {
        var parameters = JsonValue.make_object().set("email", "a\"b@example.com").set("password", "p\\w\u0001").set("level", 3).set("on", true);

        Assert.Equal("{\"email\":\"a\\\"b@example.com\",\"password\":\"p\\\\w\\u0001\",\"level\":3,\"on\":true}", parameters.to_json());
        Assert.Equal("a\"b@example.com", JsonValue.parse(parameters.to_json())["email"].as_string());
    }

    [Fact]
    public void a_field_set_twice_is_replaced()
    {
        Assert.Equal("{\"a\":2}", JsonValue.make_object().set("a", 1).set("a", 2).to_json());
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("{\"a\":}")]
    [InlineData("{\"a\" 1}")]
    [InlineData("[1,2")]
    [InlineData("\"open")]
    [InlineData("tru")]
    [InlineData("1 2")]
    [InlineData("\"\\x\"")]
    [InlineData("\"\\u12\"")]
    public void refuses_text_that_isnt_json(string text)
    {
        Assert.Throws<FormatException>(() => JsonValue.parse(text));
        Assert.Null(JsonValue.try_parse(text));
    }

    // Reading takes a call for every level, text that nests without an end must not run out of stack: that can't be caught
    [Fact]
    public void refuses_text_that_nests_too_deep()
    {
        string lists(int levels) => new string('[', levels) + new string(']', levels);
        string objects(int levels) => string.Concat(System.Linq.Enumerable.Repeat("{\"a\":", levels)) + "1" + new string('}', levels);

        Assert.NotNull(JsonValue.try_parse(lists(260)));
        Assert.NotNull(JsonValue.try_parse(objects(260)));
        Assert.Null(JsonValue.try_parse(lists(1000)));
        Assert.Null(JsonValue.try_parse(objects(1000)));
        Assert.Null(JsonValue.try_parse(new string('[', 2000000)));

        // Many next to each other are no depth
        Assert.Equal(1000, JsonValue.parse("[" + string.Join(",", System.Linq.Enumerable.Repeat("[1]", 1000)) + "]").count);
    }

    [Fact]
    public void a_number_json_has_no_text_for_is_written_as_null()
    {
        Assert.Equal("[null,null,1.5]", JsonValue.make_array().add(JsonValue.of(double.NaN)).add(JsonValue.of(double.PositiveInfinity)).add(JsonValue.of(1.5)).to_json());
    }

    [Fact]
    public void wrong_kinds_give_the_fallback()
    {
        var json = JsonValue.parse("{\"a\":\"x\"}");

        Assert.Equal(7, json["a"].as_long(7));
        Assert.Null(json["a"]["b"].as_string());
        Assert.Throws<InvalidOperationException>(() => JsonValue.of(1).set("a", 1));
    }

    [Fact]
    public void reads_the_player_of_an_answer()
    {
        var guest = Player.from_json(JsonValue.parse("{\"id\":\"p1\",\"email\":null,\"guest\":true}"));
        var account = Player.from_json(JsonValue.parse("{\"id\":\"p2\",\"email\":\"a@example.com\",\"guest\":false}"));

        Assert.True(guest.is_guest);
        Assert.Equal("p1", guest.id);
        Assert.False(account.is_guest);
        Assert.Equal("a@example.com", account.email);
        Assert.Null(Player.from_json(JsonValue.parse("null")));
        Assert.Null(Player.from_json(JsonValue.parse("{}")));
    }
}
