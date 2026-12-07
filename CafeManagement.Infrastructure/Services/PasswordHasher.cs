using CafeManagement.Core.Interfaces;
using System.Security.Cryptography;
using System.Text;

namespace CafeManagement.Infrastructure.Services;

public class PasswordHasher<T> : IPasswordHasher<T>
{
    public string HashPassword(T user, string password)
    {
        return BCrypt.Net.BCrypt.HashPassword(password, 11);
    }

    public PasswordVerificationResult VerifyHashedPassword(T user, string hashedPassword, string providedPassword)
    {
        if (string.IsNullOrEmpty(hashedPassword) || string.IsNullOrEmpty(providedPassword))
            return PasswordVerificationResult.Failed;

        // Check if hash is in BCrypt format ($2a$, $2b$, $2y$, $2x$)
        if (hashedPassword.StartsWith("$2a$") || hashedPassword.StartsWith("$2b$") || hashedPassword.StartsWith("$2y$") || hashedPassword.StartsWith("$2x$"))
        {
            try
            {
                return BCrypt.Net.BCrypt.Verify(providedPassword, hashedPassword)
                    ? PasswordVerificationResult.Success
                    : PasswordVerificationResult.Failed;
            }
            catch
            {
                return PasswordVerificationResult.Failed;
            }
        }

        try
        {
            var hashBytes = Convert.FromBase64String(hashedPassword);
            if (hashBytes.Length != 80)
                return PasswordVerificationResult.Failed;

            var salt = new byte[16];
            var storedHash = new byte[64];
            Array.Copy(hashBytes, 0, salt, 0, 16);
            Array.Copy(hashBytes, 16, storedHash, 0, 64);

            using (var hmac = new HMACSHA512(salt))
            {
                var computedHash = hmac.ComputeHash(Encoding.UTF8.GetBytes(providedPassword));
                for (int i = 0; i < computedHash.Length; i++)
                {
                    if (computedHash[i] != storedHash[i])
                        return PasswordVerificationResult.Failed;
                }
            }

            return PasswordVerificationResult.Success;
        }
        catch
        {
            return PasswordVerificationResult.Failed;
        }
    }
}