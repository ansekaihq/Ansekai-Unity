namespace ansekai
{
    // The codes in AnsekaiResult.error that a game acts on, the ones the server gives and the ones the SDK makes with status 0
    public static class ErrorCodes
    {
        public const string kNotSignedIn = "not_signed_in";
        public const string kTokenExpired = "token_expired";
        public const string kKeyNotFound = "key_not_found";
        public const string kEmailTaken = "email_taken";

        // Codes by mail: the game has no mail account in the panel, the code is wrong, and the ticket is over after five wrong codes or when its time is up
        public const string kMailOff = "mail_off";
        public const string kWrongCode = "wrong_code";
        public const string kCodeExpired = "code_expired";

        // The email is proven already, and a player without a password proves it before changing it
        public const string kAlreadyVerified = "already_verified";
        public const string kVerifyFirst = "verify_first";

        public const string kPathNotFound = "path_not_found";
        public const string kNoContent = "no_content";
        public const string kKeyExists = "key_exists";
        public const string kFileNotFound = "file_not_found";
        public const string kSdkOff = "sdk_off";
        public const string kRateLimited = "rate_limited";
        public const string kServerError = "server_error";

        // No server ran the call, it can go again. In a WebGL build a browser doesn't say why a call over HTTP failed, a write may have run there
        public const string kNetworkError = "network_error";

        // The call left and no answer came, the server may have run it: read what is there before a write like an increment goes again
        public const string kConnectionLost = "connection_lost";
        public const string kTimeout = "timeout";
        public const string kCertificateError = "certificate_error";
        public const string kTlsError = "tls_error";
        public const string kUnknownMethod = "unknown_method";
        public const string kAborted = "aborted";

        // The answer doesn't fit in the memory of the device, download_file writes a big file to the disk
        public const string kOutOfMemory = "out_of_memory";

        // The call never started, like one whose parameters aren't a JSON object
        public const string kCannotStart = "cannot_start";
    }
}
