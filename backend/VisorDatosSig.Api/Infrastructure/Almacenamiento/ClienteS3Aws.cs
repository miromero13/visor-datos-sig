using System.Net;
using System.Runtime.CompilerServices;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

namespace VisorDatosSig.Api;

public sealed record ObjetoS3(byte[] Contenido, string? ContentType);

/// <summary>The few S3 operations the photo store needs; tests use an in-memory implementation (no network).</summary>
public interface IClienteS3
{
    Task PutAsync(string bucket, string key, byte[] contenido, string contentType, CancellationToken cancellationToken);
    /// <summary>The object, or null when it does not exist.</summary>
    Task<ObjetoS3?> GetAsync(string bucket, string key, CancellationToken cancellationToken);
    /// <summary>Size of the object, or null when it does not exist.</summary>
    Task<long?> HeadAsync(string bucket, string key, CancellationToken cancellationToken);
    /// <summary>Deleting a missing object is not an error (S3 answers 204).</summary>
    Task DeleteAsync(string bucket, string key, CancellationToken cancellationToken);
    IAsyncEnumerable<string> ListAsync(string bucket, string prefix, CancellationToken cancellationToken);
    /// <summary>One cheap listing (one key at most) under the prefix: the endpoint answers, the key is valid and can read the bucket.</summary>
    Task<bool> BucketAccesibleAsync(string bucket, string prefix, CancellationToken cancellationToken);
}

/// <summary>
/// <see cref="IClienteS3"/> with the official AWS SDK for .NET against an S3-compatible endpoint (Garage): path-style
/// addresses, custom <c>ServiceURL</c>, signing region <c>Almacenamiento__S3__Region</c>. Checksums are computed only
/// when an operation requires them and uploads are not chunk-encoded, for compatibility with S3-compatible servers.
/// No ACL is ever sent: objects stay private.
/// </summary>
public sealed class ClienteS3Aws(AlmacenamientoS3Options options) : IClienteS3, IDisposable
{
    private readonly AmazonS3Client cliente = new(new BasicAWSCredentials(options.AccessKey, options.SecretKey), Config(options));

    internal static AmazonS3Config Config(AlmacenamientoS3Options options) => new()
    {
        ServiceURL = options.Endpoint,
        AuthenticationRegion = options.Region,
        ForcePathStyle = true,
        RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
        ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
        Timeout = TimeSpan.FromSeconds(30),
        MaxErrorRetry = 2
    };

    internal static PutObjectRequest Put(string bucket, string key, byte[] contenido, string contentType) => new()
    {
        BucketName = bucket,
        Key = key,
        InputStream = new MemoryStream(contenido, writable: false),
        AutoCloseStream = true,
        ContentType = contentType,
        UseChunkEncoding = false
    };

    public async Task PutAsync(string bucket, string key, byte[] contenido, string contentType, CancellationToken cancellationToken) =>
        await cliente.PutObjectAsync(Put(bucket, key, contenido, contentType), cancellationToken);

    public async Task<ObjetoS3?> GetAsync(string bucket, string key, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await cliente.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key }, cancellationToken);
            using var buffer = new MemoryStream();
            await response.ResponseStream.CopyToAsync(buffer, cancellationToken);
            return new ObjetoS3(buffer.ToArray(), response.Headers.ContentType);
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<long?> HeadAsync(string bucket, string key, CancellationToken cancellationToken)
    {
        try
        {
            var response = await cliente.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key }, cancellationToken);
            return response.ContentLength;
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task DeleteAsync(string bucket, string key, CancellationToken cancellationToken) =>
        await cliente.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key }, cancellationToken);

    public async IAsyncEnumerable<string> ListAsync(string bucket, string prefix, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var request = new ListObjectsV2Request { BucketName = bucket, Prefix = prefix };
        while (true)
        {
            var response = await cliente.ListObjectsV2Async(request, cancellationToken);
            foreach (var objeto in response.S3Objects ?? []) yield return objeto.Key;
            if (response.IsTruncated != true || string.IsNullOrEmpty(response.NextContinuationToken)) yield break;
            request.ContinuationToken = response.NextContinuationToken;
        }
    }

    public async Task<bool> BucketAccesibleAsync(string bucket, string prefix, CancellationToken cancellationToken)
    {
        await cliente.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = prefix, MaxKeys = 1 }, cancellationToken);
        return true;
    }

    public void Dispose() => cliente.Dispose();
}
