using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace GuIltyAccountManager.Services
{
    public static class PasswordCryptoService
    {
        private const int Iterations = 310_000;
        private const int KeyBytes   = 32; // AES-256
        private const int SaltBytes  = 32;

        // Generate a fresh random salt (call once when password is first set)
        public static string GenerateSalt() =>
            Convert.ToHexString(RandomNumberGenerator.GetBytes(SaltBytes));

        // Derive the AES key from the password + stored salt
        public static byte[] DeriveKey(string password, string saltHex)
        {
            byte[] salt = Convert.FromHexString(saltHex);
            using var kdf = new Rfc2898DeriveBytes(
                Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256);
            return kdf.GetBytes(KeyBytes);
        }

        // Create a verifier hash so we can check the password without decrypting the whole file
        // Uses a different salt suffix so the verifier is independent of the encryption key
        public static string CreateVerifier(string password, string saltHex)
        {
            byte[] salt = Convert.FromHexString(saltHex);
            // Mix in a fixed suffix to separate key-derivation salt from verifier salt
            byte[] vsalt = new byte[salt.Length + 1];
            salt.CopyTo(vsalt, 0);
            vsalt[^1] = 0xFF;
            using var kdf = new Rfc2898DeriveBytes(
                Encoding.UTF8.GetBytes(password), vsalt, Iterations, HashAlgorithmName.SHA256);
            return Convert.ToHexString(kdf.GetBytes(32));
        }

        public static bool VerifyPassword(string password, string saltHex, string storedVerifier) =>
            CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(CreateVerifier(password, saltHex)),
                Convert.FromHexString(storedVerifier));

        // Encrypt plaintext → base64 blob (IV prepended)
        public static string Encrypt(string plainText, byte[] key)
        {
            using var aes = Aes.Create();
            aes.Key = key;
            aes.GenerateIV();
            using var enc = aes.CreateEncryptor();
            byte[] plain = Encoding.UTF8.GetBytes(plainText);
            byte[] cipher = enc.TransformFinalBlock(plain, 0, plain.Length);
            // Layout: [16 bytes IV][ciphertext]
            byte[] blob = new byte[aes.IV.Length + cipher.Length];
            aes.IV.CopyTo(blob, 0);
            cipher.CopyTo(blob, aes.IV.Length);
            return Convert.ToBase64String(blob);
        }

        // Decrypt base64 blob → plaintext, returns null on wrong key
        public static string? Decrypt(string blob, byte[] key)
        {
            try
            {
                byte[] data = Convert.FromBase64String(blob);
                byte[] iv     = data[..16];
                byte[] cipher = data[16..];
                using var aes = Aes.Create();
                aes.Key = key;
                aes.IV  = iv;
                using var dec = aes.CreateDecryptor();
                byte[] plain = dec.TransformFinalBlock(cipher, 0, cipher.Length);
                return Encoding.UTF8.GetString(plain);
            }
            catch
            {
                return null;
            }
        }
    }
}
