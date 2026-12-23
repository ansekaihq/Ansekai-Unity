using System;
using System.IO;
using System.Text;

namespace ansekai
{
    // The file a session stays in: every server and game has its own, so a build for tests and the released one of the same product, which share a folder,
    // never send the player of one to the server of the other
    internal static class SessionFile
    {
        const string kFirstName = "ansekai.json"; // What earlier versions kept every session in

        // The path for the options of a client. A player of an earlier version stays signed in: the first client that starts takes that file as its own
        public static string path(string folder, string url, string game_key)
        {
            string own = Path.Combine(folder, "ansekai-" + mark((url ?? "").Trim().TrimEnd('/') + "\n" + (game_key ?? "").Trim()) + ".json");
            string first = Path.Combine(folder, kFirstName);

            try
            {
                if (!File.Exists(own) && File.Exists(first))
                {
                    File.Move(first, own);
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                // It stays where it is, the player signs in again
            }

            return own;
        }

        // Nothing of the player stays on the device, for a game that keeps its sessions in memory
        public static void forget(string folder, string url, string game_key)
        {
            try
            {
                File.Delete(path(folder, url, game_key));
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
            }
        }

        // 64 bits of FNV-1a: a short name that is the same on every platform and in every run, the hash of .NET isn't
        static string mark(string text)
        {
            ulong hash = 14695981039346656037;

            foreach (byte part in Encoding.UTF8.GetBytes(text))
            {
                hash = unchecked((hash ^ part) * 1099511628211);
            }

            return hash.ToString("x16");
        }
    }
}
