namespace VanDerTil.Keycloak.Client.Configuration;

/// <summary>Immutable settings for a Keycloak-generated realm key. Rotate under a new name to change these settings.</summary>
public sealed class KeyProviderTemplate
{
    private KeyProviderTemplate(string providerId, string use, string algorithm, string parameter, string value)
    {
        ProviderId = providerId;
        Use = use;
        Algorithm = algorithm;
        Parameter = parameter;
        Value = value;
    }

    internal string ProviderId { get; }
    internal string Use { get; }
    internal string Algorithm { get; }
    internal string Parameter { get; }
    internal string Value { get; }

    /// <summary>Signing keys (SIG) for creating and verifying signatures.</summary>
    public static class Signing
    {
        /// <summary>RSA signatures using SHA-256 (rsa-generated).</summary>
        public static class RS256
        {
            /// <summary>3072-bit RS256 signing key (SIG, rsa-generated).</summary>
            public static KeyProviderTemplate Bits3072 { get; } = new("rsa-generated", "SIG", "RS256", "keySize", "3072");

            /// <summary>4096-bit RS256 signing key (SIG, rsa-generated).</summary>
            public static KeyProviderTemplate Bits4096 { get; } = new("rsa-generated", "SIG", "RS256", "keySize", "4096");
        }

        /// <summary>ES384 signing key on P-384 (SIG, ecdsa-generated).</summary>
        public static KeyProviderTemplate ES384 { get; } = new("ecdsa-generated", "SIG", "ES384", "ecdsaEllipticCurveKey", "P-384");

        /// <summary>ES512 signing key on P-521 (SIG, ecdsa-generated).</summary>
        public static KeyProviderTemplate ES512 { get; } = new("ecdsa-generated", "SIG", "ES512", "ecdsaEllipticCurveKey", "P-521");
    }

    /// <summary>Encryption keys (ENC). Symmetric AES uses one secret to encrypt and decrypt.
    /// Asymmetric RSA encrypts with a public key and decrypts with its private key.</summary>
    public static class Encryption
    {
        /// <summary>Symmetric AES encryption with a 128-bit secret (ENC, aes-generated).</summary>
        public static KeyProviderTemplate AES128 { get; } = new("aes-generated", "ENC", "AES", "secretSize", "16");

        /// <summary>Symmetric AES encryption with a 192-bit secret (ENC, aes-generated).</summary>
        public static KeyProviderTemplate AES192 { get; } = new("aes-generated", "ENC", "AES", "secretSize", "24");

        /// <summary>Symmetric AES encryption with a 256-bit secret (ENC, aes-generated).</summary>
        public static KeyProviderTemplate AES256 { get; } = new("aes-generated", "ENC", "AES", "secretSize", "32");

        /// <summary>Asymmetric RSA-OAEP-256 encryption (rsa-enc-generated).</summary>
        public static class RsaOaep256
        {
            /// <summary>3072-bit RSA-OAEP-256 encryption key (ENC, rsa-enc-generated).</summary>
            public static KeyProviderTemplate Bits3072 { get; } = new("rsa-enc-generated", "ENC", "RSA-OAEP-256", "keySize", "3072");

            /// <summary>4096-bit RSA-OAEP-256 encryption key (ENC, rsa-enc-generated).</summary>
            public static KeyProviderTemplate Bits4096 { get; } = new("rsa-enc-generated", "ENC", "RSA-OAEP-256", "keySize", "4096");
        }
    }
}
