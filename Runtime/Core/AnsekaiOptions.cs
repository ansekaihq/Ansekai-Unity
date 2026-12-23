namespace ansekai
{
    // What a client starts with, the fields are the ones of the native SDK
    public sealed class AnsekaiOptions
    {
        // Address of the Ansekai server, like https://ansekai.dev
        public string url;

        // From the SDK page of the panel
        public string game_key;

        // A file where the session and the home of the game stay, null keeps them in memory; a WebGL build has the storage of the page instead
        public string storage_path;

        // Keeps the token of the player in memory only, on every platform, and with it the home and the content of the game: every start signs in again
        // A session an earlier run left in the storage of the page is removed, a file of storage_path stays as it is
        public bool memory_only;

        // For one call
        public int timeout_ms = 10000;

        // Calls that can wait on the network at once
        public int threads = 3;

        // More roots to trust in PEM, for a server with a certificate of its own
        public string ca_pem;

        // Skips the certificate check of a server on this machine, localhost and 127.x; any other host is always checked
        public bool insecure_tls;
    }
}
