using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ansekai.editor
{
    // How a still body feels to what touches it, the server takes 0.6 and 0 without one
    public sealed class Surface
    {
        public float friction = 0.6f;
        public float restitution;
    }

    // An object of the world that moves: the server moves it with physics, or the code of the room moves it like a door or a lift
    public sealed class Moving
    {
        public string key;      // The id its editor gave it, a client finds its object by it
        public bool kinematic;  // Only the code moves it
        public float mass = 1;
    }

    // The file of a world, docs/worlds.md of Ansekai: "AWLD", the format, the size of the JSON, the JSON, zeros up to 4 bytes, then the data
    // Every place comes on the axes of Unity and goes in on those of the server: z changes its sign, so do x and y of a rotation, and a triangle is wound the other way
    // It has no reference to Unity, so it is tested outside the editor
    public sealed class WorldFile
    {
        public const int kMaxConvexPoints = 256;

        readonly JsonValue bodies_ = JsonValue.make_array();
        readonly JsonValue objects_ = JsonValue.make_array();
        readonly MemoryStream data_ = new MemoryStream();
        readonly BinaryWriter writer_;

        public WorldFile()
        {
            writer_ = new BinaryWriter(data_); // Always little endian
        }

        public int bodies { get; private set; }

        public long triangles { get; private set; }

        public int objects { get; private set; }

        // With moving, the body is an object of the world that moves instead of a still one
        public void box(string name, Vec3 position, Quat rotation, Vec3 half_extents, Surface surface = null, Moving moving = null)
        {
            add(name, position, rotation, surface, JsonValue.make_object().set("type", "box").set("halfExtents", numbers(half_extents.x, half_extents.y, half_extents.z)), moving);
        }

        public void sphere(string name, Vec3 position, Quat rotation, float radius, Surface surface = null, Moving moving = null)
        {
            add(name, position, rotation, surface, JsonValue.make_object().set("type", "sphere").set("radius", radius), moving);
        }

        // Along y, half_height is half of its straight part
        public void capsule(string name, Vec3 position, Quat rotation, float radius, float half_height, Surface surface = null, Moving moving = null)
        {
            add(name, position, rotation, surface, JsonValue.make_object().set("type", "capsule").set("radius", radius).set("halfHeight", half_height), moving);
        }

        // The hull of the points, from the place of the body and scaled already
        public void convex(string name, Vec3 position, Quat rotation, IReadOnlyList<Vec3> points, Surface surface = null, Moving moving = null)
        {
            if (points.Count > kMaxConvexPoints)
            {
                throw new ArgumentException("a convex has at most " + kMaxConvexPoints + " points");
            }

            add(name, position, rotation, surface, JsonValue.make_object().set("type", "convex").set("points", vectors(points)), moving);
        }

        // Triangles of the vertices, three indices each, from the place of the body and scaled already
        public void mesh(string name, Vec3 position, Quat rotation, IReadOnlyList<Vec3> vertices, IReadOnlyList<int> indices, Surface surface = null)
        {
            if (indices.Count % 3 != 0)
            {
                throw new ArgumentException("three indices make a triangle");
            }

            var shape = JsonValue.make_object().set("type", "mesh").set("vertices", vectors(vertices));
            var part = JsonValue.make_object().set("offset", (double)data_.Length).set("count", (double)indices.Count);

            for (int index = 0; index < indices.Count; index += 3)
            {
                if (indices[index] < 0 || indices[index + 1] < 0 || indices[index + 2] < 0)
                {
                    throw new ArgumentException("an index below 0");
                }

                // A mirror turns the winding around, the second and the third change places
                writer_.Write((uint)indices[index]);
                writer_.Write((uint)indices[index + 2]);
                writer_.Write((uint)indices[index + 1]);
            }

            triangles += indices.Count / 3;
            add(name, position, rotation, surface, shape.set("indices", part));
        }

        // A terrain of Unity: corner is where it starts, its rows go along +z and a row has a height for each x, heights are meters from the corner
        // step is the distance between two samples in x and in z. Its rows are turned around, the server goes along its own +z from the other end
        public void heightfield(string name, Vec3 corner, int size, float step_x, float step_z, float[,] heights, Surface surface = null)
        {
            if (heights.GetLength(0) != size || heights.GetLength(1) != size)
            {
                throw new ArgumentException("size x size heights");
            }

            var part = JsonValue.make_object().set("offset", (double)data_.Length).set("count", (double)size * size);

            for (int row = size - 1; row >= 0; row--)
            {
                for (int column = 0; column < size; column++)
                {
                    writer_.Write(heights[row, column]);
                }
            }

            // Its far edge on the axes of Unity is its corner on those of the server, given before the turn that add makes
            var far = new Vec3(corner.x, corner.y, corner.z + (size - 1) * step_z);

            add(name, far, Quat.identity, surface,
                JsonValue.make_object().set("type", "heightfield").set("size", size).set("scale", numbers(step_x, 1, step_z)).set("samples", part));
        }

        // The whole file, source says where it came from: {"engine", "version", "scene"}
        public byte[] to_bytes(JsonValue source)
        {
            var document = JsonValue.make_object().set("bodies", bodies_).set("source", source);

            if (objects > 0)
            {
                document.set("objects", objects_);
            }

            byte[] text = Encoding.UTF8.GetBytes(document.to_json());
            var file = new MemoryStream();
            var writer = new BinaryWriter(file);

            writer.Write(Encoding.ASCII.GetBytes("AWLD"));
            writer.Write(1u);
            writer.Write((uint)text.Length);
            writer.Write(text);

            while (file.Length % 4 != 0)
            {
                writer.Write((byte)0);
            }

            writer.Write(data_.ToArray());

            return file.ToArray();
        }

        void add(string name, Vec3 position, Quat rotation, Surface surface, JsonValue shape, Moving moving = null)
        {
            var body = JsonValue.make_object()
                .set("name", name ?? "")
                .set("position", numbers(position.x, position.y, -position.z))
                .set("rotation", numbers(-rotation.x, -rotation.y, rotation.z, rotation.w))
                .set("shape", shape);

            if (surface != null)
            {
                body.set("friction", surface.friction).set("restitution", surface.restitution);
            }

            if (moving != null)
            {
                if (string.IsNullOrEmpty(moving.key))
                {
                    throw new ArgumentException("an object that moves needs its key");
                }

                objects_.add(body.set("key", moving.key).set("motion", moving.kinematic ? "kinematic" : "dynamic").set("mass", moving.mass));
                objects++;
                return;
            }

            bodies_.add(body);
            bodies++;
        }

        JsonValue vectors(IReadOnlyList<Vec3> points)
        {
            var part = JsonValue.make_object().set("offset", (double)data_.Length).set("count", (double)points.Count);

            foreach (var point in points)
            {
                writer_.Write(point.x);
                writer_.Write(point.y);
                writer_.Write(-point.z);
            }

            return part;
        }

        static JsonValue numbers(params float[] values)
        {
            var array = JsonValue.make_array();

            foreach (float value in values)
            {
                array.add(JsonValue.of(value));
            }

            return array;
        }
    }
}
