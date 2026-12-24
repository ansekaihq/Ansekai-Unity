namespace ansekai
{
    // How a call ended, error is null when it worked
    public sealed class AnsekaiResult
    {
        // The id the call returned, 0 for a call that never started
        public readonly ulong request;

        // The HTTP status, 0 when no answer came
        public readonly int status;

        // A code like "not_signed_in", "network_error" or "timeout", ErrorCodes has them
        public readonly string error;

        // Seconds to wait before trying again, set with "rate_limited"
        public readonly int retry_after;

        // The answer as JSON, "null" when there is none
        public readonly string body;

        // The connection the module asks for, like "websocket", empty when this one is right
        public readonly string protocol;

        // The bytes of the answer, only for a download that reads a file into memory, null for every other call
        public readonly byte[] body_bytes;

        public AnsekaiResult(ulong request, int status, string error, int retry_after, string body, string protocol, byte[] body_bytes = null)
        {
            this.body_bytes = body_bytes;
            this.request = request;
            this.status = status;
            this.error = error;
            this.retry_after = retry_after;
            this.body = body;
            this.protocol = protocol;
        }

        public bool ok => error == null;
    }
}
