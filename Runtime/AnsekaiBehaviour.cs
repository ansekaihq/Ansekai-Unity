using UnityEngine;

namespace ansekai
{
    // Put it on an object, or on one that stays between scenes: it makes the client and runs its callbacks every frame, on the main thread
    [DisallowMultipleComponent]
    public sealed class AnsekaiBehaviour : MonoBehaviour
    {
        [SerializeField] string url_ = "";
        [SerializeField] string game_key_ = "";
        [SerializeField] bool keep_between_scenes_ = true;
        [SerializeField] bool insecure_tls_;

        [Tooltip("What AnsekaiSync makes for the synced objects of other players, by the name of the prefab")]
        [SerializeField] GameObject[] synced_prefabs_ = new GameObject[0];

        static AnsekaiBehaviour current_;

        AnsekaiClient client_;

        // The client of this component, made on first use from the fields above
        public AnsekaiClient client => client_ ??= make_client();

        // Enter Play Mode without a domain reload keeps the statics of the SDK, what the last run left open is closed before this one starts
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void close_last_run()
        {
            AnsekaiLog.on_error = message => Debug.LogError(message);
            SyncRoom.forget_all();
#if !(UNITY_WEBGL && !UNITY_EDITOR)
            NativeBackend.close_all();
#endif
        }

        void Awake()
        {
            AnsekaiLog.on_error = message => Debug.LogError(message);
            current_ = this;

            if (keep_between_scenes_)
            {
                DontDestroyOnLoad(gameObject);
            }
        }

        void Update()
        {
            client_?.poll();
        }

        void OnDestroy()
        {
            client_?.Dispose();
            client_ = null;
        }

        // The id of the player signed in on the client of the newest AnsekaiBehaviour, null without one
        internal static string player_id()
        {
            return current_ != null && current_.client_ != null ? current_.client_.auth.player?.id : null;
        }

        // A prefab for a synced object of another player: one of Synced Prefabs of the newest AnsekaiBehaviour, or one in a Resources folder
        internal static GameObject find_prefab(string name)
        {
            if (current_ != null)
            {
                foreach (var prefab in current_.synced_prefabs_)
                {
                    if (prefab != null && prefab.name == name)
                    {
                        return prefab;
                    }
                }
            }

            return string.IsNullOrEmpty(name) ? null : Resources.Load<GameObject>(name);
        }

        AnsekaiClient make_client()
        {
            var made = new AnsekaiClient(new AnsekaiOptions
            {
                url = url_,
                game_key = game_key_,
                // The session stays between runs, in the folder Unity keeps for the player
                storage_path = System.IO.Path.Combine(Application.persistentDataPath, "ansekai.json"),
                insecure_tls = insecure_tls_,
            });

            // Every room it joins is watched for synced objects from its first event
            made.rooms.on_join += SyncRoom.attach;

            return made;
        }
    }
}
