using System.Security.Cryptography;

namespace NexoLaboral.Platform.Api.Identity;

/// <summary>
/// Generates a one-time initial credential that satisfies the ASP.NET Core Identity password
/// policy configured in <see cref="OidcRegistration"/>. It is returned once to the administrator
/// who provisioned the account; it is never persisted outside Identity's password hash.
/// </summary>
public static class TemporaryPasswordGenerator
{
    private const int Length = 20;
    private const string Uppercase = "ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const string Lowercase = "abcdefghijkmnopqrstuvwxyz";
    private const string Digits = "23456789";
    private const string Symbols = "!@#$%^&*-_=+";
    private const string Pool = Uppercase + Lowercase + Digits + Symbols;

    public static string Generate()
    {
        Span<char> characters = stackalloc char[Length];
        int index = 0;

        characters[index++] = Uppercase[RandomNumberGenerator.GetInt32(Uppercase.Length)];
        characters[index++] = Lowercase[RandomNumberGenerator.GetInt32(Lowercase.Length)];
        characters[index++] = Digits[RandomNumberGenerator.GetInt32(Digits.Length)];
        characters[index++] = Symbols[RandomNumberGenerator.GetInt32(Symbols.Length)];

        for (; index < characters.Length; index++)
        {
            characters[index] = Pool[RandomNumberGenerator.GetInt32(Pool.Length)];
        }

        for (int position = characters.Length - 1; position > 0; position--)
        {
            int swap = RandomNumberGenerator.GetInt32(position + 1);
            (characters[position], characters[swap]) = (characters[swap], characters[position]);
        }

        return new string(characters);
    }
}
