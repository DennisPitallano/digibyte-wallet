using System.Security.Cryptography;

namespace DigiByte.Pay.Api.Services;

/// <summary>The random part of an id: lower-case letters and digits that can't be mistaken for each other.</summary>
public static class RandomId
{
    public static string New(int length) => RandomNumberGenerator.GetString("abcdefghijkmnpqrstuvwxyz23456789", length);
}
