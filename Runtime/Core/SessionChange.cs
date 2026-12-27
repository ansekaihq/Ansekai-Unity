namespace ansekai
{
    // Why the signed in player changed
    public enum SessionReason
    {
        SignedIn = 1,     // register, login or guest gave a session
        SignedOut = 2,    // the game logged out, on the device at once
        SessionEnded = 3, // the server ended it, error says why: "not_signed_in" or "token_expired"
        Upgraded = 4      // the guest got an email or Google, or the player proved or changed the email, and stays the same player
    }

    public sealed class SessionChange
    {
        public readonly SessionReason reason;

        // Null when nobody is signed in now
        public readonly Player player;

        // Only for SessionEnded
        public readonly string error;

        public SessionChange(SessionReason reason, Player player, string error)
        {
            this.reason = reason;
            this.player = player;
            this.error = error;
        }
    }
}
