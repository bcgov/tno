using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using TNO.Core.Storage.Configuration;

namespace TNO.Core.Storage.Live;

/// <summary>
/// S3LiveMediaStore class, stores live media in S3.
/// </summary>
public class S3LiveMediaStore : ILiveMediaStore, IDisposable
{
    private const int MaxConcurrentDeletes = 8;

    private readonly AmazonS3Client _client;
    private readonly string _bucket;
    private readonly string _prefix;

    public S3LiveMediaStore(S3Options s3, IOptions<LiveMediaOptions> options)
    {
        _bucket = s3.BucketName;
        _prefix = options.Value.S3Prefix.Trim('/');
        _client = new AmazonS3Client(
            new BasicAWSCredentials(s3.AccessKey, s3.SecretKey),
            new AmazonS3Config
            {
                ServiceURL = s3.ServiceUrl,
                ForcePathStyle = true,
                RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
                ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
            });
    }

    private string FullKey(string key) => String.IsNullOrEmpty(_prefix) ? key : $"{_prefix}/{key}";

    public async Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken = default)
    {
        await _client.PutObjectAsync(new PutObjectRequest
        {
            BucketName = _bucket,
            Key = FullKey(key),
            InputStream = content,
            ContentType = contentType,
        }, cancellationToken);
    }

    public async Task<Stream?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await _client.GetObjectAsync(_bucket, FullKey(key), cancellationToken);
            return response.ResponseStream;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<IEnumerable<string>> ListAsync(string prefix, CancellationToken cancellationToken = default)
    {
        var keys = new List<string>();
        var request = new ListObjectsV2Request { BucketName = _bucket, Prefix = FullKey(prefix) };
        ListObjectsV2Response response;
        do
        {
            response = await _client.ListObjectsV2Async(request, cancellationToken);
            keys.AddRange((response.S3Objects ?? new List<S3Object>()).Select(o => String.IsNullOrEmpty(_prefix) ? o.Key : o.Key[(_prefix.Length + 1)..]));
            request.ContinuationToken = response.NextContinuationToken;
        } while (response.IsTruncated == true);
        return keys;
    }

    /// <summary>
    /// Delete every object under the prefix, one request per object. The multi-object delete (DeleteObjects) must carry a
    /// Content-MD5 header on our S3-compatible object store, which AWSSDK v4 no longer sends, so every call was rejected.
    /// </summary>
    public async Task DeletePrefixAsync(string prefix, CancellationToken cancellationToken = default)
    {
        var keys = await ListAsync(prefix, cancellationToken);
        var options = new ParallelOptions { MaxDegreeOfParallelism = MaxConcurrentDeletes, CancellationToken = cancellationToken };
        await Parallel.ForEachAsync(keys, options, async (key, token) => await _client.DeleteObjectAsync(_bucket, FullKey(key), token));
    }

    public void Dispose()
    {
        _client.Dispose();
        GC.SuppressFinalize(this);
    }
}
