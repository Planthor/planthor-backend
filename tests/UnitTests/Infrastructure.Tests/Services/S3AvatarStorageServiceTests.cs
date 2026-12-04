using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Amazon.S3;
using Amazon.S3.Model;
using Infrastructure.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace Infrastructure.Tests.Services;

public class S3AvatarStorageServiceTests
{
    private const string BucketName = "planthor-avatars";
    private const string ServiceUrl = "http://minio.minio.svc.cluster.local:9000";
    private const string PublicBaseUrl = "https://s3.example.test";

    private static IConfiguration CreateConfig(
        string? bucketName = BucketName,
        string? serviceUrl = ServiceUrl,
        string? publicBaseUrl = PublicBaseUrl)
    {
        var values = new Dictionary<string, string?>
        {
            ["Storage:S3:BucketName"] = bucketName,
            ["Storage:S3:ServiceUrl"] = serviceUrl,
            ["Storage:S3:PublicBaseUrl"] = publicBaseUrl,
            ["Storage:S3:AccessKey"] = "access",
            ["Storage:S3:SecretKey"] = "secret",
        };

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    private static (IAmazonS3 client, S3AvatarStorageService service) Create(IConfiguration? config = null)
    {
        var client = Substitute.For<IAmazonS3>();
        client.PutObjectAsync(Arg.Any<PutObjectRequest>(), Arg.Any<CancellationToken>())
            .Returns(new PutObjectResponse());
        client.DeleteObjectAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new DeleteObjectResponse());

        var logger = Substitute.For<ILogger<S3AvatarStorageService>>();
        return (client, new S3AvatarStorageService(client, config ?? CreateConfig(), logger));
    }

    [Fact]
    public void Constructor_MissingBucketName_ThrowsInvalidOperationException()
    {
        Assert.Throws<InvalidOperationException>(() => Create(CreateConfig(bucketName: null)));
    }

    [Fact]
    public async Task UploadAvatarAsync_PutsObjectAndReturnsPublicUrl()
    {
        var (client, service) = Create();
        var memberId = Guid.NewGuid();
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("fake-image"));

        var result = await service.UploadAvatarAsync(memberId, stream, "image/png", CancellationToken.None);

        Assert.StartsWith($"{PublicBaseUrl}/{BucketName}/avatars/{memberId}/", result);
        Assert.EndsWith(".png", result);
        await client.Received(1).PutObjectAsync(
            Arg.Is<PutObjectRequest>(r =>
                r != null && r.BucketName == BucketName
                && r.Key!.StartsWith($"avatars/{memberId}/", StringComparison.Ordinal)
                && r.ContentType == "image/png"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UploadAvatarAsync_NoPublicBaseUrl_FallsBackToServiceUrl()
    {
        var (_, service) = Create(CreateConfig(publicBaseUrl: null));
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("fake-image"));

        var result = await service.UploadAvatarAsync(Guid.NewGuid(), stream, "image/jpeg", CancellationToken.None);

        Assert.StartsWith($"{ServiceUrl}/{BucketName}/avatars/", result);
    }

    [Fact]
    public async Task UploadAvatarAsync_NonSeekableStream_IsBuffered()
    {
        var (client, service) = Create();
        var payload = Encoding.UTF8.GetBytes("fake-image");
        using var inner = new MemoryStream(payload);
        using var stream = new NonSeekableStream(inner);

        // Capture during the call: the service disposes its buffer afterwards.
        bool? uploadedSeekable = null;
        long? uploadedLength = null;
        client.PutObjectAsync(Arg.Any<PutObjectRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var body = call.Arg<PutObjectRequest>()!.InputStream!;
                uploadedSeekable = body.CanSeek;
                uploadedLength = body.Length;
                return new PutObjectResponse();
            });

        await service.UploadAvatarAsync(Guid.NewGuid(), stream, "image/jpeg", CancellationToken.None);

        Assert.True(uploadedSeekable);
        Assert.Equal(payload.Length, uploadedLength);
    }

    [Fact]
    public async Task DeleteAvatarAsync_ValidUri_DeletesObjectKey()
    {
        var (client, service) = Create();
        const string objectKey = "avatars/some-member-id/file.jpg";

        await service.DeleteAvatarAsync(
            new Uri($"{PublicBaseUrl}/{BucketName}/{objectKey}"), CancellationToken.None);

        await client.Received(1).DeleteObjectAsync(BucketName, objectKey, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteAvatarAsync_UriNotMatchingBucket_SkipsDelete()
    {
        var (client, service) = Create();

        await service.DeleteAvatarAsync(
            new Uri($"{PublicBaseUrl}/other-bucket/avatars/file.jpg"), CancellationToken.None);

        await client.DidNotReceive().DeleteObjectAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteAvatarAsync_NullUri_ThrowsArgumentNullException()
    {
        var (_, service) = Create();

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.DeleteAvatarAsync(null!, CancellationToken.None));
    }

    private sealed class NonSeekableStream(Stream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
