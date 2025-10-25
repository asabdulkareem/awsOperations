using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using S3Migrator.Data;
using System.Collections.Concurrent;
using System.Diagnostics;

namespace S3Migrator.Services
{
    public class MigrationWorker : BackgroundService
    {
        private readonly IDbContextFactory<MigrationDbContext> _dbFactory;
        private readonly MigrationOptions _opt;
        private readonly S3Options _s3;
        private readonly S3Uploader _uploader;
        private readonly Metrics _metrics;
        private readonly ILogger<MigrationWorker> _log;

        public MigrationWorker(
            IDbContextFactory<MigrationDbContext> dbFactory,
            IOptions<MigrationOptions> opt,
            IOptions<S3Options> s3,
            S3Uploader uploader,
            Metrics metrics,
            ILogger<MigrationWorker> log)
        {
            _dbFactory = dbFactory;
            _opt = opt.Value;
            _s3 = s3.Value;
            _uploader = uploader;
            _metrics = metrics;
            _log = log;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _log.LogInformation("Starting migration to s3://{Bucket}/{Prefix} with parallelism={Dop}, batch={Batch}, library={Library}",
                _s3.Bucket, _s3.Prefix, _opt.MaxDegreeOfParallelism, _opt.BatchSize, _opt.LibraryCode ?? "(all)");

            long lastId = 0;
            var sw = Stopwatch.StartNew();

            while (!stoppingToken.IsCancellationRequested)
            {
                using var db = await _dbFactory.CreateDbContextAsync(stoppingToken);

                var query = db.Files
                    .AsNoTracking()
                    .Where(f => f.FileStorage == 0 && f.Id > lastId);

                if (!string.IsNullOrEmpty(_opt.LibraryCode))
                    query = query.Where(f => f.LibraryCode == _opt.LibraryCode);


                var batch = await query
                    .OrderBy(f => f.Id)
                    .Take(_opt.BatchSize)
                    .ToListAsync(stoppingToken);

                if (batch.Count == 0)
                {
                    _log.LogInformation("No more records to migrate. Exiting.");
                    break;
                }

                lastId = batch[^1].Id;

                var toUpdate = new ConcurrentBag<long>();

                await Parallel.ForEachAsync(batch, new ParallelOptions
                {
                    MaxDegreeOfParallelism = _opt.MaxDegreeOfParallelism,
                    CancellationToken = stoppingToken
                }, async (fr, ct) =>
                {
                    _metrics.IncAttempted();

                    // Optional: Skip if object already exists in S3 (useful for retries)
                    var keyKeyFormat = _opt.S3KeyFormat
                        .Replace("{library}", fr.LibraryCode)
                        .Replace("{relativePath}", fr.RelativePath.Replace('\\', '/'));
                    var finalKey = string.IsNullOrEmpty(_s3.Prefix) ? keyKeyFormat : $"{_s3.Prefix.TrimEnd('/')}/{keyKeyFormat}";

                    if (_opt.SkipIfS3Exists)
                    {
                        var exists = await _uploader.ExistsAsync(finalKey, ct);
                        if (exists)
                        {
                            toUpdate.Add(fr.Id);
                            _metrics.IncSkipped();
                            return;
                        }
                    }

                    var ok = await _uploader.UploadAsync(fr, _opt.SourceRoot, _opt.S3KeyFormat, _metrics, ct);
                    if (ok)
                    {
                        toUpdate.Add(fr.Id);
                    }
                });

                // Batch DB updates to set IsMoved = 1
                using var dbUpdate = await _dbFactory.CreateDbContextAsync(stoppingToken);
                var ids = toUpdate.ToArray();
                _log.LogInformation("Batch complete: {Uploaded} uploaded, {Skipped} skipped, updating DB...", ids.Length, 0);

                // Break into chunks for SQL parameter limits
                foreach (var chunk in ids.Chunk(_opt.DbUpdateBatchSize))
                {
                    var idList = string.Join(",", chunk);
                    var sql = $"UPDATE [YourFileTable] SET IsMoved = 1 WHERE Id IN ({idList})";
                    await dbUpdate.Database.ExecuteSqlRawAsync(sql, stoppingToken);
                }

                _log.LogInformation("DB updated for {Count} items. Elapsed: {Elapsed:n1}s", ids.Length, sw.Elapsed.TotalSeconds);
            }

            _log.LogInformation("Migration finished. Succeeded={Succeeded}, Failed={Failed}, Skipped={Skipped}",
                _metrics.Snapshot().GetType().GetProperty("succeeded")?.GetValue(_metrics.Snapshot()),
                _metrics.Snapshot().GetType().GetProperty("failed")?.GetValue(_metrics.Snapshot()),
                _metrics.Snapshot().GetType().GetProperty("skipped")?.GetValue(_metrics.Snapshot()));
        }
    }
}
