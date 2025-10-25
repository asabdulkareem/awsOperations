using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Contrib.WaitAndRetry;
using S3Migrator.Models;

namespace S3Migrator.Services
{
    public class S3Uploader
    {
        private readonly IAmazonS3 _s3;
        private readonly S3Options _opt;

        private readonly IAsyncPolicy _policy;

        public S3Uploader(IAmazonS3 s3, IOptions<S3Options> opt)
        {
            _s3 = s3;
            _opt = opt.Value;

            var delay = Backoff.DecorrelatedJitterBackoffV2(TimeSpan.FromMilliseconds(200), 8, fastFirst: true);
            _policy = Policy
                .Handle<Exception>()
                .WaitAndRetryAsync(delay);
        }

        public async Task<bool> UploadAsync(FileRecord fr, string sourceRoot, string keyFormat, Metrics metrics, CancellationToken ct)
        {
            var localPath = Path.Combine(sourceRoot, fr.RelativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(localPath))
            {
                metrics.IncFailed();
                return false;
            }

            using var fs = File.Open(localPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var bytes = fs.Length;

            // Compute MD5 for integrity for small objects
            //using var md5 = MD5.Create();
            //var hash = await md5.ComputeHashAsync(fs, ct);
            //var contentMD5 = Convert.ToBase64String(hash);
            fs.Position = 0;

            var key = keyFormat
                .Replace("{library}", fr.LibraryCode)
                .Replace("{relativePath}", fr.RelativePath.Replace('\\', '/'));

            if (!string.IsNullOrEmpty(_opt.Prefix))
                key = $"{_opt.Prefix.TrimEnd('/')}/{key}";

            var req = new PutObjectRequest
            {
                BucketName = _opt.Bucket,
                Key = key,
                InputStream = fs,
                AutoCloseStream = false,
                ContentType = fr.ContentType ?? "application/octet-stream",
                StorageClass = S3StorageClass.FindValue(_opt.StorageClass),
                ServerSideEncryptionMethod = ServerSideEncryptionMethod.FindValue(_opt.ServerSideEncryption),
            };

            try
            {
                await _policy.ExecuteAsync(async _ =>
                {
                    fs.Position = 0; // reset on retry
                    await _s3.PutObjectAsync(req, ct);
                }, ct);

                metrics.IncSucceeded(bytes);
                return true;
            }
            catch
            {
                metrics.IncFailed();
                return false;
            }
        }

        public async Task<bool> ExistsAsync(string key, CancellationToken ct)
        {
            try
            {
                var meta = await _s3.GetObjectMetadataAsync(_opt.Bucket, key, ct);
                return meta.HttpStatusCode == System.Net.HttpStatusCode.OK;
            }
            catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return false;
            }
            catch (Exception ex)
            {
                return false;
            }
        }
    }
}
