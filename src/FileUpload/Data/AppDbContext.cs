using FileUpload.Model;
using Microsoft.EntityFrameworkCore;

namespace FileUpload.Data
{
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options)
            : base(options) { }

        public DbSet<FileRecord> FileRecords { get; set; } = default!;
    }
}
