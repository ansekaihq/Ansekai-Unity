using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ansekai;
using ansekai.editor;
using Xunit;

// The file of a world the exporter of Unity writes, docs/worlds.md of Ansekai, and its upload with a deploy key
public class WorldTests
{
    // The JSON and the data of a file
    static (JsonValue json, byte[] data) read(byte[] file)
    {
        Assert.Equal("AWLD", Encoding.ASCII.GetString(file, 0, 4));
        Assert.Equal(1u, BitConverter.ToUInt32(file, 4));

        int size = (int)BitConverter.ToUInt32(file, 8);
        int start = (12 + size + 3) / 4 * 4;

        return (JsonValue.parse(Encoding.UTF8.GetString(file, 12, size)), file[start..]);
    }

    static float number(byte[] data, int offset) => BitConverter.ToSingle(data, offset);

    static JsonValue source => JsonValue.make_object().set("engine", "unity").set("version", "6000.0.32f1").set("scene", "Arena");

    [Fact]
    public void places_turn_from_the_axes_of_unity_to_those_of_the_server()
    {
        var world = new WorldFile();

        world.box("Crate", new Vec3(1, 2, 3), new Quat(0.1f, 0.2f, 0.3f, 0.927f), new Vec3(0.5f, 0.5f, 0.5f), new Surface { friction = 0.2f, restitution = 0.5f });
        world.mesh("Ramp", new Vec3(0, 0, 5), Quat.identity, new[] { new Vec3(0, 0, 0), new Vec3(1, 0, 0), new Vec3(0, 1, 1) }, new[] { 0, 1, 2 });

        var (json, data) = read(world.to_bytes(source));
        var crate = json["bodies"][0];

        Assert.Equal(2, world.bodies);
        Assert.Equal(1, world.triangles);
        Assert.Equal("unity", json["source"]["engine"].as_string());
        Assert.Equal(-3, crate["position"][2].as_number(), 5);
        Assert.Equal(-0.1, crate["rotation"][0].as_number(), 5);
        Assert.Equal(-0.2, crate["rotation"][1].as_number(), 5);
        Assert.Equal(0.3, crate["rotation"][2].as_number(), 5);
        Assert.Equal(0.2, crate["friction"].as_number(), 5);
        Assert.False(json["bodies"][1].has("friction"));

        // The z of each vertex changes its sign and the triangle is wound the other way
        var ramp = json["bodies"][1]["shape"];
        int vertices = (int)ramp["vertices"]["offset"].as_long();
        int indices = (int)ramp["indices"]["offset"].as_long();

        Assert.Equal(-1, number(data, vertices + 8 * 4));
        Assert.Equal(new uint[] { 0, 2, 1 }, new[] { BitConverter.ToUInt32(data, indices), BitConverter.ToUInt32(data, indices + 4), BitConverter.ToUInt32(data, indices + 8) });
    }

    [Fact]
    public void a_terrain_starts_at_its_far_edge_with_its_rows_turned_around()
    {
        var world = new WorldFile();
        var heights = new float[4, 4];

        heights[0, 1] = 1;  // Near the corner of Unity
        heights[3, 2] = 7;  // At its far edge

        world.heightfield("Hills", new Vec3(-10, 0, 20), 4, 2, 3, heights);

        var (json, data) = read(world.to_bytes(source));
        var hills = json["bodies"][0];
        int samples = (int)hills["shape"]["samples"]["offset"].as_long();

        // It reaches from z 20 to 29 in Unity, so from -29 to -20 here, and the first row of the server is the last one of Unity
        Assert.Equal(-29, hills["position"][2].as_number(), 5);
        Assert.Equal(7, number(data, samples + 2 * 4));
        Assert.Equal(1, number(data, samples + (3 * 4 + 1) * 4));
        Assert.Equal(3, hills["shape"]["scale"][2].as_number(), 5);
    }

    [Fact]
    public void an_object_that_moves_goes_with_its_key_apart_from_the_still_bodies()
    {
        var world = new WorldFile();

        world.box("Floor", new Vec3(0, -0.5f, 0), Quat.identity, new Vec3(10, 0.5f, 10));
        world.sphere("Ball", new Vec3(1, 2, 3), Quat.identity, 0.5f, null, new Moving { key = "ball", mass = 2 });
        world.box("Door", new Vec3(4, 1, 0), Quat.identity, new Vec3(0.25f, 1, 1), null, new Moving { key = "door", kinematic = true });

        var (json, _) = read(world.to_bytes(source));

        Assert.Equal(1, world.bodies);
        Assert.Equal(2, world.objects);
        Assert.Equal(1, json["bodies"].count);
        Assert.Equal("ball", json["objects"][0]["key"].as_string());
        Assert.Equal("dynamic", json["objects"][0]["motion"].as_string());
        Assert.Equal(2, json["objects"][0]["mass"].as_number(), 5);
        Assert.Equal(-3, json["objects"][0]["position"][2].as_number(), 5);
        Assert.Equal("kinematic", json["objects"][1]["motion"].as_string());
        Assert.Throws<ArgumentException>(() => world.sphere("Nameless", new Vec3(0, 0, 0), Quat.identity, 1, null, new Moving()));
    }

    [Fact]
    public void a_convex_has_at_most_256_points()
    {
        Assert.Throws<ArgumentException>(() => new WorldFile().convex("Rock", new Vec3(0, 0, 0), Quat.identity, new Vec3[257]));
    }

    [Theory]
    [InlineData("https://ansekai.dev", "https://n1.example.com/", "https://n1.example.com")]
    [InlineData("https://ansekai.dev", "https://n1.example.com:8443/game/?a=1", "https://n1.example.com:8443/game")]
    [InlineData("http://127.0.0.1:3000", "http://127.0.0.1:3001", "http://127.0.0.1:3001")]
    [InlineData("http://127.0.0.1:3000", "https://n1.example.com", "https://n1.example.com")]
    [InlineData("https://ansekai.dev", "http://n1.example.com", null)]
    [InlineData("https://ansekai.dev", "https://user@n1.example.com", null)]
    [InlineData("https://ansekai.dev", "ftp://n1.example.com", null)]
    [InlineData("https://ansekai.dev", "file:///tmp/world", null)]
    [InlineData("https://ansekai.dev", "n1.example.com", null)]
    public void a_world_only_goes_to_an_address_that_counts(string url, string named, string expected)
    {
        Assert.Equal(expected, WorldUpload.server_of(url, named));
    }

    [Fact]
    public async Task a_world_whose_server_names_another_kind_of_address_stays_here()
    {
        using var server = new FakeServer(path => path == "/api/worlds/ticket" ? "{\"url\":\"ftp://n1.example.com\",\"ticket\":\"t\"}" : "{\"version\":1}");
        var refused = await Assert.ThrowsAsync<WorldUploadException>(() => WorldUpload.send(server.url, "game", "key", "Arena", new byte[4]));

        Assert.Equal("invalid_url", refused.error);
        Assert.Equal(new[] { "/api/worlds/ticket" }, server.asked.ToArray());
        Assert.Equal("invalid_url", (await Assert.ThrowsAsync<WorldUploadException>(() => WorldUpload.send("ansekai.dev", "game", "key", "Arena", new byte[4]))).error);

        using var home = new FakeServer(path => path == "/api/worlds/ticket" ? "{\"url\":\"\",\"ticket\":\"t\"}" : "{\"version\":1}");

        Assert.Equal(1, (await WorldUpload.send(home.url + "/", "game", "key", "Arena", new byte[4]))["version"].as_long());
        Assert.Equal(new[] { "/api/worlds/ticket", "/api/worlds/upload" }, home.asked.ToArray());
    }

    [SkippableFact]
    public async Task a_deploy_key_that_writes_exports_a_world_and_a_new_export_is_its_next_version()
    {
        string url = Environment.GetEnvironmentVariable("ANSEKAI_URL");
        string game = Environment.GetEnvironmentVariable("ANSEKAI_GAME_ID");
        string key = Environment.GetEnvironmentVariable("ANSEKAI_DEPLOY_KEY");

        Skip.If(string.IsNullOrEmpty(url) || string.IsNullOrEmpty(game) || string.IsNullOrEmpty(key), "ANSEKAI_GAME_ID and ANSEKAI_DEPLOY_KEY name no game");

        var world = new WorldFile();

        world.box("Floor", new Vec3(0, -0.5f, 0), Quat.identity, new Vec3(30, 0.5f, 30));
        world.capsule("Pillar", new Vec3(3, 1, 3), Quat.identity, 0.5f, 1);
        world.sphere("Rock", new Vec3(-3, 0, 2), Quat.identity, 1);
        world.convex("Ramp", new Vec3(0, 0, -6), Quat.identity, new[] { new Vec3(-1, 0, 0), new Vec3(1, 0, 0), new Vec3(-1, 0, 2), new Vec3(1, 0, 2), new Vec3(-1, 1, 2), new Vec3(1, 1, 2) });
        world.heightfield("Hills", new Vec3(-20, 0, -20), 4, 2, 2, new float[4, 4]);
        world.sphere("Ball", new Vec3(0, 0.5f, 0), Quat.identity, 0.5f, null, new Moving { key = "ball" });

        var first = await WorldUpload.send(url, game, key, "Unity Arena", world.to_bytes(source));

        Assert.Equal(1, first["version"].as_long());
        Assert.Equal(5, first["world"]["bodies"].as_long());
        Assert.Equal("unity", first["world"]["engine"].as_string());
        Assert.True(first["world"]["locked"].as_bool());

        world.box("Crate", new Vec3(5, 0.5f, 5), Quat.identity, new Vec3(0.5f, 0.5f, 0.5f));

        var second = await WorldUpload.send(url, game, key, "Unity Arena", world.to_bytes(source));

        Assert.Equal(2, second["version"].as_long());
        Assert.Equal(first["world"]["id"].as_string(), second["world"]["id"].as_string());

        // A shape the server can't take is refused with its reason, nothing of it stays
        var broken = new WorldFile();

        broken.sphere("Nothing", new Vec3(0, 0, 0), Quat.identity, float.NaN);

        var refused = await Assert.ThrowsAsync<WorldUploadException>(() => WorldUpload.send(url, game, key, "Unity Arena", broken.to_bytes(source)));

        Assert.Equal("invalid_world", refused.error);
        Assert.Equal(401, (await Assert.ThrowsAsync<WorldUploadException>(() => WorldUpload.send(url, game, "ansekai_dk_wrong", "Unity Arena", world.to_bytes(source)))).status);
    }
}
