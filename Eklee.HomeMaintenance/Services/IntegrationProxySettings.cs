using System.Net;
using System.Net.Sockets;

namespace Eklee.HomeMaintenance.Services;

public sealed class IntegrationProxySettings(SqliteDatabase database, IConfiguration configuration)
{
    public Task<IPAddress?> GetAsync(CancellationToken cancellationToken) => database.ExecuteAsync(async connection =>
    {
        using var command = SqliteDatabase.Command(connection, null,
            "SELECT TrustedProxyIp FROM IntegrationProxySettings WHERE Id = 1;");
        var stored = await command.ExecuteScalarAsync(cancellationToken);
        return ParseAddress(stored is null ? configuration["IntegrationKeys:TrustedProxyIp"] : stored as string);
    }, cancellationToken);

    public Task SaveAsync(IPAddress? address, CancellationToken cancellationToken) => database.ExecuteAsync(async connection =>
    {
        using var command = SqliteDatabase.Command(connection, null, """
            INSERT INTO IntegrationProxySettings (Id, TrustedProxyIp) VALUES (1, $address)
            ON CONFLICT (Id) DO UPDATE SET TrustedProxyIp = excluded.TrustedProxyIp;
            """, ("$address", (object?)address?.ToString() ?? DBNull.Value));
        await command.ExecuteNonQueryAsync(cancellationToken);
        return true;
    }, cancellationToken);

    internal static IPAddress? ParseAddress(string? value)
    {
        var text = value?.Trim();
        if (!IPAddress.TryParse(text, out var address)
            || (address.AddressFamily == AddressFamily.InterNetwork && address.ToString() != text))
        {
            return null;
        }

        address = NormalizeAddress(address);
        return IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any)
            || address.IsIPv6Multicast || (address.AddressFamily == AddressFamily.InterNetwork && address.GetAddressBytes()[0] >= 224)
            ? null : address;
    }

    internal static IPAddress NormalizeAddress(IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}