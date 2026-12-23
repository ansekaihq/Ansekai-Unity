using System;
using UnityEngine;

namespace ansekai
{
    // Put it on an object this player makes while the game runs, like its character or a thrown crate, and it is the same object in every client of the room:
    // no code. Once the client of AnsekaiBehaviour joined a room it tells the room about the object and sends where it is every frame, the other clients
    // make the prefab of the same name, from Synced Prefabs of AnsekaiBehaviour, and move it smoothly. In a room whose template has a world the server checks
    // every move against it: a way through a wall, a place inside one, too much speed or a jump is taken back and the object is put where the server last accepted it
    // The shape, the speed, the step and the skin the server checks with are set in the panel, for the prefab in the template of the room. A server up to Ansekai 1.18
    // takes them from here: the shape from a CharacterController, a CapsuleCollider, a SphereCollider or a BoxCollider of the object
    // With the authority Server it is an object placed in the scene, like a ball or a door: Export Scene sends it with the world and the server moves
    // it with physics; a player that touches it holds it for a while and moves it with the physics of Unity, the server checks those moves too
    [DisallowMultipleComponent]
    public sealed class AnsekaiSync : MonoBehaviour
    {
        public enum Authority
        {
            Player, // A player makes it while the game runs and moves it
            Server  // It is in the scene, the server moves it
        }

        [Tooltip("Player: an object a player makes and moves, like its character. Server: an object of the scene the server moves, like a ball or a door")]
        [SerializeField] Authority authority_ = Authority.Player;

        [Tooltip("The id the editor gives an object of the server, the same in every build; a client finds its object by it")]
        [SerializeField] string key_ = "";

        [Tooltip("What other clients make for it, a prefab with AnsekaiSync in Synced Prefabs of AnsekaiBehaviour. Empty is the name of this object")]
        [SerializeField] string prefab_ = "";

        [Tooltip("Only for a server up to Ansekai 1.18, meters a second at most and 0 checks no speed. On newer ones the template of the room says how fast this prefab may go, in the panel")]
        [SerializeField] float max_speed_;

        [Tooltip("Only for a server up to Ansekai 1.18, stairs as high as this are no wall. On newer ones it is set in the template of the room")]
        [SerializeField] float step_ = 0.3f;

        [Tooltip("Only for a server up to Ansekai 1.18, touching a wall this close is no hit. On newer ones it is set in the template of the room")]
        [SerializeField] float skin_ = 0.08f;

        [Tooltip("Seconds behind the room the copies of others are drawn, more is smoother on a bad network")]
        [SerializeField] float delay_ = 0.1f;

        [Tooltip("Turned off on the copies other players see, like the script that reads the keys, a camera or an audio listener")]
        [SerializeField] Behaviour[] only_mine_ = new Behaviour[0];

        SyncRoom room_;
        uint object_;
        bool copy_;
        bool spawning_;
        bool held_;          // An object of the server this player holds now, it moves it with its own physics
        bool was_kinematic_; // How the Rigidbody of an object of the server was before a room drew it
        float retry_at_;
        Vector3 last_position_;

        // The objects of the server in the open scenes, by key: a room finds them here
        static readonly System.Collections.Generic.Dictionary<string, AnsekaiSync> placed_ = new System.Collections.Generic.Dictionary<string, AnsekaiSync>();

        public Authority authority => authority_;

        public string key => key_;

        // True while this player holds an object of the server
        public bool is_held => held_;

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

#if UNITY_EDITOR
        // An object of the server gets its key once, it stays with the scene; Export Scene gives a copy of an object a key of its own
        void OnValidate()
        {
            if (authority_ == Authority.Server && string.IsNullOrEmpty(key_))
            {
                key_ = Guid.NewGuid().ToString("N").Substring(0, 12);
            }
        }
#endif

        void OnEnable()
        {
            if (authority_ == Authority.Server && !string.IsNullOrEmpty(key_))
            {
                placed_[key_] = this;
            }
        }

        void OnDisable()
        {
            if (authority_ == Authority.Server && placed_.TryGetValue(key_, out var found) && found == this)
            {
                placed_.Remove(key_);
            }
        }

        internal static AnsekaiSync placed(string key)
        {
            return key != null && placed_.TryGetValue(key, out var found) && found != null ? found : null;
        }

        void LateUpdate()
        {
            if (authority_ == Authority.Server)
            {
                // Before a room has it the scene plays on its own; held, its moves go every frame; otherwise it is where the server says
                if (room_ == null)
                {
                    return;
                }

                if (held_)
                {
                    send_held();
                }
                else
                {
                    draw();
                }

                return;
            }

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

        // What the room is told: the shape of its collider, scaled, its center from the place of the object as it is now
        // Servers up to Ansekai 1.18 check with it, on newer ones the template of the room decides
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

            // The room checks the body of an object of the server, the object sits around it
            if (authority_ == Authority.Server && TryGetComponent(out Collider collider))
            {
                body_of(collider, out Vector3 offset, out Quaternion turn);
                rotation *= Quaternion.Inverse(turn);
                position -= rotation * offset;
            }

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
                room_ended();
                return;
            }

            if (room_.room.sync_sample(object_, room_.room.render_time(delay_), out SyncPose pose))
            {
                place_body(pose.position.from_server_axes(), pose.rotation.from_server_axes());
            }
        }

        // The pose of the body of an object of the server, the center of its collider: the server knows that, the object may have its center elsewhere
        public static void body_of(Collider collider, out Vector3 offset, out Quaternion turn)
        {
            offset = Vector3.zero;
            turn = Quaternion.identity;

            switch (collider)
            {
                case BoxCollider box:
                    offset = box.center;
                    break;
                case SphereCollider sphere:
                    offset = sphere.center;
                    break;
                case CapsuleCollider capsule:
                    offset = capsule.center;
                    // The capsule of the server stands along y, one of Unity along x or z is turned to it
                    turn = capsule.direction == 0 ? Quaternion.Euler(0, 0, 90) : capsule.direction == 2 ? Quaternion.Euler(90, 0, 0) : Quaternion.identity;
                    break;
            }

            offset = Vector3.Scale(offset, collider.transform.lossyScale);
        }

        void pose_of_body(out Vector3 position, out Quaternion rotation)
        {
            position = transform.position;
            rotation = transform.rotation;

            if (TryGetComponent(out Collider collider))
            {
                body_of(collider, out Vector3 offset, out Quaternion turn);
                position += rotation * offset;
                rotation *= turn;
            }
        }

        void place_body(Vector3 position, Quaternion rotation)
        {
            if (authority_ == Authority.Server && TryGetComponent(out Collider collider))
            {
                body_of(collider, out Vector3 offset, out Quaternion turn);
                rotation *= Quaternion.Inverse(turn);
                position -= rotation * offset;
            }

            transform.SetPositionAndRotation(position, rotation);
        }

        // A room has an object of the server: it is drawn from the snapshots and its own physics wait, unless this player holds it
        internal void bind_world(SyncRoom room, uint sync_object)
        {
            room_ = room;
            object_ = sync_object;
            held_ = false;

            if (TryGetComponent(out Rigidbody body))
            {
                was_kinematic_ = body.isKinematic;
                body.isKinematic = true;
            }
        }

        // Who holds it now: this player moves it with the physics of Unity from where the room says, anyone else and it is drawn again
        internal void authority_changed(bool mine, SyncPose pose)
        {
            held_ = mine;
            place_body(pose.position.from_server_axes(), pose.rotation.from_server_axes());
            last_position_ = transform.position;

            if (TryGetComponent(out Rigidbody body))
            {
                body.isKinematic = !mine || was_kinematic_;

                if (mine && !was_kinematic_)
                {
                    body.velocity = pose.velocity.from_server_axes();
                }
            }
        }

        void send_held()
        {
            pose_of_body(out Vector3 position, out Quaternion rotation);

            Vector3 velocity = Time.deltaTime > 0 ? (position - last_position_) / Time.deltaTime : Vector3.zero;

            room_.room.sync_move(object_, position.to_server_axes(), rotation.to_server_axes(), velocity.to_server_axes());
            last_position_ = position;
        }

        // A copy goes with its room, an own object goes to the next room this player joins, an object of the server plays on its own again
        internal void room_ended()
        {
            if (authority_ == Authority.Server)
            {
                if (TryGetComponent(out Rigidbody body))
                {
                    body.isKinematic = was_kinematic_;
                }

                room_ = null;
                object_ = 0;
                held_ = false;
                return;
            }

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
            if (room_ == null || object_ == 0 || authority_ == Authority.Server)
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
