using System.Security.Cryptography;
using System.Text;
namespace CodeGraph.Server;
public sealed class ServerToken
{
    private readonly byte[] digest;
    public ServerToken(string? secret)
    {
        if(string.IsNullOrWhiteSpace(secret)||secret.Length<32||secret.Length>256||secret.Any(char.IsWhiteSpace))
            throw new ArgumentException("Set TCG_HTTP_TOKEN to a random secret of 32–256 non-whitespace characters.");
        digest=SHA256.HashData(Encoding.UTF8.GetBytes(secret));
    }
    public bool Matches(string? header)
        => header is not null && header.StartsWith("Bearer ",StringComparison.OrdinalIgnoreCase) && header.Length<=263
           && CryptographicOperations.FixedTimeEquals(digest,SHA256.HashData(Encoding.UTF8.GetBytes(header[7..])));
}
