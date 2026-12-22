using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using Newtonsoft.Json;

namespace Nop.Plugin.Misc.UniversalCommerce.Infrastructure
{
    public sealed record GeneratedUcpSigningKey(
        string KeyId,
        string PublicKeysJwkJson,
        string PrivateKeyPkcs8Pem);

    public static class UcpSigningKeyGenerator
    {
        /// <summary>
        /// Generates a real EC P-256 (ES256) keypair for UCP 2026-08-25 top-level "keys" publication.
        /// Returns a public-only JWK Set JSON array (never containing private key parameter "d")
        /// alongside the private PKCS#8 PEM for encrypted storage.
        /// </summary>
        public static GeneratedUcpSigningKey GenerateEcP256KeyPair()
        {
            using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var publicParams = ecdsa.ExportParameters(includePrivateParameters: false);

            var xBytes = PadCoordinate(publicParams.Q.X!, 32);
            var yBytes = PadCoordinate(publicParams.Q.Y!, 32);

            var keyId = $"rcc-es256-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..8]}";

            var jwk = new Dictionary<string, object>
            {
                ["kty"] = "EC",
                ["crv"] = "P-256",
                ["kid"] = keyId,
                ["use"] = "sig",
                ["alg"] = "ES256",
                ["x"] = Base64UrlEncode(xBytes),
                ["y"] = Base64UrlEncode(yBytes)
            };

            var publicKeysJson = JsonConvert.SerializeObject(new[] { jwk }, Formatting.Indented);
            var privatePem = ecdsa.ExportPkcs8PrivateKeyPem();

            return new GeneratedUcpSigningKey(keyId, publicKeysJson, privatePem);
        }

        private static byte[] PadCoordinate(byte[] coord, int expectedLength)
        {
            if (coord.Length == expectedLength)
                return coord;

            var padded = new byte[expectedLength];
            if (coord.Length < expectedLength)
            {
                Buffer.BlockCopy(coord, 0, padded, expectedLength - coord.Length, coord.Length);
            }
            else
            {
                Buffer.BlockCopy(coord, coord.Length - expectedLength, padded, 0, expectedLength);
            }
            return padded;
        }

        private static string Base64UrlEncode(byte[] bytes) =>
            Convert.ToBase64String(bytes)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
    }
}
