using Amazon.S3;
using AWSS3Operations.Data;
using AWSS3Operations.Models;
using AWSS3Operations.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Collections.Concurrent;

namespace AWSS3Operations.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class FilesController : ControllerBase
    {
        private readonly S3Service _s3;
        private readonly AppDbContext _db;
        private readonly IConfiguration _configuration;
        public FilesController(S3Service s3, AppDbContext db, IConfiguration configuration)
        {
            _s3 = s3;
            _db = db;
            _configuration = configuration;
        }
        // GET: api/files

        [HttpPost("Migrate/{LibraryCode}")]
        public async Task<IActionResult> MigrateFiles(string LibraryCode, CancellationToken cancellationToken)
        {
            var filesToMigrate = await _db.FileRecords
                .Where(f => f.LibraryCode == LibraryCode && f.FileStorage == 0)
                .ToListAsync(cancellationToken);
            if (!filesToMigrate.Any())
            {
                return NotFound("No files to migrate for the specified library code.");
            }
            int maxConcurrency = 5;    // number of parallel uploads
            int batchSize = 10;        // save DB every 10 files
            var maxConcurrencyConfig = _configuration["MaxConcurrency"];
            if (int.TryParse(maxConcurrencyConfig, out int configConcurrency))
            {
                maxConcurrency = configConcurrency;
            }
            var batchSizeConfig = _configuration["BatchSize"];
            if (int.TryParse(batchSizeConfig, out int configBatchSize))
            {
                batchSize = configBatchSize;
            }
            string fileshareRoot = _configuration["FileShareLocation"] ?? ""; // adjust your fileshare path
            using var semaphore = new SemaphoreSlim(maxConcurrency);
            var uploadedFiles = new ConcurrentBag<FileRecord>();
            var failedFiles = new ConcurrentBag<(FileRecord file, string error)>();
            int processedCounter = 0;
            var tasks = filesToMigrate.Select(file => Task.Run(async () =>
            {
                await semaphore.WaitAsync(cancellationToken);
                try
                {
                    var fullFilePath = Path.Combine(fileshareRoot, file.RelativePath);
                    if (!System.IO.File.Exists(fullFilePath))
                    {
                        failedFiles.Add((file, "File not found"));
                        return;
                    }

                    await using var stream = System.IO.File.OpenRead(fullFilePath);

                    // Retry logic: attempt up to 3 times
                    int retryCount = 0;
                    bool success = false;
                    while (retryCount < 3 && !success)
                    {
                        try
                        {
                            await _s3.UploadFileAsync(stream, file.RelativePath.Replace("\\", "/"), file.ContentType ?? "application/octet-stream", cancellationToken);
                            success = true;
                        }
                        catch (Exception ex)
                        {
                            retryCount++;
                            if (retryCount >= 3)
                            {
                                failedFiles.Add((file, ex.Message));
                                return;
                            }
                            await Task.Delay(2000); // wait 2 seconds before retry
                        }
                    }

                    // Mark as uploaded
                    file.FileStorage = 1;
                    file.ModifiedAt = DateTime.UtcNow;
                    uploadedFiles.Add(file);

                    // Batch save
                    int currentCount = Interlocked.Increment(ref processedCounter);
                    if (currentCount % batchSize == 0)
                    {
                        lock (_db)
                        {
                            _db.UpdateRange(uploadedFiles);
                            _db.SaveChanges();
                            uploadedFiles.Clear();
                        }
                    }
                }
                finally
                {
                    semaphore.Release();
                }
            }));
            await Task.WhenAll(tasks);

            // Save remaining uploaded files
            if (uploadedFiles.Any())
            {
                lock (_db)
                {
                    _db.UpdateRange(uploadedFiles);
                    _db.SaveChanges();
                }
            }
            if (failedFiles.Any())
            {
                foreach (var (file, error) in failedFiles)
                {
                    Console.WriteLine($"Failed: {file.RelativePath} -> {error}");
                    // optionally log to DB or a file
                }
            }
            return Ok(new
            {
                TotalFiles = filesToMigrate.Count,
                SuccessfullyMigrated = uploadedFiles.Count,
                FailedMigrations = failedFiles.Count
            });
        }

        // GET: api/files/{*key}
        [HttpGet("download/{**key}")]
        public async Task<IActionResult> Download(string key, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(key)) return BadRequest("Key required");
            try
            {
                var obj = await _s3.GetFileAsync(key, cancellationToken);
                return File(obj.ResponseStream, obj.Headers.ContentType ?? "application/octet-stream", Path.GetFileName(key));
            }
            catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return NotFound();
            }
        }


        // POST: api/files (multipart/form-data)
        [HttpPost]
        [RequestSizeLimit(50_000_000)] // 50 MB - adjust as needed
        public async Task<IActionResult> Upload([FromForm] IFormFile file, [FromForm] string? key = null, [FromForm] string? libraryCode = null, CancellationToken cancellationToken = default)
        {
            if (file == null || file.Length == 0) return BadRequest("File is required");

            var targetKey = string.IsNullOrWhiteSpace(key) ? file.FileName : key;
            using var stream = file.OpenReadStream();
            await _s3.UploadFileAsync(stream, targetKey, file.ContentType ?? "application/octet-stream", cancellationToken);

            var record = new FileRecord
            {
                LibraryCode = libraryCode ?? "DEFAULT",
                FileStorage = 1, // 1 = S3
                RelativePath = targetKey,
                FileName = Path.GetFileName(targetKey),
                ContentType = file.ContentType,
                FileSize = (int)file.Length,
                CreatedAt = DateTime.UtcNow
            };

            _db.FileRecords.Add(record);
            await _db.SaveChangesAsync(cancellationToken);

            return CreatedAtAction(nameof(Download), new { key = targetKey }, record);
        }


        // PUT: api/files/{*key} - replace an existing file (or create)
        [HttpPut("{**key}")]
        public async Task<IActionResult> Replace(string key, [FromForm] IFormFile file, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(key)) return BadRequest("Key is required");
            if (file == null || file.Length == 0) return BadRequest("File is required");

            using var stream = file.OpenReadStream();
            await _s3.ReplaceFileAsync(stream, key, file.ContentType ?? "application/octet-stream", cancellationToken);

            var record = await _db.FileRecords.FirstOrDefaultAsync(f => f.RelativePath == key, cancellationToken);
            if (record != null)
            {
                record.FileName = Path.GetFileName(key);
                record.ContentType = file.ContentType;
                record.FileSize = (int)file.Length;
                record.ModifiedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(cancellationToken);
            }

            return NoContent();
        }
        // DELETE: api/files/{*key}
        [HttpDelete("{**key}")]
        public async Task<IActionResult> Delete(string key, CancellationToken cancellationToken)
        {
            await _s3.DeleteFileAsync(key, cancellationToken);
            var record = await _db.FileRecords.FirstOrDefaultAsync(f => f.RelativePath == key, cancellationToken);
            if (record != null)
            {
                _db.FileRecords.Remove(record);
                await _db.SaveChangesAsync(cancellationToken);
            }

            return NoContent();
        }


        // Optional: return pre-signed URL
        // GET: api/files/presign/{*key}?expiresInSeconds=300
        [HttpGet("presign/{**key}")]
        public ActionResult GetPresigned(string key, int expiresInSeconds = 300)
        {
            if (string.IsNullOrEmpty(key)) return BadRequest("Key is required");
            var url = _s3.GetPreSignedURL(key, TimeSpan.FromSeconds(expiresInSeconds));
            return Ok(new { url });
        }
    }
}
