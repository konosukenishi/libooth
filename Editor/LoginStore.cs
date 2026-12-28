using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Libooth.Editor.Native;

namespace Libooth.Editor
{
    public sealed class LoginStore
    {
        private const byte FormatVersion = 1;
        private const int IvSize = 16;
        private const int TagSize = 32;

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            IncludeFields = true
        };

        public static LoginStore Local { get; } = new(
            new FileInfo(Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData),
                "dev.konosuke.libooth",
                "logins.dat")));

        private readonly FileInfo _file;

        private readonly SemaphoreSlim _semaphore = new(1, 1);

        private LoginStore(FileInfo file)
        {
            _file = file;
        }

        public async Task<List<(string Id, CookieContainer CookieContainer)>> GetLoginsAsync()
        {
            await _semaphore.WaitAsync();

            try
            {
                var logins = await ReadLoginsAsync();

                var result = new List<(string Id, CookieContainer CookieContainer)>(logins.Count);
                foreach (var login in logins)
                {
                    var cookieContainer = new CookieContainer(
                        int.MaxValue,
                        int.MaxValue,
                        int.MaxValue);

                    foreach (var (origin, header) in login.Cookies)
                    {
                        cookieContainer.SetCookies(origin, header);
                    }

                    result.Add((login.Id, cookieContainer));
                }

                return result;
            }
            finally
            {
                _semaphore.Release();
            }
        }

        public async Task SetLoginAsync(
            string id,
            (Uri Origin, string Header)[] cookies)
        {
            await _semaphore.WaitAsync();

            try
            {
                var logins = await ReadLoginsAsync();

                logins.RemoveAll(login => login.Id == id);
                logins.Insert(0, new SavedLogin(id, cookies));

                await WriteLoginsAsync(logins);
            }
            finally
            {
                _semaphore.Release();
            }
        }

        public async Task MarkLoginUsedAsync(string id)
        {
            await _semaphore.WaitAsync();

            try
            {
                var logins = await ReadLoginsAsync();
                var index = logins.FindIndex(login => login.Id == id);

                if (index <= 0)
                {
                    return;
                }

                var selectedLogin = logins[index];
                logins.RemoveAt(index);
                logins.Insert(0, selectedLogin);

                await WriteLoginsAsync(logins);
            }
            finally
            {
                _semaphore.Release();
            }
        }

        public async Task<bool> RemoveLoginAsync(string id)
        {
            await _semaphore.WaitAsync();

            try
            {
                var logins = await ReadLoginsAsync();

                if (logins.RemoveAll(login => login.Id == id) == 0)
                {
                    return false;
                }

                await WriteLoginsAsync(logins);
                return true;
            }
            finally
            {
                _semaphore.Release();
            }
        }

        private async Task<List<SavedLogin>> ReadLoginsAsync()
        {
            if (!File.Exists(_file.FullName))
            {
                return new List<SavedLogin>();
            }

            var encrypted = await File.ReadAllBytesAsync(_file.FullName);
            var json = Decrypt(encrypted);

            try
            {
                return JsonSerializer.Deserialize<List<SavedLogin>>(json, JsonOptions)
                       ?? throw new InvalidDataException(
                           "The login data is invalid.");
            }
            finally
            {
                CryptographicOperations.ZeroMemory(json);
            }
        }

        private async Task WriteLoginsAsync(
            List<SavedLogin> logins)
        {
            var json = JsonSerializer.SerializeToUtf8Bytes(logins, JsonOptions);

            try
            {
                var encrypted = Encrypt(json);

                _file.Directory!.Create();

                var temporaryPath = $"{_file.FullName}.{Guid.NewGuid():N}.tmp";

                try
                {
                    await File.WriteAllBytesAsync(temporaryPath, encrypted);

                    if (File.Exists(_file.FullName))
                    {
                        File.Replace(temporaryPath, _file.FullName, null);
                    }
                    else
                    {
                        File.Move(temporaryPath, _file.FullName);
                    }
                }
                finally
                {
                    File.Delete(temporaryPath);
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(json);
            }
        }

        private static byte[] Encrypt(byte[] plaintext)
        {
            var (encryptionKey, authenticationKey) = DeriveKeys();

            try
            {
                using var aes = Aes.Create();
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = encryptionKey;
                aes.GenerateIV();

                using var encryptor = aes.CreateEncryptor();

                var ciphertext = encryptor.TransformFinalBlock(
                    plaintext, 0, plaintext.Length);

                var encrypted = new byte[1 + IvSize + ciphertext.Length + TagSize];

                encrypted[0] = FormatVersion;

                Buffer.BlockCopy(
                    aes.IV, 0, encrypted, 1, IvSize);

                Buffer.BlockCopy(
                    ciphertext, 0, encrypted, 1 + IvSize, ciphertext.Length);

                using var hmac = new HMACSHA256(authenticationKey);

                var tag = hmac.ComputeHash(
                    encrypted, 0, encrypted.Length - TagSize);

                Buffer.BlockCopy(
                    tag, 0, encrypted, encrypted.Length - TagSize, TagSize);

                return encrypted;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(encryptionKey);
                CryptographicOperations.ZeroMemory(authenticationKey);
            }
        }

        private static byte[] Decrypt(byte[] encrypted)
        {
            var ciphertextLength = encrypted.Length - 1 - IvSize - TagSize;

            if (ciphertextLength <= 0 ||
                ciphertextLength % IvSize != 0 ||
                encrypted[0] != FormatVersion)
            {
                throw new InvalidDataException(
                    "The login data has an invalid format or an unsupported version.");
            }

            var (encryptionKey, authenticationKey) = DeriveKeys();

            try
            {
                using var hmac = new HMACSHA256(authenticationKey);

                var expectedTag = hmac.ComputeHash(
                    encrypted, 0, encrypted.Length - TagSize);

                if (!CryptographicOperations.FixedTimeEquals(
                        expectedTag,
                        encrypted.AsSpan(encrypted.Length - TagSize)))
                {
                    throw new CryptographicException(
                        "The login data failed integrity verification.");
                }

                var iv = new byte[IvSize];
                Buffer.BlockCopy(encrypted, 1, iv, 0, iv.Length);

                using var aes = Aes.Create();
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = encryptionKey;
                aes.IV = iv;

                using var decryptor = aes.CreateDecryptor();

                return decryptor.TransformFinalBlock(
                    encrypted, 1 + IvSize, ciphertextLength);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(encryptionKey);
                CryptographicOperations.ZeroMemory(authenticationKey);
            }
        }

        private static (byte[] EncryptionKey, byte[] AuthenticationKey) DeriveKeys()
        {
            var masterKey = new byte[Bindings.SecretKeySize];

            try
            {
                if (Bindings.GetSecretKey(masterKey, masterKey.Length)
                    != Bindings.Success)
                {
                    throw new CryptographicException(
                        "Failed to retrieve the secret key from the native plugin.");
                }

                using var hmac = new HMACSHA256(masterKey);

                return (
                    hmac.ComputeHash(Encoding.UTF8.GetBytes(
                        "dev.konosuke.libooth/login/v1/encryption")),
                    hmac.ComputeHash(Encoding.UTF8.GetBytes(
                        "dev.konosuke.libooth/login/v1/authentication")));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(masterKey);
            }
        }

        private sealed record SavedLogin(string Id, (Uri Origin, string Header)[] Cookies)
        {
            public string Id { get; } = Id;
            public (Uri Origin, string Header)[] Cookies { get; } = Cookies;
        }
    }
}