using HashidsNet;
using Microsoft.Extensions.Configuration;

namespace backend.Services;

public interface IHashIdService
{
    string Encode(int id);
    int Decode(string? hashId);
}

public class HashIdService : IHashIdService
{
    private readonly Hashids _hashids;

    public HashIdService(IConfiguration config)
    {
        var salt = config["HashId:Salt"] ?? "ProDesX-HRM-Secret-Salt-2024";
        var minLength = int.TryParse(config["HashId:MinLength"], out var len) ? len : 8;
        _hashids = new Hashids(salt, minLength);
    }

    public string Encode(int id) => _hashids.Encode(id);

    public int Decode(string? hashId)
    {
        if (string.IsNullOrWhiteSpace(hashId)) return 0;
        try
        {
            var decoded = _hashids.Decode(hashId);
            return decoded.Length > 0 ? decoded[0] : 0;
        }
        catch
        {
            return 0;
        }
    }
}
