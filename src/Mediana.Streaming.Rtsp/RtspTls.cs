// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using System.Net.Security;
using System.Security.Cryptography;

namespace Mediana.Streaming.Rtsp
{
    internal static class RtspTls
    {
        public static SslClientAuthenticationOptions? CreateOptions(Uri address, RtspReaderOptions options)
        {
            if (address.Scheme == "rtsp")
            {
                if (options.ServerCertificateSha256 is not null)
                {
                    throw new ArgumentException("A server certificate pin requires an rtsps URL.", nameof(options));
                }
                return null;
            }
            if (options.Transport != RtspTransport.InterleavedTcp)
            {
                throw new NotSupportedException("RTSPS requires interleaved TCP to protect the media and control channels.");
            }

            SslClientAuthenticationOptions tls = new() { TargetHost = address.IdnHost };
            if (options.ServerCertificateSha256 is string fingerprint)
            {
                byte[] pin = ParseFingerprint(fingerprint);
                tls.RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                    certificate is not null && CryptographicOperations.FixedTimeEquals(
                        certificate.GetCertHash(HashAlgorithmName.SHA256), pin);
            }
            return tls;
        }

        private static byte[] ParseFingerprint(string fingerprint)
        {
            string hex = fingerprint.Replace(":", string.Empty, StringComparison.Ordinal)
                .Replace(" ", string.Empty, StringComparison.Ordinal);
            byte[] pin = new byte[SHA256.HashSizeInBytes];
            if (hex.Length != pin.Length * 2 || Convert.FromHexString(hex, pin, out _, out _) != OperationStatus.Done)
            {
                throw new ArgumentException("The server certificate fingerprint must contain 64 hexadecimal digits.", nameof(fingerprint));
            }
            return pin;
        }
    }
}
