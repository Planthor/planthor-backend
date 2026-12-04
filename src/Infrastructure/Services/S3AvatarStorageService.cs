using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Amazon.S3;
using Amazon.S3.Model;
using Application.Shared;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Infrastructure.Services;

/// <summary>
/// Implements <see cref="IAvatarStorageService"/> on top of any S3-compatible object store
/// (MinIO, AWS S3, Ceph RGW, ...).
/// </summary>
public sealed partial class S3AvatarStorageService : IAvatarStorageService
{
    private const string ContainerName = "avatars";
    private readonly IAmazonS3 _s3Client;
    private readonly string _bucketName;
    private readonly string _publicObjectPrefix;
    private readonly ILogger<S3AvatarStorageService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="S3AvatarStorageService"/> class.
    /// </summary>
    /// <param name="s3Client">The S3 client configured by <see cref="S3ClientFactory"/>.</param>
    /// <param name="configuration">The application configuration.</param>
    /// <param name="logger">The logger.</param>
    public S3AvatarStorageService(
        IAmazonS3 s3Client,
        IConfiguration configuration,
        ILogger<S3AvatarStorageService> logger)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        _s3Client = s3Client ?? throw new ArgumentNullException(nameof(s3Client));
        _logger = logger;
        _bucketName = S3ClientFactory.GetRequired(configuration, "Storage:S3:BucketName");

        // Public URL returned to clients. Defaults to the API endpoint, but usually points
        // at the externally reachable host (e.g. ingress) while ServiceUrl is in-cluster.
        var publicBaseUrl = configuration["Storage:S3:PublicBaseUrl"];
        if (string.IsNullOrWhiteSpace(publicBaseUrl))
        {
            publicBaseUrl = S3ClientFactory.GetRequired(configuration, "Storage:S3:ServiceUrl");
        }

        _publicObjectPrefix = $"{publicBaseUrl.TrimEnd('/')}/{_bucketName}/";
    }

    /// <inheritdoc/>
    public async Task<string> UploadAvatarAsync(
        Guid memberId,
        Stream fileStream,
        string contentType,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileStream);

        var extension = AvatarFileExtensions.GetExtension(contentType);
        var objectKey = $"{ContainerName}/{memberId}/{Guid.NewGuid()}.{extension}";

        // SigV4 needs the payload length up front; avatars are small, so buffer
        // non-seekable streams (e.g. HTTP response bodies) in memory.
        MemoryStream? buffer = null;
        var body = fileStream;
        if (!fileStream.CanSeek)
        {
            buffer = new MemoryStream();
            await fileStream.CopyToAsync(buffer, cancellationToken);
            buffer.Position = 0;
            body = buffer;
        }

        try
        {
            var request = new PutObjectRequest
            {
                BucketName = _bucketName,
                Key = objectKey,
                InputStream = body,
                ContentType = contentType,
                AutoCloseStream = false,
            };

            await _s3Client.PutObjectAsync(request, cancellationToken);
        }
        finally
        {
            if (buffer is not null)
            {
                await buffer.DisposeAsync();
            }
        }

        return _publicObjectPrefix + objectKey;
    }

    /// <inheritdoc/>
    public Task DeleteAvatarAsync(Uri blobUri, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(blobUri);
        return DeleteAvatarInternalAsync(blobUri, cancellationToken);
    }

    private async Task DeleteAvatarInternalAsync(Uri blobUri, CancellationToken cancellationToken)
    {
        var uriString = blobUri.AbsoluteUri;
        if (!uriString.StartsWith(_publicObjectPrefix, StringComparison.OrdinalIgnoreCase))
        {
            LogUriNotInBucket(blobUri, _bucketName);
            return;
        }

        var objectKey = Uri.UnescapeDataString(uriString[_publicObjectPrefix.Length..]);
        await _s3Client.DeleteObjectAsync(_bucketName, objectKey, cancellationToken);
    }

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Warning,
        Message = "URI '{Uri}' does not belong to bucket '{Bucket}'. Skipping delete.")]
    private partial void LogUriNotInBucket(Uri uri, string bucket);
}
