using Amazon.S3.Model;
using AWSS3Operations.Data;
using AWSS3Operations.Models;
using AWSS3Operations.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using System.Collections.Concurrent;

namespace AWSS3Operations.Pages;

public class IndexModel : PageModel
{
    private readonly S3Service _s3;
    private readonly AppDbContext _db;
    public List<string> _libraries { get; set; } = new List<string>();
    private readonly IConfiguration _configuration;
    public IndexModel(S3Service s3, AppDbContext db, IConfiguration configuration)
    {
        _s3 = s3;
        _db = db;
        _configuration = configuration;
    }
    [BindProperty]
    public IFormFile? Upload { get; set; }
    [BindProperty]
    public string? LibraryCode { get; set; }
    [BindProperty]
    public string? KeyToDelete { get; set; }
    public List<S3Object> Objects { get; set; } = new();
    public string BucketName => _s3.BucketName;
    // Add this property to fix CS1061
    [BindProperty]
    public string? SelectedLibraryCode { get; set; }
    public string? StatusMessage { get; set; }
    public async Task OnGetAsync()
    {
        Objects = await _s3.ListFilesAsync();
        _libraries = await _db.FileRecords.Select(x => x.LibraryCode).Distinct().ToListAsync();
    }

    public IConfiguration Get_configuration()
    {
        return _configuration;
    }

    public async Task<IActionResult> OnPostMigrateAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(SelectedLibraryCode))
        {
            StatusMessage = "Please select a library code.";
            return Page();
        }

        var filesToMigrate = await _db.FileRecords
            .Where(f => f.LibraryCode == SelectedLibraryCode && f.FileStorage == 0)
            .ToListAsync(cancellationToken);

        if (!filesToMigrate.Any())
        {
            StatusMessage = "No files to migrate for the selected library.";
            return Page();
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

        // Prepare status message
        StatusMessage = $"Migration completed. Success: {filesToMigrate.Count - failedFiles.Count}, Failed: {failedFiles.Count}";

        if (failedFiles.Any())
        {
            foreach (var (file, error) in failedFiles)
            {
                Console.WriteLine($"Failed: {file.RelativePath} -> {error}");
                // optionally log to DB or a file
            }
        }

        return RedirectToPage();
    }
    public async Task<IActionResult> OnPostUploadAsync(CancellationToken cancellationToken)
    {
        if (Upload == null || Upload.Length == 0)
        {
            TempData["Error"] = "No file selected";
            return RedirectToPage();
        }
        var key = string.IsNullOrWhiteSpace(LibraryCode) ? Upload.FileName : LibraryCode + "/" + Upload.FileName;
        using var stream = Upload.OpenReadStream();
        await _s3.UploadFileAsync(stream, key, Upload.ContentType ?? "application/octet-stream", cancellationToken);
        // Save record to database
        var record = new FileRecord
        {
            LibraryCode = LibraryCode ?? "DEFAULT",
            FileStorage = 1, // 1 = S3
            RelativePath = key,
            FileName = Upload.FileName,
            ContentType = Upload.ContentType,
            FileSize = (int)Upload.Length,
            CreatedAt = DateTime.UtcNow
        };
        _db.FileRecords.Add(record);
        await _db.SaveChangesAsync(cancellationToken);
        TempData["Success"] = "Uploaded and saved to database";
        return RedirectToPage();
    }


    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(KeyToDelete)) return RedirectToPage();
        await _s3.DeleteFileAsync(KeyToDelete, cancellationToken);
        var record = await _db.FileRecords.FirstOrDefaultAsync(f => f.RelativePath == KeyToDelete, cancellationToken);
        if (record != null)
        {
            _db.FileRecords.Remove(record);
            await _db.SaveChangesAsync(cancellationToken);
        }
        TempData["Success"] = "Deleted from S3 and database";
        return RedirectToPage();
    }
    public async Task<IActionResult> OnGetDownloadAsync(string key, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(key)) return NotFound();
        var obj = await _s3.GetFileAsync(key, cancellationToken);
        return File(obj.ResponseStream, obj.Headers.ContentType ?? "application/octet-stream", Path.GetFileName(key));
    }


}
