using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace revit_mcp_plugin.Core
{
    /// <summary>
    /// Provides the shared secret used to authenticate MCP clients that connect to the plugin socket.
    /// The token is read from the REVIT_MCP_AUTH_TOKEN environment variable if set, otherwise from
    /// %APPDATA%\RevitMCP\auth-token (generated on first use).
    /// </summary>
    public static class AuthTokenProvider
    {
        public const string EnvironmentVariableName = "REVIT_MCP_AUTH_TOKEN";

        private static readonly object _lock = new object();
        private static string _token;

        public static string TokenFilePath
        {
            get
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                return Path.Combine(appData, "RevitMCP", "auth-token");
            }
        }

        public static string GetToken()
        {
            lock (_lock)
            {
                if (_token != null) return _token;

                string fromEnv = Environment.GetEnvironmentVariable(EnvironmentVariableName);
                if (!string.IsNullOrWhiteSpace(fromEnv))
                {
                    _token = fromEnv.Trim();
                    return _token;
                }

                string path = TokenFilePath;
                if (File.Exists(path))
                {
                    string existing = File.ReadAllText(path).Trim();
                    if (existing.Length >= 16)
                    {
                        _token = existing;
                        return _token;
                    }
                }

                Directory.CreateDirectory(Path.GetDirectoryName(path));
                byte[] bytes = new byte[32];
                using (var rng = RandomNumberGenerator.Create())
                {
                    rng.GetBytes(bytes);
                }
                var sb = new StringBuilder(bytes.Length * 2);
                foreach (byte b in bytes) sb.Append(b.ToString("x2"));
                _token = sb.ToString();
                File.WriteAllText(path, _token);
                return _token;
            }
        }

        /// <summary>Constant-time comparison of the supplied token with the expected one.</summary>
        public static bool IsValid(string supplied)
        {
            if (string.IsNullOrEmpty(supplied)) return false;
            byte[] a = Encoding.UTF8.GetBytes(supplied);
            byte[] b = Encoding.UTF8.GetBytes(GetToken());
            int diff = a.Length ^ b.Length;
            for (int i = 0; i < b.Length; i++)
            {
                diff |= (i < a.Length ? a[i] : 0) ^ b[i];
            }
            return diff == 0;
        }
    }
}
