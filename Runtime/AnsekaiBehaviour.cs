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

        AnsekaiClient client_;

        // The client of this component, made on first use from the fields above
        public AnsekaiClient client => client_ ??= make_client();

        // Enter Play Mode without a domain reload keeps the statics of the SDK, what the last run left open is closed before this one starts
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void close_last_run()
        {
            AnsekaiLog.on_error = message => Debug.LogError(message);
#if !(UNITY_WEBGL && !UNITY_EDITOR)
            NativeBackend.close_all();
#endif
        }

        void Awake()
        {
            AnsekaiLog.on_error = message => Debug.LogError(message);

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

        AnsekaiClient make_client()
        {
            return new AnsekaiClient(new AnsekaiOptions
            {
                url = url_,
                game_key = game_key_,
                // The session stays between runs, in the folder Unity keeps for the player
                storage_path = System.IO.Path.Combine(Application.persistentDataPath, "ansekai.json"),
                insecure_tls = insecure_tls_,
            });
        }
    }
}
