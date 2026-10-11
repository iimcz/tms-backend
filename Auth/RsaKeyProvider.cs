using System.Security.Cryptography;

namespace tms_backend.Auth;

/// <summary>
/// Loads or generates the RSA key pair used for JWT signing. The private key is persisted
/// to disk (PEM format, owner-only permissions on Unix) and never leaves this machine.
/// The public key is exposed to remote stations via the JWKS endpoint
/// (<c>/.well-known/jwks.json</c>) so they can verify tokens without holding any secret.
///
/// Key rotation: change <c>Jwt:KeyId</c> and point <c>Jwt:PrivateKeyPath</c> at a new file.
/// The old public key stays in the JWKS (add it manually or via a multi-key setup) until
/// all tokens signed with it have expired.
/// </summary>
public sealed class RsaKeyProvider
{
    public RSA PrivateKey { get; }
    public RSA PublicKey { get; }
    public string KeyId { get; }

    public RsaKeyProvider(string privateKeyPath, string keyId)
    {
        KeyId = keyId;
        var fullPath = Path.GetFullPath(privateKeyPath);

        if (File.Exists(fullPath))
        {
            // Load existing key from PEM file.
            var pem = File.ReadAllText(fullPath);
            PrivateKey = RSA.Create();
            PrivateKey.ImportFromPem(pem);
        }
        else
        {
            // Generate a new 2048-bit key pair and persist the private key.
            PrivateKey = RSA.Create(2048);

            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var pem = PrivateKey.ExportRSAPrivateKeyPem();
            File.WriteAllText(fullPath, pem);

            // Restrict to owner read/write on Unix; on Windows the file inherits ACLs.
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(fullPath,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }

        // Derive the public key from the private key for validation and JWKS.
        PublicKey = RSA.Create();
        PublicKey.ImportParameters(PrivateKey.ExportParameters(false));
    }
}
