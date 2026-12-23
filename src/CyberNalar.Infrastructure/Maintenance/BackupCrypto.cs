using System.Security.Cryptography;
using System.Text;

namespace CyberNalar.Infrastructure.Maintenance;

/// <summary>
/// Enkripsi cadangan opsional: AES-256-GCM, kunci dari frasa sandi dengan PBKDF2-HMAC-SHA256 (600.000 iterasi).
/// Format: "CNBK" ‖ versi(1) ‖ salt(16) ‖ nonce(12) ‖ tag(16) ‖ ciphertext. Seluruh berkas diproses di memori,
/// sehingga ukuran cadangan terenkripsi dibatasi <see cref="MaxBytes"/>.
/// </summary>
internal static class BackupCrypto
{
    public const long MaxBytes = 512L * 1024 * 1024;
    private const int Iterations = 600_000;
    private static readonly byte[] Magic = "CNBK"u8.ToArray();

    public static bool IsEncrypted(string path)
    {
        using var f = File.OpenRead(path);
        Span<byte> head = stackalloc byte[4];
        return f.Read(head) == 4 && head.SequenceEqual(Magic);
    }

    public static async Task EncryptAsync(string plainPath, string targetPath, string passphrase, CancellationToken cancellationToken)
    {
        var plain = await ReadLimitedAsync(plainPath, cancellationToken).ConfigureAwait(false);
        var salt = RandomNumberGenerator.GetBytes(16);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var key = DeriveKey(passphrase, salt);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(key, 16))
        {
            aes.Encrypt(nonce, plain, cipher, tag, Magic);
        }
        CryptographicOperations.ZeroMemory(key);
        CryptographicOperations.ZeroMemory(plain);
        await using var output = File.Create(targetPath);
        await output.WriteAsync(Magic, cancellationToken).ConfigureAwait(false);
        output.WriteByte(1);
        await output.WriteAsync(salt, cancellationToken).ConfigureAwait(false);
        await output.WriteAsync(nonce, cancellationToken).ConfigureAwait(false);
        await output.WriteAsync(tag, cancellationToken).ConfigureAwait(false);
        await output.WriteAsync(cipher, cancellationToken).ConfigureAwait(false);
    }

    public static async Task DecryptAsync(string encryptedPath, string targetPath, string passphrase, CancellationToken cancellationToken)
    {
        var data = await ReadLimitedAsync(encryptedPath, cancellationToken).ConfigureAwait(false);
        if (data.Length < 49 || !data.AsSpan(0, 4).SequenceEqual(Magic) || data[4] != 1)
        {
            throw new InvalidDataException("The file is not an encrypted CyberNalar backup.");
        }
        var salt = data[5..21];
        var nonce = data[21..33];
        var tag = data[33..49];
        var cipher = data[49..];
        var plain = new byte[cipher.Length];
        var key = DeriveKey(passphrase, salt);
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce, cipher, tag, plain, Magic);
        }
        catch (AuthenticationTagMismatchException)
        {
            throw new InvalidDataException("Wrong passphrase or damaged backup file.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
        await File.WriteAllBytesAsync(targetPath, plain, cancellationToken).ConfigureAwait(false);
        CryptographicOperations.ZeroMemory(plain);
    }

    private static byte[] DeriveKey(string passphrase, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase), salt, Iterations, HashAlgorithmName.SHA256, 32);

    private static async Task<byte[]> ReadLimitedAsync(string path, CancellationToken cancellationToken)
    {
        if (new FileInfo(path).Length > MaxBytes)
        {
            throw new InvalidDataException("The database is larger than 512 MB; backup encryption does not support this size yet. Use OS disk encryption.");
        }
        return await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
    }
}
