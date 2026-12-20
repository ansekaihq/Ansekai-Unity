using System;
using UnityEngine;

namespace ansekai
{
    // Put it on an object this player makes while the game runs, like its character or a thrown crate, and it is the same object in every client of the room:
    // no code. Once the client of AnsekaiBehaviour joined a room it tells the room about the object and sends where it is every frame, the other clients
    // make the prefab of the same name and move it smoothly. In a room whose template has a world the server checks every move against it: a way through
    // a wall, a place inside one, too much speed or a jump is taken back and the object is put where the server last accepted it
    // The shape the server checks with comes from a CharacterController, a CapsuleCollider, a SphereCollider or a BoxCollider of the object
    [DisallowMultipleComponent]
    public sealed class AnsekaiSync : MonoBehaviour
    {
        [Tooltip("What other clients make for it, a prefab in Synced Prefabs of AnsekaiBehaviour or in a Resources folder. Empty is the name of this object")]
        [SerializeField] string prefab_ = "";

        [Tooltip("Meters a second it may go at most, 0 checks no speed")]
        [SerializeField] float max_speed_;

        [Tooltip("Stairs as high as this are no wall")]
        [SerializeField] float step_ = 0.3f;

        [Tooltip("Touching a wall this close is no hit")]
        [SerializeField] float skin_ = 0.08f;

        [Tooltip("Seconds behind the room the copies of others are drawn, more is smoother on a bad network")]
        [SerializeField] float delay_ = 0.1f;

        [Tooltip("Turned off on the copies other players see, like the script that reads the keys, a camera or an audio listener")]
        [SerializeField] Behaviour[] only_mine_ = new Behaviour[0];

        SyncRoom room_;
        uint object_;
        bool copy_;
        bool spawning_;
        float retry_at_;
        Vector3 last_position_;

        // The number the room gave the object, 0 before it did
        public uint sync_object => object_;

        // True on the client that moves it, false on a copy of another player
        public bool is_mine => !copy_;

        // The id of the player that moves a copy, null on its own client
        public string owner { get; private set; }

        // JSON up to 1 KB the copies get, like a name or a color: set it before the object reaches the room, a copy has what its owner set
        public JsonValue data { get; set; }

        // The room took a move back and put the object where it says, after the object was moved there
        public event Action<AnsekaiSync> on_corrected;

        void LateUpdate()
        {
            if (copy_)
            {
                draw();
                return;
            }

            var current = SyncRoom.current;

            // The room ended or this player went to another one, the object goes there anew
            if (room_ != null && room_ != current)
            {
                room_ended();
            }

            if (current == null)
            {
                return;
            }

            if (object_ == 0)
            {
                if (!spawning_ && Time.unscaledTime >= retry_at_)
                {
                    spawn(current);
                }

                return;
            }

            // After everything moved this frame, even when it stands still: a correction lost on the way comes again only while moves come
            Vector3 position = transform.position;
            Vector3 velocity = Time.deltaTime > 0 ? (position - last_position_) / Time.deltaTime : Vector3.zero;

            room_.room.sync_move(object_, position.to_server_axes(), transform.rotation.to_server_axes(), velocity.to_server_axes());
            last_position_ = position;
        }

        void spawn(SyncRoom room)
        {
            spawning_ = true;
            room.room.sync_spawn(options(), reply =>
            {
                spawning_ = false;

                // Gone while the room answered: the object goes away from the room too
                if (this == null || room.room.ended)
                {
                    if (reply.ok && !room.room.ended)
                    {
                        room.room.sync_despawn(reply.value);
                    }

                    return;
                }

                if (!reply.ok)
                {
                    Debug.LogWarning("Ansekai: " + name + " couldn't be synced: " + reply.error + (reply.error == "sync_needs_binary" ? ", join the room with binary on" : ""));
                    retry_at_ = Time.unscaledTime + 5;
                    return;
                }

                room_ = room;
                object_ = reply.value;
                last_position_ = transform.position;
                room.add(object_, this);
            });
        }

        // What the room checks: the shape of its collider, scaled, its center from the place of the object as it is now
        SyncOptions options()
        {
            Vector3 scale = transform.lossyScale;
            float width = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
            float tall = Mathf.Abs(scale.y);
            Vector3 center = Vector3.zero;
            var made = new SyncOptions
            {
                prefab = string.IsNullOrEmpty(prefab_) ? name.Replace("(Clone)", "").Trim() : prefab_,
                data = data,
                max_speed = max_speed_,
                step = step_,
                skin = skin_,
                position = transform.position.to_server_axes(),
                rotation = transform.rotation.to_server_axes(),
            };

            if (TryGetComponent(out CharacterController controller))
            {
                capsule(made, controller.radius * width, controller.height * tall);
                center = controller.center;
            }
            else if (TryGetComponent(out CapsuleCollider capsule_collider))
            {
                capsule(made, capsule_collider.radius * width, capsule_collider.height * tall);
                center = capsule_collider.center;
            }
            else if (TryGetComponent(out SphereCollider sphere))
            {
                made.shape = SyncShape.Sphere;
                made.radius = sphere.radius * Mathf.Max(width, tall);
                center = sphere.center;
            }
            else if (TryGetComponent(out BoxCollider box))
            {
                made.shape = SyncShape.Box;
                made.box = Vector3.Scale(box.size, new Vector3(Mathf.Abs(scale.x), tall, Mathf.Abs(scale.z))).to_server_axes();
                center = box.center;
            }

            // The room adds the center without turning it, so it is the one of the object as it stands now
            made.center = transform.TransformVector(center).to_server_axes();

            return made;
        }

        // An upright capsule: its whole height in Unity, only the straight part for the room
        static void capsule(SyncOptions made, float radius, float height)
        {
            made.shape = SyncShape.Capsule;
            made.radius = radius;
            made.height = Mathf.Max(height - 2 * radius, 0);
        }

        // Where the room puts it: a CharacterController and a Rigidbody are moved their own way, or they would move it back
        internal void correct(SyncPose pose)
        {
            Vector3 position = pose.position.from_server_axes();
            Quaternion rotation = pose.rotation.from_server_axes();

            if (TryGetComponent(out CharacterController controller) && controller.enabled)
            {
                controller.enabled = false;
                transform.SetPositionAndRotation(position, rotation);
                controller.enabled = true;
            }
            else if (TryGetComponent(out Rigidbody body) && !body.isKinematic)
            {
                body.position = position;
                body.rotation = rotation;
                transform.SetPositionAndRotation(position, rotation);
            }
            else
            {
                transform.SetPositionAndRotation(position, rotation);
            }

            last_position_ = position;
            on_corrected?.Invoke(this);
        }

        internal void become_copy(SyncRoom room, uint sync_object, string owner, JsonValue data)
        {
            copy_ = true;
            room_ = room;
            object_ = sync_object;
            this.owner = owner;
            this.data = data;

            foreach (var item in only_mine_)
            {
                if (item != null)
                {
                    item.enabled = false;
                }
            }

            // Others move a copy, physics of this client would pull it away
            if (TryGetComponent(out Rigidbody body))
            {
                body.isKinematic = true;
            }

            if (TryGetComponent(out CharacterController controller))
            {
                controller.enabled = false;
            }
        }

        // A copy where its owner was a little while ago, blended between the snapshots around that moment
        void draw()
        {
            if (room_.room.ended)
            {
                Destroy(gameObject);
                return;
            }

            if (room_.room.sync_sample(object_, room_.room.render_time(delay_), out SyncPose pose))
            {
                transform.SetPositionAndRotation(pose.position.from_server_axes(), pose.rotation.from_server_axes());
            }
        }

        // A copy goes with its room, an own object goes to the next room this player joins
        internal void room_ended()
        {
            if (copy_)
            {
                Destroy(gameObject);
                return;
            }

            room_ = null;
            object_ = 0;
            spawning_ = false;
        }

        void OnDestroy()
        {
            if (room_ == null || object_ == 0)
            {
                return;
            }

            room_.remove(object_);

            if (!copy_ && !room_.room.ended)
            {
                room_.room.sync_despawn(object_);
            }
        }
    }
}
