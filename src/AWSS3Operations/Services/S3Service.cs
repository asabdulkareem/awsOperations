using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.S3.Transfer;
using AWSS3Operations.Models;
using Microsoft.Extensions.Options;

namespace AWSS3Operations.Services
{
    public class S3Service
    {
        private readonly IAmazonS3 _s3Client;
        private readonly AwsOptions _options;
        public S3Service(IOptions<AwsOptions> options)
        {
            _options = options.Value;
            var regionEndpoint = RegionEndpoint.GetBySystemName(_options.Region);

            var credentials = new BasicAWSCredentials(_options.AWS_Key_Id, _options.AWS_Secret_Key);
            var AWSConfigsS3 = new AmazonS3Config
            {
                RegionEndpoint = regionEndpoint,
                ForcePathStyle = _options.ForcePathStyle
            };
            // Client will pick up credentials from the environment, shared credentials file (~/.aws/credentials), or IAM role.
            _s3Client = new AmazonS3Client(credentials, AWSConfigsS3);
        }
        public string BucketName => _options.BucketName;
        public async Task UploadFileAsync(Stream stream, string key, string contentType, CancellationToken cancellationToken = default)
        {
            var uploadRequest = new TransferUtilityUploadRequest
            {
                InputStream = stream,
                Key = key,
                BucketName = BucketName,
                ContentType = contentType
            };
            var transfer = new TransferUtility(_s3Client);
            await transfer.UploadAsync(uploadRequest, cancellationToken);
        }
        public async Task<List<S3Object>> ListFilesAsync(string prefix = "", CancellationToken cancellationToken = default)
        {
            var request = new ListObjectsV2Request
            {
                BucketName = BucketName,
                Prefix = prefix ?? string.Empty
            };
            var response = await _s3Client.ListObjectsV2Async(request, cancellationToken);
            if (response.S3Objects == null || response.S3Objects.Count <= 0)
                return [];
            return response.S3Objects.ToList();
        }
        public async Task<GetObjectResponse> GetFileAsync(string key, CancellationToken cancellationToken = default)
        {
            var request = new GetObjectRequest
            {
                BucketName = BucketName,
                Key = key
            };
            return await _s3Client.GetObjectAsync(request, cancellationToken);
        }
        public async Task DeleteFileAsync(string key, CancellationToken cancellationToken = default)
        {
            var request = new DeleteObjectRequest
            {
                BucketName = BucketName,
                Key = key
            };
            await _s3Client.DeleteObjectAsync(request, cancellationToken);
        }
        // Update metadata or replace object - we implement replace by re-uploading the object with same key.
        public async Task ReplaceFileAsync(Stream stream, string key, string contentType, CancellationToken cancellationToken = default)
        {
            await UploadFileAsync(stream, key, contentType, cancellationToken);
        }
        // Optionally create a presigned URL (useful for direct downloads)
        public string GetPreSignedURL(string key, TimeSpan expiresIn)
        {
            var request = new Amazon.S3.Model.GetPreSignedUrlRequest
            {
                BucketName = BucketName,
                Key = key,
                Expires = DateTime.UtcNow.Add(expiresIn)
            };
            return _s3Client.GetPreSignedURL(request);
        }
    }
}
