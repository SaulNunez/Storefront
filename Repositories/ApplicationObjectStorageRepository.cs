using Genbox.HttpBuilders.Enums;
using Genbox.SimpleS3.AmazonS3;
using Genbox.SimpleS3.Core.Abstracts;
using Genbox.SimpleS3.Core.Enums;
using Genbox.SimpleS3.Core.Network.Requests.Objects;
using Genbox.SimpleS3.Core.Network.Requests.S3Types;

namespace Storefront.Repositories;

public interface IApplicationObjectStorageRepository
{
    Task UploadAppIcon(string bucket, string key, Stream file, string contentType);
    Task UploadApplicationScreenshotsAsync(string bucket, string key, Stream file);

    /// <summary>
    /// Streams a binary of any size to a private object with an S3 multipart upload, reading the source
    /// asynchronously one part at a time. The upload is aborted if anything fails.
    /// No Content-Type or Content-Disposition is stored: the library drops content headers on the bodiless
    /// CreateMultipartUpload request, so downloads should set them as presigned-URL response overrides.
    /// </summary>
    Task UploadBinaryAsync(string bucket, string key, Stream file, CancellationToken token = default);

    Task DeleteObjectAsync(string bucket, string key);

    /// <summary>
    /// A presigned GET URL for a private object, valid for <paramref name="expiresIn"/>. The browser saves it
    /// as <paramref name="fileName"/> with <paramref name="contentType"/>, set as response overrides because
    /// the objects themselves carry neither.
    /// </summary>
    string CreateDownloadLink(string bucket, string key, string fileName, string contentType, TimeSpan expiresIn);
}

public class ApplicationObjectStorageRepository(Lazy<AmazonS3Client> lazyClient) : IApplicationObjectStorageRepository
{
    private AmazonS3Client client => lazyClient.Value;

    /// <summary>S3 parts must be at least 5 MB except the last; 16 MB keeps memory per upload bounded.</summary>
    private const int PartSize = 16 * 1024 * 1024;

    public async Task UploadAppIcon(string bucket, string key, Stream file, string contentType)
    {
        IUpload upload = client.CreateUpload(bucket, key)
                        .WithAccessControl(ObjectCannedAcl.PublicRead)
                        .WithCacheControl(CacheControlType.NoCache)
                        .WithContentType(contentType)
                        .WithEncryption();

        // Icons are small (the controller caps them), so buffer and send a single PUT; multipart is for large binaries.
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer);
        var uploadResponse = await upload.UploadDataAsync(buffer.ToArray());
        if (!uploadResponse.IsSuccess)
        {
            throw new InvalidOperationException($"Uploading {key} to bucket {bucket} failed with status {uploadResponse.StatusCode}.");
        }
    }

    public async Task UploadApplicationScreenshotsAsync(string bucket, string key, Stream file)
    {
        IUpload upload = client.CreateUpload(bucket, key)
                        .WithAccessControl(ObjectCannedAcl.PublicRead)
                        .WithCacheControl(CacheControlType.NoCache)
                        .WithEncryption();

        var uploadResponse = await upload.UploadMultipartAsync(file);
    }

    // The library's own UploadMultipartAsync reads the stream synchronously, which Kestrel forbids on a
    // request body, and doesn't abort on failure, so the parts are driven here instead.
    public async Task UploadBinaryAsync(string bucket, string key, Stream file, CancellationToken token = default)
    {
        var create = await client.CreateMultipartUploadAsync(bucket, key, request => request.SseAlgorithm = SseAlgorithm.Aes256, token);
        if (!create.IsSuccess)
        {
            throw new InvalidOperationException($"Starting the upload of {key} to bucket {bucket} failed with status {create.StatusCode}.");
        }

        try
        {
            var parts = new List<S3PartInfo>();
            var buffer = new byte[PartSize];
            while (true)
            {
                var read = await file.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, token);
                if (read == 0 && parts.Count > 0)
                {
                    break;
                }

                var partNumber = parts.Count + 1;
                using var part = new MemoryStream(buffer, 0, read, writable: false);
                var response = await client.UploadPartAsync(bucket, key, partNumber, create.UploadId, part, token: token);
                if (!response.IsSuccess)
                {
                    throw new InvalidOperationException($"Uploading part {partNumber} of {key} failed with status {response.StatusCode}.");
                }
                parts.Add(new S3PartInfo(response.ETag, partNumber));

                if (read < buffer.Length)
                {
                    break;
                }
            }

            var complete = await client.CompleteMultipartUploadAsync(bucket, key, create.UploadId, parts, token: token);
            if (!complete.IsSuccess)
            {
                throw new InvalidOperationException($"Completing the upload of {key} failed with status {complete.StatusCode}.");
            }
        }
        catch
        {
            try
            {
                await client.AbortMultipartUploadAsync(bucket, key, create.UploadId, token: CancellationToken.None);
            }
            catch
            {
                // Keep the original error. A bucket lifecycle rule can clean up uploads that fail to abort.
            }
            throw;
        }
    }

    public async Task DeleteObjectAsync(string bucket, string key)
    {
        var response = await client.DeleteObjectAsync(bucket, key);
        if (!response.IsSuccess)
        {
            throw new InvalidOperationException($"Deleting {key} from bucket {bucket} failed with status {response.StatusCode}.");
        }
    }

    public string CreateDownloadLink(string bucket, string key, string fileName, string contentType, TimeSpan expiresIn)
    {
        var request = new GetObjectRequest(bucket, key);
        request.ResponseContentDisposition.Set(ContentDispositionType.Attachment, fileName);
        request.ResponseContentType.Set(contentType);
        return client.SignRequest(request, expiresIn);
    }
}
