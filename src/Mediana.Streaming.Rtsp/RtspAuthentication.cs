// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Mediana.Streaming.Rtsp
{
    internal class RtspAuthentication(NetworkCredential credential)
    {
        private RtspDigest? digest;
        private string? basic;

        public bool Challenge(ReadOnlySpan<char> challenges)
        {
            if (basic is not null)
            {
                return false;
            }
            if (credential.UserName.Contains(':') || credential.UserName.Any(char.IsControl))
            {
                throw new ArgumentException("The RTSP username contains an invalid character.", nameof(credential));
            }
            bool offersBasic = false;
            RtspDigest? selected = null;
            while (!challenges.IsEmpty)
            {
                string scheme = RtspHeaderParameters.ReadToken(ref challenges);
                Dictionary<string, string> parameters = RtspHeaderParameters.Read(ref challenges, ',');
                if (scheme.Equals("Digest", StringComparison.OrdinalIgnoreCase))
                {
                    RtspDigest? candidate = RtspDigest.Create(credential, parameters, digest);
                    if (candidate is not null && (selected is null || candidate.UsesSha256 && !selected.UsesSha256))
                    {
                        selected = candidate;
                    }
                }
                else if (scheme.Equals("Basic", StringComparison.OrdinalIgnoreCase))
                {
                    offersBasic = true;
                }
            }
            if (selected is not null)
            {
                digest = selected;
                return true;
            }
            if (digest is not null || !offersBasic)
            {
                return false;
            }
            byte[] bytes = Encoding.UTF8.GetBytes($"{credential.UserName}:{credential.Password}");
            try
            {
                basic = "Basic " + Convert.ToBase64String(bytes);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
            return true;
        }

        public string? Authorize(string method, Uri address) => digest?.Authorize(method, address.AbsoluteUri) ?? basic;
    }
}
