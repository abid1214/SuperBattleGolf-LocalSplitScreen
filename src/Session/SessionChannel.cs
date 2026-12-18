using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace SbgSplitScreen.Session
{
    /// <summary>
    /// Tiny file-based channel between the host and its guests (all on the same PC): the host publishes whether it is
    /// accepting players (and on which port); each guest publishes its status. Writers replace files atomically and
    /// republish periodically, so a write lost to a sharing conflict heals itself.
    /// </summary>
    internal static class SessionChannel
    {
        private const uint MOVEFILE_REPLACE_EXISTING = 0x1;

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool MoveFileExW(string existing, string replacement, uint flags);

        public static string Dir(string sessionId) =>
            Path.Combine(Path.Combine(Path.GetTempPath(), "SbgSplitScreen"), sessionId);

        public struct HostState
        {
            public bool Hosting;
            public bool Ended;
            public ushort Port;
        }

        public static void WriteHost(string sessionId, bool hosting, bool ended, ushort port)
        {
            TryWrite(sessionId, "host.txt", $"{(hosting ? 1 : 0)}|{(ended ? 1 : 0)}|{port}");
        }

        public static bool TryReadHost(string sessionId, out HostState state)
        {
            state = default;
            var text = TryRead(sessionId, "host.txt");
            if (text == null) return false;
            var parts = text.Trim().Split('|');
            if (parts.Length < 2) return false;
            state.Hosting = parts[0] == "1";
            state.Ended = parts[1] == "1";
            if (parts.Length > 2 && ushort.TryParse(parts[2], out var port)) state.Port = port;
            return true;
        }

        public static bool Exists(string sessionId) =>
            !string.IsNullOrEmpty(sessionId) && Directory.Exists(Dir(sessionId));

        public static void WriteGuest(string sessionId, int playerNumber, string status)
        {
            TryWrite(sessionId, $"guest{playerNumber}.txt", status ?? "");
        }

        public static string ReadGuest(string sessionId, int playerNumber) =>
            TryRead(sessionId, $"guest{playerNumber}.txt")?.Trim();

        public static void Delete(string sessionId)
        {
            try
            {
                var dir = Dir(sessionId);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            catch (Exception)
            {
                // A guest may still have a file open; the folder is in %TEMP% and tiny.
            }
        }

        private static void TryWrite(string sessionId, string file, string content)
        {
            if (string.IsNullOrEmpty(sessionId)) return;
            string tmp = null;
            try
            {
                var dir = Dir(sessionId);
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, file);
                tmp = path + "." + System.Diagnostics.Process.GetCurrentProcess().Id + ".tmp";
                File.WriteAllText(tmp, content);
                for (int attempt = 0; attempt < 5; attempt++)
                {
                    if (MoveFileExW(tmp, path, MOVEFILE_REPLACE_EXISTING)) return;
                    Thread.Sleep(2); // a reader has it open for a few microseconds
                }
                Plugin.Log.LogDebug($"SessionChannel could not replace {file} (error {Marshal.GetLastWin32Error()}); will retry on the next publish.");
            }
            catch (Exception e)
            {
                Plugin.Log.LogDebug($"SessionChannel write {file} failed: {e.Message}");
            }
            finally
            {
                try
                {
                    if (tmp != null && File.Exists(tmp)) File.Delete(tmp);
                }
                catch (Exception)
                {
                    // Leftover temp file in %TEMP%; harmless.
                }
            }
        }

        private static string TryRead(string sessionId, string file)
        {
            if (string.IsNullOrEmpty(sessionId)) return null;
            try
            {
                var path = Path.Combine(Dir(sessionId), file);
                if (!File.Exists(path)) return null;
                // Share everything so we never block the writer's atomic replace.
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(fs))
                    return reader.ReadToEnd();
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
