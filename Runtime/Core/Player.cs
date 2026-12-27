namespace ansekai
{
    // The player that is signed in on this device
    public sealed class Player
    {
        public readonly string id;

        // Null for a guest
        public readonly string email;

        // Proved the email with a code, false from a server before 1.21
        public readonly bool verified;

        public Player(string id, string email, bool verified = false)
        {
            this.id = id;
            this.email = email;
            this.verified = verified;
        }

        // A guest starts without an account, upgrade gives it an email and keeps its id and everything it saved
        public bool is_guest => email == null;

        // From the JSON the server gives, null when there is no player in it
        public static Player from_json(JsonValue json)
        {
            if (json == null || json.kind != JsonKind.Object || json.get("id").as_string() == null)
            {
                return null;
            }

            return new Player(json.get("id").as_string(), json.get("email").as_string(), json.get("verified").as_bool());
        }
    }
}
