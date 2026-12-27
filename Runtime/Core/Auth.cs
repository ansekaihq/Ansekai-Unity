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

    // What a change of the email needs next
    public sealed class EmailChange
    {
        public readonly string ticket;

        // The address the account has now got a code of its own, confirm_email needs both then
        public readonly bool current_code;

        public EmailChange(string ticket, bool current_code)
        {
            this.ticket = ticket;
            this.current_code = current_code;
        }

        public static EmailChange from_json(JsonValue json)
        {
            return json.kind != JsonKind.Object ? null : new EmailChange(json["ticket"].as_string(), json["currentCode"].as_bool());
        }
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

        // Mail a code to a player who forgot the password, value is the ticket for reset_password. It comes for an email nobody has too, so nobody learns who plays
        // The language is one like "tr" or "en-US", the mail is in Turkish or English and null is English. The game needs a mail account in the panel, "mail_off" says that it has none
        public ulong forgot_password(string email, Action<Reply<string>> done, string language = null)
        {
            return mail_code("auth.forgot", JsonValue.make_object().set("email", email), language, done);
        }

        // Set a new password with the ticket and the code of the mail. Every session of the player ends, sign in with the new password after it
        public ulong reset_password(string ticket, string code, string password, Action<AuthResult> done)
        {
            return send("auth.reset", JsonValue.make_object().set("ticket", ticket).set("code", code).set("password", password), done);
        }

        // Mail a code to the signed in player, value is the ticket for confirm_email
        public ulong verify_email(Action<Reply<string>> done, string language = null)
        {
            return mail_code("auth.verify", JsonValue.make_object(), language, done);
        }

        // Ask to move the account to another email, the password proves who asks. A code goes to the new address, and one to the old when the player proved that
        public ulong change_email(string email, string password, Action<Reply<EmailChange>> done, string language = null)
        {
            return Calls.send(backend_, "auth.email", JsonValue.make_object().set("email", email).set("password", password).set("locale", language), EmailChange.from_json, done);
        }

        // Finish verify_email or change_email with the code of the mail, current_code is the one the old address got when the change asked for it
        // This session goes on, after a change every other one of the player ends
        public ulong confirm_email(string ticket, string code, Action<AuthResult> done, string current_code = null)
        {
            return send("auth.confirm", JsonValue.make_object().set("ticket", ticket).set("code", code).set("currentCode", current_code), done);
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

        ulong mail_code(string method, JsonValue parameters, string language, Action<Reply<string>> done)
        {
            return Calls.send(backend_, method, parameters.set("locale", language), json => json["ticket"].as_string(), done);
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
