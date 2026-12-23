using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ansekai.editor
{
    // Ansekai > Export Scene: the still collision of the open scenes goes to the Worlds of the game as a locked world, a new export is its next version
    // Every enabled collider that isn't a trigger and has no Rigidbody goes in, one under AnsekaiIgnore stays out
    // An object with AnsekaiSync of the authority Server goes in as an object that moves, with its key; one of a player stays out
    sealed class SceneExport : EditorWindow
    {
        // The deploy key is a secret: it stays in the memory of the editor until it closes, never in the project nor in the preferences, which are plain text
        // on the disk. ANSEKAI_DEPLOY_KEY of the environment fills it in, the same as for the CLI
        const string kPrefix = "ansekai.export.";
        const int kMaxHeightfield = 2049;

        string url_;
        string game_id_;
        string deploy_key_;
        string name_;
        string status_ = "";
        bool sending_;

        [MenuItem("Ansekai/Export Scene...")]
        static void open()
        {
            GetWindow<SceneExport>(true, "Export to Ansekai").Show();
        }

        static string key(string name) => kPrefix + Application.dataPath.GetHashCode().ToString("x") + "." + name;

        void OnEnable()
        {
            url_ = EditorPrefs.GetString(key("url"), "");
            game_id_ = EditorPrefs.GetString(key("game"), "");

            // Earlier versions kept the deploy key in the preferences, it leaves them the first time
            string kept = EditorPrefs.GetString(key("deploy_key"), "");

            if (kept.Length > 0)
            {
                SessionState.SetString(key("deploy_key"), kept);
                EditorPrefs.DeleteKey(key("deploy_key"));
            }

            deploy_key_ = SessionState.GetString(key("deploy_key"), Environment.GetEnvironmentVariable("ANSEKAI_DEPLOY_KEY") ?? "");
            name_ = EditorPrefs.GetString(key("name." + SceneManager.GetActiveScene().name), SceneManager.GetActiveScene().name);
        }

        void OnGUI()
        {
            EditorGUILayout.HelpBox("The still colliders of the open scenes go to Worlds of the game. A world with this name gets the export as its next version, a template opens its rooms with it after its next publish.", MessageType.None);
            url_ = EditorGUILayout.TextField("Server", url_);
            game_id_ = EditorGUILayout.TextField("Game id", game_id_);
            deploy_key_ = EditorGUILayout.PasswordField(new GUIContent("Deploy key", "A deploy key of the game that writes, from Settings > Deploy keys in the panel. It is kept until the editor closes, ANSEKAI_DEPLOY_KEY of the environment fills it in"), deploy_key_);
            name_ = EditorGUILayout.TextField("World", name_);

            using (new EditorGUI.DisabledScope(sending_ || string.IsNullOrEmpty(url_) || string.IsNullOrEmpty(game_id_) || string.IsNullOrEmpty(deploy_key_) || string.IsNullOrEmpty(name_)))
            {
                if (GUILayout.Button(sending_ ? "Sending..." : "Export"))
                {
                    export();
                }
            }

            if (status_.Length > 0)
            {
                EditorGUILayout.HelpBox(status_, MessageType.Info);
            }
        }

        async void export()
        {
            EditorPrefs.SetString(key("url"), url_.Trim());
            EditorPrefs.SetString(key("game"), game_id_.Trim());
            SessionState.SetString(key("deploy_key"), deploy_key_.Trim());
            EditorPrefs.SetString(key("name." + SceneManager.GetActiveScene().name), name_.Trim());

            var skipped = new List<string>();
            var world = gather(skipped);

            if (world.bodies == 0 && world.objects == 0)
            {
                status_ = "The open scenes have no still collider.";
                return;
            }

            var source = JsonValue.make_object().set("engine", "unity").set("version", Application.unityVersion).set("scene", SceneManager.GetActiveScene().name);

            sending_ = true;
            status_ = "Sending " + world.bodies + " bodies...";
            Repaint();

            try
            {
                var answer = await WorldUpload.send(url_.Trim(), game_id_.Trim(), deploy_key_.Trim(), name_.Trim(), world.to_bytes(source));

                status_ = name_.Trim() + " v" + answer["version"].as_long() + ": " + answer["world"]["bodies"].as_long() + " bodies, " + world.objects + " that move, " +
                          answer["world"]["triangles"].as_long() + " triangles." +
                          (skipped.Count > 0 ? "\nLeft out: " + string.Join(", ", skipped) : "");
            }
            catch (WorldUploadException error)
            {
                status_ = error.status == 401 ? "The deploy key isn't one of this game that writes." : (error.status == 0 ? "It couldn't be sent: " : "The server refused it: ") + error.Message;
            }
            catch (Exception error)
            {
                status_ = "It couldn't be sent: " + error.Message;
            }
            finally
            {
                sending_ = false;
                Repaint();
            }
        }

        // Every still collider of the loaded scenes, on the axes of Unity: WorldFile turns them
        static WorldFile gather(List<string> skipped)
        {
            var world = new WorldFile();

            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                var scene = SceneManager.GetSceneAt(index);
            var keys = new HashSet<string>();

                if (!scene.isLoaded)
                {
                    continue;
                }

                foreach (var root in scene.GetRootGameObjects())
                {
                    foreach (var collider in root.GetComponentsInChildren<Collider>(false))
                    {
                        if (!collider.enabled || collider.isTrigger || collider is CharacterController || collider is WheelCollider || collider.GetComponentInParent<AnsekaiIgnore>(true) != null)
                        {
                            continue;
                        }

                        // An object that moves is its first collider, around which the server moves its body
                        var sync = collider.GetComponentInParent<AnsekaiSync>(true);

                        if (sync != null)
                        {
                            if (sync.authority == AnsekaiSync.Authority.Server && sync.gameObject == collider.gameObject && sync.GetComponent<Collider>() == collider)
                            {
                                var rigid = sync.GetComponent<Rigidbody>();
                                var moving = new Moving { key = unique_key(sync, keys), kinematic = rigid == null || rigid.isKinematic, mass = rigid != null ? rigid.mass : 1 };

                                try
                                {
                                    add(world, collider, skipped, moving);
                                }
                                catch (ArgumentException error)
                                {
                                    skipped.Add(collider.name + " (" + error.Message + ")");
                                }
                            }

                            continue;
                        }

                        if (collider.attachedRigidbody != null)
                        {
                            continue;
                        }

                        try
                        {
                            add(world, collider, skipped);
                        }
                        catch (ArgumentException error)
                        {
                            skipped.Add(collider.name + " (" + error.Message + ")");
                        }
                    }
                }
            }

            return world;
        }

        // A key of its own for each object of the server: a copy made in the editor has the key of the one it was copied from, it gets another
        static string unique_key(AnsekaiSync sync, HashSet<string> keys)
        {
            string key = sync.key;

            if (string.IsNullOrEmpty(key) || keys.Contains(key))
            {
                key = Guid.NewGuid().ToString("N").Substring(0, 12);

                var serialized = new SerializedObject(sync);

                serialized.FindProperty("key_").stringValue = key;
                serialized.ApplyModifiedProperties();
                EditorSceneManager.MarkSceneDirty(sync.gameObject.scene);
            }

            keys.Add(key);
            return key;
        }

        static void add(WorldFile world, Collider collider, List<string> skipped, Moving moving = null)
        {
            var place = collider.transform;
            Vector3 scale = place.lossyScale;
            Vector3 size = new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            Surface surface = null;
            string name = collider.name;

            if (collider.sharedMaterial != null)
            {
                surface = new Surface { friction = collider.sharedMaterial.dynamicFriction, restitution = collider.sharedMaterial.bounciness };
            }

            switch (collider)
            {
                case BoxCollider box:
                    world.box(name, place.TransformPoint(box.center).to_vec3(), place.rotation.to_quat(), (Vector3.Scale(box.size, size) / 2).to_vec3(), surface, moving);
                    break;
                case SphereCollider sphere:
                    world.sphere(name, place.TransformPoint(sphere.center).to_vec3(), place.rotation.to_quat(), sphere.radius * Mathf.Max(size.x, Mathf.Max(size.y, size.z)), surface, moving);
                    break;
                case CapsuleCollider capsule:
                {
                    // The capsule of the server stands along y, one of Unity along x or z is turned to it
                    int axis = capsule.direction;
                    float radius = capsule.radius * (axis == 0 ? Mathf.Max(size.y, size.z) : axis == 1 ? Mathf.Max(size.x, size.z) : Mathf.Max(size.x, size.y));
                    float half = Mathf.Max(capsule.height * size[axis] / 2 - radius, 0);
                    Quaternion turn = place.rotation * (axis == 0 ? Quaternion.Euler(0, 0, 90) : axis == 2 ? Quaternion.Euler(90, 0, 0) : Quaternion.identity);
                    Vector3 center = place.TransformPoint(capsule.center);

                    if (half < 0.001f)
                    {
                        world.sphere(name, center.to_vec3(), turn.to_quat(), radius, surface, moving);
                    }
                    else
                    {
                        world.capsule(name, center.to_vec3(), turn.to_quat(), radius, half, surface, moving);
                    }

                    break;
                }
                case MeshCollider mesh:
                    add_mesh(world, mesh, surface, skipped, moving);
                    break;
                case TerrainCollider terrain:
                    if (moving != null)
                    {
                        throw new ArgumentException("a terrain can't move");
                    }

                    add_terrain(world, terrain, surface);
                    break;
                default:
                    skipped.Add(name + " (" + collider.GetType().Name + ")");
                    break;
            }
        }

        // A mesh is kept from the place of its object, scaled; a convex one of up to 256 points is a hull, a bigger one goes in as its triangles
        static void add_mesh(WorldFile world, MeshCollider collider, Surface surface, List<string> skipped, Moving moving)
        {
            var mesh = collider.sharedMesh;

            if (mesh == null)
            {
                skipped.Add(collider.name + " (no mesh)");
                return;
            }

            var place = collider.transform;
            Vector3 scale = place.lossyScale;
            var vertices = new List<Vec3>();

            foreach (var vertex in mesh.vertices)
            {
                vertices.Add(Vector3.Scale(vertex, scale).to_vec3());
            }

            if (collider.convex && vertices.Count <= WorldFile.kMaxConvexPoints)
            {
                world.convex(collider.name, place.position.to_vec3(), place.rotation.to_quat(), vertices, surface, moving);
                return;
            }

            if (moving != null)
            {
                throw new ArgumentException("a mesh that moves must be convex, of " + WorldFile.kMaxConvexPoints + " points at most");
            }

            var indices = new List<int>(mesh.triangles);

            // A mirror in the scale turns the winding around, once more turns it back
            if (scale.x * scale.y * scale.z < 0)
            {
                for (int index = 0; index < indices.Count; index += 3)
                {
                    (indices[index + 1], indices[index + 2]) = (indices[index + 2], indices[index + 1]);
                }
            }

            world.mesh(collider.name, place.position.to_vec3(), place.rotation.to_quat(), vertices, indices, surface);
        }

        // A terrain of Unity is never turned nor scaled, its heights are 0 to 1 of its height; one finer than the server takes is halved until it fits
        static void add_terrain(WorldFile world, TerrainCollider collider, Surface surface)
        {
            var data = collider.terrainData;

            if (data == null)
            {
                return;
            }

            int size = data.heightmapResolution;
            float[,] heights = data.GetHeights(0, 0, size, size);
            int every = 1;

            while ((size - 1) / every + 1 > kMaxHeightfield)
            {
                every *= 2;
            }

            int kept = (size - 1) / every + 1;
            var samples = new float[kept, kept];

            for (int row = 0; row < kept; row++)
            {
                for (int column = 0; column < kept; column++)
                {
                    samples[row, column] = heights[row * every, column * every] * data.size.y;
                }
            }

            world.heightfield(collider.name, collider.transform.position.to_vec3(), kept, data.size.x / (kept - 1), data.size.z / (kept - 1), samples, surface);
        }
    }
}
