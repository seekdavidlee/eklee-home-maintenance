using System.Globalization;
using System.Text.RegularExpressions;
using Eklee.HomeMaintenance.Models;
using Microsoft.AspNetCore.WebUtilities;

namespace Eklee.HomeMaintenance.Services;

public static class BackupSasTarget
{
    public static (Uri Container, string Signature, bool CanDelete) Parse(string? connectionString, DateTimeOffset now)
    {
        var input = connectionString is { Length: > 0 and <= 4096 } ? connectionString.Trim() : string.Empty;
        var queryStart = input.IndexOf('?');
        const string endpointPrefix = "BlobEndpoint=";
        const string signaturePrefix = "SharedAccessSignature=";
        var fields = queryStart >= 0 && !input.Contains(';')
            ? new[] { endpointPrefix + input[..queryStart], signaturePrefix + input[(queryStart + 1)..] }
            : input.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var endpoint = fields.FirstOrDefault(field => field.StartsWith(endpointPrefix, StringComparison.OrdinalIgnoreCase));
        var signature = fields.FirstOrDefault(field => field.StartsWith(signaturePrefix, StringComparison.OrdinalIgnoreCase));
        if (fields.Length != 2 || endpoint is null || signature is null ||
            !Uri.TryCreate(endpoint[endpointPrefix.Length..], UriKind.Absolute, out var container) ||
            !Regex.IsMatch(container.OriginalString, @"\Ahttps://[a-z0-9]{3,24}\.blob\.core\.windows\.net/[a-z0-9](?:[a-z0-9]|-(?=[a-z0-9])){1,61}[a-z0-9]\z", RegexOptions.CultureInvariant))
        {
            throw Invalid("Enter an HTTPS Azure Blob container SAS URL or a connection string with BlobEndpoint and SharedAccessSignature.");
        }

        var token = signature[signaturePrefix.Length..].TrimStart('?');
        if (token.Any(character => char.IsWhiteSpace(character) || character is '#' or '?'))
        {
            throw Invalid("The SAS query string is not valid.");
        }

        var query = QueryHelpers.ParseQuery(token);
        if (query.Values.Any(values => values.Count != 1) || query.GetValueOrDefault("sr") != "c" ||
            string.IsNullOrWhiteSpace(query.GetValueOrDefault("sig")) || string.IsNullOrWhiteSpace(query.GetValueOrDefault("sv")) ||
            !DateTimeOffset.TryParse(query.GetValueOrDefault("se"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var expires))
        {
            throw Invalid("Use an Azure Blob SAS scoped to the container with a valid expiry time.");
        }

        if (expires <= now)
        {
            throw Invalid("The SAS has expired. Generate a new container SAS.");
        }

        var permissions = query.GetValueOrDefault("sp").ToString();
        if (!permissions.Contains('r') || !permissions.Contains('w') || !permissions.Contains('l'))
        {
            throw Invalid("The container SAS needs Read, Write, and List permissions.");
        }

        return (container, token, permissions.Contains('d'));
    }

    private static ApiException Invalid(string message) => new(422, ErrorCode.VALIDATION_ERROR, message);
}