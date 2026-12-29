using System.Security.Cryptography;
using System.Text;
using Azure;
using Azure.Core.Pipeline;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Specialized;
using Eklee.HomeMaintenance.Models;
using Microsoft.Data.Sqlite;
using OpenTelemetry;

namespace Eklee.HomeMaintenance.Services;

public sealed record BackupSasStatus(bool Configured, string? ContainerUrl, bool CanDelete);

public sealed class BackupSasSettings(IConfiguration configuration, IHostEnvironment environment, TimeProvider timeProvider,
    HttpPipelineTransport? transport = null)
{
    private static readonly HttpPipelineTransport DefaultTransport = new HttpClientTransport(new HttpClient(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        ActivityHeadersPropagator = null
    }));

    private const int NonceLength = 12;
    private const int TagLength = 16;
    private const int KeyLength = 32;

    public async Task<BackupSasStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        try
        {
            var value = await ReadAsync(cancellationToken);
            if (value is null) return new(false, null, true);
            var target = BackupSasTarget.Parse(value, DateTimeOffset.MinValue);
            return new(true, target.Container.AbsoluteUri, target.CanDelete);
        }
        catch (ApiException)
        {
            return new(true, null, false);
        }
    }

    public async Task<BackupSasStatus> SaveAsync(string? connectionString, CancellationToken cancellationToken)
    {
        var target = BackupSasTarget.Parse(connectionString, timeProvider.GetUtcNow());
        using (SuppressInstrumentationScope.Begin())
        {
            try
            {
                var container = CreateClient(target.Container, target.Signature);
                await using var pages = container.GetBlobsAsync(cancellationToken: cancellationToken)
                    .AsPages(pageSizeHint: 1).GetAsyncEnumerator(cancellationToken);
                await pages.MoveNextAsync();
                var probe = container.GetBlockBlobClient(".home-maintenance-sas-check");
                await probe.ExistsAsync(cancellationToken);
                using var content = new MemoryStream(new byte[1]);
                await probe.StageBlockAsync(Convert.ToBase64String("home-maintenance"u8), content,
                    cancellationToken: cancellationToken);
            }
            catch (RequestFailedException exception) when (exception.Status is 400 or 401 or 403 or 404)
            {
                throw new ApiException(422, ErrorCode.VALIDATION_ERROR,
                    "Azure rejected the SAS or container. Check the URL, start and expiry times, IP restrictions, and Read, Write, and List permissions.");
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                throw StorageUnavailable();
            }
        }

        try
        {
            var path = SettingsPath();
            using var cipher = await OpenCipherAsync(path, createKey: true, cancellationToken);
            await WriteAtomicallyAsync(path, Encrypt(connectionString!, cipher), overwrite: true, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or CryptographicException)
        {
            throw SettingsUnavailable();
        }
        return new(true, target.Container.AbsoluteUri, target.CanDelete);
    }

    public void Remove()
    {
        try
        {
            File.Delete(SettingsPath());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw SettingsUnavailable();
        }
    }

    public async Task<BlobContainerClient?> GetClientAsync(CancellationToken cancellationToken)
    {
        var value = await ReadAsync(cancellationToken);
        if (value is null) return null;

        try
        {
            var target = BackupSasTarget.Parse(value, timeProvider.GetUtcNow());
            return CreateClient(target.Container, target.Signature);
        }
        catch (ApiException)
        {
            throw StorageUnavailable();
        }
    }

    public static ApiException StorageUnavailable() => new(503, ErrorCode.SERVICE_UNAVAILABLE,
        "The configured SAS backup destination is unavailable. Check container access and SAS permissions or replace an expired SAS in Settings > Backups.");

    private BlobContainerClient CreateClient(Uri container, string signature) => new(container, new AzureSasCredential(signature),
        new BlobClientOptions
        {
            Transport = transport ?? DefaultTransport,
            Diagnostics = { IsLoggingEnabled = false, IsDistributedTracingEnabled = false }
        });

    private string SettingsPath()
    {
        var database = new SqliteConnectionStringBuilder(configuration.GetConnectionString("HomeMaintenance"));
        if (string.IsNullOrWhiteSpace(database.DataSource) || database.DataSource == ":memory:" || database.Mode == SqliteOpenMode.Memory)
        {
            throw SettingsUnavailable();
        }

        return Path.GetFullPath(database.DataSource, environment.ContentRootPath) + ".backup-sas";
    }

    private async Task<string?> ReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            var path = SettingsPath();
            var encrypted = await File.ReadAllBytesAsync(path, cancellationToken);
            if (encrypted.Length <= NonceLength + TagLength || encrypted.Length > 4096 * 4 + NonceLength + TagLength)
            {
                throw SettingsUnavailable();
            }

            var plaintext = new byte[encrypted.Length - NonceLength - TagLength];
            using var cipher = await OpenCipherAsync(path, createKey: false, cancellationToken);
            try
            {
                cipher.Decrypt(encrypted.AsSpan(0, NonceLength), encrypted.AsSpan(NonceLength + TagLength),
                    encrypted.AsSpan(NonceLength, TagLength), plaintext, "home-maintenance-backup-sas-v1"u8);
                return Encoding.UTF8.GetString(plaintext);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or CryptographicException)
        {
            throw SettingsUnavailable();
        }
    }

    private static byte[] Encrypt(string connectionString, AesGcm cipher)
    {
        var plaintext = Encoding.UTF8.GetBytes(connectionString);
        try
        {
            var encrypted = new byte[NonceLength + TagLength + plaintext.Length];
            RandomNumberGenerator.Fill(encrypted.AsSpan(0, NonceLength));
            cipher.Encrypt(encrypted.AsSpan(0, NonceLength), plaintext, encrypted.AsSpan(NonceLength + TagLength),
                encrypted.AsSpan(NonceLength, TagLength), "home-maintenance-backup-sas-v1"u8);
            return encrypted;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static async Task<AesGcm> OpenCipherAsync(string path, bool createKey, CancellationToken cancellationToken)
    {
        var keyPath = path + ".key";
        byte[] key;
        try
        {
            key = await File.ReadAllBytesAsync(keyPath, cancellationToken);
        }
        catch (FileNotFoundException) when (createKey)
        {
            var generated = RandomNumberGenerator.GetBytes(KeyLength);
            try
            {
                try
                {
                    await WriteAtomicallyAsync(keyPath, generated, overwrite: false, cancellationToken);
                    return new AesGcm(generated, TagLength);
                }
                catch (IOException) when (File.Exists(keyPath))
                {
                    key = await File.ReadAllBytesAsync(keyPath, cancellationToken);
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(generated);
            }
        }
        catch (FileNotFoundException)
        {
            throw SettingsUnavailable();
        }

        try
        {
            if (key.Length != KeyLength) throw SettingsUnavailable();
            return new AesGcm(key, TagLength);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static async Task WriteAtomicallyAsync(string path, byte[] content, bool overwrite, CancellationToken cancellationToken)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Options = FileOptions.Asynchronous };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            await using (var stream = new FileStream(temporary, options))
            {
                await stream.WriteAsync(content, cancellationToken);
                stream.Flush(flushToDisk: true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static ApiException SettingsUnavailable() => new(503, ErrorCode.SERVICE_UNAVAILABLE,
        "Backup SAS settings are unavailable. Check the persistent data directory or replace the SAS in Settings > Backups.");
}