using System;

namespace ansekai
{
    // How an auth call ended, player is the one the answer names and null when it names none
    public sealed class AuthResult
    {
        public readonly AnsekaiResult result;
        public readonly Player player;

        public AuthResult(AnsekaiResult result)
        {
            this.result = result;
            player = result.ok ? Player.from_json(JsonValue.try_parse(result.body)?.get("player")) : null;
        }

        public bool ok => result.ok;

        public string error => result.error;
    }

    // Players of a game: accounts with an email, or guests that start without one. The session stays on the device between runs
    public sealed partial class Auth
    {
        readonly IBackend backend_;

        internal Auth(IBackend backend)
        {
            backend_ = backend;
        }

        // Every change of the signed in player, so a game shows its login screen when the server ends a session; it runs inside poll
        public event Action<SessionChange> on_session;

        // The signed in player of this device, without asking the server, null when nobody is
        public Player player => Player.from_json(JsonValue.try_parse(backend_.player_json()));

        // Create a player and sign them in
        public ulong register(string email, string password, Action<AuthResult> done)
        {
            return account("auth.register", email, password, done);
        }

        public ulong login(string email, string password, Action<AuthResult> done)
        {
            return account("auth.login", email, password, done);
        }

        // Start without an account, the game must have guests on
        public ulong guest(Action<AuthResult> done)
        {
            return send("auth.guest", null, done);
        }

        // Give the guest of this device an email and a password
        public ulong upgrade(string email, string password, Action<AuthResult> done)
        {
            return account("auth.upgrade", email, password, done);
        }

        // Sign in with the ID token the game got from Google on its platform, the game must have Google on and the client ID in the panel
        // A new Google account becomes a player, a player who registered its email gets it
        public ulong google(string id_token, Action<AuthResult> done)
        {
            return send("auth.google", JsonValue.make_object().set("idToken", id_token), done);
        }

        // Give the guest of this device a Google account, it keeps its id and everything it saved
        public ulong upgrade_google(string id_token, Action<AuthResult> done)
        {
            return send("auth.upgrade", JsonValue.make_object().set("idToken", id_token), done);
        }

        // Sign out, the player is gone from this device even when the server can't be reached
        public ulong logout(Action<AuthResult> done)
        {
            return send("auth.logout", null, done);
        }

        // Ask the server who is signed in
        public ulong me(Action<AuthResult> done)
        {
            return send("auth.me", null, done);
        }

        internal void raise(SessionChange change)
        {
            on_session?.Invoke(change);
        }

        ulong account(string method, string email, string password, Action<AuthResult> done)
        {
            return send(method, JsonValue.make_object().set("email", email).set("password", password), done);
        }

        ulong send(string method, JsonValue parameters, Action<AuthResult> done)
        {
            if (done == null)
            {
                throw new ArgumentNullException(nameof(done));
            }

            return backend_.call(method, parameters?.to_json(), answer => done(new AuthResult(answer)));
        }
    }
}
