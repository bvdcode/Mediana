// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Mediana.Streaming.Rtsp
{
    /// <summary>RFC 7616 request authentication for bodyless RTSP control methods.</summary>
    internal class RtspDigest
    {
        private readonly string username;
        private readonly string realm;
        private readonly string nonce;
        private readonly string? opaque;
        private readonly string? quality;
        private readonly string algorithm;
        private readonly bool userHash;
        private readonly string clientNonce;
        private readonly string ha1;
        private uint count;

        private RtspDigest(NetworkCredential credential, Dictionary<string, string> values, string algorithm,
            string realm, string nonce, string? quality)
        {
            this.algorithm = algorithm;
            this.realm = realm;
            this.nonce = nonce;
            this.quality = quality;
            opaque = values.GetValueOrDefault("opaque");
            userHash = IsTrue(values, "userhash");
            bool session = algorithm.EndsWith("-SESS", StringComparison.Ordinal);
            clientNonce = quality is not null || session ? Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)) : string.Empty;
            string name = credential.UserName;
            string password = credential.Password;
            if (values.ContainsKey("charset"))
            {
                name = name.Normalize();
                password = password.Normalize();
            }
            username = userHash ? Hash($"{name}:{realm}") : name;
            string identity = Hash($"{name}:{realm}:{password}");
            ha1 = session ? Hash($"{identity}:{nonce}:{clientNonce}") : identity;
        }

        internal bool UsesSha256 => algorithm.StartsWith("SHA-256", StringComparison.Ordinal);

        internal static RtspDigest? Create(NetworkCredential credential, Dictionary<string, string> values, RtspDigest? previous)
        {
            string algorithm = (values.GetValueOrDefault("algorithm") ?? "MD5").ToUpperInvariant();
            if (algorithm is not ("SHA-256" or "SHA-256-SESS" or "MD5" or "MD5-SESS") ||
                !values.TryGetValue("realm", out string? realm) ||
                !values.TryGetValue("nonce", out string? nonce) || nonce.Length == 0 ||
                values.TryGetValue("charset", out string? charset) && !charset.Equals("UTF-8", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            string? quality = null;
            if (values.TryGetValue("qop", out string? choices))
            {
                string[] list = choices.Split(',', StringSplitOptions.TrimEntries);
                if (list.Contains("auth", StringComparer.OrdinalIgnoreCase))
                {
                    quality = "auth";
                }
                else if (list.Contains("auth-int", StringComparer.OrdinalIgnoreCase))
                {
                    quality = "auth-int";
                }
                else
                {
                    return null;
                }
            }
            if (previous is not null && (!IsTrue(values, "stale") || previous.nonce == nonce ||
                previous.realm != realm || previous.algorithm != algorithm || previous.quality != quality ||
                previous.userHash != IsTrue(values, "userhash")))
            {
                return null;
            }
            return new(credential, values, algorithm, realm, nonce, quality);
        }

        public string Authorize(string method, string target)
        {
            string nc = checked(++count).ToString("x8", CultureInfo.InvariantCulture);
            string request = $"{method}:{target}";
            if (quality == "auth-int")
            {
                request += ":" + Hash(string.Empty);
            }
            string ha2 = Hash(request);
            string response = quality is null
                ? Hash($"{ha1}:{nonce}:{ha2}")
                : Hash($"{ha1}:{nonce}:{nc}:{clientNonce}:{quality}:{ha2}");
            StringBuilder value = new("Digest username=");
            value.Append(Quote(username)).Append(", realm=").Append(Quote(realm))
                .Append(", nonce=").Append(Quote(nonce)).Append(", uri=").Append(Quote(target))
                .Append(", response=").Append(Quote(response)).Append(", algorithm=").Append(algorithm);
            if (opaque is not null)
            {
                value.Append(", opaque=").Append(Quote(opaque));
            }
            if (quality is not null)
            {
                value.Append(", qop=").Append(quality).Append(", nc=").Append(nc);
            }
            if (clientNonce.Length != 0)
            {
                value.Append(", cnonce=").Append(Quote(clientNonce));
            }
            if (userHash)
            {
                value.Append(", userhash=true");
            }
            return value.ToString();
        }

        private static string Quote(string value) => "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

        private static bool IsTrue(Dictionary<string, string> values, string name) =>
            string.Equals(values.GetValueOrDefault(name), "true", StringComparison.OrdinalIgnoreCase);

        private string Hash(string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            try
            {
                return Convert.ToHexStringLower(UsesSha256 ? SHA256.HashData(bytes) : MD5.HashData(bytes));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }
    }
}
